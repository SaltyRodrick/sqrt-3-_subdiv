using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Framework;
using OpenTK.GLControl;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;
using GLPixelFormat = OpenTK.Graphics.OpenGL4.PixelFormat;

namespace OpenGLRenderer
{
    /// <summary>Polygon fill modes.</summary>
    public enum RenderFillMode
    {
        SolidWireframe,
        Solid,
        Wireframe
    }

    /// <summary>Face culling modes.</summary>
    public enum CullMode
    {
        None,
        Back,
        Front
    }

    /// <summary>
    /// WinForms OpenGL viewport hosting Orbit / Free-fly camera navigation,
    /// normalized model rendering, and a VSync-paced idle loop for WSAD movement.
    /// </summary>
    public sealed class GLViewportControl : GLControl
    {
        // --- WIN32 IDLE-LOOP INTEROP ---

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMessage
        {
            public IntPtr hWnd;
            public uint msg;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public Point p;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekMessage(out NativeMessage msg, IntPtr hWnd, uint messageFilterMin, uint messageFilterMax, uint flags);

        // --- FIELDS ---

        private readonly bool _enableVSync;
        private readonly bool _manageIdleLoop;
        private readonly bool _autoFrameCamera;
        private bool _glReady;
        private ShaderProgram _meshShader;
        private ShaderProgram _lineShader;

        private TriangleMesh[] _sourceMeshes = Array.Empty<TriangleMesh>();
        private GpuMesh[] _gpuMeshes = Array.Empty<GpuMesh>();
        private int _currentStep;

        // Normalization transform computed from the initial mesh so all models
        // (whether 0.15-unit Stanford Bunny or 10000-unit CAD meshes) render around origin with diameter 2.0
        private Matrix4 _modelMatrix = Matrix4.Identity;

        private bool _isOrbiting;
        private bool _isFreeLooking;
        private Point _lastMousePos;
        private float _pendingLookDx;
        private float _pendingLookDy;
        private string _initError;

        // Free-camera WASD movement state driven by VSync-paced Application.Idle loop
        private bool _keyW, _keyS, _keyA, _keyD;
        private bool _idleHooked;
        private readonly Stopwatch _frameStopwatch = new Stopwatch();

        // --- PROPERTIES & EVENTS ---

        public OrbitCamera Camera { get; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public RenderFillMode FillMode { get; set; } = RenderFillMode.SolidWireframe;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public CullMode Culling { get; set; } = CullMode.None;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowNormals { get; set; } = false;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color ClearColorValue { get; set; } = Color.FromArgb(36, 41, 51);

        public int StepCount => _sourceMeshes.Length;
        public int CurrentStepIndex => _currentStep;
        public string InitError => _initError;
        public bool IsGLReady => _glReady;
        public bool IsFreeLooking => _isFreeLooking;
        public bool HasPendingFreeLook => _pendingLookDx != 0f || _pendingLookDy != 0f;

        public int CurrentVertexCount => GetCurrentMeshStats(out int v, out _) ? v : 0;
        public int CurrentTriangleCount => GetCurrentMeshStats(out _, out int t) ? t : 0;

        public event EventHandler StepChanged;
        public event EventHandler CameraChanged;

        // --- CONSTRUCTOR & WINFORMS SETUP ---

        private static GLControlSettings CreateControlSettings()
        {
            return new GLControlSettings
            {
                API = ContextAPI.OpenGL,
                APIVersion = new Version(4, 4, 0, 0),
                Profile = ContextProfile.Core,
                NumberOfSamples = 4
            };
        }

        public GLViewportControl(
            OrbitCamera sharedCamera = null,
            bool enableVSync = true,
            bool manageIdleLoop = true,
            bool autoFrameCamera = true)
            : base(CreateControlSettings())
        {
            Camera = sharedCamera ?? new OrbitCamera();
            _enableVSync = enableVSync;
            _manageIdleLoop = manageIdleLoop;
            _autoFrameCamera = autoFrameCamera;

            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        /// <summary>Returns and clears accumulated free-look mouse deltas for external idle loops.</summary>
        public void ConsumePendingFreeLook(out float dx, out float dy)
        {
            dx = _pendingLookDx;
            dy = _pendingLookDy;
            _pendingLookDx = 0f;
            _pendingLookDy = 0f;
        }

        // --- FREE-CAMERA IDLE RENDER LOOP ---

        private bool NeedsContinuousLoop()
        {
            if (!_manageIdleLoop || !_glReady || IsDisposed || !Visible) return false;
            if (Camera.Mode != CameraMode.Free) return false;
            return _keyW || _keyS || _keyA || _keyD || _isFreeLooking ||
                   _pendingLookDx != 0f || _pendingLookDy != 0f;
        }

        private void EnsureIdleLoopState()
        {
            bool active = NeedsContinuousLoop();
            if (active && !_idleHooked)
            {
                _frameStopwatch.Restart();
                Application.Idle += OnApplicationIdle;
                _idleHooked = true;
            }
            else if (!active && _idleHooked)
            {
                Application.Idle -= OnApplicationIdle;
                _idleHooked = false;
                _frameStopwatch.Stop();
            }
        }

        private static bool IsApplicationIdle()
        {
            return !PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        }

        /// <summary>VSync-paced loop applying WSAD movement and accumulated RMB look.</summary>
        private void OnApplicationIdle(object sender, EventArgs e)
        {
            while (NeedsContinuousLoop() && IsApplicationIdle())
            {
                double elapsed = _frameStopwatch.Elapsed.TotalSeconds;
                if (elapsed < 0.002)
                {
                    Thread.Sleep(1);
                    continue;
                }
                _frameStopwatch.Restart();
                float dt = (float)Math.Min(elapsed, 0.05);

                bool changed = false;

                if (_pendingLookDx != 0f || _pendingLookDy != 0f)
                {
                    Camera.FreeLook(_pendingLookDx, _pendingLookDy);
                    _pendingLookDx = 0f;
                    _pendingLookDy = 0f;
                    changed = true;
                }

                float forward = (_keyW ? 1f : 0f) - (_keyS ? 1f : 0f);
                float right = (_keyD ? 1f : 0f) - (_keyA ? 1f : 0f);
                if ((forward != 0f || right != 0f) && dt > 0f)
                {
                    Camera.MoveFree(forward, right, dt);
                    changed = true;
                }

                if (changed)
                {
                    RenderScene();
                }
                else
                {
                    // Avoid busy-spinning when RMB is held without moving mouse or pressing WSAD
                    break;
                }
            }

            if (!NeedsContinuousLoop())
                EnsureIdleLoopState();
        }

        // --- CAMERA & MESH SEQUENCE ---

        /// <summary>Switches camera mode and resets active input state.</summary>
        public void SetCameraMode(CameraMode mode)
        {
            _isOrbiting = false;
            _isFreeLooking = false;
            _pendingLookDx = 0f;
            _pendingLookDy = 0f;
            ClearMovementKeys();
            Camera.SetMode(mode);
            EnsureIdleLoopState();
            Invalidate();
        }

        /// <summary>Tracks WSAD keys in free-camera mode.</summary>
        public bool HandleFreeMoveKey(Keys keyCode, bool isDown)
        {
            if (Camera.Mode != CameraMode.Free)
                return false;

            switch (keyCode)
            {
                case Keys.W: _keyW = isDown; break;
                case Keys.S: _keyS = isDown; break;
                case Keys.A: _keyA = isDown; break;
                case Keys.D: _keyD = isDown; break;
                default: return false;
            }

            EnsureIdleLoopState();
            return true;
        }

        /// <summary>Clears held movement keys and pending look deltas.</summary>
        public void ClearMovementKeys()
        {
            _keyW = _keyS = _keyA = _keyD = false;
            _pendingLookDx = 0f;
            _pendingLookDy = 0f;
            EnsureIdleLoopState();
        }

        /// <summary>Centers and scales the model to unit radius for consistent depth and shading precision.</summary>
        private void SetupNormalizedModelSpace(GpuMesh referenceMesh)
        {
            float diag = Math.Max(referenceMesh.BoundsDiagonal, 1e-6f);
            float scale = 2.0f / diag;
            _modelMatrix = Matrix4.CreateTranslation(-referenceMesh.BoundsCenter) * Matrix4.CreateScale(scale);
            if (_autoFrameCamera)
                Camera.FrameBounds(Vector3.Zero, 2.0f);
        }

        /// <summary>Sets the mesh sequence and frames the first mesh.</summary>
        public void SetMeshes(TriangleMesh[] meshes)
        {
            DisposeGpuMeshes();
            _sourceMeshes = meshes ?? Array.Empty<TriangleMesh>();
            _gpuMeshes = new GpuMesh[_sourceMeshes.Length];
            _currentStep = 0;

            if (_glReady && _sourceMeshes.Length > 0)
            {
                MakeCurrent();
                GpuMesh first = EnsureMeshUploaded(0);
                if (first != null)
                    SetupNormalizedModelSpace(first);

                StepChanged?.Invoke(this, EventArgs.Empty);
                Invalidate();
            }
        }

        /// <summary>Selects a step index in the mesh sequence.</summary>
        public void SetStep(int index)
        {
            if (_sourceMeshes.Length == 0) return;
            index = Math.Clamp(index, 0, _sourceMeshes.Length - 1);
            if (index == _currentStep) return;

            _currentStep = index;
            StepChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        public void NextStep()
        {
            if (_sourceMeshes.Length <= 1) return;
            if (_currentStep + 1 < _sourceMeshes.Length)
                SetStep(_currentStep + 1);
        }

        public void PreviousStep()
        {
            if (_sourceMeshes.Length <= 1) return;
            if (_currentStep > 0)
                SetStep(_currentStep - 1);
        }

        // --- OPENGL LIFECYCLE & RENDERING ---

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (DesignMode) return;
            InitializeGL();
        }

        private void InitializeGL()
        {
            if (_glReady || !string.IsNullOrEmpty(_initError)) return;

            try
            {
                MakeCurrent();
                try { OpenTK.Windowing.GraphicsLibraryFramework.GLFW.SwapInterval(_enableVSync ? 1 : 0); } catch { }

                _meshShader = ShaderProgram.LoadFromFiles("Shaders/mesh.vert", "Shaders/mesh.frag");
                _lineShader = ShaderProgram.LoadFromFiles("Shaders/line.vert", "Shaders/line.frag");

                GL.Enable(EnableCap.DepthTest);
                GL.Enable(EnableCap.Blend);
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                GL.Enable(EnableCap.Multisample);

                _glReady = true;

                if (_sourceMeshes.Length > 0)
                {
                    GpuMesh first = EnsureMeshUploaded(0);
                    if (first != null)
                        SetupNormalizedModelSpace(first);
                }

                StepChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                _initError = ex.Message;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_glReady && Width > 0 && Height > 0)
            {
                MakeCurrent();
                GL.Viewport(0, 0, Width, Height);
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!_glReady && !DesignMode && IsHandleCreated)
                InitializeGL();

            if (!_glReady)
            {
                using (var bg = new SolidBrush(ClearColorValue))
                    e.Graphics.FillRectangle(bg, ClientRectangle);

                if (!string.IsNullOrEmpty(_initError))
                {
                    using (var fg = new SolidBrush(Color.Salmon))
                    using (var font = new Font("Segoe UI", 10f))
                    {
                        e.Graphics.DrawString(
                            "OpenGL initialization failed:\n\n" + _initError,
                            font, fg, new RectangleF(20, 20, Width - 40, Height - 40));
                    }
                }
                return;
            }

            RenderScene();
        }

        /// <summary>Renders the active mesh and optional overlays.</summary>
        public void RenderScene()
        {
            if (!_glReady || Width <= 0 || Height <= 0) return;

            MakeCurrent();
            GL.Viewport(0, 0, Width, Height);
            GL.ClearColor(ClearColorValue.R / 255f, ClearColorValue.G / 255f, ClearColorValue.B / 255f, 1.0f);
            GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            float aspect = (float)Width / Math.Max(1, Height);
            Matrix4 model = _modelMatrix;
            Matrix4 view = Camera.GetViewMatrix();
            Matrix4 projection = Camera.GetProjectionMatrix(aspect);
            Vector3 camPos = Camera.GetPosition();
            Camera.GetBasis(out _, out Vector3 camRight, out Vector3 camUp);

            switch (Culling)
            {
                case CullMode.None:
                    GL.Disable(EnableCap.CullFace);
                    break;
                case CullMode.Back:
                    GL.Enable(EnableCap.CullFace);
                    GL.CullFace(TriangleFace.Back);
                    break;
                case CullMode.Front:
                    GL.Enable(EnableCap.CullFace);
                    GL.CullFace(TriangleFace.Front);
                    break;
            }

            GpuMesh current = EnsureMeshUploaded(_currentStep);
            if (current != null && _meshShader != null)
            {
                // Solid mode uses lighting; Solid + Wireframe and Wireframe render unlit.
                // Shading is always flat; vertex colors are disabled.
                bool useLighting = (FillMode == RenderFillMode.Solid);

                _meshShader.Use();
                _meshShader.SetMatrix4("uModel", model);
                _meshShader.SetMatrix4("uView", view);
                _meshShader.SetMatrix4("uProjection", projection);
                _meshShader.SetVector3("uCameraPos", camPos);
                _meshShader.SetVector3("uCameraRight", camRight);
                _meshShader.SetVector3("uCameraUp", camUp);
                _meshShader.SetVector4("uBaseColor", 0.68f, 0.78f, 0.90f, 1.0f);
                _meshShader.SetInt("uUseLighting", useLighting ? 1 : 0);
                _meshShader.SetInt("uFlatShading", 1);

                if (FillMode == RenderFillMode.Solid || FillMode == RenderFillMode.SolidWireframe)
                {
                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
                    if (FillMode == RenderFillMode.SolidWireframe)
                    {
                        GL.Enable(EnableCap.PolygonOffsetFill);
                        GL.PolygonOffset(1.0f, 1.0f);
                    }
                    else
                    {
                        GL.Disable(EnableCap.PolygonOffsetFill);
                    }

                    _meshShader.SetInt("uUseOverrideColor", 0);
                    current.DrawTriangles();

                    if (FillMode == RenderFillMode.SolidWireframe)
                    {
                        GL.Disable(EnableCap.PolygonOffsetFill);
                        GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Line);
                        _meshShader.SetInt("uUseOverrideColor", 1);
                        _meshShader.SetVector4("uOverrideColor", 0.08f, 0.11f, 0.16f, 0.70f);
                        current.DrawTriangles();
                        GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
                    }
                }
                else if (FillMode == RenderFillMode.Wireframe)
                {
                    GL.Disable(EnableCap.PolygonOffsetFill);
                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Line);
                    _meshShader.SetInt("uUseOverrideColor", 1);
                    _meshShader.SetVector4("uOverrideColor", 0.78f, 0.88f, 1.0f, 1.0f);
                    current.DrawTriangles();
                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
                }

                if (ShowNormals && _lineShader != null)
                {
                    _lineShader.Use();
                    _lineShader.SetMatrix4("uModel", model);
                    _lineShader.SetMatrix4("uView", view);
                    _lineShader.SetMatrix4("uProjection", projection);
                    current.DrawNormals();
                }
            }

            SwapBuffers();
        }

        /// <summary>Captures the current framebuffer as a bitmap.</summary>
        public Bitmap CaptureScreenshot()
        {
            if (!_glReady || Width <= 0 || Height <= 0)
                return null;

            RenderScene();
            GL.Finish();

            int w = Width;
            int h = Height;
            var bmp = new Bitmap(w, h, DrawingPixelFormat.Format32bppArgb);
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, DrawingPixelFormat.Format32bppArgb);
            try
            {
                GL.PixelStore(PixelStoreParameter.PackAlignment, 4);
                GL.ReadPixels(0, 0, w, h, GLPixelFormat.Bgra, PixelType.UnsignedByte, data.Scan0);
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);
            return bmp;
        }

