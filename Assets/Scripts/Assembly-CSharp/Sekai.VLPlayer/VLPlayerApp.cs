namespace ReSekai
{
	/// <summary>What SekaiVL answers to the shared player code (ReSekai.Player): a live is a setlist of chapters.</summary>
	public static partial class ReSekaiPlayerApp
	{
		/// <summary>What is played, in the UI ("退出演出").</summary>
		public const string Noun = "演出";
		/// <summary>What times lie within, in messages ("超出演出范围").</summary>
		public const string Span = "演出";
		/// <summary>The remote tool that starts playing.</summary>
		public const string EnterTool = "enter_live";

		/// <summary>Chapters to jump between: countdown, songs, MCs, voice messages, the end.</summary>
		public const bool HasChapters = true;
		/// <summary>The content's own camera next to the free camera; a live has only the free camera.</summary>
		public const bool HasOriginalCamera = false;
		/// <summary>Yaw of a camera that sees the performers' faces: the audience is on the -z side, looking towards +z.</summary>
		public const float FrontYaw = 0f;
		/// <summary>How the song sounds at other speeds (remote help).</summary>
		public const string SpeedSound = "不是 1 时静音";
		/// <summary>The live's stage fades are drawn over the picture (VLFrontViewBridge).</summary>
		public const bool HasStageFade = true;
		/// <summary>MC lip sync recorded with the sound.</summary>
		public const bool HasLipSync = true;
		/// <summary>The player's own loading screen.</summary>
		public const bool HasLoadingPanel = true;
		/// <summary>The stage shaders' time follows the player's clock.</summary>
		public const bool PushesShaderTime = true;
		public const int FreeCameraOrder = 0;

		// Components that mark the VR layers (ReSekaiVRLayers), next to the ones every app has.
		public static readonly System.Type[] EffectTypes = { typeof(Sekai.Core.VirtualLive.EffectController) };
		public static readonly System.Type[] PerformerTypes = { typeof(Sekai.Core.VirtualLive.PerformerModel) };
		public static readonly System.Type[] AudienceTypes = { typeof(Sekai.Core.VirtualLive.FarAvatarGroup) };
		/// <summary>The stage screens all have a LiveMonitor, none is found by its shader.</summary>
		public static readonly string[] ScreenShaders = { };

		/// <summary>The picture is rendered with more than 8 bits, so HDR display and HDR video make sense.</summary>
		public static readonly bool HasHdr = true;

		/// <summary>
		/// Leaving goes back to the game's own screens (SekaiMV's 原版界面) instead of the start page. A live always returns
		/// to SekaiVL's own start page (VLBoot.unity): 返回列表.
		/// </summary>
		public static bool ReturnsToGameScreens => false;

		/// <summary>The live's original quality runs without SMAA.</summary>
		public const bool OriginalSmaa = false;
		/// <summary>Medium: 1024×512, the game's size.</summary>
		public const int DefaultMonitor = 1;
		public static readonly string[] MonitorLabels = { "低", "中", "高", "极高" };
		public const string MonitorHelp = "舞台大屏 低/中/高/极高";
	}
}
