using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Framework;
using OpenGLRenderer;

namespace Client
{
    /// <summary>
    /// Configuration Form for the Subdivision Application.
    /// Allows the user to select models, subdivision modes (Uniform/Adaptive), 
    /// parameters, and launch the visualization or experiments.
    /// </summary>
    public class ConfigForm : Form
    {
        // --- CONFIGURATION STRUCTS ---

        /// <summary>
        /// Struct to hold display and logic settings for a specific adaptive criteria.
        /// </summary>
        private struct CriteriaConfig
        {
            public int Min, Max, Default;
            public double Scale;
            public string Format;
            public CriteriaConfig(int min, int max, int def, double scale, string fmt) { Min = min; Max = max; Default = def; Scale = scale; Format = fmt; }
        }

        /// <summary>
        /// Configuration settings for the three adaptive criteria.
        /// Ranges are now conceptualized as percentages of the model diagonal
        /// </summary>
        private readonly Dictionary<int, CriteriaConfig> _criteriaSettings = new Dictionary<int, CriteriaConfig>()
        {
            { 0, new CriteriaConfig(1, 40, 4, 4.0, "F2") },
            { 1, new CriteriaConfig(1, 40, 4, 4.0, "F2") },
            { 2, new CriteriaConfig(1, 40, 2, 20.0, "F2") }
        };

        // --- UI CONTROLS ---
        private Dictionary<string, TriangleMesh> _meshes;
        private ComboBox cbModels, cbMode;
        private Panel pnlUniform, pnlAdaptive;
        private NumericUpDown nudIterations;
        private CheckBox chkShowIntermediate, chkShowSplitStep;
        private ComboBox cbCriteria;
        private TrackBar tbThreshold;
        private NumericUpDown nudThreshold;
        private Button btnRun;
        private Button btnBatch;

        private bool _isUpdating = false;

        /// <summary>
        /// Initializes the form with loaded meshes.
        /// </summary>
        /// <param name="meshes">Dictionary of loaded meshes.</param>
        public ConfigForm(Dictionary<string, TriangleMesh> meshes)
        {
            _meshes = meshes;
            InitializeComponent();
            UpdateVisibility();
            UpdateThresholdControls();
        }

        // --- UI INITIALIZATION ---

