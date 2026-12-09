using System;
using System.IO;

namespace ReSekai
{
	/// <summary>JSON master/user data to the msgpack layout the game's own formatters read (from SekaiCP's CPStore).</summary>
	public static class ReSekaiJson
	{
		/// <summary>
		/// JSON to msgpack for the game's formatters. FromJson writes every decimal as float64,
		/// but the float formatters only read float32 (or integers), so float64 is narrowed.
		/// </summary>
		public static byte[] JsonToMsgpack(string json)
		{
			byte[] src = MessagePack.MessagePackSerializer.FromJson(json);
			var dst = new MemoryStream(src.Length);
			int i = 0;
			while (i < src.Length)
			{
				CopyValue(src, ref i, dst);
			}
			return dst.ToArray();
		}

		private static int Be16(byte[] s, int at) => (s[at] << 8) | s[at + 1];

		private static int Be32(byte[] s, int at) => (s[at] << 24) | (s[at + 1] << 16) | (s[at + 2] << 8) | s[at + 3];

		private static void CopyBytes(byte[] s, ref int i, MemoryStream d, int count)
		{
			d.Write(s, i, count);
			i += count;
		}

		private static void CopyItems(byte[] s, ref int i, MemoryStream d, long count)
		{
			for (long n = 0; n < count; n++)
			{
				CopyValue(s, ref i, d);
			}
		}

		private static void CopyValue(byte[] s, ref int i, MemoryStream d)
		{
			byte c = s[i];
			if (c <= 0x7f || c >= 0xe0 || c == 0xc0 || c == 0xc2 || c == 0xc3)
			{
				CopyBytes(s, ref i, d, 1);
				return;
			}
			if (c >= 0x80 && c <= 0x8f)
			{
				CopyBytes(s, ref i, d, 1);
				CopyItems(s, ref i, d, (c & 0x0f) * 2);
				return;
			}
			if (c >= 0x90 && c <= 0x9f)
			{
				CopyBytes(s, ref i, d, 1);
				CopyItems(s, ref i, d, c & 0x0f);
				return;
			}
			if (c >= 0xa0 && c <= 0xbf)
			{
				CopyBytes(s, ref i, d, 1 + (c & 0x1f));
				return;
			}
			switch (c)
			{
			case 0xcb:
			{
				byte[] be = new byte[8];
				Array.Copy(s, i + 1, be, 0, 8);
				if (BitConverter.IsLittleEndian)
				{
					Array.Reverse(be);
				}
				byte[] f = BitConverter.GetBytes((float)BitConverter.ToDouble(be, 0));
				if (BitConverter.IsLittleEndian)
				{
					Array.Reverse(f);
				}
				d.WriteByte(0xca);
				d.Write(f, 0, 4);
				i += 9;
				return;
			}
			case 0xca: CopyBytes(s, ref i, d, 5); return;
			case 0xcc: case 0xd0: CopyBytes(s, ref i, d, 2); return;
			case 0xcd: case 0xd1: CopyBytes(s, ref i, d, 3); return;
			case 0xce: case 0xd2: CopyBytes(s, ref i, d, 5); return;
			case 0xcf: case 0xd3: CopyBytes(s, ref i, d, 9); return;
			case 0xd9: case 0xc4: CopyBytes(s, ref i, d, 2 + s[i + 1]); return;
			case 0xda: case 0xc5: CopyBytes(s, ref i, d, 3 + Be16(s, i + 1)); return;
			case 0xdb: case 0xc6: CopyBytes(s, ref i, d, 5 + Be32(s, i + 1)); return;
			case 0xdc: { int n = Be16(s, i + 1); CopyBytes(s, ref i, d, 3); CopyItems(s, ref i, d, n); return; }
			case 0xdd: { int n = Be32(s, i + 1); CopyBytes(s, ref i, d, 5); CopyItems(s, ref i, d, n); return; }
			case 0xde: { int n = Be16(s, i + 1); CopyBytes(s, ref i, d, 3); CopyItems(s, ref i, d, 2L * n); return; }
			case 0xdf: { int n = Be32(s, i + 1); CopyBytes(s, ref i, d, 5); CopyItems(s, ref i, d, 2L * n); return; }
			case 0xd4: CopyBytes(s, ref i, d, 3); return;
			case 0xd5: CopyBytes(s, ref i, d, 4); return;
			case 0xd6: CopyBytes(s, ref i, d, 6); return;
			case 0xd7: CopyBytes(s, ref i, d, 10); return;
			case 0xd8: CopyBytes(s, ref i, d, 18); return;
			case 0xc7: CopyBytes(s, ref i, d, 3 + s[i + 1]); return;
			case 0xc8: CopyBytes(s, ref i, d, 4 + Be16(s, i + 1)); return;
			case 0xc9: CopyBytes(s, ref i, d, 6 + Be32(s, i + 1)); return;
			default: throw new FormatException("msgpack code 0x" + c.ToString("x2"));
			}
		}
	}
}
