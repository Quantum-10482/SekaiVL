using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ReSekai
{
	/// <summary>
	/// Marks a finished MP4 as a panorama with Spherical Video V2 metadata (st3d and sv3d at the end of the video sample
	/// entry), so YouTube, VLC and VR players show it as 360°/180° and 3D by themselves. ffmpeg's faststart puts the
	/// movie box in front of the media data: then the file is rewritten and the chunk offsets move by the added length.
	/// </summary>
	public static class ReSekaiSphericalMetadata
	{
		private struct Box
		{
			public int Start;
			public int Header;
			public long Size;
			public string Type;
		}

		public static void Inject(string path, ReSekaiPanoramaKind kind)
		{
			byte[] added = Build(kind);
			long moovStart = -1L, moovSize = 0L, mdatStart = -1L, length;
			byte[] moov;
			using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
			{
				length = file.Length;
				var header = new byte[16];
				long pos = 0L;
				while (pos + 8 <= length)
				{
					file.Position = pos;
					ReadFully(file, header, 0, 8);
					long size = ReadU32(header, 0);
					string type = Encoding.ASCII.GetString(header, 4, 4);
					if (size == 1L)
					{
						ReadFully(file, header, 8, 8);
						size = (long)ReadU64(header, 8);
					}
					else if (size == 0L)
					{
						size = length - pos;
					}
					if (size < 8L) throw new InvalidDataException("MP4 结构不对");
					if (type == "moov")
					{
						moovStart = pos;
						moovSize = size;
					}
					else if (type == "mdat" && mdatStart < 0L)
					{
						mdatStart = pos;
					}
					pos += size;
				}
				if (moovStart < 0L) throw new InvalidDataException("MP4 里没有 moov");
				if (moovSize > 512L << 20) throw new InvalidDataException("moov 太大");
				moov = new byte[moovSize];
				file.Position = moovStart;
				ReadFully(file, moov, 0, moov.Length);
			}

			byte[] patched = Insert(moov, added);
			if (patched == null) return;
			if (mdatStart > moovStart) ShiftChunkOffsets(patched, patched.Length - moov.Length);

			if (moovStart + moovSize == length)
			{
				using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
				{
					file.SetLength(moovStart);
					file.Position = moovStart;
					file.Write(patched, 0, patched.Length);
				}
				return;
			}
			string temp = path + ".spherical.tmp";
			using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
			using (var target = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
			{
				Copy(source, target, 0L, moovStart);
				target.Write(patched, 0, patched.Length);
				Copy(source, target, moovStart + moovSize, length - moovStart - moovSize);
			}
			File.Delete(path);
			File.Move(temp, path);
		}

		/// <summary>The st3d and sv3d boxes for this layout.</summary>
		private static byte[] Build(ReSekaiPanoramaKind kind)
		{
			// 0 mono, 1 top-bottom (left eye on top), 2 left-right.
			byte stereo = kind == ReSekaiPanoramaKind.Stereo180 ? (byte)2 : kind == ReSekaiPanoramaKind.Stereo360 ? (byte)1 : (byte)0;
			// 180°: a quarter of the full circle cut away on each side (0.32 fixed point).
			uint side = ReSekaiPanorama.IsHalf(kind) ? 0x40000000u : 0u;
			byte[] st3d = MakeBox("st3d", true, new[] { stereo });
			byte[] svhd = MakeBox("svhd", true, Encoding.ASCII.GetBytes("ReSekai\0"));
			byte[] prhd = MakeBox("prhd", true, new byte[12]);
			var bounds = new byte[16];
			WriteU32(bounds, 8, side);
			WriteU32(bounds, 12, side);
			byte[] equi = MakeBox("equi", true, bounds);
			byte[] proj = MakeBox("proj", false, Concat(prhd, equi));
			byte[] sv3d = MakeBox("sv3d", false, Concat(svhd, proj));
			return Concat(st3d, sv3d);
		}

		/// <summary>The movie box with the boxes added to the video track's sample entry; null when it has them already.</summary>
		private static byte[] Insert(byte[] moov, byte[] added)
		{
			Box root = First(moov, 0, moov.Length, "moov") ?? throw new InvalidDataException("MP4 里没有 moov");
			foreach (Box trak in Children(moov, root))
			{
				if (trak.Type != "trak") continue;
				Box? mdia = Child(moov, trak, "mdia");
				Box? hdlr = mdia.HasValue ? Child(moov, mdia.Value, "hdlr") : null;
				if (!hdlr.HasValue || Encoding.ASCII.GetString(moov, hdlr.Value.Start + hdlr.Value.Header + 8, 4) != "vide") continue;
				Box minf = Child(moov, mdia.Value, "minf") ?? throw new InvalidDataException("视频轨缺 minf");
				Box stbl = Child(moov, minf, "stbl") ?? throw new InvalidDataException("视频轨缺 stbl");
				Box stsd = Child(moov, stbl, "stsd") ?? throw new InvalidDataException("视频轨缺 stsd");
				// stsd: version and flags, entry count, then the entries.
				int entriesStart = stsd.Start + stsd.Header + 8;
				Box entry = First(moov, entriesStart, (int)(stsd.Start + stsd.Size), null) ?? throw new InvalidDataException("视频轨没有样本描述");
				// A visual sample entry has 78 bytes of fields before its child boxes.
				int childrenStart = entry.Start + entry.Header + 78;
				foreach (Box child in Range(moov, childrenStart, (int)(entry.Start + entry.Size)))
				{
					if (child.Type == "st3d" || child.Type == "sv3d") return null;
				}
				int at = (int)(entry.Start + entry.Size);
				var result = new byte[moov.Length + added.Length];
				Buffer.BlockCopy(moov, 0, result, 0, at);
				Buffer.BlockCopy(added, 0, result, at, added.Length);
				Buffer.BlockCopy(moov, at, result, at + added.Length, moov.Length - at);
				foreach (Box grown in new[] { root, trak, mdia.Value, minf, stbl, stsd, entry }) Grow(result, grown, added.Length);
				return result;
			}
			throw new InvalidDataException("MP4 里没有视频轨");
		}

		private static void ShiftChunkOffsets(byte[] moov, int delta)
		{
			Box root = First(moov, 0, moov.Length, "moov").Value;
			foreach (Box trak in Children(moov, root))
			{
				if (trak.Type != "trak") continue;
				Box? mdia = Child(moov, trak, "mdia");
				Box? minf = mdia.HasValue ? Child(moov, mdia.Value, "minf") : null;
				Box? stbl = minf.HasValue ? Child(moov, minf.Value, "stbl") : null;
				if (!stbl.HasValue) continue;
				foreach (Box table in Children(moov, stbl.Value))
				{
					if (table.Type != "stco" && table.Type != "co64") continue;
					int count = (int)ReadU32(moov, table.Start + table.Header + 4);
					int first = table.Start + table.Header + 8;
					for (int i = 0; i < count; i++)
					{
						if (table.Type == "stco")
						{
							long offset = ReadU32(moov, first + i * 4) + (long)delta;
							if (offset > uint.MaxValue) throw new InvalidDataException("文件太大，块偏移放不下");
							WriteU32(moov, first + i * 4, (uint)offset);
						}
						else
						{
							WriteU64(moov, first + i * 8, ReadU64(moov, first + i * 8) + (ulong)delta);
						}
					}
				}
			}
		}

		// ------------------------------------------------------------------ boxes

		private static IEnumerable<Box> Children(byte[] data, Box parent)
		{
			return Range(data, parent.Start + parent.Header, (int)(parent.Start + parent.Size));
		}

		private static IEnumerable<Box> Range(byte[] data, int start, int end)
		{
			int pos = start;
			while (pos + 8 <= end)
			{
				long size = ReadU32(data, pos);
				int header = 8;
				if (size == 1L)
				{
					if (pos + 16 > end) yield break;
					size = (long)ReadU64(data, pos + 8);
					header = 16;
				}
				else if (size == 0L)
				{
					size = end - pos;
				}
				if (size < header || pos + size > end) yield break;
				yield return new Box { Start = pos, Header = header, Size = size, Type = Encoding.ASCII.GetString(data, pos + 4, 4) };
				pos += (int)size;
			}
		}

		private static Box? Child(byte[] data, Box parent, string type)
		{
			foreach (Box box in Children(data, parent))
			{
				if (box.Type == type) return box;
			}
			return null;
		}

		private static Box? First(byte[] data, int start, int end, string type)
		{
			foreach (Box box in Range(data, start, end))
			{
				if (type == null || box.Type == type) return box;
			}
			return null;
		}

		private static void Grow(byte[] data, Box box, int delta)
		{
			if (box.Header == 16) WriteU64(data, box.Start + 8, (ulong)(box.Size + delta));
			else WriteU32(data, box.Start, (uint)(box.Size + delta));
		}

		private static byte[] MakeBox(string type, bool full, byte[] payload)
		{
			int header = full ? 12 : 8;
			var box = new byte[header + payload.Length];
			WriteU32(box, 0, (uint)box.Length);
			Encoding.ASCII.GetBytes(type, 0, 4, box, 4);
			Buffer.BlockCopy(payload, 0, box, header, payload.Length);
			return box;
		}

		private static byte[] Concat(byte[] a, byte[] b)
		{
			var result = new byte[a.Length + b.Length];
			Buffer.BlockCopy(a, 0, result, 0, a.Length);
			Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
			return result;
		}

		// ------------------------------------------------------------------ bytes

		private static uint ReadU32(byte[] d, int i) => (uint)(d[i] << 24 | d[i + 1] << 16 | d[i + 2] << 8 | d[i + 3]);

		private static ulong ReadU64(byte[] d, int i) => (ulong)ReadU32(d, i) << 32 | ReadU32(d, i + 4);

		private static void WriteU32(byte[] d, int i, uint v)
		{
			d[i] = (byte)(v >> 24);
			d[i + 1] = (byte)(v >> 16);
			d[i + 2] = (byte)(v >> 8);
			d[i + 3] = (byte)v;
		}

		private static void WriteU64(byte[] d, int i, ulong v)
		{
			WriteU32(d, i, (uint)(v >> 32));
			WriteU32(d, i + 4, (uint)v);
		}

		private static void ReadFully(Stream stream, byte[] buffer, int offset, int count)
		{
			while (count > 0)
			{
				int read = stream.Read(buffer, offset, count);
				if (read <= 0) throw new EndOfStreamException();
				offset += read;
				count -= read;
			}
		}

		private static void Copy(Stream source, Stream target, long from, long count)
		{
			source.Position = from;
			var buffer = new byte[1 << 20];
			while (count > 0L)
			{
				int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
				if (read <= 0) throw new EndOfStreamException();
				target.Write(buffer, 0, read);
				count -= read;
			}
		}
	}
}
