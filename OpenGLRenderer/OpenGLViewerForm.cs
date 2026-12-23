using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Framework;

namespace OpenGLRenderer
{
    /// <summary>
    /// Interactive OpenGL 3D viewer window with toolbar controls, status bar,
    /// step navigation, rendering modes, and Orbit/Free camera switching.
    /// </summary>
    public sealed class OpenGLViewerForm : Form
    {
        // --- FIELDS & UI CONTROLS ---

        private readonly TriangleMesh[] _meshes;
        private readonly string[] _stepLabels;
        private readonly GLViewportControl _viewport;

        private ToolStrip _toolStrip;
        private ToolStripComboBox _cbStep;
        private ToolStripButton _btnPrev;
        private ToolStripButton _btnNext;
        private ToolStripButton _btnFillMode;
        private ToolStripButton _btnNormals;
        private ToolStripButton _btnCull;
        private ToolStripButton _btnCameraMode;
        private ToolStripButton _btnScreenshot;

        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _lblStepStats;

        private bool _isSyncingUi;

        // --- CONSTRUCTOR ---

        /// <summary>Initializes the viewer window for a mesh sequence.</summary>
        public OpenGLViewerForm(
            TriangleMesh[] meshes,
            string[] stepLabels = null,
            Color? backgroundColor = null,
            string title = null)
        {
            _meshes = meshes ?? Array.Empty<TriangleMesh>();
            _stepLabels = BuildStepLabels(_meshes.Length, stepLabels);

            Text = string.IsNullOrWhiteSpace(title) ? "Sqrt(3) Subdivision — OpenGL Viewer" : title;
            Size = new Size(1280, 800);
            MinimumSize = new Size(720, 480);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(28, 32, 40);
            KeyPreview = true;

            _viewport = new GLViewportControl
            {
                Dock = DockStyle.Fill,
                ClearColorValue = backgroundColor ?? Color.FromArgb(36, 41, 51)
            };

            BuildToolbar();
            BuildStatusBar();

            Controls.Add(_viewport);
            Controls.Add(_toolStrip);
            Controls.Add(_statusStrip);

            _viewport.StepChanged += (s, e) => SyncUiFromViewport();

            _viewport.SetMeshes(_meshes);
            SyncUiFromViewport();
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

        /// <summary>Builds the top toolbar controls.</summary>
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

            _cbStep = new ToolStripComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 175,
                ToolTipText = "Select subdivision step"
            };
            for (int i = 0; i < _stepLabels.Length; i++)
                _cbStep.Items.Add($"{i + 1}/{_stepLabels.Length}: {_stepLabels[i]}");
            if (_cbStep.Items.Count > 0) _cbStep.SelectedIndex = 0;
            _cbStep.SelectedIndexChanged += (s, e) =>
            {
                if (_isSyncingUi || _cbStep.SelectedIndex < 0) return;
                _viewport.SetStep(_cbStep.SelectedIndex);
                _viewport.Focus();
            };

            _btnPrev = MakeButton("<", "Previous subdivision step", (s, e) =>
            {
                _viewport.PreviousStep();
                _viewport.Focus();
            });
            _btnNext = MakeButton(">", "Next subdivision step", (s, e) =>
            {
                _viewport.NextStep();
                _viewport.Focus();
            });

            _btnFillMode = MakeButton("Mode: Solid + Wire", "Cycle render mode", (s, e) =>
            {
                CycleFillMode();
                _viewport.Focus();
            });

            _btnNormals = MakeToggleButton("Normals", "Toggle vertex normal vectors", _viewport.ShowNormals, () =>
            {
                _viewport.ShowNormals = !_viewport.ShowNormals;
                SyncUiFromViewport();
                _viewport.Invalidate();
                _viewport.Focus();
            });

            _btnCull = MakeButton("Cull: None", "Cycle backface culling", (s, e) =>
            {
                CycleCulling();
                _viewport.Focus();
            });

