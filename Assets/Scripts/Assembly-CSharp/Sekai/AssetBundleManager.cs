using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using CP;
using Sekai.Extensions;
using UnityEngine;

namespace Sekai
{
	public class AssetBundleManager : global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleManager>
	{
		public delegate void DownloadResourceResultHandler(global::CP.HttpResult httpResult);

		public delegate void DownloadEventHandler(DownloadInfo downloadInfo);

		public delegate void LoadAssetFinishHandler<T>(T asset);

		public enum DownloadResultCode
		{
			None,
			Success,
			DownloadError,
			StorageError,
			ExceptionError
		}

		public enum DownloadErrorAction
		{
			None,
			Cancel,
			Retry
		}

		public enum CompareType
		{
			Hash,
			Crc
		}

		public enum ParallelDownloadControlStatus
		{
			InProgress,
			WaitForError,
			Abort
		}

		public class DownloadInfo
		{
			public int FileNumber;

			public int CompletedNumber;

			public float SingleProgress;

			public float AllProgress;

			public float BeforeAllProgress;

			public global::System.Collections.Generic.Dictionary<string, uint> Bundles;

			public DownloadResultCode ResultCode;

			public DownloadErrorAction ErrorAction;

			public global::CP.HttpResult HttpResult;

			public string BundleUrl;

			public long TotalFileSize;

			public DownloadInfo()
			{
				TotalFileSize = 0L;
				ResultCode = DownloadResultCode.None;
				ErrorAction = DownloadErrorAction.None;
				FileNumber = 0;
				CompletedNumber = 0;
				SingleProgress = 0f;
				AllProgress = 0f;
				BeforeAllProgress = 0f;
				Bundles = new global::System.Collections.Generic.Dictionary<string, uint>();
			}
		}

		public class DeleteOldAssetBundleInfo
		{
			public string BundleName;

			public string FilePath;

			public DeleteOldAssetBundleInfo(string bundleName, string filePath)
			{
				BundleName = bundleName;
				FilePath = filePath;
			}
		}

		public class ParallelDownloadContainer
		{
			public enum DownloadStatus
			{
				Ready,
				NormalDL,
				HugeDL
			}

			public DownloadStatus Status { get; set; }

			public global::System.Collections.Generic.List<string> Bundles { get; set; }

			public int Complete { get; set; }

			public ParallelDownloadContainer()
			{
				Bundles = new global::System.Collections.Generic.List<string>();
				Status = DownloadStatus.Ready;
				Complete = 0;
			}
		}

		public const int CRYPT_HEADER_SIZE = 4;

		public const int CRYPT_INVERSE_BIT_ON = 16;

		public const int CRYPT_INVERSE_BIT_OFF = 32;

		public const string KEY_LOCAL_ASSETBUNDLE_PATH = "SEKAI_LOCAL_ASSET_BUNDLE_PATH";

		public const string ASSET_HASH_LOCAL_ASSETBUNDLE = "local";

		private const int HUGE_FILE_SIZE = 20971520;

		private const int DOWNLOAD_TEMPBUFFER_SIZE = 131072;

		public const int CRYPT_BUFFER_SIZE = 128;

		private const int DOWNLOAD_GC_INTERVAL = 300;

		private static byte[] cryptTempBuffer = new byte[128];

		private static byte[] cryptHeaderTempBuffer = new byte[4];

		public const uint DEFAULT_READ_BUFFER_SIZE = 65536u;

		private string assetBundleInfoName = "AssetBundleInfo";

		private string assetBundleURLBase;

		private string assetBundleSecondaryURLBase;

		private string cacheStorage;

		private string cacheStoragePath = string.Empty;

		private string clientAssetBundleInfoPath;

		private string metaMapPath;

		private AssetBundleInfo serverAssetBundleInfo;

		private AssetBundleInfo clientAssetBundleInfo;

		private global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<string>> categoryResourceMap;

		private global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> serverAssetBundleCacheFileNameMap;

		private bool isClientInfoDirty;

		private DownloadInfo downloadInfo;

		private global::System.Collections.IEnumerator downloadCoroutine;

		private global::System.Collections.IEnumerator cleanUpCoroutine;

		private global::System.Collections.IEnumerator updateMetaCoroutine;

		private global::System.Collections.IEnumerator updateClientInfoCoroutine;

		private DownloadEventHandler onProgress;

		private DownloadResourceResultHandler onFinishAssetBundleDownload;

		private DownloadEventHandler onFinishedDownload;

		private DownloadEventHandler onErrorDownload;

		private global::System.Collections.Generic.Queue<global::Sekai.AssetBundleElement> updateMetaQueue;

		private global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> accessBundles;

		private byte[] downloadTempBuffer;

		private ParallelDownloadControlStatus parallelDLControlState;

		private int parallelDLFinishCount;

		private int parallelDownloadCount;

		private global::System.Collections.Generic.Dictionary<string, string> downloadRequestHeaders = new global::System.Collections.Generic.Dictionary<string, string>();

		private bool _isSecondaryDownload;

		private float lastGCTime;

		private CompareType AssetCompareType { get; set; } = CompareType.Crc;

		private global::System.Collections.Generic.Stack<byte[]> _clientAssetBundleInfoByteArrayPool = new global::System.Collections.Generic.Stack<byte[]>();

		public bool IsValid => serverAssetBundleInfo != null;

		public bool IsDownloading => downloadCoroutine != null;

		public long TotalDownloadFileSize => downloadInfo?.TotalFileSize ?? 0L;

		public bool IsCleanUpPause { get; set; }

		public override void OnInitialize()
		{
			categoryResourceMap = null;
			downloadInfo = null;
			downloadTempBuffer = new byte[131072];
			updateMetaQueue = new global::System.Collections.Generic.Queue<global::Sekai.AssetBundleElement>();
			accessBundles = new global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement>();
		}

		private void CreateCachePath()
		{
			cacheStorage = global::UnityEngine.Application.persistentDataPath;
			// ReSekai: the bundle files live in the cache shared by all apps; this app's list of them stays in its own folder.
			cacheStoragePath = global::ReSekai.ReSekaiPaths.Bundles;
		}

		private void InitLocalPaths()
		{
			CreateCachePath();
			if (!global::System.IO.Directory.Exists(cacheStoragePath))
			{
				global::CP.FileUtility.CreateDirectory(cacheStoragePath);
			}
			global::System.IO.Directory.CreateDirectory(global::ReSekai.ReSekaiPaths.BundleIndex);
			clientAssetBundleInfoPath = global::System.IO.Path.Combine(global::ReSekai.ReSekaiPaths.BundleIndex, assetBundleInfoName);
		}

		private static string CombineUrl(string baseUrl, string segment)
		{
			if (string.IsNullOrEmpty(baseUrl)) return segment ?? string.Empty;
			if (string.IsNullOrEmpty(segment)) return baseUrl;
			return baseUrl.TrimEnd('/', '\\') + "/" + segment.TrimStart('/', '\\');
		}

		private bool InitPaths()
		{
			InitLocalPaths();
			AppVersionResponse versionResponse = EnvironmentConfig.VersionData.VersionResponse;
			if (versionResponse != null)
			{
				assetBundleURLBase = CombineUrl(EnvironmentConfig.AssetBundleUrlBase, EnvironmentConfig.AssetBundleDataVersion);
				assetBundleSecondaryURLBase = CombineUrl(EnvironmentConfig.AssetBundleSecondaryUrlBase, EnvironmentConfig.AssetBundleDataVersion);
				assetBundleURLBase = CombineUrl(assetBundleURLBase, EnvironmentConfig.AssetHash);
				assetBundleSecondaryURLBase = CombineUrl(assetBundleSecondaryURLBase, EnvironmentConfig.AssetHash);
				assetBundleURLBase = CombineUrl(assetBundleURLBase, global::ReSekai.ReSekaiSourcePlatform.Os);
				assetBundleSecondaryURLBase = CombineUrl(assetBundleSecondaryURLBase, global::ReSekai.ReSekaiSourcePlatform.Os);
			}
			else
			{
				global::CP.LogUtility.LogError("[AssetBundleManager] EnvironmentConfig.VersionData.VersionResponse is null!!");
			}
			return versionResponse != null;
		}

		public void OverwriteDataVersion(string dataVersion)
		{
			assetBundleURLBase = CombineUrl(EnvironmentConfig.AssetBundleUrlBase, dataVersion);
			assetBundleSecondaryURLBase = CombineUrl(EnvironmentConfig.AssetBundleSecondaryUrlBase, dataVersion);
			assetBundleURLBase = CombineUrl(assetBundleURLBase, EnvironmentConfig.AssetHash);
			assetBundleSecondaryURLBase = CombineUrl(assetBundleSecondaryURLBase, EnvironmentConfig.AssetHash);
			assetBundleURLBase = CombineUrl(assetBundleURLBase, global::ReSekai.ReSekaiSourcePlatform.Os);
			assetBundleSecondaryURLBase = CombineUrl(assetBundleSecondaryURLBase, global::ReSekai.ReSekaiSourcePlatform.Os);
		}

		public bool Initialize()
		{
			bool flag = InitPaths();
			onProgress = null;
			if (flag)
			{
				AssetCompareType = CompareType.Crc;
				_isSecondaryDownload = false;
				LoadClientAssetBundleInfo();
			}
			return flag;
		}

		/// <summary>
		/// ReSekai mirror (<see cref="global::ReSekai.ReSekaiSource"/>): the manifest is the mirror's bundle index, the files
		/// come from the mirror without a signature (on the page what was downloaded only counts for the session).
		/// </summary>
		public void InitializeWeb(AssetBundleInfo info)
		{
			InitLocalPaths();
			assetBundleURLBase = global::ReSekai.ReSekaiWeb.BundleBase;
			assetBundleSecondaryURLBase = assetBundleURLBase;
			onProgress = null;
			AssetCompareType = CompareType.Crc;
			_isSecondaryDownload = false;
			LoadClientAssetBundleInfo();
			serverAssetBundleInfo = info;
			ParseServerAssetBundleInfo();
		}

		public void InitializeForLocalCache()
		{
			InitLocalPaths();
			LoadClientAssetBundleInfo();
		}

		public void ClearServerBundleInfo()
		{
			serverAssetBundleInfo = null;
		}

