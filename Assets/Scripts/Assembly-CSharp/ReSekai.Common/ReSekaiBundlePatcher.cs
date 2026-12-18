#if UNITY_STANDALONE && !UNITY_STANDALONE_OSX
#define RESEKAI_CONVERT_TEXTURES // ASTC to BC7 (vltex); not on macOS, whose iOS files keep ASTC, which Apple GPUs sample
#endif
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Opens encrypted Sekai AssetBundles for AssetBundle.LoadFromStream / LoadFromStreamAsync.
	/// - On Android / iOS / Editor: returns the native zero-overhead AssetBundleStream directly.
	///   Exceptions, as a converted copy: meshes that scripts read, and the character shaders on old Mali drivers.
	/// - On Windows / Linux / macOS Standalone (OpenGLCore):
	///   1. Decrypts the Sekai 4-byte header + 128-byte bit-inversion cleanly.
	///   2. Patches UnityFS SerializedFile targetPlatform (Android=13 -> Win64=19 / Linux64=24 / OSX=2).
	///   3. For bundles containing Unity Shader assets (ClassID 48), converts Android GLES3x (platform 9)
	///      shader subprograms to OpenGLCore (platform 15, GLCore32/GLCore43, GLSL #version 430),
	///      allowing Desktop OpenGLCore players to render official Android CDN AssetBundles natively.
	///   4. Converts ASTC textures to BC7, which desktop GPUs can sample, and keeps the result on disk.
	///   5. Uses a self-contained, exact LZ4 block codec (avoiding IL2CPP-decompiled LZ4Codec truncation bugs
	///      that previously truncated .resS archive node names).
	/// - In the browser (WebGL 2): only the targetPlatform is patched (Android=13 -> WebGL=20). WebGL 2 runs the GLES3x
	///   shader programs as they are, and Unity decompresses ASTC itself where the browser cannot sample it.
	///   The result is a session file, like the downloads (in browser memory, not in the wasm heap).
	/// </summary>
	public static partial class ReSekaiBundlePatcher
	{
		private const uint ShaderPlatformGLES3x = 9u;
		private const uint ShaderPlatformOpenGLCore = 15u;

		public static Stream OpenBundleStream(string storagePath)
		{
			bool readable = KeepsMeshesReadable(storagePath), precise = KeepsFullPrecision(storagePath);
			int runtimeTargetPlatform = ConversionPlatform;
			if (runtimeTargetPlatform < 0 && !readable && !precise)
			{
				return OpenAsStored(storagePath);
			}

#if UNITY_WEBGL
			// The patched copy goes to a session file: the page's files keep their bytes in browser memory, outside the
			// wasm heap (which never shrinks, and WebGL drawing breaks past 2 GB). A MemoryStream would hold the whole
			// bundle in the managed heap for as long as the bundle is open.
			string cachePath = GetPatchedPath(storagePath, readable, precise);
			Stream cached = TryOpenPatched(cachePath);
			if (cached != null) return cached;
			byte[] plain = ReadDecrypted(storagePath);
			try
			{
				byte[] patched = PatchUnityFsBundle(plain, runtimeTargetPlatform, readable, precise);
				return StorePatched(cachePath, patched) ?? new MemoryStream(patched, writable: false);
			}
			catch (Exception ex)
			{
				lock (failedPaths) failedPaths.Add(storagePath);
				Debug.LogError($"[ReSekaiBundlePatcher] '{storagePath}': {ex.GetType().Name}: {ex.Message}");
				return new MemoryStream(plain, writable: false);
			}
#else
			string cachePath = GetPatchedPath(storagePath, readable, precise);
			Stream cached = TryOpenPatched(cachePath);
			if (cached != null) return cached;

			System.Threading.Tasks.Task running;
			lock (preparing) preparing.TryGetValue(cachePath, out running);
			if (running != null)
			{
				// A worker is converting this file already (synchronous load during an async one): wait for its copy.
				running.Wait();
				cached = TryOpenPatched(cachePath);
				if (cached != null) return cached;
			}

			byte[] decrypted = ReadDecrypted(storagePath);
			if (IsPatchFailure(storagePath))
			{
				// Already failed on a worker thread (PrepareInBackground): don't freeze on it again.
				return new MemoryStream(decrypted, writable: false);
			}
			try
			{
				byte[] patched = PatchUnityFsBundle(decrypted, runtimeTargetPlatform, readable, precise);
				return StorePatched(cachePath, patched) ?? new MemoryStream(patched, writable: false);
			}
			catch (Exception ex)
			{
				lock (failedPaths) failedPaths.Add(storagePath);
				Debug.LogError($"[ReSekaiBundlePatcher] '{storagePath}': {ex.GetType().Name}: {ex.Message}");
				return new MemoryStream(decrypted, writable: false);
			}
#endif
		}

		/// <summary>The platform number converted copies get; below 0 where the game's bundles load as they are.</summary>
		private static int ConversionPlatform =>
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
			-1;
#else
			GetRuntimeTargetPlatform();
#endif

		// =========================================================================
		// Meshes scripts have to read
		// =========================================================================

		/// <summary>Files registered by <see cref="KeepMeshesReadable"/>, by their path on disk.</summary>
		private static readonly HashSet<string> readablePaths = new HashSet<string>();

		/// <summary>
		/// The game's meshes are not readable from scripts. From the next time this file is opened on, its meshes are
		/// (Mesh.isReadable), in a converted copy on every platform; other files open as before. A bundle that is open
		/// already keeps the meshes it has.
		/// </summary>
		public static void KeepMeshesReadable(string storagePath)
		{
			if (string.IsNullOrEmpty(storagePath)) return;
			lock (readablePaths) readablePaths.Add(storagePath);
		}

		private static bool KeepsMeshesReadable(string storagePath)
		{
			lock (readablePaths) return readablePaths.Contains(storagePath);
		}

		// =========================================================================
		// Character shaders on old Mali drivers
		// =========================================================================

		/// <summary>Files registered by <see cref="UseBundle"/> for <see cref="breaksMixedPrecision"/>, by their path on disk.</summary>
		private static readonly HashSet<string> precisePaths = new HashSet<string>();

		/// <summary>
		/// The GLES driver of the first Valhall Mali chips hands the character shader wrong texture coordinates when the
		/// values between its two stages mix highp and mediump: every character drawn in the colours of its texture's
		/// corner (iQOO U3, Mali-G57, driver r21p0: 2026-12). With the same programs in highp only it is right.
		/// </summary>
		private static bool breaksMixedPrecision = false;

#if UNITY_ANDROID && !UNITY_EDITOR
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
		private static void CheckDriver()
		{
			breaksMixedPrecision = IsOldValhallDriver(SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceVersion);
			if (breaksMixedPrecision) Debug.Log("[ReSekaiBundlePatcher] character shaders in full precision: " + SystemInfo.graphicsDeviceVersion);
		}
#endif

		/// <summary>"Mali-G57 MC3" with "OpenGL ES 3.2 v1.r21p0-01rel0.…": drivers from r30 on came with Android 12.</summary>
		public static bool IsOldValhallDriver(string gpu, string version)
		{
			if (!System.Text.RegularExpressions.Regex.IsMatch(gpu ?? string.Empty, @"^Mali-G(57|68|77|78)\b")) return false;
			System.Text.RegularExpressions.Match release = System.Text.RegularExpressions.Regex.Match(version ?? string.Empty, @"\br(\d+)p\d+");
			return !release.Success || int.Parse(release.Groups[1].Value) < 30;
		}

		/// <summary>Tells which bundle a file holds, before it is opened.</summary>
		public static void UseBundle(string bundleName, string storagePath)
		{
			if (!breaksMixedPrecision || bundleName != "shader/live") return;
			lock (precisePaths) precisePaths.Add(storagePath);
		}

		private static bool KeepsFullPrecision(string storagePath)
		{
			if (!breaksMixedPrecision) return false;
			lock (precisePaths) return precisePaths.Contains(storagePath);
		}

		/// <summary>The two with that mix: 25 highp numbers and one mediump. Eyes, accessories and the rest are drawn right.</summary>
		private static bool NeedsFullPrecision(string shaderName)
		{
			return shaderName == "Hidden/Sekai/Live/Character/Toon-v3" || shaderName == "Hidden/Sekai/Live/Character/Toon-CollaboE";
		}

		/// <summary>
		/// The stored file as Unity has to read it. The game's own files start with a 4-byte header and an inverted
		/// start that <see cref="global::Sekai.AssetBundleStream"/> undoes; the mirror keeps the bundles decrypted
		/// (plain UnityFS), and read through that stream they had no valid header: on the phone every bundle from the
		/// mirror failed to load and was downloaded again on each try.
		/// </summary>
		private static Stream OpenAsStored(string storagePath)
		{
			FileStream file = new FileStream(storagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			byte[] head = new byte[7];
			bool plain = ReadFully(file, head, 0, head.Length) == head.Length && head[0] == (byte)'U' && head[1] == (byte)'n'
				&& head[2] == (byte)'i' && head[3] == (byte)'t' && head[4] == (byte)'y' && head[5] == (byte)'F' && head[6] == (byte)'S';
			file.Position = 0L;
			return plain ? (Stream)file : new global::Sekai.AssetBundleStream(file);
		}

		// =========================================================================
		// Patched copies on disk: converting the textures takes a while, so it happens once per downloaded file
		// =========================================================================

		/// <summary>2: Texture2DArray converted too (copies made before kept them ASTC).</summary>
		public const int PatchVersion = 2;

		private static readonly HashSet<string> failedPaths = new HashSet<string>();

		/// <summary>The download is fine, only the desktop conversion failed: the cached file must be kept.</summary>
		public static bool IsPatchFailure(string storagePath)
		{
			lock (failedPaths) return failedPaths.Contains(storagePath);
		}

		private static string patchedDirectory;

		/// <summary>Main thread only; the worker threads of <see cref="PrepareAsync"/> read the cached value.</summary>
		public static string PatchedDirectory => patchedDirectory ?? (patchedDirectory = ReSekaiPaths.Patched);

		private static string GetPatchedPath(string storagePath, bool readable, bool precise = false)
		{
			var info = new FileInfo(storagePath);
			string suffix = (readable ? "_r" : string.Empty) + (precise ? "_h" : string.Empty);
			return Path.Combine(PatchedDirectory, $"{PatchedPrefix(storagePath)}_{(info.Exists ? info.Length : 0L):x}_{(info.Exists ? info.LastWriteTimeUtc.Ticks : 0L):x}_v{PatchVersion}{suffix}.ab");
		}

		/// <summary>Start of the converted copy's file name: a hash of the downloaded file's path.</summary>
		public static string PatchedPrefix(string storagePath)
		{
			ulong hash = 14695981039346656037UL;
			foreach (char c in storagePath)
			{
				hash = (hash ^ c) * 1099511628211UL;
			}
			return hash.ToString("x16");
		}

		private static Stream TryOpenPatched(string cachePath)
		{
			try
			{
				return File.Exists(cachePath) ? new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : null;
			}
			catch (IOException)
			{
				return null;
			}
		}

		private static Stream StorePatched(string cachePath, byte[] patched)
		{
			try
			{
				WritePatched(cachePath, patched);
				return TryOpenPatched(cachePath);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				// Disk full or locked: still playable, just converted again next time.
				Debug.LogWarning($"[ReSekaiBundlePatcher] cache: {ex.Message}");
				return null;
			}
		}

		private static void WritePatched(string cachePath, byte[] patched)
		{
			// The folder is shared: another app may convert the same file at the same time, with the same result.
			// Copies of files that are gone are removed by ReSekaiCache.
			ReSekaiCache.WriteAllBytes(cachePath, patched);
		}

		/// <summary>Converts downloaded bundles ahead of time on worker threads, so loading a live does not freeze.</summary>
		public static async UniTask PrepareAsync(IReadOnlyList<string> storagePaths, Action<int, int> onProgress, CancellationToken ct)
		{
#if UNITY_STANDALONE && !UNITY_EDITOR
			int platform = GetRuntimeTargetPlatform();
			_ = PatchedDirectory;
			var todo = new List<string>();
			foreach (string path in storagePaths)
			{
				if (File.Exists(path) && !File.Exists(GetPatchedPath(path, KeepsMeshesReadable(path)))) todo.Add(path);
			}
			if (todo.Count == 0) return;
			int done = 0, next = -1;
			var workers = new List<UniTask>();
			for (int w = 0; w < Math.Min(4, Math.Max(1, Environment.ProcessorCount / 2)); w++)
			{
				workers.Add(UniTask.RunOnThreadPool(() =>
				{
					int i;
					while (!ct.IsCancellationRequested && (i = Interlocked.Increment(ref next)) < todo.Count)
					{
						try
						{
							bool readable = KeepsMeshesReadable(todo[i]);
							WritePatched(GetPatchedPath(todo[i], readable), PatchUnityFsBundle(ReadDecrypted(todo[i]), platform, readable));
						}
						catch (Exception ex)
						{
							// Reported properly when the bundle is actually opened.
							Debug.LogWarning($"[ReSekaiBundlePatcher] prepare '{todo[i]}': {ex.Message}");
						}
						Interlocked.Increment(ref done);
					}
				}));
			}
			UniTask all = UniTask.WhenAll(workers);
			while (all.Status == UniTaskStatus.Pending)
			{
				onProgress?.Invoke(Volatile.Read(ref done), todo.Count);
				await UniTask.Yield();
			}
			await all;
			ct.ThrowIfCancellationRequested();
#else
			await UniTask.CompletedTask;
#endif
		}

		private static readonly Dictionary<string, System.Threading.Tasks.Task> preparing = new Dictionary<string, System.Threading.Tasks.Task>();

		/// <summary>
		/// Converts one downloaded bundle on a worker thread, so that OpenBundleStream on the main thread only opens the
		/// converted copy. Call from the main thread; requests for the same file share one task. A failure is remembered
		/// and OpenBundleStream then loads the original.
		/// </summary>
		public static System.Threading.Tasks.Task PrepareInBackground(string storagePath)
		{
#if !UNITY_WEBGL
			int platform = ConversionPlatform;
			bool readable = KeepsMeshesReadable(storagePath), precise = KeepsFullPrecision(storagePath);
			if ((platform < 0 && !readable && !precise) || IsPatchFailure(storagePath) || !File.Exists(storagePath))
			{
				return System.Threading.Tasks.Task.CompletedTask;
			}
			string cachePath = GetPatchedPath(storagePath, readable, precise);
			if (File.Exists(cachePath))
			{
				return System.Threading.Tasks.Task.CompletedTask;
			}
			lock (preparing)
			{
				if (preparing.TryGetValue(cachePath, out System.Threading.Tasks.Task running))
				{
					return running;
				}
				System.Threading.Tasks.Task task = System.Threading.Tasks.Task.Run(() =>
				{
					try
					{
						WritePatched(cachePath, PatchUnityFsBundle(ReadDecrypted(storagePath), platform, readable, precise));
					}
					catch (Exception ex)
					{
						if (!File.Exists(cachePath))
						{
							lock (failedPaths) failedPaths.Add(storagePath);
						}
						Debug.LogError($"[ReSekaiBundlePatcher] '{storagePath}': {ex.GetType().Name}: {ex.Message}");
					}
					finally
					{
						lock (preparing) preparing.Remove(cachePath);
					}
				});
				preparing[cachePath] = task;
				return task;
			}
#else
			return System.Threading.Tasks.Task.CompletedTask;
#endif
		}

		/// <summary>Background conversions still running.</summary>
		public static int PreparingCount
		{
			get
			{
				lock (preparing) return preparing.Count;
			}
		}

		private static byte[] ReadDecrypted(string storagePath)
		{
			byte[] decrypted;
			using (var fs = new FileStream(storagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
			{
				long fileLen = fs.Length;
				if (fileLen < 16L)
				{
					return Array.Empty<byte>();
				}

				byte[] hdr4 = new byte[4];
				if (ReadFully(fs, hdr4, 0, 4) < 4)
				{
					return Array.Empty<byte>();
				}

				if (hdr4[0] == (byte)'U' && hdr4[1] == (byte)'n' && hdr4[2] == (byte)'i' && hdr4[3] == (byte)'t')
				{
					decrypted = new byte[fileLen];
					Buffer.BlockCopy(hdr4, 0, decrypted, 0, 4);
					int rest = ReadFully(fs, decrypted, 4, (int)fileLen - 4);
					if (rest + 4 != decrypted.Length)
					{
						Array.Resize(ref decrypted, rest + 4);
					}
				}
				else
				{
					int headerVal = BitConverter.ToInt32(hdr4, 0);
					int payloadLen = (int)(fileLen - 4L);
					decrypted = new byte[payloadLen];
					int readTotal = ReadFully(fs, decrypted, 0, payloadLen);
					if (readTotal != payloadLen)
					{
						Array.Resize(ref decrypted, readTotal);
					}

					bool alreadyPlain = decrypted.Length >= 7
						&& decrypted[0] == (byte)'U' && decrypted[1] == (byte)'n'
						&& decrypted[2] == (byte)'i' && decrypted[3] == (byte)'t'
						&& decrypted[4] == (byte)'y' && decrypted[5] == (byte)'F'
						&& decrypted[6] == (byte)'S';

					if (!alreadyPlain && headerVal != global::Sekai.AssetBundleManager.CRYPT_INVERSE_BIT_OFF)
					{
						int invLimit = Math.Min(128, decrypted.Length);
						for (int i = 0; i < invLimit; i++)
						{
							if ((i & 7) < 5)
							{
								decrypted[i] = (byte)~decrypted[i];
							}
						}
					}
				}
			}
			return decrypted;
		}

		private static int GetRuntimeTargetPlatform()
		{
#if UNITY_STANDALONE_WIN
			return 19; // BuildTarget.StandaloneWindows64
#elif UNITY_STANDALONE_LINUX
			return 24; // BuildTarget.StandaloneLinux64
#elif UNITY_STANDALONE_OSX
			return 2;  // BuildTarget.StandaloneOSX
#elif UNITY_WEBGL
			return 20; // BuildTarget.WebGL
#else
			return -1;
#endif
		}

		private struct BlockEntry
		{
			public uint UncompressedSize;
			public uint CompressedSize;
			public ushort Flags;
			public int DataOffset; // offset inside source decrypted array (-1 if RawBytes != null)
			public byte[] RawBytes; // non-null if this block is stored as uncompressed raw bytes
		}

		private struct NodeEntry
		{
			public long Offset;
			public long Size;
			public uint Flags;
			public string Path;
		}

		public static byte[] PatchUnityFsBundle(byte[] src, int targetPlatform, bool readableMeshes = false, bool fullPrecision = false)
		{
			int pos = 0;
			string sig = ReadCString(src, ref pos);
			if (sig != "UnityFS")
			{
				return src;
			}

			uint fmtVer = ReadUInt32BE(src, ref pos);
			string unityVer = ReadCString(src, ref pos);
			string genVer = ReadCString(src, ref pos);

			int fileSizeFieldOffset = pos;
			ulong origFileSize = ReadUInt64BE(src, ref pos);
			uint compInfoSize = ReadUInt32BE(src, ref pos);
			uint uncompInfoSize = ReadUInt32BE(src, ref pos);
			uint flags = ReadUInt32BE(src, ref pos);
			int headerEnd = pos;

			uint infoCompType = flags & 0x3Fu;
			bool blocksInfoAtEnd = (flags & 0x80u) != 0u;
			bool needPaddingAtStart = (flags & 0x200u) != 0u;

			if (infoCompType == 1u)
			{
				return src;
			}

			if (fmtVer >= 7u)
			{
				headerEnd = (headerEnd + 15) & ~15;
			}

			int binfoOffset;
			int dataStart;
			if (blocksInfoAtEnd)
			{
				binfoOffset = src.Length - (int)compInfoSize;
				dataStart = headerEnd;
			}
			else
			{
				binfoOffset = headerEnd;
				dataStart = headerEnd + (int)compInfoSize;
			}

			if (needPaddingAtStart)
			{
				dataStart = (dataStart + 15) & ~15;
			}

			if (binfoOffset < 0 || binfoOffset + (int)compInfoSize > src.Length || dataStart > src.Length)
			{
				return src;
			}

			byte[] binfo = DecompressChunk(src, binfoOffset, (int)compInfoSize, (int)uncompInfoSize, infoCompType);
			if (binfo == null || binfo.Length < 24)
			{
				return src;
			}

			byte[] hash16 = new byte[16];
			Buffer.BlockCopy(binfo, 0, hash16, 0, 16);
			int bp = 16;
			int blockCount = (int)ReadUInt32BE(binfo, ref bp);
			if (blockCount <= 0 || blockCount > 1000000)
			{
				return src;
			}

			var blocks = new List<BlockEntry>(blockCount);
			int runningComp = dataStart;
			for (int i = 0; i < blockCount; i++)
			{
				uint uSz = ReadUInt32BE(binfo, ref bp);
				uint cSz = ReadUInt32BE(binfo, ref bp);
				ushort bFlags = ReadUInt16BE(binfo, ref bp);
				blocks.Add(new BlockEntry
				{
					UncompressedSize = uSz,
					CompressedSize = cSz,
					Flags = bFlags,
					DataOffset = runningComp,
					RawBytes = null
				});
				runningComp += (int)cSz;
			}

			int nodeCount = (int)ReadUInt32BE(binfo, ref bp);
			var nodes = new NodeEntry[nodeCount];
			for (int i = 0; i < nodeCount; i++)
			{
				long nOff = (long)ReadUInt64BE(binfo, ref bp);
				long nSz = (long)ReadUInt64BE(binfo, ref bp);
				uint nFlags = ReadUInt32BE(binfo, ref bp);
				string nPath = ReadCString(binfo, ref bp);
				nodes[i] = new NodeEntry
				{
					Offset = nOff,
					Size = nSz,
					Flags = nFlags,
					Path = nPath
				};
			}

			bool anyPatched = false;

			for (int ni = 0; ni < nodeCount; ni++)
			{
				var node = nodes[ni];
				if ((node.Flags & 0x4u) == 0u || node.Size < 64)
				{
					continue;
				}

				// Compute current block uncompressed starts
				long[] blkStarts = ComputeBlockStarts(blocks);

				// First read 48-byte SerializedFile header to get exact metadata/dataOffset length
				long miniLen = Math.Min(node.Size, 64L);
				if (!FindOverlappingBlocks(blocks, blkStarts, node.Offset, node.Offset + miniLen, out int mFirst, out int mLast)
					|| !EnsureBlocksDecompressed(src, blocks, mFirst, mLast))
				{
					continue;
				}
				byte[] miniHdr = new byte[(int)miniLen];
				CopyFromBlocks(blocks, blkStarts, mFirst, mLast, node.Offset, miniHdr, 0, miniHdr.Length);

				// Determine exact header size (dataOffset for v22+, or 4096 fallback) so full TypeTree is always probed
				long probeLen = Math.Min(node.Size, 4096L);
				if (miniHdr.Length >= 40)
				{
					int mp = 8;
					uint sfVerProbe = ReadUInt32BE(miniHdr, ref mp);
					if (sfVerProbe >= 22u && sfVerProbe <= 40u)
					{
						mp = 32;
						ulong dOff = ReadUInt64BE(miniHdr, ref mp);
						if (dOff >= 64UL && dOff <= (ulong)node.Size && dOff <= 8UL * 1024UL * 1024UL)
						{
							probeLen = (long)dOff;
						}
					}
				}

				if (!FindOverlappingBlocks(blocks, blkStarts, node.Offset, node.Offset + probeLen, out int pFirst, out int pLast))
				{
					continue;
				}

				if (!EnsureBlocksDecompressed(src, blocks, pFirst, pLast))
				{
					continue;
				}

				byte[] probeBuf = new byte[(int)probeLen];
				CopyFromBlocks(blocks, blkStarts, pFirst, pLast, node.Offset, probeBuf, 0, probeBuf.Length);

				// Quick check: does this SerializedFile contain shaders, textures or meshes that need a change?
#if UNITY_WEBGL
				// Meshes whose vertices sit in the .resS (see PatchMeshObject).
				bool needsObjectPatch = SerializedFileContainsClassId(probeBuf, 43);
#else
				bool needsObjectPatch = ((targetPlatform >= 0 || fullPrecision) && SerializedFileContainsClassId(probeBuf, 48))
					|| (readableMeshes && SerializedFileContainsClassId(probeBuf, 43));
#endif
#if RESEKAI_CONVERT_TEXTURES
				if (targetPlatform >= 0)
				{
					needsObjectPatch |= SerializedFileContainsClassId(probeBuf, 28) || SerializedFileContainsClassId(probeBuf, 89) || SerializedFileContainsClassId(probeBuf, 187);
				}
#endif

				if (needsObjectPatch)
				{
					// The whole CAB decompressed, its objects changed one by one
					if (FindOverlappingBlocks(blocks, blkStarts, node.Offset, node.Offset + node.Size, out int cFirst, out int cLast)
						&& EnsureBlocksDecompressedOrRepack(src, blocks, cFirst, cLast, pFirst, pLast, out var unpacked))
					{
						byte[] cab = new byte[(int)node.Size];
						CopyFromBlocks(blocks, blkStarts, cFirst, cLast, node.Offset, cab, 0, cab.Length);

						byte[] newCab = PatchSerializedFileObjects(cab, targetPlatform, readableMeshes, fullPrecision, path => ReadNode(src, blocks, nodes, path), out bool cabChanged, out var newNodes);
						if (cabChanged && newCab != null)
						{
							ReplaceNodeBytesInBlocks(blocks, blkStarts, nodes, ni, cFirst, cLast, newCab);
							foreach (var pair in newNodes)
							{
								ReplaceNode(src, blocks, nodes, pair.Key, pair.Value);
							}
							anyPatched = true;
							continue;
						}
						Repack(blocks, unpacked);
					}
				}

				// Fast path (no shaders or shader patch unnecessary): only patch 4-byte targetPlatform in header block
				if (targetPlatform >= 0 && TryPatchSerializedFileHeader(probeBuf, targetPlatform, out int patchOffset, out byte[] patchBytes))
				{
					WriteToBlocks(blocks, blkStarts, pFirst, pLast, node.Offset + patchOffset, patchBytes, 0, 4);
					anyPatched = true;
				}
			}

			if (!anyPatched)
			{
				return src;
			}

			// Rebuild uncompressed BlocksInfo with updated sizes/flags/nodes
			using (var binfoMs = new MemoryStream(binfo.Length + 256))
			{
				binfoMs.Write(hash16, 0, 16);
				WriteUInt32BE(binfoMs, (uint)blocks.Count);
				for (int bi = 0; bi < blocks.Count; bi++)
				{
					var blk = blocks[bi];
					if (blk.RawBytes != null)
					{
						WriteUInt32BE(binfoMs, (uint)blk.RawBytes.Length);
						WriteUInt32BE(binfoMs, (uint)blk.RawBytes.Length);
						WriteUInt16BE(binfoMs, (ushort)(blk.Flags & ~0x3F));
					}
					else
					{
						WriteUInt32BE(binfoMs, blk.UncompressedSize);
						WriteUInt32BE(binfoMs, blk.CompressedSize);
						WriteUInt16BE(binfoMs, blk.Flags);
					}
				}
				WriteUInt32BE(binfoMs, (uint)nodeCount);
				for (int ni = 0; ni < nodeCount; ni++)
				{
					WriteUInt64BE(binfoMs, (ulong)nodes[ni].Offset);
					WriteUInt64BE(binfoMs, (ulong)nodes[ni].Size);
					WriteUInt32BE(binfoMs, nodes[ni].Flags);
					byte[] pathBytes = Encoding.UTF8.GetBytes(nodes[ni].Path);
					binfoMs.Write(pathBytes, 0, pathBytes.Length);
					binfoMs.WriteByte(0);
				}

				byte[] newBinfo = binfoMs.ToArray();
				uint newFlags = (flags & ~0xBFu) | 0x40u;

				using (var outMs = new MemoryStream(src.Length + 65536))
				{
					outMs.Write(src, 0, fileSizeFieldOffset);
					WriteUInt64BE(outMs, 0UL);
					WriteUInt32BE(outMs, (uint)newBinfo.Length);
					WriteUInt32BE(outMs, (uint)newBinfo.Length);
					WriteUInt32BE(outMs, newFlags);

					if (fmtVer >= 7u)
					{
						PadTo16(outMs);
					}

					outMs.Write(newBinfo, 0, newBinfo.Length);

					if ((newFlags & 0x200u) != 0u)
					{
						PadTo16(outMs);
					}

					for (int bi = 0; bi < blocks.Count; bi++)
					{
						var blk = blocks[bi];
						if (blk.RawBytes != null)
						{
							outMs.Write(blk.RawBytes, 0, blk.RawBytes.Length);
						}
						else
						{
							outMs.Write(src, blk.DataOffset, (int)blk.CompressedSize);
						}
					}

					long finalSize = outMs.Length;
					outMs.Position = fileSizeFieldOffset;
					WriteUInt64BE(outMs, (ulong)finalSize);
					return outMs.ToArray();
				}
			}
		}

		// =========================================================================
		// SerializedFile + Shader (ClassID 48): GLES3x -> OpenGLCore, or GLES3x in full precision
		// =========================================================================

		private static bool SerializedFileContainsClassId(byte[] hdr, int wantedClassId)
		{
			if (hdr == null || hdr.Length < 64) return false;
			int p = 8;
			uint sfVer = ReadUInt32BE(hdr, ref p);
			byte endian = hdr[16];
			if (sfVer < 22u || sfVer > 40u || endian != 0) return false;

			int sp = 48;
			while (sp < hdr.Length && hdr[sp] != 0) sp++;
			sp++; // null terminator
			if (sp + 9 > hdr.Length) return false;

			sp += 4; // targetPlatform
			bool hasTypeTree = hdr[sp++] != 0;
			int typeCount = BitConverter.ToInt32(hdr, sp);
			sp += 4;
			if (typeCount <= 0 || typeCount > 4096) return false;

			for (int t = 0; t < typeCount; t++)
			{
				if (sp + 23 > hdr.Length) return false;
				int cid = BitConverter.ToInt32(hdr, sp);
				if (cid == wantedClassId) return true;
				sp += 4; // classID
				sp += 1; // isStripped
				sp += 2; // scriptTypeIndex
				if (cid == 114) sp += 16; // scriptID
				sp += 16; // oldTypeHash
				if (hasTypeTree)
				{
					if (sp + 8 > hdr.Length) return false;
					int nodeCnt = BitConverter.ToInt32(hdr, sp);
					int strBytes = BitConverter.ToInt32(hdr, sp + 4);
					sp += 8;
					if (nodeCnt < 0 || strBytes < 0) return false;
					long skip = (long)nodeCnt * 32L + strBytes;
					if (sp + skip + 4 > hdr.Length) return false;
					sp += (int)skip;
					int depCnt = BitConverter.ToInt32(hdr, sp);
					sp += 4;
					if (depCnt < 0 || sp + (long)depCnt * 4L > hdr.Length) return false;
					sp += depCnt * 4;
				}
			}
			return false;
		}

		private struct TtNode
		{
			public byte Level;
			public byte TypeFlags;
			public int ByteSize;
			public int MetaFlag;
			public string Name;
			public List<int> Children;
		}

		private struct SfObjectEntry
		{
			public long PathId;
			public long ByteStart;
			public uint ByteSize;
			public int TypeIndex;
			public int ClassId;
			public int TableOffset; // offset of byteStart in cab header
		}

		private static byte[] ReadNode(byte[] src, List<BlockEntry> blocks, NodeEntry[] nodes, string path)
		{
			int index = Array.FindIndex(nodes, n => n.Path == path);
			if (index < 0) return null;
			long[] starts = ComputeBlockStarts(blocks);
			NodeEntry node = nodes[index];
			if (!FindOverlappingBlocks(blocks, starts, node.Offset, node.Offset + node.Size, out int first, out int last)
				|| !EnsureBlocksDecompressed(src, blocks, first, last))
			{
				return null;
			}
			var bytes = new byte[(int)node.Size];
			CopyFromBlocks(blocks, starts, first, last, node.Offset, bytes, 0, bytes.Length);
			return bytes;
		}

		private static void ReplaceNode(byte[] src, List<BlockEntry> blocks, NodeEntry[] nodes, string path, byte[] bytes)
		{
			int index = Array.FindIndex(nodes, n => n.Path == path);
			long[] starts = ComputeBlockStarts(blocks);
			NodeEntry node = nodes[index];
			if (!FindOverlappingBlocks(blocks, starts, node.Offset, node.Offset + node.Size, out int first, out int last)
				|| !EnsureBlocksDecompressed(src, blocks, first, last))
			{
				throw new InvalidDataException("cannot replace " + path);
			}
			ReplaceNodeBytesInBlocks(blocks, starts, nodes, index, first, last, bytes);
		}

		private static byte[] PatchSerializedFileObjects(byte[] cab, int targetPlatform, bool readableMeshes, bool fullPrecision, Func<string, byte[]> readNode, out bool changed, out Dictionary<string, byte[]> newNodes)
		{
			changed = false;
			newNodes = new Dictionary<string, byte[]>();
			if (cab == null || cab.Length < 64) return cab;

			int hp = 8;
			uint sfVer = ReadUInt32BE(cab, ref hp);
			byte endian = cab[16];
			if (sfVer < 22u || endian != 0) return cab;

			hp = 20;
			uint metaSize = ReadUInt32BE(cab, ref hp);
			ulong origFileSize = ReadUInt64BE(cab, ref hp);
			ulong dataOffset = ReadUInt64BE(cab, ref hp);

			int sp = 48;
			while (sp < cab.Length && cab[sp] != 0) sp++;
			int targetPlatformOffset = sp + 1;
			sp = targetPlatformOffset;
			int curPlatform = BitConverter.ToInt32(cab, sp);
			sp += 4;

			bool hasTypeTree = cab[sp++] != 0;
			if (!hasTypeTree) return cab;

			int typeCount = BitConverter.ToInt32(cab, sp);
			sp += 4;
			if (typeCount <= 0 || typeCount > 4096) return cab;

			var typeClassIds = new int[typeCount];
			var typeTrees = new TtNode[typeCount][];
			TtNode[] shaderTree = null;

			for (int t = 0; t < typeCount; t++)
			{
				int cid = BitConverter.ToInt32(cab, sp);
				typeClassIds[t] = cid;
				sp += 4 + 1 + 2;
				if (cid == 114) sp += 16;
				sp += 16;

				int nodeCnt = BitConverter.ToInt32(cab, sp);
				int strBytes = BitConverter.ToInt32(cab, sp + 4);
				sp += 8;
				int nodesStart = sp;
				int strStart = sp + nodeCnt * 32;
				sp = strStart + strBytes;
				int depCnt = BitConverter.ToInt32(cab, sp);
				sp += 4 + depCnt * 4;

				typeTrees[t] = ParseTypeTree(cab, nodesStart, nodeCnt, strStart, strBytes);
				if (cid == 48 && shaderTree == null)
				{
					shaderTree = typeTrees[t];
				}
			}

			int objCount = BitConverter.ToInt32(cab, sp);
			sp += 4;
			if (objCount <= 0 || objCount > 500000) return cab;

			var objects = new SfObjectEntry[objCount];
			for (int oi = 0; oi < objCount; oi++)
			{
				sp = (sp + 3) & ~3;
				long pathId = BitConverter.ToInt64(cab, sp);
				int byteStartFieldOff = sp + 8;
				long byteStart = BitConverter.ToInt64(cab, byteStartFieldOff);
				uint byteSize = BitConverter.ToUInt32(cab, sp + 16);
				int typeIdx = BitConverter.ToInt32(cab, sp + 20);
				sp += 24;

				objects[oi] = new SfObjectEntry
				{
					PathId = pathId,
					ByteStart = byteStart,
					ByteSize = byteSize,
					TypeIndex = typeIdx,
					ClassId = typeClassIds[typeIdx],
					TableOffset = byteStartFieldOff
				};
			}

#if RESEKAI_CONVERT_TEXTURES
			bool otherStreams = false;
			for (int oi = 0; oi < objCount && !otherStreams; oi++)
			{
				otherStreams = !IsTextureClass(objects[oi].ClassId) && TreeHasStreamedData(typeTrees[objects[oi].TypeIndex]);
			}
			var textures = new TextureConverter(readNode, otherStreams);
			var untouchedTextures = new List<int>();
#endif

			// Patch every Shader (48), Mesh (43) and Texture2D / Cubemap / Texture2DArray (28 / 89 / 187) object
			var objData = new byte[objCount][];
			bool anyShaderPatched = false;
			Dictionary<string, byte[]> meshStreams = null;
			for (int oi = 0; oi < objCount; oi++)
			{
				int srcOff = (int)((long)dataOffset + objects[oi].ByteStart);
				int srcLen = (int)objects[oi].ByteSize;
				if ((targetPlatform >= 0 || fullPrecision) && objects[oi].ClassId == 48)
				{
					byte[] patchedShader = PatchShaderObject(cab, srcOff, srcLen, shaderTree, targetPlatform >= 0, out bool sPatched);
					if (sPatched)
					{
						objData[oi] = patchedShader;
						anyShaderPatched = true;
						continue;
					}
				}
				byte[] copy = new byte[srcLen];
				Buffer.BlockCopy(cab, srcOff, copy, 0, srcLen);
#if UNITY_WEBGL
				const bool patchMeshes = true;
#else
				bool patchMeshes = readableMeshes;
#endif
				if (patchMeshes && objects[oi].ClassId == 43)
				{
					if (meshStreams == null) meshStreams = new Dictionary<string, byte[]>();
					copy = PatchMeshObject(copy, typeTrees[objects[oi].TypeIndex], readNode, meshStreams, readableMeshes, out bool meshChanged);
					anyShaderPatched |= meshChanged;
				}
#if RESEKAI_CONVERT_TEXTURES
				if (targetPlatform >= 0 && IsTextureClass(objects[oi].ClassId))
				{
					byte[] converted = textures.Convert(copy, typeTrees[objects[oi].TypeIndex]);
					if (converted != null)
					{
						copy = converted;
						anyShaderPatched = true;
					}
					else
					{
						untouchedTextures.Add(oi);
					}
				}
#endif
				objData[oi] = copy;
			}
#if RESEKAI_CONVERT_TEXTURES
			if (targetPlatform >= 0 && textures.Streams.Count > 0)
			{
				foreach (int oi in untouchedTextures)
				{
					objData[oi] = textures.Relocate(objData[oi], typeTrees[objects[oi].TypeIndex]);
				}
			}
			foreach (var pair in textures.Streams)
			{
				newNodes[pair.Key] = pair.Value.ToArray();
			}
#endif

#if UNITY_WEBGL
			// No mesh changed: the caller patches the platform in the header only.
			if (!anyShaderPatched) return cab;
#endif
			bool tpNeedsPatch = targetPlatform >= 0 && curPlatform != targetPlatform && curPlatform >= -2 && curPlatform <= 64;
			if (!anyShaderPatched && !tpNeedsPatch)
			{
				return cab;
			}

			// Rebuild SerializedFile preserving exact header [0..dataOffset) and re-laying out object payloads (8-byte aligned)
			using (var ms = new MemoryStream(cab.Length + 65536))
			{
				byte[] headerCopy = new byte[(int)dataOffset];
				Buffer.BlockCopy(cab, 0, headerCopy, 0, (int)dataOffset);

				if (tpNeedsPatch)
				{
					byte[] tpBytes = BitConverter.GetBytes(targetPlatform);
					Buffer.BlockCopy(tpBytes, 0, headerCopy, targetPlatformOffset, 4);
				}

				ms.Write(headerCopy, 0, headerCopy.Length);

				long curRelPos = 0L;
				for (int oi = 0; oi < objCount; oi++)
				{
					long alignedRel = (curRelPos + 7L) & ~7L;
					while (curRelPos < alignedRel)
					{
						ms.WriteByte(0);
						curRelPos++;
					}

					byte[] payload = objData[oi];
					long newByteStart = curRelPos;
					uint newByteSize = (uint)payload.Length;

					byte[] bsBytes = BitConverter.GetBytes(newByteStart);
					byte[] szBytes = BitConverter.GetBytes(newByteSize);
					Buffer.BlockCopy(bsBytes, 0, headerCopy, objects[oi].TableOffset, 8);
					Buffer.BlockCopy(szBytes, 0, headerCopy, objects[oi].TableOffset + 8, 4);

					ms.Write(payload, 0, payload.Length);
					curRelPos += payload.Length;
				}

				long finalCabSize = ms.Length;
				// Write updated header (with updated fileSize at offset 24 BE + updated object table)
				ms.Position = 0;
				ms.Write(headerCopy, 0, headerCopy.Length);
				ms.Position = 24;
				WriteUInt64BE(ms, (ulong)finalCabSize);

				changed = true;
				return ms.ToArray();
			}
		}

		/// <summary>
		/// An Android bundle keeps the vertices of big static meshes in its .resS (Mesh.m_StreamData). The WebGL player
		/// never uploads those: it draws the mesh with whatever vertex buffer the previous draw left bound (spikes and
		/// wedges across the screen, walls in one flat colour). This moves the vertices back into m_VertexData, where a
		/// WebGL build keeps them and a readable mesh needs them. With <paramref name="readable"/> the mesh also keeps its
		/// data for scripts (Mesh.isReadable). Returns the object as it was when the layout looks unexpected.
		/// </summary>
		private static byte[] PatchMeshObject(
			byte[] obj,
			TtNode[] tree,
			Func<string, byte[]> readNode,
			Dictionary<string, byte[]> streams,
			bool readable,
			out bool changed)
		{
			changed = false;
			var at = new MeshFields();
			try
			{
				// The walk must end exactly at the end of the object, or the layout was misread.
				int pos = 0;
				WalkMesh(tree, 0, obj, ref pos, at);
				if (pos != obj.Length) return obj;
			}
			catch (Exception)
			{
				return obj;
			}

			if (readable)
			{
				if (at.IsReadableOffset >= 0 && obj[at.IsReadableOffset] == 0)
				{
					obj[at.IsReadableOffset] = 1;
					changed = true;
				}
				if (at.KeepVerticesOffset >= 0 && obj[at.KeepVerticesOffset] == 0)
				{
					obj[at.KeepVerticesOffset] = 1;
					changed = true;
				}
				if (at.KeepIndicesOffset >= 0 && obj[at.KeepIndicesOffset] == 0)
				{
					obj[at.KeepIndicesOffset] = 1;
					changed = true;
				}
			}

			if (at.DataLength < 0 || at.StreamOffset < 0 || !at.DataAligned || at.DataEnd > at.StreamOffset) return obj;
			uint size = BitConverter.ToUInt32(obj, at.StreamSize);
			if (size == 0u || BitConverter.ToInt32(obj, at.DataLength) != 0) return obj;
			string node = at.StreamPath.Substring(at.StreamPath.LastIndexOf('/') + 1);
			if (!streams.TryGetValue(node, out byte[] source))
			{
				streams[node] = source = readNode(node);
			}
			long offset = at.StreamOffsetBytes == 8 ? BitConverter.ToInt64(obj, at.StreamOffset) : BitConverter.ToUInt32(obj, at.StreamOffset);
			if (source == null || offset < 0L || offset + size > source.Length) return obj;

			using (var ms = new MemoryStream(obj.Length + (int)size + 8))
			{
				ms.Write(obj, 0, at.DataLength);
				WriteInt32LE(ms, (int)size);
				ms.Write(source, (int)offset, (int)size);
				while ((ms.Length & 3L) != 0L) ms.WriteByte(0);
				ms.Write(obj, at.DataEnd, at.StreamOffset - at.DataEnd);
				ms.Write(new byte[at.StreamOffsetBytes + 4 + 4], 0, at.StreamOffsetBytes + 4 + 4); // offset 0, size 0, path ""
				ms.Write(obj, at.StreamEnd, obj.Length - at.StreamEnd);
				changed = true;
				return ms.ToArray();
			}
		}

		private sealed class MeshFields
		{
			public int IsReadableOffset = -1;
			public int KeepVerticesOffset = -1;
			public int KeepIndicesOffset = -1;
			public int DataLength = -1;   // m_VertexData.m_DataSize: int32 length, then the bytes
			public int DataEnd = -1;
			public bool DataAligned;
			public int StreamOffset = -1; // m_StreamData: offset, size, path
			public int StreamOffsetBytes = 8;
			public int StreamSize = -1;
			public string StreamPath = string.Empty;
			public int StreamEnd = -1;
		}

		private static void WalkMesh(TtNode[] tree, int index, byte[] buf, ref int pos, MeshFields at)
		{
			TtNode node = tree[index];
			bool aligned = (node.MetaFlag & 0x4000) != 0;
			if (node.Name == "m_StreamData" && node.Children.Count == 3)
			{
				at.StreamOffset = pos;
				at.StreamOffsetBytes = tree[node.Children[0]].ByteSize;
				at.StreamSize = pos + at.StreamOffsetBytes;
				int pathLength = BitConverter.ToInt32(buf, at.StreamSize + 4);
				at.StreamPath = Encoding.UTF8.GetString(buf, at.StreamSize + 8, pathLength);
				pos = (at.StreamSize + 8 + pathLength + 3) & ~3;
				at.StreamEnd = pos;
				return;
			}
			if (node.Name == "m_DataSize" && node.Children.Count == 2 && at.DataLength < 0)
			{
				// TypelessData: int32 length, then the bytes.
				at.DataLength = pos;
				at.DataAligned = aligned || (tree[node.Children[1]].MetaFlag & 0x4000) != 0;
				int length = BitConverter.ToInt32(buf, pos);
				if (length < 0 || pos + 4 + length > buf.Length) throw new InvalidDataException("bad vertex data in mesh object");
				pos += 4 + length;
				if (at.DataAligned) pos = (pos + 3) & ~3;
				at.DataEnd = pos;
				return;
			}
			if ((node.TypeFlags & 1) != 0 && node.Children.Count == 2)
			{
				int count = BitConverter.ToInt32(buf, pos);
				pos += 4;
				TtNode element = tree[node.Children[1]];
				if (count < 0 || count > buf.Length) throw new InvalidDataException("bad array in mesh object");
				if (element.Children.Count == 0)
				{
					pos += count * element.ByteSize;
				}
				else
				{
					for (int i = 0; i < count; i++) WalkMesh(tree, node.Children[1], buf, ref pos, at);
				}
				if (aligned) pos = (pos + 3) & ~3;
				return;
			}
			if (node.Children.Count == 0)
			{
				if (node.Level == 1 && node.ByteSize == 1)
				{
					if (node.Name == "m_IsReadable") at.IsReadableOffset = pos;
					else if (node.Name == "m_KeepVertices") at.KeepVerticesOffset = pos;
					else if (node.Name == "m_KeepIndices") at.KeepIndicesOffset = pos;
				}
				pos += Math.Max(0, node.ByteSize);
			}
			else
			{
				foreach (int child in node.Children) WalkMesh(tree, child, buf, ref pos, at);
			}
			if (aligned) pos = (pos + 3) & ~3;
		}

		/// <summary>Where "m_Name" is in Unity's built-in string table; the only built-in name needed here, others stay null.</summary>
		private const int CommonStringName = 427;

		private static TtNode[] ParseTypeTree(byte[] buf, int nodesStart, int nodeCnt, int strStart, int strBytes)
		{
			var nodes = new TtNode[nodeCnt];
			var stack = new Stack<int>();
			for (int i = 0; i < nodeCnt; i++)
			{
				int o = nodesStart + i * 32;
				byte level = buf[o + 2];
				byte typeFlags = buf[o + 3];
				int nameStrOff = BitConverter.ToInt32(buf, o + 8);
				int byteSize = BitConverter.ToInt32(buf, o + 12);
				int metaFlag = BitConverter.ToInt32(buf, o + 20);

				string name = null;
				if ((nameStrOff & unchecked((int)0x80000000)) == 0 && nameStrOff >= 0 && nameStrOff < strBytes)
				{
					int s = strStart + nameStrOff;
					int e = s;
					int limit = strStart + strBytes;
					while (e < limit && buf[e] != 0) e++;
					name = Encoding.ASCII.GetString(buf, s, e - s);
				}
				else if (nameStrOff == unchecked((int)0x80000000) + CommonStringName)
				{
					name = "m_Name";
				}

				nodes[i] = new TtNode
				{
					Level = level,
					TypeFlags = typeFlags,
					ByteSize = byteSize,
					MetaFlag = metaFlag,
					Name = name,
					Children = new List<int>()
				};

				while (stack.Count > 0 && nodes[stack.Peek()].Level >= level)
				{
					stack.Pop();
				}
				if (stack.Count > 0)
				{
					nodes[stack.Peek()].Children.Add(i);
				}
				stack.Push(i);
			}
			return nodes;
		}

		private sealed class ShaderScanResult
		{
			public string Name;
			public List<int> GpuProgramTypeOffsets = new List<int>();
			public int PlatformsStart = -1;
			public int CompressedBlobEnd = -1;
			public uint[] Platforms;
			public uint[][] Offsets;
			public uint[][] CompressedLengths;
			public uint[][] DecompressedLengths;
			public byte[] CompressedBlob;
		}

		/// <summary>
		/// The GLES3x programs of one shader: turned into OpenGLCore ones (<paramref name="toOpenGLCore"/>, desktop), or
		/// left GLES3x but in highp throughout, where <see cref="NeedsFullPrecision"/> asks for it.
		/// </summary>
		private static byte[] PatchShaderObject(byte[] cab, int objOffset, int objSize, TtNode[] tree, bool toOpenGLCore, out bool patched)
		{
			patched = false;
			byte[] obj = new byte[objSize];
			Buffer.BlockCopy(cab, objOffset, obj, 0, objSize);

			var scan = new ShaderScanResult();
			int endPos = WalkShaderTypeTree(tree, 0, obj, 0, scan);
			if (endPos != objSize || scan.Platforms == null || scan.PlatformsStart < 0 || scan.CompressedBlobEnd < 0)
			{
				return obj;
			}
			if (!toOpenGLCore && !NeedsFullPrecision(scan.Name))
			{
				return obj;
			}

			int glesIdx = -1;
			for (int i = 0; i < scan.Platforms.Length; i++)
			{
				if (scan.Platforms[i] == ShaderPlatformOpenGLCore)
				{
					return obj; // already has OpenGLCore
				}
				if (scan.Platforms[i] == ShaderPlatformGLES3x)
				{
					glesIdx = i;
				}
			}
			if (glesIdx < 0)
			{
				return obj;
			}

			// 1. Patch m_GpuProgramType bytes inside m_ParsedForm (both m_SubPrograms and m_PlayerSubPrograms)
			if (toOpenGLCore)
			{
				foreach (int gtOff in scan.GpuProgramTypeOffsets)
				{
					byte mapped = MapGpuProgramTypeToGLCore(obj[gtOff]);
					if (mapped != obj[gtOff])
					{
						obj[gtOff] = mapped;
					}
				}
			}

			// 2. Patch platform ID 9 (GLES3x) -> 15 (OpenGLCore)
			uint[] newPlatforms = (uint[])scan.Platforms.Clone();
			if (toOpenGLCore) newPlatforms[glesIdx] = ShaderPlatformOpenGLCore;

			// 3. Rebuild compressedBlob: decompress GLES3x segments, patch subprogram m_ProgramType & #version 300/310 es -> #version 430, re-compress with LZ4
			int platCount = newPlatforms.Length;
			var newOffsets = new uint[platCount][];
			var newCompLens = new uint[platCount][];
			var newDecompLens = scan.DecompressedLengths;

			using (var blobMs = new MemoryStream(scan.CompressedBlob.Length + 4096))
			{
				for (int pi = 0; pi < platCount; pi++)
				{
					int segCount = scan.Offsets[pi].Length;
					newOffsets[pi] = new uint[segCount];
					newCompLens[pi] = new uint[segCount];

					// The entry table is at the start of segment 0; each entry is (offset, length, segment) with the offset
					// counted within its own segment. Small shaders keep everything in segment 0; big ones (e.g.
					// Mysekai/Effect/UberUnlit: table only in 0, programs in 1 and 2) span several, so patch them together.
					byte[][] patchedSegments = null;
					if (pi == glesIdx)
					{
						var decs = new byte[segCount][];
						for (int si = 0; si < segCount; si++)
						{
							if (scan.CompressedLengths[pi][si] > 0 && scan.DecompressedLengths[pi][si] > 0)
							{
								decs[si] = Lz4Decompress(scan.CompressedBlob, (int)scan.Offsets[pi][si], (int)scan.CompressedLengths[pi][si], (int)scan.DecompressedLengths[pi][si]);
							}
						}
						PatchGlslSubProgramBlob(decs, toOpenGLCore);
						patchedSegments = new byte[segCount][];
						for (int si = 0; si < segCount; si++)
						{
							if (decs[si] != null) patchedSegments[si] = Lz4Compress(decs[si]);
						}
					}

					for (int si = 0; si < segCount; si++)
					{
						uint srcOff = scan.Offsets[pi][si];
						uint srcCompLen = scan.CompressedLengths[pi][si];

						newOffsets[pi][si] = (uint)blobMs.Position;

						byte[] reComp = patchedSegments?[si];
						if (reComp != null)
						{
							blobMs.Write(reComp, 0, reComp.Length);
							newCompLens[pi][si] = (uint)reComp.Length;
						}
						else
						{
							blobMs.Write(scan.CompressedBlob, (int)srcOff, (int)srcCompLen);
							newCompLens[pi][si] = srcCompLen;
						}
					}
				}

				byte[] newBlob = blobMs.ToArray();

				// 4. Reassemble Shader object: [0..PlatformsStart) + updated arrays + newBlob (4-byte aligned) + [CompressedBlobEnd..objSize)
				using (var outMs = new MemoryStream(objSize + Math.Max(0, newBlob.Length - scan.CompressedBlob.Length) + 64))
				{
					outMs.Write(obj, 0, scan.PlatformsStart);

					// platforms: vector<UInt32>
					WriteInt32LE(outMs, newPlatforms.Length);
					for (int i = 0; i < newPlatforms.Length; i++) WriteUInt32LE(outMs, newPlatforms[i]);

					// offsets: vector<vector<UInt32>>
					WriteNestedUInt32Array(outMs, newOffsets);
					// compressedLengths: vector<vector<UInt32>>
					WriteNestedUInt32Array(outMs, newCompLens);
					// decompressedLengths: vector<vector<UInt32>>
					WriteNestedUInt32Array(outMs, newDecompLens);

					// compressedBlob: vector<UInt8> (4-byte aligned after bytes)
					WriteInt32LE(outMs, newBlob.Length);
					outMs.Write(newBlob, 0, newBlob.Length);
					while ((outMs.Position & 3L) != 0L) outMs.WriteByte(0);

					// Trailing fields (stageCounts, m_Dependencies, m_NonModifiableTextures, m_ShaderIsBaked) verbatim
					int tailLen = objSize - scan.CompressedBlobEnd;
					if (tailLen > 0)
					{
						outMs.Write(obj, scan.CompressedBlobEnd, tailLen);
					}

					patched = true;
					return outMs.ToArray();
				}
			}
		}

		private static byte MapGpuProgramTypeToGLCore(byte gpuType)
		{
			switch (gpuType)
			{
				case 4: return 6; // GLES3 -> GLCore32
				case 3: return 8; // GLES31 -> GLCore43
				case 2: return 8; // GLES31AEP -> GLCore43
				default: return gpuType;
			}
		}

		private static readonly byte[] Version300EsBytes = Encoding.ASCII.GetBytes("#version 300 es");
		private static readonly byte[] Version310EsBytes = Encoding.ASCII.GetBytes("#version 310 es");
		private static readonly byte[] Version430PaddedBytes = Encoding.ASCII.GetBytes("#version 430   ");
		private static readonly byte[] MediumpBytes = Encoding.ASCII.GetBytes("mediump");
		private static readonly byte[] HighpPaddedBytes = Encoding.ASCII.GetBytes("highp  ");

		private static void PatchGlslSubProgramBlob(byte[][] segments, bool toOpenGLCore)
		{
			byte[] table = segments.Length > 0 ? segments[0] : null;
			if (table == null || table.Length < 16) return;
			uint entryCount = BitConverter.ToUInt32(table, 0);
			if (entryCount == 0 || 4L + (long)entryCount * 12L > table.Length) return;

			for (uint ei = 0; ei < entryCount; ei++)
			{
				int hdrOff = 4 + (int)ei * 12;
				int po = (int)BitConverter.ToUInt32(table, hdrOff);
				int plen = (int)BitConverter.ToUInt32(table, hdrOff + 4);
				uint segment = BitConverter.ToUInt32(table, hdrOff + 8);
				byte[] dec = segment < (uint)segments.Length ? segments[segment] : null;
				if (dec == null || po < 0 || plen < 36 || po + plen > dec.Length) continue;

				if (!toOpenGLCore)
				{
					ReplaceFixedLengthBytes(dec, po, plen, MediumpBytes, HighpPaddedBytes);
					continue;
				}

				// Only patch actual GLSL ShaderSubProgram entries (never ShaderSubProgramParameters entries!)
				bool replacedAny = ReplaceFixedLengthBytes(dec, po, plen, Version300EsBytes, Version430PaddedBytes);
				replacedAny |= ReplaceFixedLengthBytes(dec, po, plen, Version310EsBytes, Version430PaddedBytes);

				if (replacedAny)
				{
					int ptype = BitConverter.ToInt32(dec, po + 4);
					int mapped = MapGpuProgramTypeToGLCore((byte)ptype);
					if (mapped != ptype)
					{
						byte[] mBytes = BitConverter.GetBytes(mapped);
						Buffer.BlockCopy(mBytes, 0, dec, po + 4, 4);
					}
				}
			}
		}

		private static bool ReplaceFixedLengthBytes(byte[] buf, int start, int length, byte[] pattern, byte[] replacement)
		{
			bool foundAny = false;
			int end = start + length - pattern.Length;
			byte first = pattern[0];
			for (int i = start; i <= end; i++)
			{
				if (buf[i] != first) continue;
				bool match = true;
				for (int j = 1; j < pattern.Length; j++)
				{
					if (buf[i + j] != pattern[j]) { match = false; break; }
				}
				if (match)
				{
					Buffer.BlockCopy(replacement, 0, buf, i, replacement.Length);
					foundAny = true;
					i += pattern.Length - 1;
				}
			}
			return foundAny;
		}

		private static int WalkShaderTypeTree(TtNode[] tree, int idx, byte[] buf, int pos, ShaderScanResult scan)
		{
			ref TtNode node = ref tree[idx];
			bool align = (node.MetaFlag & 0x4000) != 0;

			if (node.Level == 2 && node.Name == "m_Name")
			{
				// m_ParsedForm.m_Name; the walk below still steps over it.
				scan.Name = Encoding.UTF8.GetString(buf, pos + 4, BitConverter.ToInt32(buf, pos));
			}

			if (node.Level == 1 && node.Name != null)
			{
				if (node.Name == "platforms")
				{
					scan.PlatformsStart = pos;
					int cnt = BitConverter.ToInt32(buf, pos); pos += 4;
					scan.Platforms = new uint[cnt];
					for (int i = 0; i < cnt; i++) { scan.Platforms[i] = BitConverter.ToUInt32(buf, pos); pos += 4; }
					if (align) pos = (pos + 3) & ~3;
					return pos;
				}
				if (node.Name == "offsets")
				{
					scan.Offsets = ReadNestedUInt32Array(buf, ref pos);
					if (align) pos = (pos + 3) & ~3;
					return pos;
				}
				if (node.Name == "compressedLengths")
				{
					scan.CompressedLengths = ReadNestedUInt32Array(buf, ref pos);
					if (align) pos = (pos + 3) & ~3;
					return pos;
				}
				if (node.Name == "decompressedLengths")
				{
					scan.DecompressedLengths = ReadNestedUInt32Array(buf, ref pos);
					if (align) pos = (pos + 3) & ~3;
					return pos;
				}
				if (node.Name == "compressedBlob")
				{
					int cnt = BitConverter.ToInt32(buf, pos); pos += 4;
					scan.CompressedBlob = new byte[cnt];
					Buffer.BlockCopy(buf, pos, scan.CompressedBlob, 0, cnt);
					pos += cnt;
					pos = (pos + 3) & ~3;
					scan.CompressedBlobEnd = pos;
					return pos;
				}
			}

			var children = node.Children;
			if ((node.TypeFlags & 1) != 0)
			{
				// Array: children[0] = size (int32), children[1] = element type
				int cnt = BitConverter.ToInt32(buf, pos);
				pos += 4;
				int elemIdx = children[1];
				ref TtNode elem = ref tree[elemIdx];
				if (elem.Children.Count == 0 && elem.ByteSize > 0)
				{
					pos += cnt * elem.ByteSize;
				}
				else
				{
					for (int i = 0; i < cnt; i++)
					{
						pos = WalkShaderTypeTree(tree, elemIdx, buf, pos, scan);
					}
				}
			}
			else if (children.Count == 0)
			{
				if (node.ByteSize == 1 && node.Name == "m_GpuProgramType")
				{
					scan.GpuProgramTypeOffsets.Add(pos);
				}
				pos += node.ByteSize;
			}
			else
			{
				for (int i = 0; i < children.Count; i++)
				{
					pos = WalkShaderTypeTree(tree, children[i], buf, pos, scan);
				}
			}

			if (align)
			{
				pos = (pos + 3) & ~3;
			}
			return pos;
		}

		private static uint[][] ReadNestedUInt32Array(byte[] buf, ref int pos)
		{
			int outer = BitConverter.ToInt32(buf, pos); pos += 4;
			var result = new uint[outer][];
			for (int i = 0; i < outer; i++)
			{
				int inner = BitConverter.ToInt32(buf, pos); pos += 4;
				result[i] = new uint[inner];
				for (int j = 0; j < inner; j++)
				{
					result[i][j] = BitConverter.ToUInt32(buf, pos);
					pos += 4;
				}
			}
			return result;
		}

		private static void WriteNestedUInt32Array(Stream s, uint[][] arr)
		{
			WriteInt32LE(s, arr.Length);
			for (int i = 0; i < arr.Length; i++)
			{
				WriteInt32LE(s, arr[i].Length);
				for (int j = 0; j < arr[i].Length; j++)
				{
					WriteUInt32LE(s, arr[i][j]);
				}
			}
		}

		// =========================================================================
		// UnityFS Block Helpers
		// =========================================================================

		private static long[] ComputeBlockStarts(List<BlockEntry> blocks)
		{
			var starts = new long[blocks.Count];
			long acc = 0L;
			for (int i = 0; i < blocks.Count; i++)
			{
				starts[i] = acc;
				acc += blocks[i].RawBytes != null ? blocks[i].RawBytes.Length : blocks[i].UncompressedSize;
			}
			return starts;
		}

		private static bool FindOverlappingBlocks(List<BlockEntry> blocks, long[] starts, long rangeStart, long rangeEnd, out int firstBlock, out int lastBlock)
		{
			firstBlock = -1;
			lastBlock = -1;
			for (int bi = 0; bi < blocks.Count; bi++)
			{
				long bs = starts[bi];
				long bLen = blocks[bi].RawBytes != null ? blocks[bi].RawBytes.Length : blocks[bi].UncompressedSize;
				long be = bs + bLen;
				if (be > rangeStart && bs < rangeEnd)
				{
					if (firstBlock < 0) firstBlock = bi;
					lastBlock = bi;
				}
			}
			return firstBlock >= 0;
		}

		/// <summary>
		/// <see cref="EnsureBlocksDecompressed"/> for a whole serialized file that may turn out to need no change. Lists the
		/// blocks it unpacked outside [keepFirst, keepLast] (the header blocks, patched in place), so that
		/// <see cref="Repack"/> can write them out compressed again. The web checks every bundle with meshes this way;
		/// other platforms keep the list empty and so behave as before.
		/// </summary>
		private static bool EnsureBlocksDecompressedOrRepack(byte[] src, List<BlockEntry> blocks, int firstBlock, int lastBlock, int keepFirst, int keepLast, out List<int> unpacked)
		{
			unpacked = new List<int>();
#if UNITY_WEBGL
			for (int bi = firstBlock; bi <= lastBlock; bi++)
			{
				if (blocks[bi].RawBytes == null && (bi < keepFirst || bi > keepLast)) unpacked.Add(bi);
			}
#endif
			if (EnsureBlocksDecompressed(src, blocks, firstBlock, lastBlock)) return true;
			Repack(blocks, unpacked);
			return false;
		}

		private static void Repack(List<BlockEntry> blocks, List<int> unpacked)
		{
			foreach (int bi in unpacked)
			{
				BlockEntry blk = blocks[bi];
				blk.RawBytes = null;
				blocks[bi] = blk;
			}
		}

		private static bool EnsureBlocksDecompressed(byte[] src, List<BlockEntry> blocks, int firstBlock, int lastBlock)
		{
			for (int bi = firstBlock; bi <= lastBlock; bi++)
			{
				var blk = blocks[bi];
				if (blk.RawBytes != null) continue;
				uint bComp = (uint)(blk.Flags & 0x3F);
				if (bComp == 1u) return false;
				byte[] dec = DecompressChunk(src, blk.DataOffset, (int)blk.CompressedSize, (int)blk.UncompressedSize, bComp);
				if (dec == null) return false;
				blk.RawBytes = dec;
				blocks[bi] = blk;
			}
			return true;
		}

		private static void ReplaceNodeBytesInBlocks(List<BlockEntry> blocks, long[] starts, NodeEntry[] nodes, int nodeIdx, int firstBlock, int lastBlock, byte[] newNodeBytes)
		{
			long nodeStart = nodes[nodeIdx].Offset;
			long oldNodeEnd = nodeStart + nodes[nodeIdx].Size;
			long firstBlkStart = starts[firstBlock];
			byte[] lastBlkBytes = blocks[lastBlock].RawBytes;
			long lastBlkEnd = starts[lastBlock] + lastBlkBytes.Length;

			int prefixLen = (int)(nodeStart - firstBlkStart);
			int suffixLen = (int)(lastBlkEnd - oldNodeEnd);
			ushort baseFlags = (ushort)(blocks[firstBlock].Flags & ~0x3F);

			var replacement = new List<BlockEntry>();
			if (prefixLen > 0)
			{
				byte[] pref = new byte[prefixLen];
				Buffer.BlockCopy(blocks[firstBlock].RawBytes, 0, pref, 0, prefixLen);
				replacement.Add(new BlockEntry
				{
					UncompressedSize = (uint)pref.Length,
					CompressedSize = (uint)pref.Length,
					Flags = baseFlags,
					DataOffset = -1,
					RawBytes = pref
				});
			}

			// Emit newNodeBytes in 128 KB uncompressed chunks
			const int ChunkSize = 131072;
			int written = 0;
			while (written < newNodeBytes.Length)
			{
				int take = Math.Min(ChunkSize, newNodeBytes.Length - written);
				byte[] chunk = new byte[take];
				Buffer.BlockCopy(newNodeBytes, written, chunk, 0, take);
				replacement.Add(new BlockEntry
				{
					UncompressedSize = (uint)take,
					CompressedSize = (uint)take,
					Flags = baseFlags,
					DataOffset = -1,
					RawBytes = chunk
				});
				written += take;
			}

			if (suffixLen > 0)
			{
				byte[] suff = new byte[suffixLen];
				Buffer.BlockCopy(lastBlkBytes, lastBlkBytes.Length - suffixLen, suff, 0, suffixLen);
				replacement.Add(new BlockEntry
				{
					UncompressedSize = (uint)suff.Length,
					CompressedSize = (uint)suff.Length,
					Flags = baseFlags,
					DataOffset = -1,
					RawBytes = suff
				});
			}

			blocks.RemoveRange(firstBlock, lastBlock - firstBlock + 1);
			blocks.InsertRange(firstBlock, replacement);

			long delta = newNodeBytes.Length - nodes[nodeIdx].Size;
			nodes[nodeIdx].Size = newNodeBytes.Length;
			if (delta != 0L)
			{
				for (int k = 0; k < nodes.Length; k++)
				{
					if (k != nodeIdx && nodes[k].Offset >= oldNodeEnd)
					{
						nodes[k].Offset += delta;
					}
				}
			}
		}

		private static bool TryPatchSerializedFileHeader(byte[] hdr, int targetPlatform, out int patchOffset, out byte[] patchBytes)
		{
			patchOffset = -1;
			patchBytes = null;
			if (hdr == null || hdr.Length < 56) return false;

			int p = 0;
			ReadUInt32BE(hdr, ref p); // metaSz
			ReadUInt32BE(hdr, ref p); // fileSz
			uint sfVer = ReadUInt32BE(hdr, ref p);
			ReadUInt32BE(hdr, ref p); // dataOff
			byte endian = hdr[p++];
			p += 3;

			if (sfVer < 9u || sfVer > 40u || endian > 1) return false;
			p = sfVer >= 22u ? 48 : 20;

			int vEnd = p;
			while (vEnd < hdr.Length && hdr[vEnd] != 0) vEnd++;
			if (vEnd + 5 > hdr.Length) return false;

			int tpOff = vEnd + 1;
			int curPlatform = endian == 0
				? (hdr[tpOff] | (hdr[tpOff + 1] << 8) | (hdr[tpOff + 2] << 16) | (hdr[tpOff + 3] << 24))
				: ((hdr[tpOff] << 24) | (hdr[tpOff + 1] << 16) | (hdr[tpOff + 2] << 8) | hdr[tpOff + 3]);

			if (curPlatform == targetPlatform) return false;
			if (curPlatform < -2 || curPlatform > 64) return false;

			patchOffset = tpOff;
			patchBytes = endian == 0
				? new byte[]
				{
					(byte)(targetPlatform & 0xFF),
					(byte)((targetPlatform >> 8) & 0xFF),
					(byte)((targetPlatform >> 16) & 0xFF),
					(byte)((targetPlatform >> 24) & 0xFF)
				}
				: new byte[]
				{
					(byte)((targetPlatform >> 24) & 0xFF),
					(byte)((targetPlatform >> 16) & 0xFF),
					(byte)((targetPlatform >> 8) & 0xFF),
					(byte)(targetPlatform & 0xFF)
				};
			return true;
		}

		// =========================================================================
		// Self-Contained Exact LZ4 Block Codec (Zero external/decompiled deps)
		// =========================================================================

		private static byte[] DecompressChunk(byte[] src, int offset, int compSize, int uncompSize, uint compType)
		{
			if (compType == 0u)
			{
				byte[] copy = new byte[uncompSize];
				Buffer.BlockCopy(src, offset, copy, 0, Math.Min(compSize, uncompSize));
				return copy;
			}
			if (compType == 2u || compType == 3u)
			{
				return Lz4Decompress(src, offset, compSize, uncompSize);
			}
			return null;
		}

		public static byte[] Lz4Decompress(byte[] src, int srcOffset, int srcLen, int expectedOutLen)
		{
			byte[] dst = new byte[expectedOutLen];
			int ip = srcOffset;
			int ipEnd = srcOffset + srcLen;
			int op = 0;

			while (ip < ipEnd)
			{
				int token = src[ip++];

				// Literals
				int litLen = token >> 4;
				if (litLen == 15)
				{
					int b;
					do
					{
						b = src[ip++];
						litLen += b;
					} while (b == 255);
				}

				if (litLen > 0)
				{
					Buffer.BlockCopy(src, ip, dst, op, litLen);
					ip += litLen;
					op += litLen;
				}

				if (ip >= ipEnd)
				{
					break;
				}

				// Match offset (16-bit little endian)
				int matchOff = src[ip] | (src[ip + 1] << 8);
				ip += 2;

				// Match length
				int matchLen = (token & 0x0F) + 4;
				if ((token & 0x0F) == 15)
				{
					int b;
					do
					{
						b = src[ip++];
						matchLen += b;
					} while (b == 255);
				}

				int matchSrc = op - matchOff;
				for (int k = 0; k < matchLen; k++)
				{
					dst[op++] = dst[matchSrc + k];
				}
			}

			if (op != expectedOutLen)
			{
				throw new InvalidDataException($"LZ4 decompress length mismatch: got {op}, expected {expectedOutLen}");
			}
			return dst;
		}

		public static byte[] Lz4Compress(byte[] src)
		{
			int len = src.Length;
			if (len == 0) return Array.Empty<byte>();

			// Fast, spec-compliant LZ4 block compressor with 4096-entry hash table
			const int HashBits = 12;
			const int HashSize = 1 << HashBits;
			const int MFLimit = 12;
			const int MinMatch = 4;

			int[] hashTable = new int[HashSize];
			for (int i = 0; i < HashSize; i++) hashTable[i] = -1;

			var outMs = new MemoryStream(len + (len / 255) + 16);
			int ip = 0;
			int anchor = 0;
			int matchLimit = len - MFLimit;
			int endMatchLimit = len - 5; // last 5 bytes must be literals per LZ4 block spec

			while (ip < matchLimit)
			{
				uint seq = (uint)(src[ip] | (src[ip + 1] << 8) | (src[ip + 2] << 16) | (src[ip + 3] << 24));
				int h = (int)((seq * 2654435761u) >> (32 - HashBits));
				int candidate = hashTable[h];
				hashTable[h] = ip;

				if (candidate >= 0 && ip - candidate <= 65535
					&& src[candidate] == src[ip]
					&& src[candidate + 1] == src[ip + 1]
					&& src[candidate + 2] == src[ip + 2]
					&& src[candidate + 3] == src[ip + 3])
				{
					int matchLen = MinMatch;
					while (ip + matchLen < endMatchLimit && src[candidate + matchLen] == src[ip + matchLen])
					{
						matchLen++;
					}

					int litLen = ip - anchor;
					int offset = ip - candidate;
					int mlCode = matchLen - MinMatch;

					byte token = (byte)((Math.Min(litLen, 15) << 4) | Math.Min(mlCode, 15));
					outMs.WriteByte(token);

					if (litLen >= 15)
					{
						int rem = litLen - 15;
						while (rem >= 255) { outMs.WriteByte(255); rem -= 255; }
						outMs.WriteByte((byte)rem);
					}
					if (litLen > 0)
					{
						outMs.Write(src, anchor, litLen);
					}

					outMs.WriteByte((byte)(offset & 0xFF));
					outMs.WriteByte((byte)((offset >> 8) & 0xFF));

					if (mlCode >= 15)
					{
						int rem = mlCode - 15;
						while (rem >= 255) { outMs.WriteByte(255); rem -= 255; }
						outMs.WriteByte((byte)rem);
					}

					ip += matchLen;
					anchor = ip;
				}
				else
				{
					ip++;
				}
			}

			// Emit final literals sequence (no match offset follows)
			int lastLit = len - anchor;
			outMs.WriteByte((byte)(Math.Min(lastLit, 15) << 4));
			if (lastLit >= 15)
			{
				int rem = lastLit - 15;
				while (rem >= 255) { outMs.WriteByte(255); rem -= 255; }
				outMs.WriteByte((byte)rem);
			}
			if (lastLit > 0)
			{
				outMs.Write(src, anchor, lastLit);
			}

			return outMs.ToArray();
		}

		// =========================================================================
		// Buffer & Binary IO Helpers
		// =========================================================================

		private static int ReadFully(Stream stream, byte[] buffer, int offset, int count)
		{
			int total = 0;
			while (total < count)
			{
				int n = stream.Read(buffer, offset + total, count - total);
				if (n <= 0) break;
				total += n;
			}
			return total;
		}

		private static void CopyFromBlocks(List<BlockEntry> blocks, long[] blockStarts, int firstBlock, int lastBlock, long virtualOffset, byte[] dst, int dstOffset, int count)
		{
			int copied = 0;
			for (int bi = firstBlock; bi <= lastBlock && copied < count; bi++)
			{
				byte[] blk = blocks[bi].RawBytes;
				long bs = blockStarts[bi];
				long be = bs + blk.Length;
				long cur = virtualOffset + copied;
				if (cur >= bs && cur < be)
				{
					int srcOff = (int)(cur - bs);
					int take = (int)Math.Min(count - copied, be - cur);
					Buffer.BlockCopy(blk, srcOff, dst, dstOffset + copied, take);
					copied += take;
				}
			}
		}

		private static void WriteToBlocks(List<BlockEntry> blocks, long[] blockStarts, int firstBlock, int lastBlock, long virtualOffset, byte[] src, int srcOffset, int count)
		{
			int written = 0;
			for (int bi = firstBlock; bi <= lastBlock && written < count; bi++)
			{
				byte[] blk = blocks[bi].RawBytes;
				long bs = blockStarts[bi];
				long be = bs + blk.Length;
				long cur = virtualOffset + written;
				if (cur >= bs && cur < be)
				{
					int dstOff = (int)(cur - bs);
					int take = (int)Math.Min(count - written, be - cur);
					Buffer.BlockCopy(src, srcOffset + written, blk, dstOff, take);
					written += take;
				}
			}
		}

		private static void PadTo16(MemoryStream ms)
		{
			int rem = (int)(ms.Position & 15L);
			if (rem != 0)
			{
				int pad = 16 - rem;
				for (int i = 0; i < pad; i++) ms.WriteByte(0);
			}
		}

		private static string ReadCString(byte[] data, ref int pos)
		{
			int start = pos;
			while (pos < data.Length && data[pos] != 0) pos++;
			string s = Encoding.UTF8.GetString(data, start, pos - start);
			if (pos < data.Length) pos++;
			return s;
		}

		private static ushort ReadUInt16BE(byte[] d, ref int p)
		{
			ushort v = (ushort)((d[p] << 8) | d[p + 1]);
			p += 2;
			return v;
		}

		private static uint ReadUInt32BE(byte[] d, ref int p)
		{
			uint v = ((uint)d[p] << 24) | ((uint)d[p + 1] << 16) | ((uint)d[p + 2] << 8) | d[p + 3];
			p += 4;
			return v;
		}

		private static ulong ReadUInt64BE(byte[] d, ref int p)
		{
			ulong hi = ReadUInt32BE(d, ref p);
			ulong lo = ReadUInt32BE(d, ref p);
			return (hi << 32) | lo;
		}

		private static void WriteUInt16BE(Stream s, ushort v)
		{
			s.WriteByte((byte)((v >> 8) & 0xFF));
			s.WriteByte((byte)(v & 0xFF));
		}

		private static void WriteUInt32BE(Stream s, uint v)
		{
			s.WriteByte((byte)((v >> 24) & 0xFF));
			s.WriteByte((byte)((v >> 16) & 0xFF));
			s.WriteByte((byte)((v >> 8) & 0xFF));
			s.WriteByte((byte)(v & 0xFF));
		}

		private static void WriteUInt64BE(Stream s, ulong v)
		{
			WriteUInt32BE(s, (uint)(v >> 32));
			WriteUInt32BE(s, (uint)(v & 0xFFFFFFFFUL));
		}

		private static void WriteInt32LE(Stream s, int v)
		{
			WriteUInt32LE(s, (uint)v);
		}

		private static void WriteUInt32LE(Stream s, uint v)
		{
			s.WriteByte((byte)(v & 0xFF));
			s.WriteByte((byte)((v >> 8) & 0xFF));
			s.WriteByte((byte)((v >> 16) & 0xFF));
			s.WriteByte((byte)((v >> 24) & 0xFF));
		}
	}
}
