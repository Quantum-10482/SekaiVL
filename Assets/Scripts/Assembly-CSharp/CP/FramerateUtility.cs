using Sekai;
using UnityEngine;

namespace CP
{
	public static class FramerateUtility
	{
		public const int DefaultFrameRate = 60;

		// ReSekai: the refresh rate below comes from ReSekaiMac.RefreshRate, the display's real one (Unity reported 165 Hz for
		// a display running at 160 Hz, which made this pick 82 frames a second instead of 80).
		public static void SetFrameRate(int targetFrameRate = -1)
		{
			int num;
			if (targetFrameRate != -1)
			{
				if ((uint)(targetFrameRate + -1) <= 58u)
				{
					num = targetFrameRate;
					goto IL_0135;
				}
				num = targetFrameRate;
			}
			else
			{
				num = (global::Sekai.LiveSettingData.LoadFromStorage().Use120FPS ? 120 : 60);
			}
			int refreshRate = (int)global::System.Math.Round(global::ReSekai.ReSekaiMac.RefreshRate());
			int num2 = refreshRate;
			int num3 = refreshRate;
			int num4 = num;
			int num5 = num3;
			if (num2 - num4 switch
			{
				0 => 0, 
				-1 => -num5, 
				_ => num5 / num4, 
			} * num != 0)
			{
				num = GetFeasibleFramerate();
			}
			IL_0135:
			global::UnityEngine.Application.targetFrameRate = num;
		}

		private static int GetFeasibleFramerate()
		{
			int num = (int)global::System.Math.Round(global::ReSekai.ReSekaiMac.RefreshRate());
			long num2 = (uint)num;
			while (num > 120)
			{
				num = (int)(((ulong)num2 >> 1) & 0x7FFFFFFFL);
				num2 = (long)(((ulong)num2 >> 1) & 0x7FFFFFFFL);
			}
			return num;
		}
	}
}