		public void ClearCache()
		{
			try
			{
				CreateCachePath();
				global::System.Collections.IEnumerator enumerator = cleanUpCoroutine;
				if (enumerator != null)
				{
					StopCoroutine(enumerator);
					cleanUpCoroutine = null;
				}
				clientAssetBundleInfo = null;
				serverAssetBundleInfo = null;
				updateMetaQueue.Clear();
				accessBundles.Clear();
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.ClearCache();
				// ReSekai: forget this app's list only; the shared files are removed by ReSekaiCache.Clean.
				if (global::System.IO.Directory.Exists(global::ReSekai.ReSekaiPaths.BundleIndex))
				{
					global::CP.FileUtility.DeleteDirectory(global::ReSekai.ReSekaiPaths.BundleIndex, sw: true);
				}
				global::System.IO.Directory.CreateDirectory(global::ReSekai.ReSekaiPaths.BundleIndex);
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
			}
		}

		public void StopDownloadCoroutine()
		{
			global::CP.SystemUtility.StopCoroutine(this, downloadCoroutine);
			global::CP.SystemUtility.StopCoroutine(this, updateClientInfoCoroutine);
		}

		public global::System.Collections.Generic.List<string> GetAssetBundleContainsNameFilesInCategory(string categoryName, string[] containNames, string[] excludeNames)
		{
			global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
			global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<string>> dictionary = categoryResourceMap;
			if (dictionary != null && dictionary.ContainsKey(categoryName))
			{
				foreach (string item in categoryResourceMap[categoryName])
				{
					int num = excludeNames.Length;
					if (num < 1)
					{
						continue;
					}
					long num2 = 0L;
					uint num3 = (uint)num;
					while (true)
					{
						if ((uint)num2 >= num3)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						if (item == null)
						{
							throw new global::System.NullReferenceException();
						}
						if (!item.Contains(excludeNames[(nint)num2]) && containNames.Length >= 1)
						{
							long num4 = 0L;
							while (true)
							{
								if (!item.Contains(containNames[(nint)num4]))
								{
									if (num4 + 1L >= containNames.Length)
									{
										break;
									}
									num4++;
									continue;
								}
								list.Add(item);
								break;
							}
						}
						int num5 = excludeNames.Length;
						if (num2 + 1L >= num5)
						{
							break;
						}
						num2++;
						num3 = (uint)num5;
					}
				}
			}
			return list;
		}

		public global::System.Collections.Generic.List<string> GetAssetBundleContainsNameFilesInCategory(string categoryName, string[] containNames)
		{
			global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
			global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<string>> dictionary = categoryResourceMap;
			if (dictionary != null && dictionary.ContainsKey(categoryName))
			{
				foreach (string item in categoryResourceMap[categoryName])
				{
					int num = containNames.Length;
					if (num < 1)
					{
						continue;
					}
					long num2 = 0L;
					uint num3 = (uint)num;
					while (true)
					{
						if ((uint)num2 >= num3)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						if (item == null)
						{
							throw new global::System.NullReferenceException();
						}
						if (!item.Contains(containNames[(nint)num2]))
						{
							int num4 = containNames.Length;
							if (num2 + 1L >= num4)
							{
								break;
							}
							num2++;
							num3 = (uint)num4;
							continue;
						}
						list.Add(item);
						break;
					}
				}
			}
			return list;
		}

		public global::System.Collections.Generic.List<string> GetAssetBundleContainsNameFiles(string[] containNames)
		{
			global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
			global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<string>> dictionary = categoryResourceMap;
			if (dictionary != null)
			{
				foreach (string key in dictionary.Keys)
				{
					foreach (string item in categoryResourceMap[key])
					{
						int num = containNames.Length;
						if (num < 1)
						{
							continue;
						}
						long num2 = 0L;
						uint num3 = (uint)num;
						while (true)
						{
							if ((uint)num2 >= num3)
							{
								throw new global::System.IndexOutOfRangeException();
							}
							if (item == null)
							{
								throw new global::System.NullReferenceException();
							}
							if (!item.Contains(containNames[(nint)num2]))
							{
								int num4 = containNames.Length;
								if (num2 + 1L >= num4)
								{
									break;
								}
								num2++;
								num3 = (uint)num4;
								continue;
							}
							list.Add(item);
							break;
						}
					}
				}
			}
			return list;
		}

		public bool MatchWithServerInfo(AssetBundleElement elem)
		{
			AssetBundleInfo assetBundleInfo = serverAssetBundleInfo;
			if (assetBundleInfo != null && assetBundleInfo.bundles.ContainsKey(elem.bundleName))
			{
				if (AssetCompareType == CompareType.Hash)
				{
					{
						foreach (global::System.Collections.Generic.KeyValuePair<string, global::Sekai.AssetBundleElement> bundle in serverAssetBundleInfo.bundles)
						{
							if (!bundle.Value.hash.Equals(elem.hash))
							{
								continue;
							}
							return true;
						}
						return false;
					}
				}
				{
					foreach (global::System.Collections.Generic.KeyValuePair<string, global::Sekai.AssetBundleElement> bundle2 in serverAssetBundleInfo.bundles)
					{
						if (bundle2.Value == null)
						{
							throw new global::System.NullReferenceException();
						}
						if (bundle2.Value.crc != elem.crc)
						{
							continue;
						}
						return true;
					}
					return false;
				}
			}
			return false;
		}

		public bool MatchWithServerInfo(string bundleName)
		{
			AssetBundleInfo assetBundleInfo = serverAssetBundleInfo;
			if (assetBundleInfo != null)
			{
				global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement>.Enumerator enumerator = assetBundleInfo.bundles.GetEnumerator();
				bool flag;
				int num;
				while (true)
				{
					bool flag2;
					try
					{
						flag = enumerator.MoveNext();
						if (flag)
						{
							flag2 = enumerator.Current.Value.bundleName.Contains(bundleName);
							goto IL_00e6;
						}
					}
					catch (global::System.Exception ex)
					{
						enumerator.Dispose();
						if (ex == null)
						{
							flag = false;
							num = 0;
							break;
						}
						throw;
					}
					num = 6;
					IL_011c:
					enumerator.Dispose();
					break;
					IL_00e6:
					if (!flag2)
					{
						continue;
					}
					num = 5;
					goto IL_011c;
				}
				return flag && num == 5;
			}
			return false;
		}

		public global::System.Collections.Generic.List<string> GetServerAssetBundleMatchList(string regularExpressionName)
		{
			global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
			AssetBundleInfo assetBundleInfo = serverAssetBundleInfo;
			if (assetBundleInfo != null)
			{
				foreach (AssetBundleElement value in assetBundleInfo.bundles.Values)
				{
					string bundleName = value.bundleName;
					global::System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(global::System.Text.RegularExpressions.Regex).TypeHandle);
					if (global::System.Text.RegularExpressions.Regex.IsMatch(bundleName, regularExpressionName))
					{
						list.Add(value.bundleName);
					}
				}
			}
			else
			{
				list = new global::System.Collections.Generic.List<string>();
			}
			return list;
		}

		private void LoadClientAssetBundleInfo()
		{
			string path = clientAssetBundleInfoPath;
			try
			{
				if (global::System.IO.File.Exists(path))
				{
					clientAssetBundleInfo = global::CP.BinarySerializer.Deserialize<AssetBundleInfo>(global::CP.FileUtility.ReadAllBytes(clientAssetBundleInfoPath));
				}
				else
				{
					clientAssetBundleInfo = new AssetBundleInfo();
				}
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.SetAssetBundleMeta();
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
				clientAssetBundleInfo = new AssetBundleInfo();
			}
			isClientInfoDirty = false;
		}

		private void SaveClientAssetBundleInfoCore(bool isForce)
		{
			if (!(isClientInfoDirty | isForce))
			{
				return;
			}
			try
			{
				global::System.Collections.Generic.Stack<byte[]> clientAssetBundleInfoByteArrayPool = _clientAssetBundleInfoByteArrayPool;
				byte[] buffer = ((clientAssetBundleInfoByteArrayPool.Count == 0) ? new byte[6291456] : clientAssetBundleInfoByteArrayPool.Pop());
				global::CP.FileUtility.WriteBytes(length: global::CP.BinarySerializer.Serialize(ref buffer, clientAssetBundleInfo), path: clientAssetBundleInfoPath, data: buffer, offset: 0);
				global::System.Collections.Generic.Stack<byte[]> clientAssetBundleInfoByteArrayPool2 = _clientAssetBundleInfoByteArrayPool;
				isClientInfoDirty = false;
				clientAssetBundleInfoByteArrayPool2.Push(buffer);
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
			}
		}

		public void DownloadResourceList(DownloadResourceResultHandler onFinished)
		{
			onFinishAssetBundleDownload = onFinished;
			StartCoroutine(DownloadResourceListProduction(EnvironmentConfig.AssetBundleDataVersion, null));
		}

		public global::System.Collections.IEnumerator RemoveUnnecessaryAssetBundles(string version)
		{
			global::System.Collections.Generic.List<string> assetBundleNameList = new global::System.Collections.Generic.List<string>();
			yield return StartCoroutine(DownloadResourceListProduction(version, (global::CP.UnityWebRequestClient client) =>
			{
				if (client.ResultInfo.HttpStatus != global::CP.HttpResult.Status.Success)
				{
					return;
				}
				try
				{
					AssetBundleInfo assetBundleInfo = global::CP.BinarySerializer.Deserialize<AssetBundleInfo>(global::CP.SingletonMonoBehaviour<global::Sekai.APIManager>.Instance.Crypt.DecryptBytes(client.ResponseBytes));
					if (this is null)
					{
						throw new global::System.NullReferenceException();
					}
					assetBundleNameList = this.GetRemoveUnnecessaryAssetBundles(assetBundleInfo.bundles);
				}
				catch (global::System.Exception exception)
				{
					global::CP.LogUtility.LogException(exception);
					client.ResultInfo.SetResult(global::CP.HttpResult.Status.ClientError, 400, "Deserialize Error", "Deserialize Error");
					client.ResultInfo.SetHttpStatus(400, "Deserialize Error");
				}
			}, saveAssetBundleInfo: false));
			if (assetBundleNameList.Count == 0)
			{
				yield break;
			}
			for (int i = 0; i < assetBundleNameList.Count; i++)
			{
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleManager>.Instance.DeleteBundle(assetBundleNameList[i]);
			}
		}

