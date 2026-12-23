using UnityEngine;
using static ReSekai.OpenXR;

namespace ReSekai
{
	/// <summary>
	/// Copies a picture's bytes into one of the headset's images (OpenGL ES, on the render thread). Both hold sRGB values,
	/// but only the headset's image says so: a plain blit would encode them a second time and the picture come out too bright.
	/// </summary>
	internal static unsafe class ReSekaiRawCopy
	{
		private static bool tried;
		private static uint readBuffer;
		private static uint drawBuffer;

		/// <summary>The driver refused the direct copy: a blit with the encoding switched off does it instead.</summary>
		public static bool Blits { get; set; }

		public static void Copy(uint from, uint to, int width, int height)
		{
			if (Blits)
			{
				Blit(from, to, width, height);
				return;
			}
			if (!tried)
			{
				for (int i = 0; i < 16 && glGetError() != 0; i++) { }
			}
			glCopyImageSubData(from, GL_TEXTURE_2D, 0, 0, 0, 0, to, GL_TEXTURE_2D, 0, 0, 0, 0, width, height, 1);
			if (tried) return;
			tried = true;
			int error = glGetError();
			if (error == 0) return;
			Debug.LogWarning($"[Quest] 不能直接拷贝画面（{error:X}），改用转绘");
			Blits = true;
			Blit(from, to, width, height);
		}

		private static void Blit(uint from, uint to, int width, int height)
		{
			int oldRead, oldDraw;
			glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &oldRead);
			glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &oldDraw);
			if (readBuffer == 0)
			{
				uint* names = stackalloc uint[2];
				glGenFramebuffers(2, names);
				readBuffer = names[0];
				drawBuffer = names[1];
			}
			glBindFramebuffer(GL_READ_FRAMEBUFFER, readBuffer);
			glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, from, 0);
			glBindFramebuffer(GL_DRAW_FRAMEBUFFER, drawBuffer);
			glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, to, 0);
			bool scissor = glIsEnabled(GL_SCISSOR_TEST) != 0;
			if (scissor) glDisable(GL_SCISSOR_TEST);
			glDisable(GL_FRAMEBUFFER_SRGB_EXT);
			glBlitFramebuffer(0, 0, width, height, 0, 0, width, height, GL_COLOR_BUFFER_BIT, GL_NEAREST);
			glEnable(GL_FRAMEBUFFER_SRGB_EXT);
			if (scissor) glEnable(GL_SCISSOR_TEST);
			glBindFramebuffer(GL_READ_FRAMEBUFFER, (uint)oldRead);
			glBindFramebuffer(GL_DRAW_FRAMEBUFFER, (uint)oldDraw);
		}
	}
}
