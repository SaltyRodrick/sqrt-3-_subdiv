using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenTK;
using OpenTK.Graphics.OpenGL4;

namespace OpenGLRenderer.Native
{
    /// <summary>
    /// Creates an OpenGL 3.3 Core WGL context attached to a WinForms HWND and
    /// provides <see cref="IBindingsContext"/> for OpenTK 4 <see cref="GL.LoadBindings"/>.
    /// </summary>
    internal sealed class GLContext : IBindingsContext, IDisposable
    {
        private const uint PFD_DOUBLEBUFFER = 0x00000001;
        private const uint PFD_DRAW_TO_WINDOW = 0x00000004;
        private const uint PFD_SUPPORT_OPENGL = 0x00000020;
        private const byte PFD_TYPE_RGBA = 0;
        private const byte PFD_MAIN_PLANE = 0;

        private const int WGL_DRAW_TO_WINDOW_ARB = 0x2001;
        private const int WGL_SUPPORT_OPENGL_ARB = 0x2010;
        private const int WGL_DOUBLE_BUFFER_ARB = 0x2011;
        private const int WGL_PIXEL_TYPE_ARB = 0x2013;
        private const int WGL_TYPE_RGBA_ARB = 0x202B;
        private const int WGL_COLOR_BITS_ARB = 0x2014;
        private const int WGL_DEPTH_BITS_ARB = 0x2022;
        private const int WGL_STENCIL_BITS_ARB = 0x2023;
        private const int WGL_SAMPLE_BUFFERS_ARB = 0x2041;
        private const int WGL_SAMPLES_ARB = 0x2042;

        private const int WGL_CONTEXT_MAJOR_VERSION_ARB = 0x2091;
        private const int WGL_CONTEXT_MINOR_VERSION_ARB = 0x2092;
        private const int WGL_CONTEXT_PROFILE_MASK_ARB = 0x9126;
        private const int WGL_CONTEXT_CORE_PROFILE_BIT_ARB = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct PIXELFORMATDESCRIPTOR
        {
            public ushort nSize;
            public ushort nVersion;
            public uint dwFlags;
            public byte iPixelType;
            public byte cColorBits;
            public byte cRedBits;
            public byte cRedShift;
            public byte cGreenBits;
            public byte cGreenShift;
            public byte cBlueBits;
            public byte cBlueShift;
            public byte cAlphaBits;
            public byte cAlphaShift;
            public byte cAccumBits;
            public byte cAccumRedBits;
            public byte cAccumGreenBits;
            public byte cAccumBlueBits;
            public byte cAccumAlphaBits;
            public byte cDepthBits;
            public byte cStencilBits;
            public byte cAuxBuffers;
            public byte iLayerType;
            public byte bReserved;
            public uint dwLayerMask;
            public uint dwVisibleMask;
            public uint dwDamageMask;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate bool WglChoosePixelFormatARBDelegate(
            IntPtr hdc,
            [In] int[] piAttribIList,
            [In] float[] pfAttribFList,
            uint nMaxFormats,
            [Out] int[] piFormats,
            out uint nNumFormats);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate IntPtr WglCreateContextAttribsARBDelegate(
            IntPtr hDC,
            IntPtr hShareContext,
            [In] int[] attribList);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate bool WglSwapIntervalEXTDelegate(int interval);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int ChoosePixelFormat(IntPtr hdc, ref PIXELFORMATDESCRIPTOR ppfd);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern int DescribePixelFormat(IntPtr hdc, int iPixelFormat, uint nBytes, ref PIXELFORMATDESCRIPTOR ppfd);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool SetPixelFormat(IntPtr hdc, int format, ref PIXELFORMATDESCRIPTOR ppfd);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool SwapBuffers(IntPtr hdc);

        [DllImport("opengl32.dll", SetLastError = true)]
        private static extern IntPtr wglCreateContext(IntPtr hdc);

        [DllImport("opengl32.dll", SetLastError = true)]
        private static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);

        [DllImport("opengl32.dll", SetLastError = true)]
        private static extern bool wglDeleteContext(IntPtr hglrc);