		private global::System.Collections.Generic.List<string> GetRemoveUnnecessaryAssetBundles(global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles)
		{
			global::System.IO.StringReader stringReader = new global::System.IO.StringReader(global::UnityEngine.Resources.Load<global::UnityEngine.TextAsset>("RemoveAssetBundlePrefix/removeAssetBundlePrefix").text);
			global::System.Collections.Generic.List<string> removeAssetBundlePrefixList = new global::System.Collections.Generic.List<string>();
			if ((uint)stringReader.Peek() >> 31 << 31 == 0)
			{
				do
				{
					string text = stringReader.ReadLine();
					string[] array = text.Split(',');
					object[] array2;
					string formatMessage;
					if (array[0] == string.Empty)
					{
						array2 = new object[1];
						if (!(text is object))
						{
							throw new global::System.ArrayTypeMismatchException();
						}
						array2[0] = text;
						formatMessage = "{0}が入力されていません";
					}
					else
					{
						if (array.Length == 0)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						global::System.Collections.Generic.List<string> list = removeAssetBundlePrefixList;
						if (list == null)
						{
							throw new global::System.NullReferenceException();
						}
						if (!list.Contains(array[0]))
						{
							if (array.Length == 0)
							{
								throw new global::System.IndexOutOfRangeException();
							}
							global::System.Collections.Generic.List<string> list2 = removeAssetBundlePrefixList;
							if (list2 == null)
							{
								throw new global::System.NullReferenceException();
							}
							list2.Add(array[0]);
							continue;
						}
						array2 = new object[1];
						if (!(text is object))
						{
							throw new global::System.ArrayTypeMismatchException();
						}
						array2[0] = text;
						formatMessage = "{0}は既に存在しています";
					}
					global::CP.LogUtility.LogError(formatMessage, array2);
				}
				while ((uint)stringReader.Peek() >> 31 << 31 == 0);
			}
			return bundles.Keys.Where((string bundle) => removeAssetBundlePrefixList.Any((string name) => bundle.StartsWith(name) && global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleManager>.Instance.ExistsClientBundleFile(bundle))).ToList();
		}

		private global::System.Collections.IEnumerator DownloadResourceListProduction(string version, global::System.Action<global::CP.UnityWebRequestClient> onFinished, bool saveAssetBundleInfo = true)
		{
			downloadRequestHeaders.Clear();
			downloadRequestHeaders.Add("Cookie", global::CP.SingletonMonoBehaviour<global::Sekai.APIManager>.Instance.SignedCookieSignature);
			global::CP.UnityWebRequestClient client = new global::CP.UnityWebRequestClient();
			client.Get($"{EnvironmentConfig.AssetBundleInfoUrlBase}version/{version}/{EnvironmentConfig.AssetHash}/os/{(global::ReSekai.ReSekaiSourcePlatform.Os)}" + string.Format("?t={0}", global::System.DateTime.Now.ToString("yyyyMMddHHmmss")), downloadRequestHeaders);
			client.SendRequest();
			yield return StartCoroutine(client.WaitForResponse(OnDownloadProgress));
			if (saveAssetBundleInfo)
			{
				if (client.ResultInfo.HttpStatus == global::CP.HttpResult.Status.Success)
				{
					try
					{
						serverAssetBundleInfo = global::CP.BinarySerializer.Deserialize<AssetBundleInfo>(global::CP.SingletonMonoBehaviour<global::Sekai.APIManager>.Instance.Crypt.DecryptBytes(client.ResponseBytes));
						ParseServerAssetBundleInfo();
						SaveResourceListCache(version, client.ResponseBytes);
					}
					catch (global::System.Exception exception)
					{
						global::CP.LogUtility.LogException(exception);
						client.ResultInfo.SetResult(global::CP.HttpResult.Status.ClientError, 400, "Deserialize Error", "Deserialize Error");
						client.ResultInfo.SetHttpStatus(400, "Deserialize Error");
					}
				}
				else
				{
					serverAssetBundleInfo = null;
				}
				onFinishAssetBundleDownload?.Invoke(client.ResultInfo);
				onFinishAssetBundleDownload = null;
			}
			onFinished?.Invoke(client);
		}

		/// <summary>One file per asset version and hash: the manifest at that address never changes.</summary>
		private static string GetResourceListCachePath(string version)
		{
			string hash = EnvironmentConfig.AssetHash;
			return global::System.IO.Path.Combine(global::ReSekai.ReSekaiPaths.Manifest, (string.IsNullOrEmpty(hash) ? version : version + "_" + hash) + global::ReSekai.ReSekaiSourcePlatform.CacheTag + ".bin");
		}

		/// <summary>The manifest of the last sync stays on disk so downloaded lives can be opened without network.</summary>
		private static void SaveResourceListCache(string version, byte[] encrypted)
		{
			try
			{
				// ReSekai: shared by all apps, which may be on other versions: keep the newest few.
				string path = GetResourceListCachePath(version);
				global::ReSekai.ReSekaiCache.WriteAllBytes(path, encrypted, replace: true);
				global::ReSekai.ReSekaiCache.KeepNewest(global::System.IO.Path.GetDirectoryName(path), 3, path, pattern: "*.bin");
			}
			catch (global::System.IO.IOException exception)
			{
				global::UnityEngine.Debug.LogWarning("[AssetBundleManager] manifest cache: " + exception.Message);
			}
		}

		public async global::Cysharp.Threading.Tasks.UniTask<bool> LoadCachedResourceListAsync(string version)
		{
			string path = GetResourceListCachePath(version);
			if (string.IsNullOrEmpty(version) || !global::System.IO.File.Exists(path))
			{
				return false;
			}
			var crypt = global::CP.SingletonMonoBehaviour<global::Sekai.APIManager>.Instance.Crypt;
			AssetBundleInfo info;
			try
			{
				info = await global::ReSekai.ReSekaiWeb.Run(() =>
					global::CP.BinarySerializer.Deserialize<AssetBundleInfo>(crypt.DecryptBytes(global::System.IO.File.ReadAllBytes(path))));
			}
			catch (global::System.Exception exception) when (!(exception is global::System.OperationCanceledException))
			{
				// Cut off or damaged: downloaded again.
				global::UnityEngine.Debug.LogWarning("[AssetBundleManager] saved manifest unreadable: " + exception.Message);
				global::ReSekai.ReSekaiCache.TryDelete(path);
				return false;
			}
			if (info?.bundles == null || info.bundles.Count == 0 || (!string.IsNullOrEmpty(info.version) && info.version != version))
			{
				return false;
			}
			serverAssetBundleInfo = info;
			ParseServerAssetBundleInfo();
			return true;
		}

		/// <summary>Use a newly signed cookie for the rest of the running download.</summary>
		public void RefreshSignedCookie()
		{
			downloadRequestHeaders["Cookie"] = global::CP.SingletonMonoBehaviour<global::Sekai.APIManager>.Instance.SignedCookieSignature;
		}

		/// <summary>Null when the bundle is not on disk.</summary>
		public string GetDownloadedBundlePath(string bundleName)
		{
			if (clientAssetBundleInfo == null || !clientAssetBundleInfo.bundles.ContainsKey(bundleName))
			{
				return null;
			}
			string path = GetStorageAssetBundleName(bundleName);
			return global::System.IO.File.Exists(path) ? path : null;
		}

		/// <summary>Forget bundles whose file vanished, so they are downloaded again instead of failing to load.</summary>
		public void ForgetMissingBundle(string bundleName)
		{
			if (clientAssetBundleInfo != null && clientAssetBundleInfo.bundles.TryGetValue(bundleName, out AssetBundleElement element)
				&& !element.isBuiltin && GetDownloadedBundlePath(bundleName) == null)
			{
				clientAssetBundleInfo.bundles.Remove(bundleName);
				isClientInfoDirty = true;
			}
		}

		private void ParseServerAssetBundleInfo()
		{
			categoryResourceMap = null;
			categoryResourceMap = new global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<string>>();
			serverAssetBundleCacheFileNameMap = new global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement>();
			foreach (AssetBundleElement value in serverAssetBundleInfo.bundles.Values)
			{
				if (!serverAssetBundleCacheFileNameMap.ContainsKey(value.cacheFileName))
				{
					serverAssetBundleCacheFileNameMap.Add(value.cacheFileName, value);
				}
				if (categoryResourceMap.ContainsKey(value.category))
				{
					categoryResourceMap[value.category].Add(value.bundleName);
					continue;
				}
				global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
				list.Add(value.bundleName);
				categoryResourceMap.Add(value.category, list);
			}
			// ReSekai: once per run, remove old versions from the shared cache.
			global::ReSekai.ReSekaiCache.SweepOldVersions(global::System.Linq.Enumerable.Select(serverAssetBundleInfo.bundles.Values,
				e => global::ReSekai.ReSekaiPaths.BundleFile(e.cacheDirectoryName, e.cacheFileName, e.hash, e.crc)));
		}