            _btnCameraMode = MakeButton("Camera: Orbit", "Switch between Orbit (LMB) and Free (WSAD + RMB)", (s, e) =>
            {
                CameraMode nextMode = (_viewport.Camera.Mode == CameraMode.Orbit)
                    ? CameraMode.Free
                    : CameraMode.Orbit;
                _viewport.SetCameraMode(nextMode);
                SyncUiFromViewport();
                _viewport.Focus();
            });

            _btnScreenshot = MakeButton("Screenshot", "Save PNG screenshot", (s, e) =>
            {
                SaveScreenshot();
                _viewport.Focus();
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

        /// <summary>Builds the bottom status bar.</summary>
        private void BuildStatusBar()
        {
            _statusStrip = new StatusStrip
            {
                Dock = DockStyle.Bottom,
                BackColor = Color.FromArgb(32, 36, 46),
                ForeColor = Color.Gainsboro,
                SizingGrip = true
            };

            _lblStepStats = new ToolStripStatusLabel
            {
                Spring = false,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.WhiteSmoke
            };

            _statusStrip.Items.Add(_lblStepStats);
        }

        // --- UI ACTIONS ---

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

        /// <summary>Updates toolbar labels and status bar counts from the viewport.</summary>
        private void SyncUiFromViewport()
        {
            _isSyncingUi = true;
            try
            {
                int step = _viewport.CurrentStepIndex;
                int total = _viewport.StepCount;

                if (step >= 0 && step < _cbStep.Items.Count)
                    _cbStep.SelectedIndex = step;

                _btnPrev.Enabled = total > 1 && step > 0;
                _btnNext.Enabled = total > 1 && step < total - 1;

                _btnFillMode.Text = FormatFillMode(_viewport.FillMode);
                _btnNormals.Checked = _viewport.ShowNormals;
                _btnCull.Text = $"Cull: {_viewport.Culling}";
                _btnCameraMode.Text = _viewport.Camera.Mode == CameraMode.Orbit
                    ? "Camera: Orbit"
                    : "Camera: Free";

                string label = (step >= 0 && step < _stepLabels.Length) ? _stepLabels[step] : "-";
                _lblStepStats.Text = total > 0
                    ? $"Step {step + 1}/{total} ({label})   |   Verts: {_viewport.CurrentVertexCount:N0}   |   Tris: {_viewport.CurrentTriangleCount:N0}"
                    : "No mesh loaded";
            }
            finally
            {
                _isSyncingUi = false;
            }
        }

        private void CycleFillMode()
        {
            int next = ((int)_viewport.FillMode + 1) % 3;
            _viewport.FillMode = (RenderFillMode)next;
            SyncUiFromViewport();
            _viewport.Invalidate();
        }

        private void CycleCulling()
        {
            int next = ((int)_viewport.Culling + 1) % 3;
            _viewport.Culling = (CullMode)next;
            SyncUiFromViewport();
            _viewport.Invalidate();
        }

        /// <summary>Saves a screenshot of the current viewport frame.</summary>
        private void SaveScreenshot()
        {
            using (Bitmap bmp = _viewport.CaptureScreenshot())
            {
                if (bmp == null) return;

                using (var sfd = new SaveFileDialog())
                {
                    sfd.Filter = "PNG Image (*.png)|*.png|Bitmap Image (*.bmp)|*.bmp";
                    sfd.DefaultExt = "png";
                    sfd.FileName = $"subdiv_step_{_viewport.CurrentStepIndex + 1}.png";
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        ImageFormat fmt = Path.GetExtension(sfd.FileName).Equals(".bmp", StringComparison.OrdinalIgnoreCase)
                            ? ImageFormat.Bmp
                            : ImageFormat.Png;
                        bmp.Save(sfd.FileName, fmt);
                    }
                }
            }
        }

        // --- FREE-CAMERA INPUT ---

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_viewport.HandleFreeMoveKey(e.KeyCode, isDown: true))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (_viewport.HandleFreeMoveKey(e.KeyCode, isDown: false))
            {
                e.Handled = true;
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            _viewport.ClearMovementKeys();
            base.OnDeactivate(e);
        }
    }
}
