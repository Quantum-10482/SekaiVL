#if UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ReSekai
{
	public static partial class ReSekaiBundlePatcher
	{
		[DllImport("vltex", CallingConvention = CallingConvention.Cdecl)]
		private static extern int vltex_transcode(byte[] src, long srcLen, int width, int height, int mipCount, int imageCount,
			int blockX, int blockY, int profile, int outFormat, byte[] dst, long dstLen, int threads);

		/// <summary>Texture2D, Cubemap, Texture2DArray.</summary>
		private static bool IsTextureClass(int classId) => classId == 28 || classId == 89 || classId == 187;

		/// <summary>
		/// Desktop GPUs cannot sample the ASTC textures of the Android bundles (Unity drops them and the models show up
		/// untextured). Converts Texture2D / Cubemap / Texture2DArray data to BC7 and rebuilds the .resS it is streamed from.
		/// A Texture2DArray (MySEKAI's clouds, snow) keeps its format as a GraphicsFormat in m_Format, its slice count in
		/// m_Depth and its whole size in m_DataSize; its slices lie one after another like a cubemap's faces.
		/// </summary>
		private sealed class TextureConverter
		{
			private const int FormatRgba32 = 4;
			private const int FormatRgbaHalf = 17;
			private const int FormatBc7 = 25;

			// UnityEngine.Experimental.Rendering.GraphicsFormat (Unity 2022.3).
			private const int GraphicsRgba32Srgb = 4;
			private const int GraphicsRgba32 = 8;
			private const int GraphicsRgbaHalf = 48;
			private const int GraphicsBc7Srgb = 108;
			private const int GraphicsBc7 = 109;

			private readonly Func<string, byte[]> readNode;
			private readonly bool keepOriginalStream;
			private readonly Dictionary<string, byte[]> sources = new Dictionary<string, byte[]>();

			public readonly Dictionary<string, MemoryStream> Streams = new Dictionary<string, MemoryStream>();
			public int Converted { get; private set; }

			/// <param name="keepOriginalStream">Something that is not converted still points into the old stream.</param>
			public TextureConverter(Func<string, byte[]> readNode, bool keepOriginalStream)
			{
				this.readNode = readNode;
				this.keepOriginalStream = keepOriginalStream;
			}

			private struct Field
			{
				public int Offset;
				public int Size;
			}

			private sealed class Fields
			{
				public readonly Dictionary<string, Field> ByName = new Dictionary<string, Field>();
				public int ImageLengthOffset = -1;
				public int ImageDataOffset = -1;
				public int ImageEnd = -1;
				public int StreamOffsetField = -1;
				public int StreamOffsetBytes = 8;
				public int StreamSizeField = -1;
				public string StreamPath = string.Empty;
			}

			/// <summary>Null when the texture needs no conversion.</summary>
			public byte[] Convert(byte[] obj, TtNode[] tree)
			{
				var fields = new Fields();
				int pos = 0;
				Walk(tree, 0, obj, ref pos, fields);
				// Texture2D / Cubemap: TextureFormat, per-image size, m_ImageCount. Texture2DArray: GraphicsFormat, whole size, m_Depth.
				bool array = !fields.ByName.ContainsKey("m_TextureFormat") && fields.ByName.ContainsKey("m_Depth");
				if (!fields.ByName.TryGetValue(array ? "m_Format" : "m_TextureFormat", out Field format)
					|| !fields.ByName.TryGetValue("m_Width", out Field widthField)
					|| !fields.ByName.TryGetValue("m_Height", out Field heightField)
					|| !fields.ByName.TryGetValue(array ? "m_DataSize" : "m_CompleteImageSize", out Field sizeField)
					|| !fields.ByName.TryGetValue("m_MipCount", out Field mipField)
					|| !fields.ByName.TryGetValue(array ? "m_Depth" : "m_ImageCount", out Field countField)
					|| fields.ImageLengthOffset < 0)
				{
					throw new InvalidDataException("unknown texture layout");
				}
				int formatValue = BitConverter.ToInt32(obj, format.Offset);
				bool srgb;
				int block;
				bool hdr;
				if (array)
				{
					if (!TryGetAstcGraphics(formatValue, out block, out hdr, out srgb)) return null;
				}
				else
				{
					if (!TryGetAstc(formatValue, out block, out hdr)) return null;
					srgb = fields.ByName.TryGetValue("m_ColorSpace", out Field space) && BitConverter.ToInt32(obj, space.Offset) == 1;
				}

				int width = BitConverter.ToInt32(obj, widthField.Offset);
				int height = BitConverter.ToInt32(obj, heightField.Offset);
				int mips = BitConverter.ToInt32(obj, mipField.Offset);
				int images = Math.Max(1, BitConverter.ToInt32(obj, countField.Offset));

				bool streamed = fields.StreamSizeField >= 0 && BitConverter.ToUInt32(obj, fields.StreamSizeField) > 0u;
				string node = null;
				byte[] data;
				if (streamed)
				{
					node = fields.StreamPath.Substring(fields.StreamPath.LastIndexOf('/') + 1);
					byte[] whole = Source(node);
					long offset = fields.StreamOffsetBytes == 8 ? BitConverter.ToInt64(obj, fields.StreamOffsetField) : BitConverter.ToUInt32(obj, fields.StreamOffsetField);
					data = Slice(whole, offset, BitConverter.ToUInt32(obj, fields.StreamSizeField));
				}
				else
				{
					data = Slice(obj, fields.ImageDataOffset, BitConverter.ToInt32(obj, fields.ImageLengthOffset));
				}

				int target = hdr ? FormatRgbaHalf : ((width & 3) == 0 && (height & 3) == 0 ? FormatBc7 : FormatRgba32);
				long perImage = SizeOf(width, height, mips, target);
				var converted = new byte[perImage * images];
				int error = vltex_transcode(data, data.Length, width, height, mips, images, block, block,
					hdr ? 3 : (srgb ? 0 : 1), hdr ? 2 : (target == FormatBc7 ? 1 : 0), converted, converted.Length, Environment.ProcessorCount);
				if (error != 0) throw new InvalidDataException($"texture conversion failed ({error}) {width}x{height} mips {mips} block {block}");

				var result = (byte[])obj.Clone();
				int newFormat = !array ? target
					: target == FormatBc7 ? (srgb ? GraphicsBc7Srgb : GraphicsBc7)
					: target == FormatRgbaHalf ? GraphicsRgbaHalf : (srgb ? GraphicsRgba32Srgb : GraphicsRgba32);
				Put(result, format.Offset, BitConverter.GetBytes(newFormat));
				Put(result, sizeField.Offset, BitConverter.GetBytes((uint)(array ? perImage * images : perImage)));
				Converted++;
				if (streamed)
				{
					AppendStream(result, fields, node, converted);
					return result;
				}

				// Stored inside the object: the payload grows, everything behind it keeps its 4-byte alignment.
				int padded = (converted.Length + 3) & ~3;
				var grown = new byte[fields.ImageDataOffset + padded + (obj.Length - fields.ImageEnd)];
				Buffer.BlockCopy(result, 0, grown, 0, fields.ImageDataOffset);
				Put(grown, fields.ImageLengthOffset, BitConverter.GetBytes(converted.Length));
				Buffer.BlockCopy(converted, 0, grown, fields.ImageDataOffset, converted.Length);
				Buffer.BlockCopy(result, fields.ImageEnd, grown, fields.ImageDataOffset + padded, obj.Length - fields.ImageEnd);
				return grown;
			}

			/// <summary>Moves a texture that was not converted into the rebuilt stream.</summary>
			public byte[] Relocate(byte[] obj, TtNode[] tree)
			{
				if (keepOriginalStream) return obj;
				var fields = new Fields();
				int pos = 0;
				Walk(tree, 0, obj, ref pos, fields);
				if (fields.StreamSizeField < 0) return obj;
				uint size = BitConverter.ToUInt32(obj, fields.StreamSizeField);
				if (size == 0u) return obj;
				string node = fields.StreamPath.Substring(fields.StreamPath.LastIndexOf('/') + 1);
				long offset = fields.StreamOffsetBytes == 8 ? BitConverter.ToInt64(obj, fields.StreamOffsetField) : BitConverter.ToUInt32(obj, fields.StreamOffsetField);
				var result = (byte[])obj.Clone();
				AppendStream(result, fields, node, Slice(Source(node), offset, size));
				return result;
			}

			private void AppendStream(byte[] obj, Fields fields, string node, byte[] data)
			{
				MemoryStream stream = Target(node);
				while ((stream.Length & 15L) != 0L) stream.WriteByte(0);
				long offset = stream.Length;
				stream.Write(data, 0, data.Length);
				Put(obj, fields.StreamOffsetField, fields.StreamOffsetBytes == 8 ? BitConverter.GetBytes(offset) : BitConverter.GetBytes((uint)offset));
				Put(obj, fields.StreamSizeField, BitConverter.GetBytes((uint)data.Length));
			}

			private byte[] Source(string node)
			{
				if (!sources.TryGetValue(node, out byte[] bytes))
				{
					bytes = readNode(node) ?? throw new InvalidDataException("missing " + node);
					sources[node] = bytes;
				}
				return bytes;
			}

			private MemoryStream Target(string node)
			{
				if (!Streams.TryGetValue(node, out MemoryStream stream))
				{
					stream = new MemoryStream();
					if (keepOriginalStream)
					{
						byte[] original = Source(node);
						stream.Write(original, 0, original.Length);
					}
					Streams[node] = stream;
				}
				return stream;
			}

			private static byte[] Slice(byte[] data, long offset, long length)
			{
				if (offset < 0L || length <= 0L || offset + length > data.Length) throw new InvalidDataException("texture data out of range");
				var slice = new byte[length];
				Buffer.BlockCopy(data, (int)offset, slice, 0, (int)length);
				return slice;
			}

			private static void Put(byte[] data, int offset, byte[] value)
			{
				Buffer.BlockCopy(value, 0, data, offset, value.Length);
			}

			private static long SizeOf(int width, int height, int mips, int format)
			{
				long total = 0L;
				for (int i = 0; i < mips; i++)
				{
					long w = Math.Max(1, width >> i), h = Math.Max(1, height >> i);
					total += format == FormatBc7 ? (w + 3) / 4 * ((h + 3) / 4) * 16 : w * h * (format == FormatRgbaHalf ? 8 : 4);
				}
				return total;
			}

			/// <summary>UnityEngine.TextureFormat: 48..53 ASTC 4..12 (54..59 the old RGBA names), 66..71 HDR.</summary>
			private static bool TryGetAstc(int format, out int block, out bool hdr)
			{
				int index = format >= 48 && format <= 53 ? format - 48 : (format >= 54 && format <= 59 ? format - 54 : (format >= 66 && format <= 71 ? format - 66 : -1));
				hdr = format >= 66;
				block = index < 0 ? 0 : new[] { 4, 5, 6, 8, 10, 12 }[index];
				return index >= 0;
			}

			/// <summary>GraphicsFormat: 129..140 ASTC 4..12 (odd sRGB, even UNorm), 145..150 HDR (UFloat).</summary>
			private static bool TryGetAstcGraphics(int format, out int block, out bool hdr, out bool srgb)
			{
				int index = format >= 129 && format <= 140 ? (format - 129) / 2 : (format >= 145 && format <= 150 ? format - 145 : -1);
				hdr = format >= 145;
				srgb = format >= 129 && format <= 140 && (format & 1) == 1;
				block = index < 0 ? 0 : new[] { 4, 5, 6, 8, 10, 12 }[index];
				return index >= 0;
			}

			private static void Walk(TtNode[] tree, int index, byte[] buf, ref int pos, Fields fields)
			{
				TtNode node = tree[index];
				if (node.Name == "image data")
				{
					int length = BitConverter.ToInt32(buf, pos);
					fields.ImageLengthOffset = pos;
					fields.ImageDataOffset = pos + 4;
					pos = (pos + 4 + length + 3) & ~3;
					fields.ImageEnd = pos;
					return;
				}
				if (node.Name == "m_StreamData" && node.Children.Count == 3)
				{
					fields.StreamOffsetField = pos;
					fields.StreamOffsetBytes = tree[node.Children[0]].ByteSize;
					fields.StreamSizeField = pos + fields.StreamOffsetBytes;
					int pathLength = BitConverter.ToInt32(buf, fields.StreamSizeField + 4);
					fields.StreamPath = Encoding.UTF8.GetString(buf, fields.StreamSizeField + 8, pathLength);
					pos = (fields.StreamSizeField + 8 + pathLength + 3) & ~3;
					return;
				}
				if ((node.TypeFlags & 1) != 0 && node.Children.Count == 2)
				{
					int count = BitConverter.ToInt32(buf, pos);
					pos += 4;
					TtNode element = tree[node.Children[1]];
					if (count < 0 || count > buf.Length) throw new InvalidDataException("bad array in texture object");
					if (element.Children.Count == 0)
					{
						pos += count * element.ByteSize;
					}
					else
					{
						for (int i = 0; i < count; i++) Walk(tree, node.Children[1], buf, ref pos, fields);
					}
				}
				else if (node.Children.Count == 0)
				{
					if (node.Name != null && node.Level == 1 && node.ByteSize > 0)
					{
						fields.ByName[node.Name] = new Field { Offset = pos, Size = node.ByteSize };
					}
					pos += Math.Max(0, node.ByteSize);
				}
				else
				{
					foreach (int child in node.Children) Walk(tree, child, buf, ref pos, fields);
				}
				if ((node.MetaFlag & 0x4000) != 0) pos = (pos + 3) & ~3;
			}
		}

		private static bool TreeHasStreamedData(TtNode[] tree)
		{
			foreach (TtNode node in tree)
			{
				if (node.Name == "m_StreamData" || node.Name == "m_Resource") return true;
			}
			return false;
		}
	}
}
#endif