		public int InitCategoryDownloadInfo(global::System.Collections.Generic.List<string> categoryNames, global::System.Collections.Generic.List<string> bundleNames = null)
		{
			if (categoryResourceMap != null)
			{
				this.downloadInfo = new DownloadInfo();
				AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
				AssetBundleInfo assetBundleInfo2 = serverAssetBundleInfo;
				if (assetBundleInfo.version != assetBundleInfo2.version)
				{
					AssetBundleInfo assetBundleInfo3 = serverAssetBundleInfo;
					clientAssetBundleInfo.version = assetBundleInfo3.version;
					isClientInfoDirty = true;
				}
				if (categoryNames != null)
				{
					foreach (string categoryName in categoryNames)
					{
						if (categoryResourceMap.ContainsKey(categoryName))
						{
							foreach (string item in categoryResourceMap[categoryName])
							{
								if (!CheckNeedsDownload(item))
								{
									continue;
								}
								if (!this.downloadInfo.Bundles.ContainsKey(item))
								{
									this.downloadInfo.Bundles.Add(item, 1u);
									DownloadInfo downloadInfo = this.downloadInfo;
									global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles = serverAssetBundleInfo.bundles;
									long totalFileSize = downloadInfo.TotalFileSize;
									downloadInfo.TotalFileSize = bundles[item].fileSize + totalFileSize;
								}
								if (serverAssetBundleInfo.bundles[item].dependencies == null || serverAssetBundleInfo.bundles[item].dependencies.Length == 0)
								{
									continue;
								}
								string[] dependencies = serverAssetBundleInfo.bundles[item].dependencies;
								int num = dependencies.Length;
								if (num < 1)
								{
									continue;
								}
								long num2 = 0L;
								uint num3 = (uint)num;
								while (true)
								{
									if ((uint)num2 >= num3)
									{
										throw new global::System.IndexOutOfRangeException();
									}
									global::System.Collections.Generic.Dictionary<string, uint> bundles2 = this.downloadInfo.Bundles;
									if (bundles2 == null)
									{
										throw new global::System.NullReferenceException();
									}
									string text = dependencies[(nint)num2];
									if (!bundles2.ContainsKey(text) && CheckNeedsDownload(text))
									{
										this.downloadInfo.Bundles.Add(text, 1u);
										DownloadInfo downloadInfo2 = this.downloadInfo;
										global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles3 = serverAssetBundleInfo.bundles;
										long totalFileSize2 = downloadInfo2.TotalFileSize;
										downloadInfo2.TotalFileSize = bundles3[text].fileSize + totalFileSize2;
									}
									int num4 = dependencies.Length;
									if (num2 + 1L >= num4)
									{
										break;
									}
									num2++;
									num3 = (uint)num4;
								}
							}
						}
						else
						{
							global::UnityEngine.Debug.LogWarning("[AssetBundleManager]InitCategoryDownloadInfo category is not found. " + categoryName);
						}
					}
				}
				if (bundleNames != null && bundleNames.Count >= 1)
				{
					foreach (string bundleName in bundleNames)
					{
						if (!CheckNeedsDownload(bundleName))
						{
							continue;
						}
						if (serverAssetBundleInfo.bundles.ContainsKey(bundleName))
						{
							if (!this.downloadInfo.Bundles.ContainsKey(bundleName))
							{
								this.downloadInfo.Bundles.Add(bundleName, 1u);
								DownloadInfo downloadInfo3 = this.downloadInfo;
								global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles4 = serverAssetBundleInfo.bundles;
								long totalFileSize3 = downloadInfo3.TotalFileSize;
								downloadInfo3.TotalFileSize = bundles4[bundleName].fileSize + totalFileSize3;
							}
							if (serverAssetBundleInfo.bundles[bundleName].dependencies == null || serverAssetBundleInfo.bundles[bundleName].dependencies.Length == 0)
							{
								continue;
							}
							string[] dependencies2 = serverAssetBundleInfo.bundles[bundleName].dependencies;
							int num5 = dependencies2.Length;
							if (num5 < 1)
							{
								continue;
							}
							long num6 = 0L;
							uint num7 = (uint)num5;
							while (true)
							{
								if ((uint)num6 >= num7)
								{
									throw new global::System.IndexOutOfRangeException();
								}
								global::System.Collections.Generic.Dictionary<string, uint> bundles5 = this.downloadInfo.Bundles;
								if (bundles5 == null)
								{
									throw new global::System.NullReferenceException();
								}
								string text2 = dependencies2[(nint)num6];
								if (!bundles5.ContainsKey(text2) && CheckNeedsDownload(text2))
								{
									this.downloadInfo.Bundles.Add(text2, 1u);
									DownloadInfo downloadInfo4 = this.downloadInfo;
									global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles6 = serverAssetBundleInfo.bundles;
									long totalFileSize4 = downloadInfo4.TotalFileSize;
									downloadInfo4.TotalFileSize = bundles6[text2].fileSize + totalFileSize4;
								}
								int num8 = dependencies2.Length;
								if (num6 + 1L >= num8)
								{
									break;
								}
								num6++;
								num7 = (uint)num8;
							}
						}
						else
						{
							global::UnityEngine.Debug.LogError("not register serverAssetBundleInfo bundleName:" + bundleName);
						}
					}
				}
				DownloadInfo downloadInfo5 = this.downloadInfo;
				downloadInfo5.FileNumber = downloadInfo5.Bundles.Count;
				SaveClientAssetBundleInfoCore(isForce: false);
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.SaveClientAssetBundleMetaMapCore();
				return this.downloadInfo.FileNumber;
			}
			return -1;
		}

		public int InitBundleListDownloadInfo(global::System.Collections.Generic.List<string> bundleNames, global::System.Action onAssetBundleError = null)
		{
			this.downloadInfo = new DownloadInfo();
			AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
			AssetBundleInfo assetBundleInfo2 = serverAssetBundleInfo;
			if (assetBundleInfo.version != assetBundleInfo2.version)
			{
				AssetBundleInfo assetBundleInfo3 = serverAssetBundleInfo;
				clientAssetBundleInfo.version = assetBundleInfo3.version;
				isClientInfoDirty = true;
			}
			foreach (string bundleName in bundleNames)
			{
				if (!CheckNeedsDownload(bundleName))
				{
					continue;
				}
				if (serverAssetBundleInfo.bundles.ContainsKey(bundleName))
				{
					if (!this.downloadInfo.Bundles.ContainsKey(bundleName))
					{
						this.downloadInfo.Bundles.Add(bundleName, 1u);
						DownloadInfo downloadInfo = this.downloadInfo;
						global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles = serverAssetBundleInfo.bundles;
						long totalFileSize = downloadInfo.TotalFileSize;
						downloadInfo.TotalFileSize = bundles[bundleName].fileSize + totalFileSize;
					}
					if (serverAssetBundleInfo.bundles[bundleName].dependencies == null || serverAssetBundleInfo.bundles[bundleName].dependencies.Length == 0)
					{
						continue;
					}
					string[] dependencies = serverAssetBundleInfo.bundles[bundleName].dependencies;
					int num = dependencies.Length;
					if (num < 1)
					{
						continue;
					}
					long num2 = 0L;
					uint num3 = (uint)num;
					while (true)
					{
						if ((uint)num2 >= num3)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						global::System.Collections.Generic.Dictionary<string, uint> bundles2 = this.downloadInfo.Bundles;
						if (bundles2 == null)
						{
							throw new global::System.NullReferenceException();
						}
						string text = dependencies[(nint)num2];
						if (!bundles2.ContainsKey(text) && CheckNeedsDownload(text))
						{
							this.downloadInfo.Bundles.Add(text, 1u);
							DownloadInfo downloadInfo2 = this.downloadInfo;
							global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles3 = serverAssetBundleInfo.bundles;
							long totalFileSize2 = downloadInfo2.TotalFileSize;
							downloadInfo2.TotalFileSize = bundles3[text].fileSize + totalFileSize2;
						}
						int num4 = dependencies.Length;
						if (num2 + 1L >= num4)
						{
							break;
						}
						num2++;
						num3 = (uint)num4;
					}
				}
				else
				{
					global::UnityEngine.Debug.LogError("not register serverAssetBundleInfo bundleName:" + bundleName);
					global::CP.SystemUtility.SafeCallback(onAssetBundleError);
				}
			}
			DownloadInfo downloadInfo3 = this.downloadInfo;
			downloadInfo3.FileNumber = downloadInfo3.Bundles.Count;
			SaveClientAssetBundleInfoCore(isForce: false);
			global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.SaveClientAssetBundleMetaMapCore();
			return this.downloadInfo.FileNumber;
		}

		public global::System.Collections.IEnumerator IsRequireBundleListDownloadInfo(string[] bundleNames, float delay, int intervalCount, global::System.Action<bool> callback)
		{
			_ = global::UnityEngine.Time.realtimeSinceStartup;
			if (delay > 0f)
			{
				yield return new global::UnityEngine.WaitForSeconds(delay);
			}
			int count = 0;
			int num = 0;
			int num2 = 0;
			long num3 = 0L;
			global::System.Action<bool> action;
			bool param;
			while (true)
			{
				string[] array = bundleNames;
				if (num2 < array.Length)
				{
					string bundleName = array[(nint)num3];
					int num4 = count;
					count = num4 + 1;
					if (num4 + 1 >= intervalCount)
					{
						count = 0;
						_ = global::UnityEngine.Time.realtimeSinceStartup;
						yield return null;
					}
					try
					{
						if (CheckNeedsDownload(bundleName))
						{
							if (serverAssetBundleInfo.bundles.ContainsKey(bundleName))
							{
								goto IL_02b3;
							}
							global::CP.LogUtility.LogError("not register serverAssetBundleInfo bundleName:" + bundleName);
						}
					}
					catch (global::System.Exception exception)
					{
						global::CP.LogUtility.LogException(exception);
					}
					int num5 = num;
					num = num5 + 1;
					num2 = num5 + 1;
					num3 = (uint)(num5 + 1);
					continue;
				}
				_ = global::UnityEngine.Time.realtimeSinceStartup;
				action = callback;
				param = false;
				break;
				IL_02b3:
				_ = global::UnityEngine.Time.realtimeSinceStartup;
				action = callback;
				param = true;
				break;
			}
			global::CP.SystemUtility.SafeCallback(action, param);
		}

		public bool ExistsBundleFile(string bundleName)
		{
			return serverAssetBundleInfo?.bundles.ContainsKey(bundleName) ?? false;
		}

		public long GetClientBundleFileSize(string bundleName)
		{
			AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
			if (assetBundleInfo != null)
			{
				if (!assetBundleInfo.bundles.ContainsKey(bundleName))
				{
					return 0L;
				}
				return clientAssetBundleInfo.bundles[bundleName].fileSize;
			}
			return 0L;
		}

		public long GetClientBundleFileTotalSize()
		{
			return clientAssetBundleInfo?.bundles.Sum((global::System.Collections.Generic.KeyValuePair<string, global::Sekai.AssetBundleElement> bundle) => bundle.Value.fileSize) ?? 0L;
		}

		public bool ExistsClientBundleFile(string bundleName)
		{
			return clientAssetBundleInfo?.bundles.ContainsKey(bundleName) ?? false;
		}

		public global::System.Collections.Generic.List<string> GetClientBundleNameList()
		{
			global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
			clientAssetBundleInfo?.bundles.Keys.ForEach((string bundleName, int i) =>
			{
				list.Add(bundleName);
			});
			return list;
		}

		/// <summary>
		/// ReSekai: the bundle files are shared by all apps. A version another app has stored already is taken over instead
		/// of downloaded, and a file that is gone (cache cleaned) is downloaded again although this app's list has it.
		/// </summary>
		public bool CheckNeedsDownload(string bundleName)
		{
			if (!serverAssetBundleInfo.bundles.ContainsKey(bundleName))
			{
				return false;
			}
			if (!CheckNeedsDownloadCore(bundleName))
			{
				if (!clientAssetBundleInfo.bundles.TryGetValue(bundleName, out AssetBundleElement have) || have.isBuiltin
					|| global::System.IO.File.Exists(GetStorageAssetBundleName(bundleName)))
				{
					return false;
				}
			}
			if (serverAssetBundleInfo.bundles.TryGetValue(bundleName, out AssetBundleElement server) && !server.isBuiltin
				// Stored by this or another app: the file name carries the bundle's version and files are put in place only
				// once downloaded in full. The manifest's fileSize is not the size of the file on the CDN for most bundles,
				// so it is not compared.
				&& global::ReSekai.ReSekaiCache.IsComplete(GetServerInfoAssetBundleName(bundleName), 0L))
			{
				if (clientAssetBundleInfo.bundles.ContainsKey(bundleName))
				{
					clientAssetBundleInfo.bundles[bundleName].Copy(server);
				}
				else
				{
					clientAssetBundleInfo.bundles.Add(bundleName, new AssetBundleElement(server));
				}
				isClientInfoDirty = true;
				return false;
			}
			return true;
		}

