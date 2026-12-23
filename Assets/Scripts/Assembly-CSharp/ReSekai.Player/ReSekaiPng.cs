using System;
using System.IO;
using System.IO.Compression;

namespace ReSekai
{
	/// <summary>
	/// PNG files with 16 bits per channel. Unity's ImageConversion.EncodeArrayToPNG takes 16-bit pixels but writes an 8-bit
	/// file (2022.3, seen 2026-12-15 in the file's header).
	/// </summary>
	public static class ReSekaiPng
	{
		private static readonly uint[] CrcTable = MakeCrcTable();

		/// <summary>
		/// An RGB picture from RGBA pixels of 16 bits per channel as the GPU gives them: little-endian, the bottom row first
		/// (the same order ImageConversion takes). Safe on any thread.
		/// </summary>
		public static byte[] EncodeRgb16(byte[] rgba, int width, int height)
		{
			if (rgba.Length < (long)width * height * 8) throw new ArgumentException("像素数据不完整");
			using (var file = new MemoryStream(width * height * 4))
			{
				file.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
				var header = new byte[13];
				BigEndian(header, 0, (uint)width);
				BigEndian(header, 4, (uint)height);
				header[8] = 16;   // bits per channel
				header[9] = 2;    // RGB
				Chunk(file, "IHDR", header, header.Length);
				using (var packed = new MemoryStream(width * height * 4))
				{
					Pack(packed, rgba, width, height);
					Chunk(file, "IDAT", packed.GetBuffer(), (int)packed.Length);
				}
				Chunk(file, "IEND", header, 0);
				return file.ToArray();
			}
		}

		/// <summary>The rows as a zlib stream, each with the Paeth filter (the neighbour closest to left + above − above left).</summary>
		private static void Pack(Stream to, byte[] rgba, int width, int height)
		{
			const int Pixel = 6;
			int stride = width * Pixel;
			var above = new byte[stride];
			var row = new byte[stride];
			var line = new byte[stride + 1];
			line[0] = 4;
			uint a = 1, b = 0;   // Adler-32
			to.WriteByte(0x78);
			to.WriteByte(0x01);
			using (var deflate = new DeflateStream(to, CompressionLevel.Fastest, true))
			{
				for (int y = height - 1; y >= 0; y--)
				{
					int from = y * width * 8;
					for (int i = 0; i < stride; i += Pixel, from += 8)
					{
						row[i] = rgba[from + 1];
						row[i + 1] = rgba[from];
						row[i + 2] = rgba[from + 3];
						row[i + 3] = rgba[from + 2];
						row[i + 4] = rgba[from + 5];
						row[i + 5] = rgba[from + 4];
					}
					for (int i = 0; i < stride; i++)
					{
						int left = i >= Pixel ? row[i - Pixel] : 0, up = above[i], corner = i >= Pixel ? above[i - Pixel] : 0;
						int toLeft = Math.Abs(up - corner), toUp = Math.Abs(left - corner), toCorner = Math.Abs(left + up - 2 * corner);
						int guess = toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
						line[i + 1] = (byte)(row[i] - guess);
					}
					deflate.Write(line, 0, line.Length);
					for (int i = 0; i < line.Length;)
					{
						// As many bytes as fit before b can overflow.
						for (int end = Math.Min(i + 5552, line.Length); i < end; i++)
						{
							a += line[i];
							b += a;
						}
						a %= 65521;
						b %= 65521;
					}
					byte[] swap = above;
					above = row;
					row = swap;
				}
			}
			var sum = new byte[4];
			BigEndian(sum, 0, b << 16 | a);
			to.Write(sum, 0, 4);
		}

		private static void Chunk(Stream to, string type, byte[] data, int length)
		{
			var head = new byte[8];
			BigEndian(head, 0, (uint)length);
			for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
			to.Write(head, 0, 8);
			to.Write(data, 0, length);
			uint crc = Crc(Crc(0xFFFFFFFF, head, 4, 4), data, 0, length) ^ 0xFFFFFFFF;
			BigEndian(head, 0, crc);
			to.Write(head, 0, 4);
		}

		private static uint Crc(uint crc, byte[] data, int from, int count)
		{
			for (int i = from; i < from + count; i++) crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ crc >> 8;
			return crc;
		}

		private static uint[] MakeCrcTable()
		{
			var table = new uint[256];
			for (uint n = 0; n < 256; n++)
			{
				uint c = n;
				for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1;
				table[n] = c;
			}
			return table;
		}

		private static void BigEndian(byte[] to, int at, uint value)
		{
			to[at] = (byte)(value >> 24);
			to[at + 1] = (byte)(value >> 16);
			to[at + 2] = (byte)(value >> 8);
			to[at + 3] = (byte)value;
		}
	}
}
