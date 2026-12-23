using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Framework;

namespace OpenGLRenderer
{
    /// <summary>
    /// Dual-viewport OpenGL comparison window displaying two subdivision schemes side-by-side
    /// with a shared, synchronized Orbit/Free-fly camera and unified rendering controls.
    /// </summary>
    public sealed class ComparisonViewerForm : Form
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

        // --- FIELDS & UI CONTROLS ---

        private readonly string _leftTitle;
        private readonly string _rightTitle;
        private readonly string[] _leftLabels;
        private readonly string[] _rightLabels;
        private readonly string _comparisonSummary;

        private readonly OrbitCamera _sharedCamera = new OrbitCamera();
        private readonly GLViewportControl _leftViewport;
        private readonly GLViewportControl _rightViewport;

        private ToolStrip _toolStrip;
        private ToolStripComboBox _cbStep;
        private ToolStripButton _btnPrev;
        private ToolStripButton _btnNext;
        private ToolStripButton _btnFillMode;
        private ToolStripButton _btnNormals;
        private ToolStripButton _btnCull;
        private ToolStripButton _btnCameraMode;
        private ToolStripButton _btnScreenshot;

        private Label _lblLeftHeader;
        private Label _lblRightHeader;
        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _lblSummary;

        private bool _isSyncingUi;
        private bool _keyW, _keyS, _keyA, _keyD;
        private bool _idleHooked;
        private readonly Stopwatch _frameStopwatch = new Stopwatch();

        // --- CONSTRUCTOR ---

        /// <summary>Initializes the dual-viewport comparison window for two aligned mesh sequences.</summary>
        public ComparisonViewerForm(
            TriangleMesh[] leftMeshes,
            string[] leftLabels,
            string leftTitle,
            TriangleMesh[] rightMeshes,
            string[] rightLabels,
            string rightTitle,
            string comparisonSummary = null,
            int initialStepIndex = 0,
            Color? backgroundColor = null,
            string title = null)
        {
            TriangleMesh[] safeLeft = leftMeshes ?? Array.Empty<TriangleMesh>();
            TriangleMesh[] safeRight = rightMeshes ?? Array.Empty<TriangleMesh>();

            _leftTitle = string.IsNullOrWhiteSpace(leftTitle) ? "Sqrt(3) Subdivision" : leftTitle;
            _rightTitle = string.IsNullOrWhiteSpace(rightTitle) ? "Loop Subdivision" : rightTitle;
            _leftLabels = BuildStepLabels(safeLeft.Length, leftLabels);
            _rightLabels = BuildStepLabels(safeRight.Length, rightLabels);
            _comparisonSummary = comparisonSummary ?? string.Empty;

            Text = string.IsNullOrWhiteSpace(title) ? "Subdivision Comparison — OpenGL Viewer" : title;
            Size = new Size(1520, 860);
            MinimumSize = new Size(920, 540);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 28, 36);
            KeyPreview = true;

            Color clearColor = backgroundColor ?? Color.FromArgb(36, 41, 51);