		private bool CheckNeedsDownloadCore(string bundleName)
		{
			if (serverAssetBundleInfo.bundles.ContainsKey(bundleName))
			{
				AssetBundleElement assetBundleElement = serverAssetBundleInfo.bundles[bundleName];
				global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles = clientAssetBundleInfo.bundles;
				bool isBuiltin = assetBundleElement.isBuiltin;
				bool flag = bundles.ContainsKey(bundleName);
				if (isBuiltin)
				{
					if (flag)
					{
						return false;
					}
					AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
					global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles2 = serverAssetBundleInfo.bundles;
					assetBundleInfo.bundles.Add(bundleName, bundles2[bundleName]);
					isClientInfoDirty = true;
					return false;
				}
				if (flag)
				{
					global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles3 = clientAssetBundleInfo.bundles;
					CompareType compareType = AssetCompareType;
					AssetBundleElement assetBundleElement2 = bundles3[bundleName];
					if (compareType != CompareType.Hash)
					{
						global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles4 = serverAssetBundleInfo.bundles;
						if (assetBundleElement2.crc != bundles4[bundleName].crc)
						{
							return true;
						}
					}
					else
					{
						global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles5 = serverAssetBundleInfo.bundles;
						if (assetBundleElement2.hash != bundles5[bundleName].hash)
						{
							return true;
						}
					}
					AssetBundleElement assetBundleElement3 = clientAssetBundleInfo.bundles[bundleName];
					global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles6 = serverAssetBundleInfo.bundles;
					if (assetBundleElement3.isBuiltin != bundles6[bundleName].isBuiltin)
					{
						if (serverAssetBundleInfo.bundles[bundleName].isBuiltin)
						{
							global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.UpdateClientMetaLastCheckDate(bundleName);
							return false;
						}
						return true;
					}
					global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.UpdateClientMetaLastCheckDate(bundleName);
					return false;
				}
				return true;
			}
			return false;
		}

		public int StartCategoryDownload(global::System.Collections.Generic.List<string> categoryNames, global::System.Collections.Generic.List<string> bundleNames, DownloadEventHandler onDownloadProgress, DownloadEventHandler onFinished, DownloadEventHandler onError, int parallelDLSize = 1)
		{
			int num = InitCategoryDownloadInfo(categoryNames, bundleNames);
			parallelDownloadCount = parallelDLSize;
			if (num != 0)
			{
				if ((uint)num >> 31 << 31 == 0)
				{
					global::System.Collections.IEnumerator enumerator = downloadCoroutine;
					if (enumerator != null)
					{
						StopCoroutine(enumerator);
						downloadCoroutine = null;
					}
					downloadCoroutine = StartDownload(onDownloadProgress, onFinished, onError);
					global::UnityEngine.Coroutine coroutine = StartCoroutine(downloadCoroutine);
					return this.downloadInfo.FileNumber;
				}
				DownloadInfo downloadInfo = this.downloadInfo;
				downloadInfo.ResultCode = DownloadResultCode.ExceptionError;
				onFinished(downloadInfo);
				return 0;
			}
			this.downloadInfo.ResultCode = DownloadResultCode.Success;
			return 0;
		}

		public int StartBundleListDownload(global::System.Collections.Generic.List<string> bundleNames, DownloadEventHandler onDownloadProgress, DownloadEventHandler onFinished, DownloadEventHandler onError, int parallelDLSize = 1)
		{
			int num = InitBundleListDownloadInfo(bundleNames);
			parallelDownloadCount = parallelDLSize;
			DownloadInfo downloadInfo;
			if (num != 0)
			{
				if ((uint)num >> 31 << 31 == 0)
				{
					global::System.Collections.IEnumerator enumerator = downloadCoroutine;
					if (enumerator != null)
					{
						StopCoroutine(enumerator);
						downloadCoroutine = null;
					}
					downloadCoroutine = StartDownload(onDownloadProgress, onFinished, onError);
					global::UnityEngine.Coroutine coroutine = StartCoroutine(downloadCoroutine);
					return this.downloadInfo.FileNumber;
				}
				downloadInfo = this.downloadInfo;
				downloadInfo.ResultCode = DownloadResultCode.ExceptionError;
				onFinished(downloadInfo);
				return 0;
			}
			downloadInfo = this.downloadInfo;
			downloadInfo.ResultCode = DownloadResultCode.Success;
			onFinished(downloadInfo);
			return 0;
		}

		private global::System.Collections.IEnumerator StartDownload(DownloadEventHandler onProgress, DownloadEventHandler onFinished, DownloadEventHandler onError)
		{
			onFinishedDownload = onFinished;
			onErrorDownload = onError;
			downloadRequestHeaders.Clear();
			if (!global::ReSekai.ReSekaiSource.Mirror)
			{
				downloadRequestHeaders.Add("Cookie", global::CP.SingletonMonoBehaviour<global::Sekai.APIManager>.Instance.SignedCookieSignature);
			}
			parallelDLControlState = ParallelDownloadControlStatus.InProgress;
			this.onProgress = onProgress;
			global::CP.SystemUtility.StopCoroutine(this, updateClientInfoCoroutine);
			updateClientInfoCoroutine = PollingUpdateClientInfo();
			StartCoroutine(updateClientInfoCoroutine);
			if (parallelDownloadCount == 1)
			{
				global::CP.UnityWebRequestClient www = new global::CP.UnityWebRequestClient();
				global::System.Collections.Generic.Dictionary<string, uint>.KeyCollection.Enumerator enumerator = downloadInfo.Bundles.Keys.GetEnumerator();
				try
				{
					while (enumerator.MoveNext())
					{
						yield return StartCoroutine(DownloadOne(www, ((global::System.Collections.Generic.Dictionary<string, uint>.KeyCollection.Enumerator)enumerator).Current, onError));
						if (downloadInfo.ErrorAction != DownloadErrorAction.Cancel)
						{
							continue;
						}
						break;
					}
				}
				finally
				{
					enumerator.Dispose();
				}
				www.Close();
			}
			else
			{
				string[] array = downloadInfo.Bundles.Keys.ToArray();
				ParallelDownloadContainer[] array2 = new ParallelDownloadContainer[parallelDownloadCount];
				if (parallelDownloadCount >= 1)
				{
					long num = 0L;
					while (true)
					{
						ParallelDownloadContainer parallelDownloadContainer = new ParallelDownloadContainer();
						if (array2 == null)
						{
							throw new global::System.NullReferenceException();
						}
						if (parallelDownloadContainer != null && !(parallelDownloadContainer is ParallelDownloadContainer))
						{
							throw new global::System.ArrayTypeMismatchException();
						}
						array2[(nint)num] = parallelDownloadContainer;
						if (num + 1L >= parallelDownloadCount)
						{
							break;
						}
						num++;
					}
				}
				int num2 = array.Length;
				if (num2 >= 1)
				{
					int num3 = 0;
					long num4 = 0L;
					uint num5 = (uint)num2;
					while (true)
					{
						int num6 = parallelDownloadCount;
						int num7 = array2.Length;
						int num8 = num3;
						int num9 = num3;
						int num10 = num6;
						int num11 = num9;
						if ((uint)(num8 - num10 switch
						{
							0 => 0, 
							-1 => -num11, 
							_ => num11 / num10, 
						} * num6) >= (uint)num7)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						int num12 = num3;
						int num13 = num3;
						int num14 = num6;
						int num15 = num13;
						ParallelDownloadContainer parallelDownloadContainer2 = array2[num12 - num14 switch
						{
							0 => 0, 
							-1 => -num15, 
							_ => num15 / num14, 
						} * num6];
						if (parallelDownloadContainer2 == null)
						{
							throw new global::System.NullReferenceException();
						}
						if ((uint)num4 >= num5)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						global::System.Collections.Generic.List<string> bundles = parallelDownloadContainer2.Bundles;
						if (bundles == null)
						{
							throw new global::System.NullReferenceException();
						}
						bundles.Add(array[(nint)num4]);
						int num16 = array.Length;
						if (num4 + 1L >= num16)
						{
							break;
						}
						num3++;
						num4++;
						num5 = (uint)num16;
					}
				}
				int num17 = parallelDownloadCount;
				parallelDLFinishCount = 0;
				if (num17 >= 1)
				{
					int num18 = 0;
					while (true)
					{
						StartCoroutine(ParallelDownload(array2, num18, onError));
						if (num18 + 1 >= parallelDownloadCount)
						{
							break;
						}
						num18++;
					}
				}
				while (parallelDLFinishCount != parallelDownloadCount)
				{
					yield return null;
				}
			}
			global::CP.SystemUtility.StopCoroutine(this, updateClientInfoCoroutine);
			SaveClientAssetBundleInfoCore(isForce: true);
			global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.SaveClientAssetBundleMetaMapCore();
			onFinishedDownload?.Invoke(downloadInfo);
			downloadCoroutine = null;
		}

		private global::System.Collections.IEnumerator ParallelDownload(ParallelDownloadContainer[] dlContainers, int myIndex, DownloadEventHandler onError)
		{
			global::CP.UnityWebRequestClient www = new global::CP.UnityWebRequestClient();
			ParallelDownloadContainer myContainer = dlContainers[myIndex];
			global::System.Collections.Generic.List<string>.Enumerator enumerator = myContainer.Bundles.GetEnumerator();
			try
			{
				while (enumerator.MoveNext())
				{
					ParallelDownloadContainer parallelDownloadContainer = myContainer;
					string current = ((global::System.Collections.Generic.List<string>.Enumerator)enumerator).Current;
					parallelDownloadContainer.Status = ParallelDownloadContainer.DownloadStatus.NormalDL;
					yield return StartCoroutine(DownloadOne(www, current, onError));
					ParallelDownloadContainer parallelDownloadContainer2 = myContainer;
					parallelDownloadContainer2.Status = ParallelDownloadContainer.DownloadStatus.Ready;
					if (downloadInfo.ErrorAction == DownloadErrorAction.Cancel)
					{
						break;
					}
					parallelDownloadContainer2.Complete += 1;
				}
			}
			finally
			{
				enumerator.Dispose();
			}
			www.Close();
			parallelDLFinishCount++;
		}