        private GpuMesh EnsureMeshUploaded(int index)
        {
            if (!_glReady || index < 0 || index >= _sourceMeshes.Length) return null;
            if (_gpuMeshes[index] == null && _sourceMeshes[index] != null)
                _gpuMeshes[index] = new GpuMesh(_sourceMeshes[index]);
            return _gpuMeshes[index];
        }

        private bool GetCurrentMeshStats(out int verts, out int tris)
        {
            verts = 0;
            tris = 0;
            if (_currentStep < 0 || _currentStep >= _sourceMeshes.Length || _sourceMeshes[_currentStep] == null)
                return false;

            verts = _sourceMeshes[_currentStep].points?.Length ?? 0;
            tris = _sourceMeshes[_currentStep].triangles?.Length ?? 0;
            return true;
        }

        // --- MOUSE INPUT ---

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            _lastMousePos = e.Location;

            if (Camera.Mode == CameraMode.Orbit && e.Button == MouseButtons.Left)
            {
                _isOrbiting = true;
            }
            else if (Camera.Mode == CameraMode.Free && e.Button == MouseButtons.Right)
            {
                _isFreeLooking = true;
                if (_manageIdleLoop) EnsureIdleLoopState();
                else CameraChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_isOrbiting && !_isFreeLooking) return;