        /// <summary>
        /// Sets up the form layout and controls.
        /// </summary>
        private void InitializeComponent()
        {
            this.Text = "Subdivision Configuration";
            this.Size = new Size(400, 480);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;

            int padding = 15;
            int currentY = 15;

            // 1. Model Selection
            this.Controls.Add(new Label() { Text = "Select Model:", Location = new Point(padding, currentY), AutoSize = true, Font = new Font(this.Font, FontStyle.Bold) });
            currentY += 20;
            cbModels = new ComboBox() { Location = new Point(padding, currentY), Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var name in _meshes.Keys) cbModels.Items.Add(name);
            if (cbModels.Items.Count > 0) cbModels.SelectedIndex = 0;
            this.Controls.Add(cbModels);
            currentY += 35;

            // 2. Mode Selection
            this.Controls.Add(new Label() { Text = "Subdivision Mode:", Location = new Point(padding, currentY), AutoSize = true, Font = new Font(this.Font, FontStyle.Bold) });
            currentY += 20;
            cbMode = new ComboBox() { Location = new Point(padding, currentY), Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
            cbMode.Items.Add("Uniform Sqrt(3) Subdivision");
            cbMode.Items.Add("Adaptive Sqrt(3) Subdivision");
            cbMode.Items.Add("Uniform Loop Subdivision");
            cbMode.Items.Add("Adaptive Loop Subdivision");
            cbMode.SelectedIndex = 1;
            cbMode.SelectedIndexChanged += (s, e) => UpdateVisibility();
            this.Controls.Add(cbMode);
            currentY += 40;

            int panelY = currentY;
            int panelHeight = 130;

            // 3. Panel: Uniform Settings
            pnlUniform = new Panel() { Location = new Point(padding, panelY), Size = new Size(350, panelHeight), Visible = false };
            pnlUniform.BorderStyle = BorderStyle.FixedSingle;
            pnlUniform.Controls.Add(new Label() { Text = "Levels (Double Steps):", Location = new Point(10, 10), AutoSize = true });
            nudIterations = new NumericUpDown() { Location = new Point(10, 30), Width = 80, Minimum = 1, Maximum = 6, Value = 2 };
            pnlUniform.Controls.Add(nudIterations);
            chkShowIntermediate = new CheckBox() { Text = "Show Rotated Steps", Location = new Point(10, 60), AutoSize = true };
            chkShowIntermediate.CheckedChanged += ChkShowIntermediate_CheckedChanged;
            pnlUniform.Controls.Add(chkShowIntermediate);
            chkShowSplitStep = new CheckBox() { Text = "Show 'Split' Step", Location = new Point(150, 60), AutoSize = true, Enabled = false };
            pnlUniform.Controls.Add(chkShowSplitStep);
            this.Controls.Add(pnlUniform);

            // 4. Panel: Adaptive Settings
            pnlAdaptive = new Panel() { Location = new Point(padding, panelY), Size = new Size(350, panelHeight), Visible = true };
            pnlAdaptive.BorderStyle = BorderStyle.FixedSingle;
            pnlAdaptive.Controls.Add(new Label() { Text = "Criteria:", Location = new Point(10, 10), AutoSize = true });
            cbCriteria = new ComboBox() { Location = new Point(10, 28), Width = 325, DropDownStyle = ComboBoxStyle.DropDownList };
            cbCriteria.Items.Add("0: Edge Length");
            cbCriteria.Items.Add("1: Local Curvature");
            cbCriteria.Items.Add("2: Approximation Error");
            cbCriteria.SelectedIndex = 0;
            cbCriteria.SelectedIndexChanged += (s, e) => UpdateThresholdControls();
            pnlAdaptive.Controls.Add(cbCriteria);

            // Threshold Controls
            pnlAdaptive.Controls.Add(new Label() { Text = "Threshold (%):", Location = new Point(10, 60), AutoSize = true });

            nudThreshold = new NumericUpDown() { Location = new Point(270, 58), Width = 70, DecimalPlaces = 2, Increment = 0.01M };
            nudThreshold.ValueChanged += (s, e) => SyncNudToTrackBar();
            pnlAdaptive.Controls.Add(nudThreshold);

            tbThreshold = new TrackBar() { Location = new Point(5, 80), Width = 335, Height = 40, TickStyle = TickStyle.None };
            tbThreshold.Scroll += (s, e) => SyncTrackBarToNud();
            pnlAdaptive.Controls.Add(tbThreshold);

            this.Controls.Add(pnlAdaptive);

            // Set currentY after panels
            currentY = panelY + panelHeight + 15;

            // 5. Buttons
            btnRun = new Button() { Text = "Run Visualization", Location = new Point(padding, currentY), Width = 350, Height = 45, Font = new Font(this.Font, FontStyle.Bold), BackColor = Color.LightBlue };
            btnRun.Click += BtnRun_Click;
            this.Controls.Add(btnRun);
            currentY += 50;

            btnBatch = new Button() { Text = "Run Batch Experiments (All Models)", Location = new Point(padding, currentY), Width = 350, Height = 35 };
            btnBatch.Click += BtnBatch_Click;
            this.Controls.Add(btnBatch);
            currentY += 35;

            // Final resize
            this.ClientSize = new Size(385, currentY + 15);
        }

        // --- EVENT HANDLERS ---

        /// <summary>
        /// Toggles the availability of the split-step checkbox based on intermediate steps.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void ChkShowIntermediate_CheckedChanged(object sender, EventArgs e)
        {
            chkShowSplitStep.Enabled = chkShowIntermediate.Checked;
            if (!chkShowIntermediate.Checked) chkShowSplitStep.Checked = false;
        }

        /// <summary>
        /// Updates the visibility of configuration panels based on the selected mode.
        /// </summary>
        /// <summary>
        /// Updates the visibility of configuration panels based on the selected subdivision scheme and mode.
        /// </summary>
        private void UpdateVisibility()
        {
            int mode = cbMode.SelectedIndex;
            bool isSqrt3Uniform = (mode == 0);
            bool isAdaptive = (mode == 1 || mode == 3);
            bool isLoopUniform = (mode == 2);

            pnlUniform.Visible = isSqrt3Uniform || isLoopUniform;
            pnlAdaptive.Visible = isAdaptive;

            chkShowIntermediate.Visible = isSqrt3Uniform;
            chkShowSplitStep.Visible = isSqrt3Uniform;
        }

        /// <summary>
        /// Updates the min/max/tick values of the threshold slider based on selected criteria.
        /// </summary>
        private void UpdateThresholdControls()
        {
            if (!_criteriaSettings.ContainsKey(cbCriteria.SelectedIndex)) return;

            _isUpdating = true;
            CriteriaConfig cfg = _criteriaSettings[cbCriteria.SelectedIndex];

            tbThreshold.Minimum = cfg.Min;
            tbThreshold.Maximum = cfg.Max;
            tbThreshold.TickFrequency = (cfg.Max - cfg.Min) / 10;

            int defaultVal = Math.Max(cfg.Min, Math.Min(cfg.Max, cfg.Default));
            tbThreshold.Value = defaultVal;

            nudThreshold.Minimum = (decimal)(cfg.Min / cfg.Scale);
            nudThreshold.Maximum = (decimal)(cfg.Max / cfg.Scale);
            nudThreshold.Value = (decimal)(defaultVal / cfg.Scale);

            _isUpdating = false;
        }

        /// <summary>
        /// Synchronizes the numeric threshold control when the trackbar is moved.
        /// </summary>
        private void SyncTrackBarToNud()
        {
            if (_isUpdating) return;
            _isUpdating = true;

            CriteriaConfig cfg = _criteriaSettings[cbCriteria.SelectedIndex];
            nudThreshold.Value = (decimal)(tbThreshold.Value / cfg.Scale);

            _isUpdating = false;
        }

        /// <summary>
        /// Synchronizes the trackbar position when the numeric threshold value changes.
        /// </summary>
        private void SyncNudToTrackBar()
        {
            if (_isUpdating) return;
            _isUpdating = true;

            CriteriaConfig cfg = _criteriaSettings[cbCriteria.SelectedIndex];
            int tickValue = (int)Math.Round((double)nudThreshold.Value * cfg.Scale);

            if (tickValue < tbThreshold.Minimum) tickValue = tbThreshold.Minimum;
            if (tickValue > tbThreshold.Maximum) tickValue = tbThreshold.Maximum;

            tbThreshold.Value = tickValue;

            _isUpdating = false;
        }

        /// <summary>
        /// Handler for Batch Experiments.
        /// Instantiates BatchExperimentRunner to process all meshes.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void BtnBatch_Click(object sender, EventArgs e)
        {
            if (_meshes == null || _meshes.Count == 0)
            {
                MessageBox.Show("No models loaded to process.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var res = MessageBox.Show($"This will run all experiments on {_meshes.Count} models.\n" +
                                      "Uniform: 3 levels (6 steps).\n" +
                                      "Adaptive: All criteria with multiple relative thresholds.\n\n" +
                                      "It may take a significant amount of time and disk space.\n\n" +
                                      "Continue?",
                                      "Start Batch Run", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                this.Cursor = Cursors.WaitCursor;
                this.Enabled = false;

                try
                {
                    BatchExperimentRunner runner = new BatchExperimentRunner(_meshes);
                    runner.RunAll();
                    MessageBox.Show("Batch processing finished successfully.\nResults saved in 'BatchResults' folder.", "Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Critical Error during batch run: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    this.Cursor = Cursors.Default;
                    this.Enabled = true;
                }
            }
        }

        /// <summary>
        /// Calculates the bounding box diagonal length of a mesh.
        /// Helper used to convert percentage threshold to absolute units.
        /// </summary>
        /// <param name="mesh">The mesh to evaluate.</param>
        /// <returns>The diagonal length of the bounding box.</returns>
        private double GetMeshDiagonal(TriangleMesh mesh)
        {
            if (mesh.points == null || mesh.points.Length == 0) return 1.0;

            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

            foreach (var p in mesh.points)
            {
                if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
            }

            double dx = maxX - minX;
            double dy = maxY - minY;
            double dz = maxZ - minZ;

            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// Handler for the main visualization button.
        /// Prepares input parameters and delegates the execution to Experiments.cs.
        /// Then launches the renderer with the result.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void BtnRun_Click(object sender, EventArgs e)
        {
            if (cbModels.SelectedItem == null || !_meshes.ContainsKey(cbModels.SelectedItem.ToString())) return;

            // Prepare Initial State UI
            string selectedModelName = cbModels.SelectedItem.ToString();
            TriangleMesh meshOriginal = _meshes[selectedModelName].DeepCopy();
            meshOriginal.DetectSharpFeatures(60);

            this.Cursor = Cursors.WaitCursor;
            btnRun.Enabled = false;

            // Gather UI Parameters 
            int modeIdx = cbMode.SelectedIndex;
            bool isSqrt3Uniform = (modeIdx == 0);
            bool isLoopUniform = (modeIdx == 2);
            bool isLoopAdaptive = (modeIdx == 3);
            int uniLevels = (int)nudIterations.Value;
            bool showRotated = chkShowIntermediate.Checked;
            bool showSplit = chkShowSplitStep.Checked;

            int adpIdx = cbCriteria.SelectedIndex;
            string adpName = cbCriteria.SelectedItem.ToString();

            double percentage = (double)nudThreshold.Value;
            double factor = percentage / 100.0;

            // Compute Diagonal
            double diag = GetMeshDiagonal(meshOriginal);

            // Final Absolute Threshold passed to logic
            double adpAbsoluteThreshold = factor * diag;

            var task = System.Threading.Tasks.Task.Factory.StartNew<Tuple<List<TriangleMesh>, List<string>>>(() =>
            {
                List<string> labels;
                List<TriangleMesh> seq;
                if (isLoopUniform)
                {
                    seq = Experiments.RunLoopExperiment(
                        meshOriginal,
                        selectedModelName,
                        uniLevels,
                        out labels
                    );
                }
                else if (isLoopAdaptive)
                {
                    seq = Experiments.RunLoopAdaptiveExperiment(
                        meshOriginal,
                        selectedModelName,
                        adpIdx,
                        adpName,
                        adpAbsoluteThreshold,
                        out labels
                    );
                }
                else
                {
                    seq = Experiments.RunDetailedExperiment(
                        meshOriginal,
                        selectedModelName,
                        isSqrt3Uniform,
                        uniLevels,
                        showRotated,
                        showSplit,
                        adpIdx,
                        adpName,
                        adpAbsoluteThreshold,
                        out labels
                    );
                }
                return Tuple.Create(seq, labels);
            });

            task.ContinueWith(t =>
            {
                this.Cursor = Cursors.Default;
                btnRun.Enabled = true;

                if (t.IsFaulted)
                {
                    Exception ex = t.Exception;
                    while (ex is AggregateException && ex.InnerException != null) ex = ex.InnerException;
                    MessageBox.Show($"Error during experiment: {ex.Message}", "Computation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else
                {
                    List<TriangleMesh> meshSeq = t.Result.Item1;
                    List<string> stepLabels = t.Result.Item2;
                    foreach (var mesh in meshSeq) mesh.CompactForVisualization();

                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();

                    this.Hide();
                    try
                    {
                        using (OpenGLMeshRenderer renderer = new OpenGLMeshRenderer())
                        {
                            string schemeName = (isLoopUniform || isLoopAdaptive) ? "Loop Subdivision" : "Sqrt(3) Subdivision";
                            renderer.WindowTitle = $"{schemeName} — {selectedModelName}";
                            renderer.ShowRenderWindow(meshSeq.ToArray(), stepLabels.ToArray());
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Renderer Error: {ex.Message}", "Visualizer Crash", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    finally
                    {
                        this.Show();
                        this.Activate();
                    }
                }
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}