		private bool ExistsHugeDL(ParallelDownloadContainer[] dlContainers, int myIndex)
		{
			int num = dlContainers.Length;
			if (num >= 1)
			{
				if ((long)(uint)num == 0L)
				{
					return 0L < num;
				}
				long num2 = 0L;
				while (true)
				{
					if ((uint)myIndex != num2 && dlContainers[(nint)num2].Status == ParallelDownloadContainer.DownloadStatus.HugeDL)
					{
						return num2 < num;
					}
					if ((uint)num == num2 + 1L)
					{
						break;
					}
					num2++;
				}
				return num2 + 1L < num;
			}
			return 0L < num;
		}

		private bool CheckAllReady(ParallelDownloadContainer[] dlContainers, int myIndex)
		{
			int num = dlContainers.Length;
			if (num >= 1)
			{
				if ((long)(uint)num == 0L)
				{
					return 0L >= num;
				}
				long num2 = 0L;
				while (true)
				{
					if ((uint)myIndex != num2 && dlContainers[(nint)num2].Status != ParallelDownloadContainer.DownloadStatus.Ready)
					{
						return num2 >= num;
					}
					if ((uint)num == num2 + 1L)
					{
						break;
					}
					num2++;
				}
				return num2 + 1L >= num;
			}
			return 0L >= num;
		}

		private global::System.Collections.IEnumerator PollingUpdateClientInfo()
		{
			global::System.Collections.IEnumerator routine = global::CP.SystemUtility.WaitForSeconds(2f);
			if (this is null)
			{
				throw new global::System.NullReferenceException();
			}
			while (true)
			{
				yield return StartCoroutine(routine);
				SaveClientAssetBundleInfoCore(isForce: false);
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.SaveClientAssetBundleMetaMapCore();
				routine = global::CP.SystemUtility.WaitForSeconds(2f);
			}
		}

		public void ReplaceEventHandler(DownloadEventHandler onFinished, DownloadEventHandler onError)
		{
			onFinishedDownload = onFinished;
			onErrorDownload = onError;
		}

		private string CreateDownloadUrl(string bundleName, bool isRetry)
		{
			if (global::ReSekai.ReSekaiSource.Mirror)
			{
				return global::ReSekai.ReSekaiWeb.BundleUrl(bundleName, serverAssetBundleInfo.bundles[bundleName].hash);
			}
			return CombineUrl(isRetry ? assetBundleURLBase : (_isSecondaryDownload ? (serverAssetBundleInfo.bundles[bundleName].isRelocate ? assetBundleSecondaryURLBase : assetBundleURLBase) : assetBundleURLBase), bundleName);
		}

		private global::System.Collections.IEnumerator DownloadOne(global::CP.UnityWebRequestClient www, string bundleName, DownloadEventHandler onError, bool isRetry = false)
		{
			if (serverAssetBundleInfo.bundles.ContainsKey(bundleName))
			{
				// ReSekai mirror: no time stamp, the URL carries the bundle's hash and caches may keep it.
				string url = CreateDownloadUrl(bundleName, isRetry) + (global::ReSekai.ReSekaiSource.Mirror ? string.Empty : string.Format("?t={0}", global::System.DateTime.Now.ToString("yyyyMMddHHmmss")));
				string serverInfoAssetBundleName = GetServerInfoAssetBundleName(bundleName);
				CreateAssetBundleCacheDirectory(serverAssetBundleInfo.bundles[bundleName].cacheDirectoryName);
				// ReSekai: written under a temporary name, the shared folder may get the same file from another app meanwhile.
				string downloadTemp = global::ReSekai.ReSekaiCache.TempFor(serverInfoAssetBundleName);
				AssetBundleDownloadHandler donwloadHandler = new AssetBundleDownloadHandler(fileSize: (int)serverAssetBundleInfo.bundles[bundleName].fileSize, path: downloadTemp, buffer: downloadTempBuffer);
				www.Get(url, donwloadHandler, downloadRequestHeaders);
				www.SendRequest();
				yield return StartCoroutine(www.WaitForResponseForAssetBundle(OnDownloadProgress));
				if (www.ResultInfo.HttpStatus == global::CP.HttpResult.Status.Success)
				{
					yield return StartCoroutine(donwloadHandler.WaitComplete());
				}
				donwloadHandler.Close();
				if (www.ResultInfo.HttpStatus == global::CP.HttpResult.Status.Success && donwloadHandler.Status == AssetBundleDownloadHandler.WriteStatus.Succcess)
				{
					global::ReSekai.ReSekaiCache.Commit(downloadTemp, serverInfoAssetBundleName);
				}
				else
				{
					global::ReSekai.ReSekaiCache.TryDelete(downloadTemp);
				}
				if (parallelDLControlState == ParallelDownloadControlStatus.WaitForError)
				{
					while (true)
					{
						switch (parallelDLControlState)
						{
						case ParallelDownloadControlStatus.Abort:
							yield break;
						default:
							yield return StartCoroutine(DownloadOne(www, bundleName, onError, isRetry: true));
							yield break;
						case ParallelDownloadControlStatus.WaitForError:
							yield return null;
							break;
						}
					}
				}
				if (www.ResultInfo.HttpStatus == global::CP.HttpResult.Status.Success && donwloadHandler.Status == AssetBundleDownloadHandler.WriteStatus.Succcess)
				{
					try
					{
						if (clientAssetBundleInfo.bundles.ContainsKey(bundleName))
						{
							clientAssetBundleInfo.bundles[bundleName].Copy(serverAssetBundleInfo.bundles[bundleName]);
						}
						else
						{
							AssetBundleElement value = new AssetBundleElement(serverAssetBundleInfo.bundles[bundleName]);
							clientAssetBundleInfo.bundles.Add(bundleName, value);
						}
						global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.UpdateClientMetaLastCheckDate(bundleName);
					}
					catch (global::System.Exception exception)
					{
						DownloadInfo downloadInfo = this.downloadInfo;
						downloadInfo.ResultCode = DownloadResultCode.DownloadError;
						downloadInfo.ErrorAction = DownloadErrorAction.Cancel;
						global::CP.LogUtility.LogException(exception);
						yield break;
					}
					DownloadInfo downloadInfo2 = this.downloadInfo;
					isClientInfoDirty = true;
					int completedNumber = downloadInfo2.CompletedNumber;
					downloadInfo2.ResultCode = DownloadResultCode.Success;
					downloadInfo2.CompletedNumber = completedNumber + 1;
					downloadInfo2.BundleUrl = url;
					yield break;
				}
				global::CP.LogUtility.LogError("[Download Finish]Status Write:{0} Http:{1} Name:{2}", donwloadHandler.Status, www.ResultInfo.HttpStatus, bundleName);
				parallelDLControlState = ParallelDownloadControlStatus.WaitForError;
				AssetBundleDownloadHandler assetBundleDownloadHandler = donwloadHandler;
				DownloadInfo downloadInfo3 = this.downloadInfo;
				DownloadResultCode resultCode = assetBundleDownloadHandler.ResultCode;
				downloadInfo3.ResultCode = ((resultCode != DownloadResultCode.None) ? resultCode : DownloadResultCode.DownloadError);
				downloadInfo3.HttpResult = www.ResultInfo;
				this.downloadInfo.BundleUrl = url;
				DownloadInfo downloadInfo4 = this.downloadInfo;
				DownloadEventHandler downloadEventHandler = onErrorDownload;
				if (downloadEventHandler != null)
				{
					downloadInfo4.ErrorAction = DownloadErrorAction.None;
					downloadEventHandler(downloadInfo4);
					while (true)
					{
						switch (this.downloadInfo.ErrorAction)
						{
						default:
							yield break;
						case DownloadErrorAction.Cancel:
							parallelDLControlState = ParallelDownloadControlStatus.Abort;
							yield break;
						case DownloadErrorAction.Retry:
							parallelDLControlState = ParallelDownloadControlStatus.InProgress;
							yield return StartCoroutine(DownloadOne(www, bundleName, onError, isRetry: true));
							yield break;
						case DownloadErrorAction.None:
							yield return null;
							break;
						}
					}
				}
				downloadInfo4.ErrorAction = DownloadErrorAction.Cancel;
				parallelDLControlState = ParallelDownloadControlStatus.Abort;
			}
			else
			{
				DownloadInfo downloadInfo5 = this.downloadInfo;
				downloadInfo5.ResultCode = DownloadResultCode.DownloadError;
				downloadInfo5.HttpResult = new global::CP.HttpResult();
				this.downloadInfo.BundleUrl = string.Empty;
				this.downloadInfo.ErrorAction = DownloadErrorAction.Cancel;
			}
		}

		private void OnDownloadProgress(global::CP.UnityWebRequestClient www, float progress)
		{
			if (onProgress == null)
			{
				return;
			}
			DownloadInfo downloadInfo = this.downloadInfo;
			int fileNumber = downloadInfo.FileNumber;
			int completedNumber = downloadInfo.CompletedNumber;
			float beforeAllProgress = downloadInfo.BeforeAllProgress;
			downloadInfo.SingleProgress = progress;
			if (1f / (float)fileNumber * (float)completedNumber + 1f / (float)fileNumber * progress > beforeAllProgress)
			{
				float allProgress = downloadInfo.AllProgress;
				downloadInfo.AllProgress = 1f / (float)fileNumber * (float)completedNumber + 1f / (float)fileNumber * progress;
				downloadInfo.BeforeAllProgress = allProgress;
				if ((uint)((int)((uint)(completedNumber * -1775253149 + -1746620037) >> 2) | ((((((completedNumber & 3) * 3) & 3) + 3) & 3) << 30)) > 14316556u)
				{
					onProgress(this.downloadInfo);
					return;
				}
				if (!(global::UnityEngine.Time.realtimeSinceStartup - lastGCTime > 1f))
				{
					onProgress(this.downloadInfo);
					return;
				}
				global::System.GC.Collect();
				lastGCTime = global::UnityEngine.Time.realtimeSinceStartup;
			}
			onProgress(this.downloadInfo);
		}