        [DllImport("opengl32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr wglGetProcAddress(string lpszProc);

        private readonly IntPtr _opengl32Module;
        private IntPtr _hwnd;
        private IntPtr _hdc;
        private IntPtr _hglrc;
        private bool _disposed;

        public string VersionString { get; private set; }
        public string RendererString { get; private set; }
        public bool IsMultisampled { get; private set; }

        public GLContext(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                throw new ArgumentException("Window handle cannot be zero.", nameof(hwnd));

            _hwnd = hwnd;
            _opengl32Module = NativeLibrary.Load("opengl32.dll");

            BootstrapWglExtensions(
                out WglChoosePixelFormatARBDelegate choosePixelFormatARB,
                out WglCreateContextAttribsARBDelegate createContextAttribsARB,
                out WglSwapIntervalEXTDelegate swapIntervalEXT);

            _hdc = GetDC(_hwnd);
            if (_hdc == IntPtr.Zero)
                throw new InvalidOperationException($"GetDC failed (Win32 error {Marshal.GetLastWin32Error()}).");

            try
            {
                int pixelFormat = 0;
                PIXELFORMATDESCRIPTOR pfd = CreateLegacyPfd();

                if (choosePixelFormatARB != null)
                {
                    if (TryChooseMsaaPixelFormat(choosePixelFormatARB, _hdc, 4, out pixelFormat) ||
                        TryChooseMsaaPixelFormat(choosePixelFormatARB, _hdc, 2, out pixelFormat))
                    {
                        IsMultisampled = true;
                    }
                    else if (TryChooseMsaaPixelFormat(choosePixelFormatARB, _hdc, 0, out pixelFormat))
                    {
                        IsMultisampled = false;
                    }
                }

                if (pixelFormat == 0)
                {
                    pixelFormat = ChoosePixelFormat(_hdc, ref pfd);
                    if (pixelFormat == 0)
                        throw new InvalidOperationException($"ChoosePixelFormat failed (Win32 error {Marshal.GetLastWin32Error()}).");
                }

                DescribePixelFormat(_hdc, pixelFormat, (uint)Marshal.SizeOf(typeof(PIXELFORMATDESCRIPTOR)), ref pfd);
                if (!SetPixelFormat(_hdc, pixelFormat, ref pfd))
                    throw new InvalidOperationException($"SetPixelFormat failed (Win32 error {Marshal.GetLastWin32Error()}).");

                if (createContextAttribsARB != null)
                {
                    int[] attribs = new int[]
                    {
                        WGL_CONTEXT_MAJOR_VERSION_ARB, 3,
                        WGL_CONTEXT_MINOR_VERSION_ARB, 3,
                        WGL_CONTEXT_PROFILE_MASK_ARB, WGL_CONTEXT_CORE_PROFILE_BIT_ARB,
                        0
                    };
                    _hglrc = createContextAttribsARB(_hdc, IntPtr.Zero, attribs);
                }

                if (_hglrc == IntPtr.Zero)
                    _hglrc = wglCreateContext(_hdc);

                if (_hglrc == IntPtr.Zero)
                    throw new InvalidOperationException($"Failed to create OpenGL context (Win32 error {Marshal.GetLastWin32Error()}).");

                if (!wglMakeCurrent(_hdc, _hglrc))
                    throw new InvalidOperationException($"wglMakeCurrent failed (Win32 error {Marshal.GetLastWin32Error()}).");

                try { swapIntervalEXT?.Invoke(1); } catch { }

                // Bind OpenTK OpenGL 4/3.3 entry points to this active context
                GL.LoadBindings(this);
                VersionString = GL.GetString(StringName.Version);
                RendererString = GL.GetString(StringName.Renderer);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public IntPtr GetProcAddress(string procName)
        {
            IntPtr ptr = wglGetProcAddress(procName);
            if (IsValidProcAddress(ptr))
                return ptr;

            if (_opengl32Module != IntPtr.Zero && NativeLibrary.TryGetExport(_opengl32Module, procName, out IntPtr corePtr))
                return corePtr;

            return IntPtr.Zero;
        }

        private static PIXELFORMATDESCRIPTOR CreateLegacyPfd()
        {
            return new PIXELFORMATDESCRIPTOR
            {
                nSize = (ushort)Marshal.SizeOf(typeof(PIXELFORMATDESCRIPTOR)),
                nVersion = 1,
                dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER,
                iPixelType = PFD_TYPE_RGBA,
                cColorBits = 32,
                cAlphaBits = 8,
                cDepthBits = 24,
                cStencilBits = 8,
                iLayerType = PFD_MAIN_PLANE
            };
        }

        private static bool TryChooseMsaaPixelFormat(
            WglChoosePixelFormatARBDelegate choosePixelFormatARB,
            IntPtr hdc,
            int samples,
            out int format)
        {
            int[] attribs = samples > 0
                ? new int[]
                {
                    WGL_DRAW_TO_WINDOW_ARB, 1,
                    WGL_SUPPORT_OPENGL_ARB, 1,
                    WGL_DOUBLE_BUFFER_ARB, 1,
                    WGL_PIXEL_TYPE_ARB, WGL_TYPE_RGBA_ARB,
                    WGL_COLOR_BITS_ARB, 32,
                    WGL_DEPTH_BITS_ARB, 24,
                    WGL_STENCIL_BITS_ARB, 8,
                    WGL_SAMPLE_BUFFERS_ARB, 1,
                    WGL_SAMPLES_ARB, samples,
                    0
                }
                : new int[]
                {
                    WGL_DRAW_TO_WINDOW_ARB, 1,
                    WGL_SUPPORT_OPENGL_ARB, 1,
                    WGL_DOUBLE_BUFFER_ARB, 1,
                    WGL_PIXEL_TYPE_ARB, WGL_TYPE_RGBA_ARB,
                    WGL_COLOR_BITS_ARB, 32,
                    WGL_DEPTH_BITS_ARB, 24,
                    WGL_STENCIL_BITS_ARB, 8,
                    0
                };

            int[] formats = new int[1];
            if (choosePixelFormatARB(hdc, attribs, null, 1, formats, out uint numFormats) && numFormats > 0 && formats[0] != 0)
            {
                format = formats[0];
                return true;
            }

            format = 0;
            return false;
        }

        private sealed class DummyWindow : NativeWindow, IDisposable
        {
            public DummyWindow()
            {
                CreateHandle(new CreateParams
                {
                    Caption = "GLBootstrap",
                    ClassStyle = 0x0020, // CS_OWNDC
                    Width = 1,
                    Height = 1
                });
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero)
                    DestroyHandle();
            }
        }

        private static void BootstrapWglExtensions(
            out WglChoosePixelFormatARBDelegate choosePixelFormatARB,
            out WglCreateContextAttribsARBDelegate createContextAttribsARB,
            out WglSwapIntervalEXTDelegate swapIntervalEXT)
        {
            choosePixelFormatARB = null;
            createContextAttribsARB = null;
            swapIntervalEXT = null;

            using (var dummy = new DummyWindow())
            {
                IntPtr dummyDc = GetDC(dummy.Handle);
                if (dummyDc == IntPtr.Zero) return;

                IntPtr dummyRc = IntPtr.Zero;
                try
                {
                    PIXELFORMATDESCRIPTOR pfd = CreateLegacyPfd();
                    int pf = ChoosePixelFormat(dummyDc, ref pfd);
                    if (pf == 0 || !SetPixelFormat(dummyDc, pf, ref pfd))
                        return;

                    dummyRc = wglCreateContext(dummyDc);
                    if (dummyRc == IntPtr.Zero || !wglMakeCurrent(dummyDc, dummyRc))
                        return;

                    choosePixelFormatARB = GetWglDelegate<WglChoosePixelFormatARBDelegate>("wglChoosePixelFormatARB");
                    createContextAttribsARB = GetWglDelegate<WglCreateContextAttribsARBDelegate>("wglCreateContextAttribsARB");
                    swapIntervalEXT = GetWglDelegate<WglSwapIntervalEXTDelegate>("wglSwapIntervalEXT");
                }
                finally
                {
                    wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                    if (dummyRc != IntPtr.Zero) wglDeleteContext(dummyRc);
                    ReleaseDC(dummy.Handle, dummyDc);
                }
            }
        }

        private static T GetWglDelegate<T>(string procName) where T : class
        {
            IntPtr ptr = wglGetProcAddress(procName);
            if (!IsValidProcAddress(ptr)) return null;
            return Marshal.GetDelegateForFunctionPointer(ptr, typeof(T)) as T;
        }

        private static bool IsValidProcAddress(IntPtr ptr)
        {
            long val = ptr.ToInt64();
            return val != 0 && val != 1 && val != 2 && val != 3 && val != -1;
        }

        public void MakeCurrent()
        {
            if (_disposed) return;
            if (_hdc != IntPtr.Zero && _hglrc != IntPtr.Zero)
                wglMakeCurrent(_hdc, _hglrc);
        }

        public void SwapBuffers()
        {
            if (_disposed) return;
            if (_hdc != IntPtr.Zero)
                SwapBuffers(_hdc);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_hglrc != IntPtr.Zero)
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(_hglrc);
                _hglrc = IntPtr.Zero;
            }

            if (_hdc != IntPtr.Zero && _hwnd != IntPtr.Zero)
            {
                ReleaseDC(_hwnd, _hdc);
                _hdc = IntPtr.Zero;
            }
        }
    }
}
