using System;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// The ReSekai apps. This folder (ReSekai.Common) is the same on every app branch; which app is running comes
	/// from the product name in ProjectSettings (company "ReSekai", product = the app's product name).
	/// </summary>
	public static class ReSekaiApp
	{
		public const string Company = "ReSekai";

		public sealed class Info
		{
			/// <summary>Short code, e.g. VL.</summary>
			public readonly string Code;

			/// <summary>Product name, e.g. SekaiVL: exe, window title, folder names.</summary>
			public readonly string Product;

			/// <summary>The game's own name for the feature, e.g. VirtualLive.</summary>
			public readonly string FullName;

			public readonly string AndroidId;

			/// <summary>Default port of the HTTP remote control.</summary>
			public readonly int RemotePort;

			/// <summary>The app's own colour in the interface: main buttons, selections, progress.</summary>
			public readonly Color32 Accent;

			/// <summary>What the app is, in a few words, under its name on the start screen.</summary>
			public readonly string Tagline;

			/// <summary>Published with its source, under the series' licence. Otherwise all rights are reserved and there is no public release to look for.</summary>
			public readonly bool Open;

			public Info(string code, string product, string fullName, int remotePort, uint accent, string tagline, bool open = true)
			{
				Open = open;
				Code = code;
				Product = product;
				FullName = fullName;
				RemotePort = remotePort;
				Accent = new Color32((byte)(accent >> 16), (byte)(accent >> 8), (byte)accent, 0xFF);
				Tagline = tagline;
				AndroidId = "com.metamiku.resekai." + fullName.ToLowerInvariant();
			}
		}

		public static readonly Info[] All =
		{
			new Info("VL", "SekaiVL", "VirtualLive", 8765, 0x39C5BB, "虚拟演唱会"),
			new Info("CP", "SekaiCP", "CustomProfile", 8766, 0xA4A9FF, "自定义名片"),
			new Info("MV", "SekaiMV", "MusicVideo", 8767, 0xF58CB9, "3D MV"),
			new Info("ST", "SekaiST", "Story", 8768, 0xF2B45A, "剧情"),
			new Info("SL", "SekaiSL", "SoloLive", 8769, 0x6CC9F5, "演奏"),
			new Info("MS", "SekaiMS", "MySekai", 8770, 0x8FD46E, "自由建造"),
			new Info("CL", "SekaiCL", "ConnectLive", 8771, 0xE8746B, "Connect Live", open: false),
		};

		public static Info Find(string product)
		{
			foreach (Info app in All)
			{
				if (app.Product == product) return app;
			}
			return null;
		}

		private static Info current;

		/// <summary>The running app. First read on the main thread (done at startup), cached after.</summary>
		public static Info Current => current ?? (current = Find(Application.productName)
			?? throw new InvalidOperationException($"ProjectSettings productName '{Application.productName}' is not a ReSekai app"));

		public static string Product => Current.Product;

		public static int RemotePort => Current.RemotePort;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void Init()
		{
			current = null;
			_ = Current;
		}
	}
}