		private void OnDownloadProgress(global::CP.UnityWebRequestClient www)
		{
			if (onProgress != null)
			{
				this.downloadInfo.SingleProgress = www.Progress;
				int fileNumber = this.downloadInfo.FileNumber;
				float progress = www.Progress;
				DownloadInfo downloadInfo = this.downloadInfo;
				int completedNumber = downloadInfo.CompletedNumber;
				float beforeAllProgress = downloadInfo.BeforeAllProgress;
				if (progress * (1f / (float)fileNumber) + 1f / (float)fileNumber * (float)completedNumber > beforeAllProgress)
				{
					float allProgress = downloadInfo.AllProgress;
					downloadInfo.AllProgress = progress * (1f / (float)fileNumber) + 1f / (float)fileNumber * (float)completedNumber;
					downloadInfo.BeforeAllProgress = allProgress;
				}
				onProgress(downloadInfo);
			}
		}

		public global::System.Collections.IEnumerator LoadAssetBundleAsync(string bundleName, global::System.Action<global::Sekai.AssetBundleResource> onFinished, uint readBufferSize = 65536u)
		{
			global::System.Collections.IEnumerator enumerator = LoadAssetBundleAsyncCore(bundleName, onFinished, readBufferSize);
			global::UnityEngine.Coroutine coroutine = StartCoroutine(enumerator);
			return enumerator;
		}

		public global::System.Collections.IEnumerator LoadAssetBundleAsyncCore(string bundleName, global::System.Action<global::Sekai.AssetBundleResource> onFinished, uint readBufferSize = 65536u)
		{
			if (clientAssetBundleInfo.bundles.ContainsKey(bundleName))
			{
				string dataPath = GetStorageAssetBundleName(bundleName);
				AssetBundleElement element = clientAssetBundleInfo.bundles[bundleName];
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.UpdateClientMetaLastCheckDate(bundleName);
				if (element.isBuiltin && !global::System.IO.File.Exists(dataPath))
				{
					CreateAssetBundleCacheDirectory(element.cacheDirectoryName);
					string streamingAssetsAssetBundleName = GetStreamingAssetsAssetBundleName(bundleName);
					byte[] data = null;
					yield return StartCoroutine(global::CP.FileUtility.ReadAllBytesFromStreamingAssetsAsync(this, streamingAssetsAssetBundleName, (byte[] b) =>
					{
						data = b;
					}));
					byte[] array = data;
					if (array != null)
					{
						yield return StartCoroutine(global::CP.FileUtility.WriteAllBytesAsync(dataPath, array));
					}
				}
				global::System.IO.Stream abStream = null;
				bool isBuiltin = element.isBuiltin;
				string path = dataPath;
				global::UnityEngine.AssetBundleCreateRequest bRequest;
				if (isBuiltin)
				{
					bRequest = global::UnityEngine.AssetBundle.LoadFromFileAsync(path);
					yield return bRequest;
				}
				else
				{
					abStream = global::ReSekai.ReSekaiBundlePatcher.OpenBundleStream(path);
					bRequest = global::UnityEngine.AssetBundle.LoadFromStreamAsync(abStream, 0u, readBufferSize);
					yield return bRequest;
				}
				global::UnityEngine.AssetBundle assetBundle = bRequest.assetBundle;
				AssetBundleResource assetBundleResource = new AssetBundleResource();
				assetBundleResource.Bundle = assetBundle;
				assetBundleResource.Element = element;
				assetBundleResource.DataPath = dataPath;
				assetBundleResource.Stream = abStream;
				if (assetBundle == null)
				{
					global::CP.LogUtility.LogError("[LoadAssetAsync]Failed to load AssetBundle!");
					assetBundleResource.Unload(unloadLoadedAsset: true);
					if (!element.isBuiltin && !global::ReSekai.ReSekaiBundlePatcher.IsPatchFailure(dataPath))
					{
						DeleteBundle(bundleName);
						// ReSekai: the file goes too, or the next download would keep it (unless another app has it open).
						global::ReSekai.ReSekaiCache.TryDelete(dataPath);
						global::CP.LogUtility.LogError("[LoadAssetBundle]Delete Cache:" + bundleName);
					}
					onFinished?.Invoke(null);
				}
				else
				{
					onFinished?.Invoke(assetBundleResource);
				}
			}
			else
			{
				global::CP.LogUtility.LogError((global::CP.LogFilterType)0, "[LoadAssetBundleAsync]bundleName is not found.bundleName=" + bundleName);
				global::CP.SystemUtility.SafeCallback(onFinished, null);
			}
		}

		private bool CreateAssetBundleCacheDirectory(string directoryName)
		{
			try
			{
				if (!string.IsNullOrEmpty(directoryName))
				{
					string path = $"{cacheStoragePath}/{directoryName}";
					if (!global::System.IO.Directory.Exists(path))
					{
						global::CP.FileUtility.CreateDirectory(path);
					}
				}
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
				return false;
			}
			return true;
		}

		public AssetBundleResource LoadAssetBundle(string bundleName, uint readBufferSize = 65536u)
		{
			AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
			AssetBundleResource assetBundleResource;
			if (assetBundleInfo != null)
			{
				global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles = assetBundleInfo.bundles;
				if (bundles == null)
				{
					global::CP.LogUtility.LogError("clientAssetBundleInfo is null.");
					assetBundleResource = null;
				}
				else if (bundles.ContainsKey(bundleName))
				{
					string storageAssetBundleName = GetStorageAssetBundleName(bundleName);
					AssetBundleElement assetBundleElement = clientAssetBundleInfo.bundles[bundleName];
					global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.UpdateClientMetaLastCheckDate(bundleName);
					global::System.IO.Stream stream;
					global::UnityEngine.AssetBundle assetBundle;
					if (assetBundleElement.isBuiltin)
					{
						if (!global::System.IO.File.Exists(storageAssetBundleName))
						{
							bool flag = CreateAssetBundleCacheDirectory(assetBundleElement.cacheDirectoryName);
							byte[] array = global::CP.FileUtility.ReadAllBytesFromStreamingAssets(GetStreamingAssetsAssetBundleName(bundleName));
							if (array != null)
							{
								global::CP.FileUtility.WriteAllBytes(storageAssetBundleName, array);
							}
						}
						if (!assetBundleElement.isBuiltin)
						{
							stream = global::ReSekai.ReSekaiBundlePatcher.OpenBundleStream(storageAssetBundleName);
							assetBundle = global::UnityEngine.AssetBundle.LoadFromStream(stream, 0u, readBufferSize);
						}
						else
						{
							assetBundle = global::UnityEngine.AssetBundle.LoadFromFile(storageAssetBundleName);
							stream = null;
						}
					}
					else
					{
						stream = global::ReSekai.ReSekaiBundlePatcher.OpenBundleStream(storageAssetBundleName);
						assetBundle = global::UnityEngine.AssetBundle.LoadFromStream(stream, 0u, readBufferSize);
					}
					assetBundleResource = new AssetBundleResource();
					assetBundleResource.Bundle = assetBundle;
					assetBundleResource.Element = assetBundleElement;
					assetBundleResource.DataPath = storageAssetBundleName;
					assetBundleResource.Stream = stream;
					if (assetBundle == null)
					{
						global::CP.LogUtility.LogError("[LoadAssetBundle]Failed to load AssetBundle!");
						assetBundleResource.Unload(unloadLoadedAsset: true);
						if (!assetBundleElement.isBuiltin && !global::ReSekai.ReSekaiBundlePatcher.IsPatchFailure(storageAssetBundleName))
						{
							bool flag2 = DeleteBundle(bundleName);
							global::ReSekai.ReSekaiCache.TryDelete(storageAssetBundleName);
							global::CP.LogUtility.LogError("[LoadAssetBundle]Delete Cache:" + bundleName);
						}
						assetBundleResource = null;
					}
				}
				else
				{
					global::CP.LogUtility.LogError((global::CP.LogFilterType)0, "[LoadAssetBundle]bundleName is not found.bundleName=" + bundleName);
					assetBundleResource = null;
				}
			}
			else
			{
				global::CP.LogUtility.LogError("clientAssetBundleInfo is null.");
				assetBundleResource = null;
			}
			return assetBundleResource;
		}

		public static void XORStream(AssetBundleElement element, global::System.IO.FileStream stream)
		{
			long num = stream.Seek(4L, global::System.IO.SeekOrigin.Begin);
			int num2 = stream.Read(cryptTempBuffer, 0, 128);
			global::CP.SystemUtility.InvertedBytesAB(ref cryptTempBuffer, 128);
			long num3 = stream.Seek(4L, global::System.IO.SeekOrigin.Begin);
			stream.Write(cryptTempBuffer, 0, 128);
		}

		public static void XORStream(global::System.IO.FileStream stream, int headerValue)
		{
			cryptHeaderTempBuffer = global::System.BitConverter.GetBytes(headerValue);
			long num = stream.Seek(0L, global::System.IO.SeekOrigin.Begin);
			stream.Write(cryptHeaderTempBuffer, 0, 4);
			int num2 = stream.Read(cryptTempBuffer, 0, 128);
			global::CP.SystemUtility.InvertedBytesAB(ref cryptTempBuffer, 128);
			long num3 = stream.Seek(4L, global::System.IO.SeekOrigin.Begin);
			stream.Write(cryptTempBuffer, 0, 128);
		}

		public int GetAssetBundleHeader(global::System.IO.FileStream stream)
		{
			long num = stream.Seek(0L, global::System.IO.SeekOrigin.Begin);
			int num2 = stream.Read(cryptHeaderTempBuffer, 0, 4);
			return global::System.BitConverter.ToInt32(cryptHeaderTempBuffer, 0);
		}

		public void SetAssetBundleHeader(global::System.IO.FileStream stream, int value)
		{
			cryptHeaderTempBuffer = global::System.BitConverter.GetBytes(value);
			long num = stream.Seek(0L, global::System.IO.SeekOrigin.Begin);
			stream.Write(cryptHeaderTempBuffer, 0, 4);
		}

		public bool ExistsDownloadedBundleFile(string bundleName)
		{
			AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
			if (assetBundleInfo != null)
			{
				global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles = assetBundleInfo.bundles;
				if (bundles == null)
				{
					global::CP.LogUtility.LogError("clientAssetBundleInfo is null.");
				}
				else
				{
					if (bundles.ContainsKey(bundleName))
					{
						return global::System.IO.File.Exists(GetStorageAssetBundleName(bundleName));
					}
					global::CP.LogUtility.LogError((global::CP.LogFilterType)0, "[LoadAssetBundle]bundleName is not found.bundleName=" + bundleName);
				}
			}
			else
			{
				global::CP.LogUtility.LogError("clientAssetBundleInfo is null.");
			}
			return false;
		}