            // Both viewports share one OrbitCamera; left paces VSync while right swaps immediately
            _leftViewport = new GLViewportControl(_sharedCamera, enableVSync: true, manageIdleLoop: false, autoFrameCamera: true)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                ClearColorValue = clearColor
            };

            _rightViewport = new GLViewportControl(_sharedCamera, enableVSync: false, manageIdleLoop: false, autoFrameCamera: false)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                ClearColorValue = clearColor
            };

            BuildToolbar();
            BuildStatusBar();
            TableLayoutPanel viewportGrid = BuildViewportGrid();

            Controls.Add(viewportGrid);
            Controls.Add(_toolStrip);
            Controls.Add(_statusStrip);

            _leftViewport.StepChanged += (s, e) => SyncUiFromViewports();
            _rightViewport.StepChanged += (s, e) => SyncUiFromViewports();
            _leftViewport.CameraChanged += OnViewportCameraChanged;
            _rightViewport.CameraChanged += OnViewportCameraChanged;

            _leftViewport.SetMeshes(safeLeft);
            _rightViewport.SetMeshes(safeRight);

            SetBothSteps(initialStepIndex);
            SyncUiFromViewports();
        }

        // --- UI INITIALIZATION ---

        private static string[] BuildStepLabels(int count, string[] provided)
        {
            string[] labels = new string[count];
            for (int i = 0; i < count; i++)
            {
                if (provided != null && i < provided.Length && !string.IsNullOrWhiteSpace(provided[i]))
                    labels[i] = provided[i];
                else
                    labels[i] = i == 0 ? "Original" : $"Step {i}";
            }
            return labels;
        }

        /// <summary>Builds the side-by-side layout with per-scheme headers and OpenGL viewports.</summary>
        private TableLayoutPanel BuildViewportGrid()
        {
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 2,
                BackColor = Color.FromArgb(22, 26, 34),
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 3f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _lblLeftHeader = CreatePaneHeader();
            _lblRightHeader = CreatePaneHeader();

            var dividerTop = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(62, 70, 86), Margin = new Padding(0) };
            var dividerBottom = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(62, 70, 86), Margin = new Padding(0) };

            grid.Controls.Add(_lblLeftHeader, 0, 0);
            grid.Controls.Add(dividerTop, 1, 0);
            grid.Controls.Add(_lblRightHeader, 2, 0);

            grid.Controls.Add(_leftViewport, 0, 1);
            grid.Controls.Add(dividerBottom, 1, 1);
            grid.Controls.Add(_rightViewport, 2, 1);

            return grid;
        }

        private static Label CreatePaneHeader()
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(34, 39, 49),
                ForeColor = Color.WhiteSmoke,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Margin = new Padding(0),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
        }

        /// <summary>Builds the shared top toolbar controls.</summary>
        private void BuildToolbar()
        {
            _toolStrip = new ToolStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                RenderMode = ToolStripRenderMode.System,
                BackColor = Color.FromArgb(42, 47, 58),
                ForeColor = Color.WhiteSmoke,
                Padding = new Padding(6, 3, 6, 3)
            };

            int totalSteps = Math.Max(_leftLabels.Length, _rightLabels.Length);
            _cbStep = new ToolStripComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 240,
                ToolTipText = "Select paired comparison step"
            };
            for (int i = 0; i < totalSteps; i++)
            {
                string l = (i < _leftLabels.Length) ? _leftLabels[i] : _leftLabels[^1];
                string r = (i < _rightLabels.Length) ? _rightLabels[i] : _rightLabels[^1];
                string label = string.Equals(l, r, StringComparison.Ordinal) ? l : $"{l}  vs  {r}";
                _cbStep.Items.Add($"{i + 1}/{totalSteps}: {label}");
            }
            if (_cbStep.Items.Count > 0) _cbStep.SelectedIndex = 0;
            _cbStep.SelectedIndexChanged += (s, e) =>
            {
                if (_isSyncingUi || _cbStep.SelectedIndex < 0) return;
                SetBothSteps(_cbStep.SelectedIndex);
                _leftViewport.Focus();
            };

            _btnPrev = MakeButton("<", "Previous step", (s, e) =>
            {
                SetBothSteps(GetActiveStepIndex() - 1);
                _leftViewport.Focus();
            });
            _btnNext = MakeButton(">", "Next step", (s, e) =>
            {
                SetBothSteps(GetActiveStepIndex() + 1);
                _leftViewport.Focus();
            });

            _btnFillMode = MakeButton("Mode: Solid + Wire", "Cycle render mode", (s, e) =>
            {
                CycleFillMode();
                _leftViewport.Focus();
            });

            _btnNormals = MakeToggleButton("Normals", "Toggle vertex normal vectors", _leftViewport.ShowNormals, () =>
            {
                bool next = !_leftViewport.ShowNormals;
                _leftViewport.ShowNormals = next;
                _rightViewport.ShowNormals = next;
                SyncUiFromViewports();
                InvalidateBoth();
                _leftViewport.Focus();
            });

            _btnCull = MakeButton("Cull: None", "Cycle backface culling", (s, e) =>
            {
                CycleCulling();
                _leftViewport.Focus();
            });

            _btnCameraMode = MakeButton("Camera: Orbit", "Switch between Orbit (LMB) and Free (WSAD + RMB)", (s, e) =>
            {
                CameraMode nextMode = (_sharedCamera.Mode == CameraMode.Orbit)
                    ? CameraMode.Free
                    : CameraMode.Orbit;
                SetBothCameraModes(nextMode);
                SyncUiFromViewports();
                _leftViewport.Focus();
            });

            _btnScreenshot = MakeButton("Screenshot", "Save side-by-side PNG screenshot", (s, e) =>
            {
                SaveComparisonScreenshot();
                _leftViewport.Focus();
            });
            _btnScreenshot.Alignment = ToolStripItemAlignment.Right;

            _toolStrip.Items.AddRange(new ToolStripItem[]
            {
                _cbStep,
                _btnPrev,
                _btnNext,
                new ToolStripSeparator(),
                _btnFillMode,
                new ToolStripSeparator(),
                _btnNormals,
                new ToolStripSeparator(),
                _btnCull,
                new ToolStripSeparator(),
                _btnCameraMode,
                _btnScreenshot
            });
        }

        private static ToolStripButton MakeButton(string text, string tooltip, EventHandler onClick)
        {
            var btn = new ToolStripButton(text)
            {
                ToolTipText = tooltip,
                ForeColor = Color.WhiteSmoke,
                DisplayStyle = ToolStripItemDisplayStyle.Text
            };
            btn.Click += onClick;
            return btn;
        }

        private static ToolStripButton MakeToggleButton(string text, string tooltip, bool initialState, Action onToggle)
        {
            var btn = new ToolStripButton(text)
            {
                ToolTipText = tooltip,
                ForeColor = Color.WhiteSmoke,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Checked = initialState
            };
            btn.Click += (s, e) => onToggle();
            return btn;
        }

        /// <summary>Builds the bottom status bar displaying numerical comparison metrics.</summary>
        private void BuildStatusBar()
        {
            _statusStrip = new StatusStrip
            {
                Dock = DockStyle.Bottom,
                BackColor = Color.FromArgb(32, 36, 46),
                ForeColor = Color.Gainsboro,
                SizingGrip = true
            };

            _lblSummary = new ToolStripStatusLabel
            {
                Spring = false,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.WhiteSmoke,
                Text = _comparisonSummary
            };

            _statusStrip.Items.Add(_lblSummary);
        }

        // --- SYNCHRONIZED CAMERA & IDLE RENDER LOOP ---

        private void OnViewportCameraChanged(object sender, EventArgs e)
        {
            if (_sharedCamera.Mode == CameraMode.Orbit)
            {
                // Repaint the sibling immediately so both viewports stay locked together
                if (ReferenceEquals(sender, _leftViewport))
                    _rightViewport.Invalidate();
                else
                    _leftViewport.Invalidate();
            }
            else
            {
                EnsureIdleLoopState();
            }
        }

        private bool NeedsContinuousLoop()
        {
            if (IsDisposed || !Visible) return false;
            if (_sharedCamera.Mode != CameraMode.Free) return false;
            if (!_leftViewport.IsGLReady && !_rightViewport.IsGLReady) return false;

            return _keyW || _keyS || _keyA || _keyD ||
                   _leftViewport.IsFreeLooking || _rightViewport.IsFreeLooking ||
                   _leftViewport.HasPendingFreeLook || _rightViewport.HasPendingFreeLook;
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

        /// <summary>VSync-paced loop applying WSAD movement and RMB look to the shared camera and both viewports.</summary>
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

                _leftViewport.ConsumePendingFreeLook(out float ldx, out float ldy);
                _rightViewport.ConsumePendingFreeLook(out float rdx, out float rdy);
                float dx = ldx + rdx;
                float dy = ldy + rdy;

                bool changed = false;
                if (dx != 0f || dy != 0f)
                {
                    _sharedCamera.FreeLook(dx, dy);
                    changed = true;
                }

                float forward = (_keyW ? 1f : 0f) - (_keyS ? 1f : 0f);
                float right = (_keyD ? 1f : 0f) - (_keyA ? 1f : 0f);
                if ((forward != 0f || right != 0f) && dt > 0f)
                {
                    _sharedCamera.MoveFree(forward, right, dt);
                    changed = true;
                }

                if (changed)
                {
                    _leftViewport.RenderScene();
                    _rightViewport.RenderScene();
                }
                else
                {
                    break;
                }
            }

            if (!NeedsContinuousLoop())
                EnsureIdleLoopState();
        }

        // --- UI ACTIONS ---

        private int GetActiveStepIndex()
        {
            return _leftViewport.CurrentStepIndex;
        }

        private void SetBothSteps(int index)
        {
            int maxStep = Math.Max(_leftViewport.StepCount, _rightViewport.StepCount) - 1;
            if (maxStep < 0) return;

            int clamped = Math.Clamp(index, 0, maxStep);
            if (_leftViewport.StepCount > 0)
                _leftViewport.SetStep(Math.Min(clamped, _leftViewport.StepCount - 1));
            if (_rightViewport.StepCount > 0)
                _rightViewport.SetStep(Math.Min(clamped, _rightViewport.StepCount - 1));

            SyncUiFromViewports();
        }

        private void SetBothCameraModes(CameraMode mode)
        {
            ClearMovementKeys();
            _leftViewport.SetCameraMode(mode);
            _rightViewport.SetCameraMode(mode);
            EnsureIdleLoopState();
            InvalidateBoth();
        }

        private void InvalidateBoth()
        {
            _leftViewport.Invalidate();
            _rightViewport.Invalidate();
        }

        private static string FormatFillMode(RenderFillMode mode)
        {
            switch (mode)
            {
                case RenderFillMode.SolidWireframe: return "Mode: Solid + Wire";
                case RenderFillMode.Solid: return "Mode: Solid";
                case RenderFillMode.Wireframe: return "Mode: Wireframe";
                default: return "Mode: Solid + Wire";
            }
        }

        /// <summary>Updates toolbar labels and per-pane headers from both viewports.</summary>
        private void SyncUiFromViewports()
        {
            _isSyncingUi = true;
            try
            {
                int total = Math.Max(_leftViewport.StepCount, _rightViewport.StepCount);
                int step = _leftViewport.CurrentStepIndex;

                if (step >= 0 && step < _cbStep.Items.Count)
                    _cbStep.SelectedIndex = step;

                _btnPrev.Enabled = total > 1 && step > 0;
                _btnNext.Enabled = total > 1 && step < total - 1;

                _btnFillMode.Text = FormatFillMode(_leftViewport.FillMode);
                _btnNormals.Checked = _leftViewport.ShowNormals;
                _btnCull.Text = $"Cull: {_leftViewport.Culling}";
                _btnCameraMode.Text = _sharedCamera.Mode == CameraMode.Orbit
                    ? "Camera: Orbit"
                    : "Camera: Free";

                string leftLabel = (_leftViewport.CurrentStepIndex >= 0 && _leftViewport.CurrentStepIndex < _leftLabels.Length)
                    ? _leftLabels[_leftViewport.CurrentStepIndex]
                    : "-";
                string rightLabel = (_rightViewport.CurrentStepIndex >= 0 && _rightViewport.CurrentStepIndex < _rightLabels.Length)
                    ? _rightLabels[_rightViewport.CurrentStepIndex]
                    : "-";

                _lblLeftHeader.Text = $"{_leftTitle}  —  {leftLabel}   |   Verts: {_leftViewport.CurrentVertexCount:N0}   |   Tris: {_leftViewport.CurrentTriangleCount:N0}";
                _lblRightHeader.Text = $"{_rightTitle}  —  {rightLabel}   |   Verts: {_rightViewport.CurrentVertexCount:N0}   |   Tris: {_rightViewport.CurrentTriangleCount:N0}";

                if (!string.IsNullOrEmpty(_comparisonSummary))
                {
                    _lblSummary.Text = _comparisonSummary;
                }
                else
                {
                    _lblSummary.Text = $"Step {step + 1}/{total}   |   Left Tris: {_leftViewport.CurrentTriangleCount:N0}   |   Right Tris: {_rightViewport.CurrentTriangleCount:N0}";
                }
            }
            finally
            {
                _isSyncingUi = false;
            }
        }

        private void CycleFillMode()
        {
            RenderFillMode next = (RenderFillMode)(((int)_leftViewport.FillMode + 1) % 3);
            _leftViewport.FillMode = next;
            _rightViewport.FillMode = next;
            SyncUiFromViewports();
            InvalidateBoth();
        }

        private void CycleCulling()
        {
            CullMode next = (CullMode)(((int)_leftViewport.Culling + 1) % 3);
            _leftViewport.Culling = next;
            _rightViewport.Culling = next;
            SyncUiFromViewports();
            InvalidateBoth();
        }

        /// <summary>Captures both viewports and saves them stitched side-by-side.</summary>
        private void SaveComparisonScreenshot()
        {
            using (Bitmap leftBmp = _leftViewport.CaptureScreenshot())
            using (Bitmap rightBmp = _rightViewport.CaptureScreenshot())
            {
                if (leftBmp == null && rightBmp == null) return;

                const int dividerWidth = 4;
                int w = (leftBmp?.Width ?? 0) + (rightBmp?.Width ?? 0) + ((leftBmp != null && rightBmp != null) ? dividerWidth : 0);
                int h = Math.Max(leftBmp?.Height ?? 0, rightBmp?.Height ?? 0);
                if (w <= 0 || h <= 0) return;

                using (var combined = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(combined))
                {
                    g.Clear(Color.FromArgb(62, 70, 86));
                    int x = 0;
                    if (leftBmp != null)
                    {
                        g.DrawImage(leftBmp, x, 0);
                        x += leftBmp.Width + dividerWidth;
                    }
                    if (rightBmp != null)
                    {
                        g.DrawImage(rightBmp, x, 0);
                    }

                    using (var sfd = new SaveFileDialog())
                    {
                        sfd.Filter = "PNG Image (*.png)|*.png|Bitmap Image (*.bmp)|*.bmp";
                        sfd.DefaultExt = "png";
                        sfd.FileName = $"comparison_step_{GetActiveStepIndex() + 1}.png";
                        if (sfd.ShowDialog(this) == DialogResult.OK)
                        {
                            ImageFormat fmt = Path.GetExtension(sfd.FileName).Equals(".bmp", StringComparison.OrdinalIgnoreCase)
                                ? ImageFormat.Bmp
                                : ImageFormat.Png;
                            combined.Save(sfd.FileName, fmt);
                        }
                    }
                }
            }
        }

        // --- FREE-CAMERA INPUT & CLEANUP ---

        private bool HandleFreeMoveKey(Keys keyCode, bool isDown)
        {
            if (_sharedCamera.Mode != CameraMode.Free)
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

        private void ClearMovementKeys()
        {
            _keyW = _keyS = _keyA = _keyD = false;
            _leftViewport.ClearMovementKeys();
            _rightViewport.ClearMovementKeys();
            EnsureIdleLoopState();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (HandleFreeMoveKey(e.KeyCode, isDown: true))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (HandleFreeMoveKey(e.KeyCode, isDown: false))
            {
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            ClearMovementKeys();
            base.OnDeactivate(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _idleHooked)
            {
                Application.Idle -= OnApplicationIdle;
                _idleHooked = false;
            }
            base.Dispose(disposing);
        }
    }
}