            float dx = e.X - _lastMousePos.X;
            float dy = e.Y - _lastMousePos.Y;
            _lastMousePos = e.Location;

            if (_isOrbiting)
            {
                Camera.Orbit(dx, dy);
                Invalidate();
                CameraChanged?.Invoke(this, EventArgs.Empty);
            }
            else if (_isFreeLooking)
            {
                // Accumulate look delta; applied once per VSync frame alongside WSAD movement
                _pendingLookDx += dx;
                _pendingLookDy += dy;
                if (_manageIdleLoop) EnsureIdleLoopState();
                else CameraChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
                _isOrbiting = false;
            if (e.Button == MouseButtons.Right)
            {
                _isFreeLooking = false;
                if (_manageIdleLoop) EnsureIdleLoopState();
                else CameraChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Camera.Mode == CameraMode.Orbit)
            {
                Camera.Zoom(e.Delta / 120.0f);
                Invalidate();
                CameraChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // --- CLEANUP ---

        private void DisposeGpuMeshes()
        {
            if (_gpuMeshes == null) return;
            if (_glReady && IsHandleCreated && !IsDisposed) MakeCurrent();
            for (int i = 0; i < _gpuMeshes.Length; i++)
            {
                _gpuMeshes[i]?.Dispose();
                _gpuMeshes[i] = null;
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            CleanupGL();
            base.OnHandleDestroyed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_idleHooked)
                {
                    Application.Idle -= OnApplicationIdle;
                    _idleHooked = false;
                }
                CleanupGL();
            }
            base.Dispose(disposing);
        }

        private void CleanupGL()
        {
            if (!_glReady) return;
            if (IsHandleCreated && !IsDisposed)
                MakeCurrent();

            DisposeGpuMeshes();

            _meshShader?.Dispose();
            _meshShader = null;
            _lineShader?.Dispose();
            _lineShader = null;

            _glReady = false;
        }
    }
}
