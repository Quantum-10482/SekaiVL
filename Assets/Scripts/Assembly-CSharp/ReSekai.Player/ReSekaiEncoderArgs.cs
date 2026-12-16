using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ReSekai
{
	/// <summary>
	/// 附加编码参数: encoder options of the player's own, spelled as for ffmpeg ("-name value" pairs) and put after ours, so
	/// they win. Only options that tune the encoder, with values that cannot be a path: ffmpeg's other options read and
	/// write any file, and the remote control can set these too.
	/// </summary>
	public static class ReSekaiEncoderArgs
	{
		public const int MaxLength = 400;

		private const string X265Params = "-x265-params";

		private static readonly HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal)
		{
			"-preset", "-tune", "-profile:v", "-level", "-level:v", "-tier",
			"-crf", "-qp", "-cq", "-q:v", "-qmin", "-qmax", "-b:v", "-minrate", "-maxrate", "-bufsize", "-b:a",
			"-rc", "-rc-lookahead", "-multipass", "-constant_bit_rate", "-prio_speed", "-power_efficient",
			"-g", "-keyint_min", "-sc_threshold", "-bf", "-refs", "-b_ref_mode", "-b_strategy", "-coder", "-threads",
			"-aq-mode", "-aq-strength", "-spatial-aq", "-spatial_aq", "-temporal-aq", "-temporal_aq", "-psy-rd", "-trellis", "-subq", "-me_range", "-deblock",
			"-x264-params", X265Params
		};

		private static readonly Regex Value = new Regex(@"^(-?[0-9][0-9.,:\-]*[kM]?|[A-Za-z][A-Za-z0-9._\-]*)\z");
		private static readonly Regex ParamKey = new Regex(@"^[a-z0-9][a-z0-9_-]*\z");
		private static readonly Regex ParamNumber = new Regex(@"^-?[0-9][0-9.,\-]*\z");
		private static readonly HashSet<string> ParamWords = new HashSet<string>(StringComparer.Ordinal)
		{
			"true", "false", "auto", "none", "dia", "hex", "umh", "star", "esa", "tesa", "sea", "full", "spatial", "temporal"
		};

		private static string checkedText = string.Empty;
		private static string checkedProblem;

		/// <summary>What is wrong with the text, for the player; null when it can be used (also when it is empty).</summary>
		public static string Problem(string text)
		{
			text = text ?? string.Empty;
			if (text == checkedText) return checkedProblem;
			string problem = Read(text, null);
			checkedProblem = problem == null ? null : "附加编码参数：" + problem;
			checkedText = text;
			return checkedProblem;
		}

		/// <summary>The options for ffmpeg's command line, with a space at the end. x265 takes one list of its own options only, so ours goes in front of the player's.</summary>
		public static string Build(string text, string ownX265Params = null)
		{
			var pairs = new List<KeyValuePair<string, string>>();
			if (Read(text ?? string.Empty, pairs) != null) pairs.Clear();
			var line = new StringBuilder();
			string x265 = ownX265Params;
			foreach (KeyValuePair<string, string> pair in pairs)
			{
				if (pair.Key != X265Params) line.Append(pair.Key).Append(' ').Append(pair.Value).Append(' ');
				else x265 = string.IsNullOrEmpty(x265) ? pair.Value : x265 + ":" + pair.Value;
			}
			if (!string.IsNullOrEmpty(x265)) line.Append(X265Params).Append(' ').Append(x265).Append(' ');
			return line.ToString();
		}

		private static string Read(string text, List<KeyValuePair<string, string>> pairs)
		{
			if (text.Length > MaxLength) return $"最长 {MaxLength} 个字符";
			string[] words = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
			for (int i = 0; i < words.Length; i += 2)
			{
				string name = words[i];
				if (!name.StartsWith("-", StringComparison.Ordinal)) return $"「{Short(name)}」前面少了选项名，写法是 -选项 值";
				if (!Names.Contains(name)) return $"不支持 {Short(name)}，只接受调整编码器的选项";
				if (i + 1 >= words.Length) return $"{name} 后面少了值";
				string value = words[i + 1];
				bool list = name == X265Params || name == "-x264-params";
				if (!list && !Value.IsMatch(value)) return $"{name} 的值「{Short(value)}」不能用";
				if (list && !IsParamList(value)) return $"{name} 的值「{Short(value)}」不能用，写法是 名称=数值，用冒号隔开，例如 aq-mode=3:no-sao=1";
				pairs?.Add(new KeyValuePair<string, string>(name, value));
			}
			return null;
		}

		/// <summary>key=value:key=value…, where a value is a number, a list of numbers or a known word. File names never pass.</summary>
		private static bool IsParamList(string text)
		{
			foreach (string item in text.Split(':'))
			{
				int equals = item.IndexOf('=');
				// ffmpeg reads a name without a value together with the next one.
				if (equals < 0 || !ParamKey.IsMatch(item.Substring(0, equals))) return false;
				string value = item.Substring(equals + 1);
				if (!ParamNumber.IsMatch(value) && !ParamWords.Contains(value)) return false;
			}
			return true;
		}

		private static string Short(string word) => word.Length > 40 ? word.Substring(0, 40) + "…" : word;
	}
}
