namespace ReSekai
{
	/// <summary>
	/// Which platform's files the official servers are asked for. Android everywhere (ReSekaiBundlePatcher converts its
	/// GLES3 programs and ASTC textures for desktop GPUs), except on macOS: Unity has no OpenGLCore on Apple Silicon, so
	/// the player runs on Metal and takes the iOS files, which carry Metal programs and the ASTC textures Apple GPUs
	/// sample as they are. The mirror only has the Android files.
	/// </summary>
	public static class ReSekaiSourcePlatform
	{
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
		/// <summary>X-OS header, and the "/os/&lt;name&gt;" part of the manifest address.</summary>
		public const string Os = "ios";
		/// <summary>X-Platform header.</summary>
		public const string Name = "iOS";
		public const bool IsAndroid = false;
#else
		public const string Os = "android";
		public const string Name = "Android";
		public const bool IsAndroid = true;
#endif

		/// <summary>Added to cache file names that differ by platform; empty for Android, whose caches keep their names.</summary>
		public static string CacheTag => IsAndroid ? string.Empty : "-" + Os;
	}
}
