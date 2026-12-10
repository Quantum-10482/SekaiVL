// EGL / OpenGL ES 3 P/Invoke + a raw FBO blit helper for the render-thread path.
// On Android GLES the Unity "native texture pointer" of a RenderTexture is the GL texture name, and the
// OpenXR swapchain image (XrSwapchainImageOpenGLESKHR.image) is likewise a GLuint. We copy one into the
// other with glBlitFramebuffer between two throwaway FBOs (both GL_RGBA8 => same-format blit, no sRGB issue).
using System;
using System.Runtime.InteropServices;

namespace XRSandbox
{
    public static class GLES
    {
        // GL ES 3 enums
        public const int GL_TEXTURE_2D = 0x0DE1;
        public const int GL_FRAMEBUFFER = 0x8D40;
        public const int GL_READ_FRAMEBUFFER = 0x8CA8;
        public const int GL_DRAW_FRAMEBUFFER = 0x8CA9;
        public const int GL_COLOR_ATTACHMENT0 = 0x8CE0;
        public const int GL_COLOR_BUFFER_BIT = 0x00004000;
        public const int GL_NEAREST = 0x2600;
        public const int GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
        public const int GL_READ_FRAMEBUFFER_BINDING = 0x8CA8;
        public const int GL_DRAW_FRAMEBUFFER_BINDING = 0x8CA9;

        [DllImport("EGL", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr eglGetCurrentDisplay();
        [DllImport("EGL", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr eglGetCurrentContext();

        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern void glGenFramebuffers(int n, uint[] ids);
        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern void glDeleteFramebuffers(int n, uint[] ids);
        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern void glBindFramebuffer(int target, uint framebuffer);
        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern void glFramebufferTexture2D(int target, int attachment, int textarget, uint texture, int level);
        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern int glCheckFramebufferStatus(int target);
        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern void glBlitFramebuffer(int srcX0, int srcY0, int srcX1, int srcY1, int dstX0, int dstY0, int dstX1, int dstY1, uint mask, int filter);
        [DllImport("GLESv2", CallingConvention = CallingConvention.Cdecl)] public static extern void glGetIntegerv(int pname, int[] param);

        private static uint _readFbo;
        private static uint _writeFbo;
        private static bool _init;

        public static void InitFbo()
        {
            if (_init) return;
            uint[] ids = new uint[2];
            glGenFramebuffers(2, ids);
            _readFbo = ids[0];
            _writeFbo = ids[1];
            _init = true;
        }

        // Copy srcTex (GL_RGBA8 color texture) into dstTex (the acquired swapchain image texture), both w x h.
        // Returns false with a reason on framebuffer-incomplete / zero-handle cases.
        public static bool BlitRgba(uint srcTex, uint dstTex, int w, int h, out string err)
        {
            err = null;
            if (!_init) { err = "fbo not init"; return false; }
            if (srcTex == 0 || dstTex == 0) { err = "src or dst tex zero"; return false; }

            glBindFramebuffer(GL_READ_FRAMEBUFFER, _readFbo);
            glFramebufferTexture2D(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, srcTex, 0);
            int rs = glCheckFramebufferStatus(GL_READ_FRAMEBUFFER);

            glBindFramebuffer(GL_DRAW_FRAMEBUFFER, _writeFbo);
            glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, dstTex, 0);
            int ws = glCheckFramebufferStatus(GL_DRAW_FRAMEBUFFER);

            if (rs != GL_FRAMEBUFFER_COMPLETE || ws != GL_FRAMEBUFFER_COMPLETE)
            {
                err = "fbo incomplete read=" + rs.ToString("X") + " write=" + ws.ToString("X");
                RestoreFramebuffer();
                return false;
            }

            glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            RestoreFramebuffer();
            return true;
        }

        private static void RestoreFramebuffer()
        {
            glBindFramebuffer(GL_READ_FRAMEBUFFER, 0);
            glBindFramebuffer(GL_DRAW_FRAMEBUFFER, 0);
        }
    }
}