		public bool DeleteBundle(string bundleName, bool isSaveClientAssetBundleInfo = true)
		{
			bool result = default;
			try
			{
				AssetBundleInfo assetBundleInfo = clientAssetBundleInfo;
				result = false;
				global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles = assetBundleInfo.bundles;
				result = false;
				result = false;
				bool flag = bundles.ContainsKey(bundleName);
				result = false;
				if (ExistsDownloadedBundleFile(bundleName))
				{
					result = false;
					string storageAssetBundleName = GetStorageAssetBundleName(bundleName);
					result = false;
					// ReSekai: the file is shared with other apps; it stays until ReSekaiCache removes it.
					AssetBundleInfo assetBundleInfo2 = clientAssetBundleInfo;
					result = false;
					global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles2 = assetBundleInfo2.bundles;
					result = false;
					result = false;
					bool flag2 = bundles2.Remove(bundleName);
					result = false;
					AssetBundleMetaManager assetBundleMetaManager = global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance;
					result = false;
					result = false;
					assetBundleMetaManager.RemoveClientMetaLastCheckDate(bundleName);
				}
				else
				{
					AssetBundleInfo assetBundleInfo3 = clientAssetBundleInfo;
					result = false;
					global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement> bundles3 = assetBundleInfo3.bundles;
					result = false;
					result = false;
					bool flag3 = bundles3.Remove(bundleName);
					result = false;
					AssetBundleMetaManager assetBundleMetaManager2 = global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance;
					result = false;
					result = false;
					assetBundleMetaManager2.RemoveClientMetaLastCheckDate(bundleName);
				}
				if (isSaveClientAssetBundleInfo)
				{
					result = true;
					SaveClientAssetBundleInfoCore(isForce: true);
					result = true;
					AssetBundleMetaManager assetBundleMetaManager3 = global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance;
					result = true;
					result = true;
					assetBundleMetaManager3.SaveClientAssetBundleMetaMapCore();
				}
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
				return result;
			}
			return true;
		}

		public string[] GetDependencies(string bundleName)
		{
			if (serverAssetBundleInfo.bundles.ContainsKey(bundleName))
			{
				return serverAssetBundleInfo.bundles[bundleName].dependencies;
			}
			return null;
		}

		public bool ExistsDependencies(string bundleName)
		{
			AssetBundleInfo assetBundleInfo = serverAssetBundleInfo;
			AssetBundleElement assetBundleElement;
			if (assetBundleInfo != null)
			{
				try
				{
					if (assetBundleInfo.bundles.ContainsKey(bundleName))
					{
						assetBundleElement = serverAssetBundleInfo.bundles[bundleName];
						goto IL_00ac;
					}
				}
				catch (global::System.Exception exception)
				{
					global::CP.LogUtility.LogException(exception);
					return true;
				}
			}
			return false;
			IL_00ac:
			string[] dependencies = assetBundleElement.dependencies;
			if (dependencies != null && dependencies.Length != 0)
			{
				return true;
			}
			return false;
		}

		private string GetStorageAssetBundleName(string bundleName)
		{
			AssetBundleElement element = clientAssetBundleInfo.bundles[bundleName];
			string path = global::ReSekai.ReSekaiPaths.BundleFile(element.cacheDirectoryName, element.cacheFileName, element.hash, element.crc);
			global::ReSekai.ReSekaiBundlePatcher.UseBundle(bundleName, path);
			return path;
		}

		private string GetStreamingAssetsAssetBundleName(string bundleName)
		{
			AssetBundleElement assetBundleElement = clientAssetBundleInfo.bundles[bundleName];
			string cacheFileName = assetBundleElement.cacheFileName;
			string cacheDirectoryName = assetBundleElement.cacheDirectoryName;
			string streamingAssetsPath = global::UnityEngine.Application.streamingAssetsPath;
			if (string.IsNullOrEmpty(cacheDirectoryName))
			{
				return $"{streamingAssetsPath}/{cacheFileName}";
			}
			return $"{streamingAssetsPath}/{cacheDirectoryName}/{cacheFileName}";
		}

		private string GetServerInfoAssetBundleName(string bundleName)
		{
			AssetBundleElement element = serverAssetBundleInfo.bundles[bundleName];
			return global::ReSekai.ReSekaiPaths.BundleFile(element.cacheDirectoryName, element.cacheFileName, element.hash, element.crc);
		}

		public void CleanUpOldBundles()
		{
			// ReSekai: the shared cache is swept by ReSekaiCache.SweepOldVersions; this would delete other apps' files.
		}

		private global::System.Collections.IEnumerator CleanUpOldBundlesCore()
		{
			_ = global::UnityEngine.Time.realtimeSinceStartup;
			global::System.IO.DirectoryInfo directoryInfo = new global::System.IO.DirectoryInfo(cacheStoragePath);
			global::System.IO.DirectoryInfo[] directories = directoryInfo.GetDirectories();
			_ = global::UnityEngine.Time.realtimeSinceStartup;
			global::System.Collections.Generic.List<global::System.IO.DirectoryInfo> list = directories.ToList();
			list.Add(directoryInfo);
			_ = global::UnityEngine.Time.realtimeSinceStartup;
			bool isDeleteOldMeta = false;
			int oldCount = 0;
			int fileCount = 0;
			global::System.Collections.Generic.List<global::System.IO.DirectoryInfo>.Enumerator enumerator = list.GetEnumerator();
			try
			{
				while (enumerator.MoveNext())
				{
					global::System.IO.DirectoryInfo current = ((global::System.Collections.Generic.List<global::System.IO.DirectoryInfo>.Enumerator)enumerator).Current;
					_ = global::UnityEngine.Time.realtimeSinceStartup;
					global::System.IO.FileInfo[] files = current.GetFiles("*", global::System.IO.SearchOption.TopDirectoryOnly);
					_ = global::UnityEngine.Time.realtimeSinceStartup;
					if (files == null)
					{
						continue;
					}
					yield return null;
					global::System.IO.FileInfo[] array = files;
					int num = 0;
					int num2 = 0;
					long num3 = 0L;
					while (true)
					{
						global::System.IO.FileInfo[] array2 = array;
						int num4 = array2.Length;
						if (num2 >= num4)
						{
							break;
						}
						if ((uint)num2 >= (uint)num4)
						{
							throw new global::System.IndexOutOfRangeException();
						}
						try
						{
							if (this is null)
							{
								throw new global::System.NullReferenceException();
							}
							global::System.IO.FileInfo fileInfo = array2[(nint)num3];
							if (!serverAssetBundleCacheFileNameMap.ContainsKey(fileInfo.Name) && fileInfo.Name != assetBundleInfoName)
							{
								global::CP.FileUtility.DeleteFile(fileInfo.FullName);
								goto IL_0559;
							}
						}
						catch (global::System.Exception exception)
						{
							global::CP.LogUtility.LogException(exception);
						}
						IL_057c:
						int num5 = fileCount;
						fileCount = num5 + 1;
						if ((uint)((int)((((uint)((num5 + 1) * -1030792151) >> 1) + 42949672) & 0x7FFFFFFF) | (((((num5 & 1) == 0) ? 1 : 0) & 1) << 31)) <= 85899344u)
						{
							if (isDeleteOldMeta)
							{
								isDeleteOldMeta = false;
								yield return null;
							}
							else
							{
								yield return null;
							}
						}
						int num6 = num;
						num = num6 + 1;
						num2 = num6 + 1;
						num3 = (uint)(num6 + 1);
						continue;
						IL_0559:
						oldCount++;
						goto IL_057c;
					}
				}
			}
			finally
			{
				enumerator.Dispose();
			}
			_ = global::UnityEngine.Time.realtimeSinceStartup;
			cleanUpCoroutine = null;
		}

		public void CleanUpOldClientAssetBundleInfo()
		{
			try
			{
				float realtimeSinceStartup = global::UnityEngine.Time.realtimeSinceStartup;
				global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
				global::System.Collections.Generic.Dictionary<string, global::Sekai.AssetBundleElement>.KeyCollection.Enumerator enumerator = clientAssetBundleInfo.bundles.Keys.GetEnumerator();
				bool flag = false;
				try
				{
					while (enumerator.MoveNext())
					{
						string current = enumerator.Current;
						if (!serverAssetBundleInfo.bundles.ContainsKey(current))
						{
							flag = true;
							list.Add(current);
						}
					}
				}
				finally
				{
					enumerator.Dispose();
				}
				foreach (string item in list)
				{
					bool flag2 = clientAssetBundleInfo.bundles.Remove(item);
				}
				float realtimeSinceStartup2 = global::UnityEngine.Time.realtimeSinceStartup;
				float realtimeSinceStartup3 = global::UnityEngine.Time.realtimeSinceStartup;
				int count = list.Count;
				list.Clear();
				foreach (AssetBundleElement value in clientAssetBundleInfo.bundles.Values)
				{
					if (!serverAssetBundleCacheFileNameMap.ContainsKey(value.cacheFileName))
					{
						string bundleName = value.bundleName;
						flag = true;
						list.Add(bundleName);
						flag = true;
					}
				}
				float realtimeSinceStartup4 = global::UnityEngine.Time.realtimeSinceStartup;
				foreach (string item2 in list)
				{
					bool flag3 = clientAssetBundleInfo.bundles.Remove(item2);
				}
				if (flag)
				{
					SaveClientAssetBundleInfoCore(isForce: true);
				}
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
			}
		}

		private global::System.Collections.Generic.List<string> FindAssetBundles(string assetBundleName)
		{
			global::System.Collections.Generic.List<string> list = new global::System.Collections.Generic.List<string>();
			foreach (global::System.Collections.Generic.KeyValuePair<string, global::Sekai.AssetBundleElement> bundle in clientAssetBundleInfo.bundles)
			{
				if (bundle.Key.StartsWith(assetBundleName))
				{
					list.Add(bundle.Key);
				}
			}
			return list;
		}

		public void DeleteAssetBundles(string assetBundleName)
		{
			global::System.Collections.Generic.List<string> list = FindAssetBundles(assetBundleName);
			try
			{
				foreach (string item in list)
				{
					bool flag = DeleteBundle(item, isSaveClientAssetBundleInfo: false);
				}
			}
			catch (global::System.Exception exception)
			{
				global::CP.LogUtility.LogException(exception);
			}
			finally
			{
				SaveClientAssetBundleInfoCore(isForce: true);
				global::CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance.SaveClientAssetBundleMetaMapCore();
			}
		}

		public void CleanUpMemory()
		{
			_clientAssetBundleInfoByteArrayPool.Clear();
		}
	}
}
