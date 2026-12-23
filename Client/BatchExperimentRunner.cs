using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using Framework;

namespace Client
{
    /// <summary>
    /// Handles the execution of batch experiments on a collection of loaded models.
    /// Uses relative thresholds based on mesh bounding box to ensure consistent results across different model scales.
    /// </summary>
    public class BatchExperimentRunner
    {
        // --- DATA ---

        private readonly Dictionary<string, TriangleMesh> _meshes;
        private readonly string _baseOutputDirectory;

        /// <summary>
        /// Defines relative threshold factors for each adaptive criterion.
        /// The actual threshold used will be: Factor * ModelDiagonalLength.
        /// </summary>
        private readonly Dictionary<int, double[]> _adaptiveParams = new Dictionary<int, double[]>
        {
            // 0: Edge Length (Factors relative to model size)
            { 0, new double[] { 0.10, 0.075, 0.05, 0.025, 0.01, 0.005, 0.0025 } }, 
            
            // 1: Local Curvature (Laplacian magnitude also scales with size)
            { 1, new double[] { 0.10, 0.075, 0.05, 0.025, 0.01, 0.005, 0.0025 } }, 
            
            // 2: Approx Error (Euclidean distance factors)
            { 2, new double[] { 0.10, 0.075, 0.05, 0.025, 0.01, 0.005, 0.0025 } }
        };

        private readonly string[] _criteriaNames = { "EdgeLength", "Curvature", "ApproxError" };

        // --- CONSTRUCTOR ---

        /// <summary>
        /// Initializes the batch runner and cleans up the previous results directory.
        /// It automatically detects if running from Visual Studio or Deployment to target 'sem/Run/output'.
        /// </summary>
        /// <param name="meshes">The collection of models to process.</param>
        public BatchExperimentRunner(Dictionary<string, TriangleMesh> meshes)
        {
            _meshes = meshes;

            // --- PATH LOGIC ---
            string exePath = AppDomain.CurrentDomain.BaseDirectory;
            // Check if 'Run' folder exists 4 levels up - sem/code/Client/bin/Release -> sem/Run
            string devRunPath = Path.GetFullPath(Path.Combine(exePath, @"..\..\..\..\Run"));

            if (Directory.Exists(devRunPath))
            {
                _baseOutputDirectory = Path.Combine(devRunPath, "output");
            }
            else
            {
                _baseOutputDirectory = Path.Combine(exePath, "output");
            }

            if (Directory.Exists(_baseOutputDirectory))
                Directory.Delete(_baseOutputDirectory, true); // Cleanup previous results

            Directory.CreateDirectory(_baseOutputDirectory);
        }



        // --- PUBLIC API ---

        /// <summary>
        /// Executes all batch processes: Uniform, Adaptive, and Efficiency comparisons.
        /// </summary>
        public void RunAll()
        {
            Console.WriteLine("=== BATCH RUN STARTED (Relative Thresholds) ===");
            Console.WriteLine($"Output Directory: {_baseOutputDirectory}");

            try
            {
                //RunUniformBatch();
                //RunAdaptiveBatch();
                RunExperimentEfficiencyBatch();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CRITICAL BATCH ERROR]: {ex.Message}");
            }

            Console.WriteLine($"=== BATCH RUN FINISHED ===\nResults saved to: {_baseOutputDirectory}");
        }

        // --- HELPERS ---

        /// <summary>
        /// Calculates the length of the bounding box diagonal.
        /// Used to normalize thresholds.
        /// </summary>
        /// <param name="mesh">The input mesh.</param>
        /// <returns>The diagonal length.</returns>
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



        // --- ADAPTIVE EXPERIMENTS ---

        /// <summary>
        /// Runs adaptive subdivision experiments for all models, criteria, and thresholds.
        /// Generates OBJ files and summary reports.
        /// </summary>
        private void RunAdaptiveBatch()
        {
            Console.WriteLine("Processing Adaptive Subdivision...");
            Sqrt3AdaptiveSubdivider adaptive = new Sqrt3AdaptiveSubdivider();

            // Safety limit
            int maxIterSafe = 10;

            foreach (var criteriaEntry in _adaptiveParams)
            {
                int criteriaType = criteriaEntry.Key;
                double[] factors = criteriaEntry.Value; // Relative factors
                string criteriaName = _criteriaNames[criteriaType];

                Console.WriteLine($"  -> Criteria: {criteriaName}");

                string criterionDir = Path.Combine(_baseOutputDirectory, $"Adaptive_{criteriaName}");
                Directory.CreateDirectory(criterionDir);

                // Storage maps
                var resMaxErr = new Dictionary<string, List<double>>();
                var resAvgErr = new Dictionary<string, List<double>>();
                var resTris = new Dictionary<string, List<int>>();
                var resRatio = new Dictionary<string, List<double>>();
                var resTime = new Dictionary<string, List<double>>();

                // Headers
                List<string> headers = new List<string>();
                headers.Add("Original");
                headers.AddRange(factors.Select(f => $"{(f * 100):F2}%"));

                foreach (var kvp in _meshes)
                {
                    string modelName = kvp.Key;
                    Console.Write($"     Model: {modelName} ... ");

                    GC.Collect();

                    TriangleMesh meshBase = kvp.Value.DeepCopy();
                    meshBase.DetectSharpFeatures(60.0);

                    double diag = GetMeshDiagonal(meshBase);
                    int originalTris = meshBase.triangles.Length;

                    resMaxErr[modelName] = new List<double>();
                    resAvgErr[modelName] = new List<double>();
                    resTris[modelName] = new List<int>();
                    resRatio[modelName] = new List<double>();
                    resTime[modelName] = new List<double>();

                    // Original state data
                    try
                    {
                        var initErr = Experiments.CalculateGeometricErrors(meshBase);

                        resMaxErr[modelName].Add(initErr.MaxError);
                        resAvgErr[modelName].Add(initErr.AvgError);
                        resTris[modelName].Add(originalTris);
                        resRatio[modelName].Add(1.0);
                        resTime[modelName].Add(0.0);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Error Init]: {ex.Message}");
                        resMaxErr[modelName].Add(-1); resAvgErr[modelName].Add(-1);
                        resTris[modelName].Add(-1); resRatio[modelName].Add(-1); resTime[modelName].Add(-1);
                    }

                    // Loop through thresholds
                    foreach (double factor in factors)
                    {
                        double threshold = factor * diag;

                        try
                        {
                            Stopwatch sw = Stopwatch.StartNew();
                            TriangleMesh result = adaptive.Subdivide(meshBase, criteriaType, threshold, maxIterSafe);
                            sw.Stop();

                            var errors = Experiments.CalculateGeometricErrors(result);

                            resMaxErr[modelName].Add(errors.MaxError);
                            resAvgErr[modelName].Add(errors.AvgError);
                            resTris[modelName].Add(result.triangles.Length);
                            resRatio[modelName].Add((double)result.triangles.Length / originalTris);
                            resTime[modelName].Add(sw.Elapsed.TotalMilliseconds);

                            // Save Result OBJ
                            string objName = $"{modelName}_F{factor.ToString("F4", CultureInfo.InvariantCulture)}.obj";
                            SaveMeshToObj(result, Path.Combine(criterionDir, objName));
                        }
                        catch (Exception ex)
                        {
                            //Console.WriteLine($"[Error] {ex.Message}");
                            resMaxErr[modelName].Add(-1);
                            resAvgErr[modelName].Add(-1);
                            resTris[modelName].Add(-1);
                            resRatio[modelName].Add(-1);
                            resTime[modelName].Add(-1);
                        }
                    }
                    Console.WriteLine("Done.");
                }

                string reportPath = Path.Combine(criterionDir, $"Adaptive_{criteriaName}_Report.txt");
                GenerateAdaptiveReportFile(reportPath, criteriaName, headers, resMaxErr, resAvgErr, resTris, resRatio, resTime);
            }
        }



        // --- EFFICIENCY EXPERIMENT ---

        /// <summary>
        /// Compares Adaptive efficiency against Uniform baselines.
        /// </summary>
        private void RunExperimentEfficiencyBatch()
        {
            Console.WriteLine("Processing efficiency comparison experiment...");
            string exp3Dir = Path.Combine(_baseOutputDirectory, "EfficiencyComp");
            Directory.CreateDirectory(exp3Dir);
            string reportFile = Path.Combine(exp3Dir, "EfficiencyReport.txt");

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== Efficiency Comparison (Adaptive matching Uniform Error) ===");
            sb.AppendLine($"Run on: {DateTime.Now}");
            sb.AppendLine();

            foreach (var kvp in _meshes)
            {
                string modelName = kvp.Key;
                Console.WriteLine($"  -> Model: {modelName}");

                try
                {
                    TriangleMesh meshBase = kvp.Value.DeepCopy();
                    meshBase.DetectSharpFeatures(60.0);

                    var expResults = Experiments.RunEfficiencyComparison(meshBase);

                    sb.AppendLine(new string('=', 80));
                    sb.AppendLine($"Model: {modelName} (Diag: {GetMeshDiagonal(meshBase):F2})");
                    sb.AppendLine(new string('-', 80));
                    sb.AppendLine(string.Format("{0,-6} | {1,-10} | {2,-12} | {3,-10} | {4,-12} | {5,-8} | {6}",
                        "Level", "UniTris", "UniMaxErr", "AdpTris", "AdpMaxErr", "Ratio%", "Note"));
                    sb.AppendLine(new string('-', 80));

                    foreach (var r in expResults)
                    {
                        string note = r.Matched ? "" : "(!)";
                        sb.AppendLine(string.Format("{0,-6} | {1,-10} | {2,-12:F6} | {3,-10} | {4,-12:F6} | {5,-8:F1} | {6}",
                            r.Level, r.UniformTriangles, r.UniformMax,
                            r.AdaptiveTriangles, r.AdaptiveMax, r.RatioPercent, note));
                    }
                    sb.AppendLine();
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"Error for {modelName}: {ex.Message}");
                }
            }

            File.WriteAllText(reportFile, sb.ToString(), Encoding.UTF8);
        }



        // --- UNIFORM BATCH ---

        /// <summary>
        /// Runs uniform subdivision (levels 0 to 3) on all models.
        /// Includes safety checks to prevent Out Of Memory exceptions on large meshes.
        /// Now saves all tables into a single report file (stacked sections) instead of 4 separate files.
        /// </summary>
        private void RunUniformBatch()
        {
            Console.WriteLine("Processing Uniform Subdivision...");
            string uniformDir = Path.Combine(_baseOutputDirectory, "Uniform");
            Directory.CreateDirectory(uniformDir);

            var dataTris = new Dictionary<string, List<int>>();
            var dataMaxErr = new Dictionary<string, List<double>>();
            var dataAvgErr = new Dictionary<string, List<double>>();
            var dataTime = new Dictionary<string, List<double>>();

            int totalHalfSteps = 6; // 3 levels * 2 steps
            List<string> headers = new List<string> { "L0.0" };
            for (int i = 1; i <= totalHalfSteps; i++) headers.Add($"L{(i * 0.5):F1}");

            foreach (var kvp in _meshes)
            {
                string modelName = kvp.Key;
                GC.Collect();
                GC.WaitForPendingFinalizers();

                TriangleMesh current = kvp.Value.DeepCopy();
                current.DetectSharpFeatures(60.0);

                dataTris[modelName] = new List<int>();
                dataMaxErr[modelName] = new List<double>();
                dataAvgErr[modelName] = new List<double>();
                dataTime[modelName] = new List<double>();

                Sqrt3UniformSubdivider uniform = new Sqrt3UniformSubdivider();

                Console.WriteLine($"  -> Model: {modelName} (Start Tris: {current.triangles.Length})");

                // L0.0
                try
                {
                    var initErr = Experiments.CalculateGeometricErrors(current);
                    dataTris[modelName].Add(current.triangles.Length);
                    dataMaxErr[modelName].Add(initErr.MaxError);
                    dataAvgErr[modelName].Add(initErr.AvgError);
                    dataTime[modelName].Add(0.0);
                    SaveMeshToObj(current, Path.Combine(uniformDir, $"{modelName}_L0.0.obj"));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"     [Error Init]: {ex.Message}");
                }

                for (int step = 0; step < totalHalfSteps; step++)
                {
                    // SAFETY CHECK for huge meshes
                    if (current.triangles.Length > 1_500_000)
                    {
                        Console.WriteLine($"     [Skipping]: Triangle count {current.triangles.Length} too high for next step.");
                        dataTris[modelName].Add(-1);
                        dataMaxErr[modelName].Add(-1);
                        dataAvgErr[modelName].Add(-1);
                        dataTime[modelName].Add(-1);
                        continue;
                    }

                    try
                    {
                        Stopwatch sw = Stopwatch.StartNew();
                        bool isSecondHalf = (step % 2 != 0);

                        TriangleMesh nextMesh = uniform.Subdivide(current, enableBoundarySplit: isSecondHalf, performFlip: true);
                        sw.Stop();

                        current = null; // Release old memory

                        var err = Experiments.CalculateGeometricErrors(nextMesh);

                        dataTris[modelName].Add(nextMesh.triangles.Length);
                        dataMaxErr[modelName].Add(err.MaxError);
                        dataAvgErr[modelName].Add(err.AvgError);
                        dataTime[modelName].Add(sw.Elapsed.TotalMilliseconds);

                        SaveMeshToObj(nextMesh, Path.Combine(uniformDir, $"{modelName}_L{(step + 1) * 0.5:F1}.obj"));

                        current = nextMesh;
                        GC.Collect();
                    }
                    catch (OutOfMemoryException)
                    {
                        Console.WriteLine($"     [OOM Error]: System ran out of memory at step {step + 1}.");
                        current = null;
                        GC.Collect();
                        break;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"     [Error] Step {step}: {ex.Message}");
                        break;
                    }
                }
            }

            // Write single stacked report file containing all four tables
            string reportFile = Path.Combine(uniformDir, "Uniform_Report.txt");
            GenerateUniformReportFile(reportFile, headers, dataTris, dataMaxErr, dataAvgErr, dataTime);
        }


        // --- FILE I/O HELPERS ---

        /// <summary>
        /// Saves a tabular report of results to a text file.
        /// </summary>
        /// <typeparam name="T">The type of data being saved.</typeparam>
        /// <param name="filePath">The destination file path.</param>
        /// <param name="title">The title of the report.</param>
        /// <param name="colHeaders">List of column headers.</param>
        /// <param name="data">The data dictionary (Model Name -> Values).</param>
        private void SaveTable<T>(string filePath, string title, List<string> colHeaders, Dictionary<string, List<T>> data)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(title);
            sb.Append(string.Format("{0,-25} |", "Model"));
            foreach (var h in colHeaders) sb.Append(string.Format(" {0,-12} |", h));
            sb.AppendLine();
            sb.AppendLine(new string('-', 25 + colHeaders.Count * 15));

            foreach (var kvp in data)
            {
                sb.Append(string.Format("{0,-25} |", kvp.Key.Length > 24 ? kvp.Key.Substring(0, 21) + "..." : kvp.Key));
                foreach (var val in kvp.Value)
                {
                    string s = val.ToString();
                    if (val is double d) s = (d < 0) ? "Err" : d.ToString("F6");
                    sb.Append(string.Format(" {0,-12} |", s));
                }
                sb.AppendLine();
            }
            File.WriteAllText(filePath, sb.ToString());
        }

        /// <summary>
        /// Generates a combined detailed report for adaptive subdivision.
        /// </summary>
        /// <param name="filePath">Output file path.</param>
        /// <param name="criteria">The name of the criteria used.</param>
        /// <param name="headers">Column headers (factors).</param>
        /// <param name="max">Max error data.</param>
        /// <param name="avg">Average error data.</param>
        /// <param name="tris">Triangle count data.</param>
        /// <param name="ratio">Compression ratio data.</param>
        /// <param name="time">Execution time data.</param>
        private void GenerateAdaptiveReportFile(string filePath, string criteria, List<string> headers,
            Dictionary<string, List<double>> max, Dictionary<string, List<double>> avg,
            Dictionary<string, List<int>> tris, Dictionary<string, List<double>> ratio, Dictionary<string, List<double>> time)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== ADAPTIVE RESULTS: {criteria} (Relative Factors) ===");
            sb.AppendLine($"Factors: {string.Join(", ", headers)}");
            sb.AppendLine();

            Action<string, Dictionary<string, List<double>>> appendDouble = (name, d) =>
            {
                sb.AppendLine($"--- {name} ---");
                sb.Append(string.Format("{0,-20} |", "Model"));
                foreach (var h in headers) sb.Append(string.Format(" {0,-10} |", h));
                sb.AppendLine();
                foreach (var kv in d)
                {
                    sb.Append(string.Format("{0,-20} |", kv.Key));
                    foreach (var v in kv.Value) sb.Append(string.Format(" {0,-10:F6} |", v));
                    sb.AppendLine();
                }
                sb.AppendLine();
            };

            Action<string, Dictionary<string, List<int>>> appendInt = (name, d) =>
            {
                sb.AppendLine($"--- {name} ---");
                sb.Append(string.Format("{0,-20} |", "Model"));
                foreach (var h in headers) sb.Append(string.Format(" {0,-10} |", h));
                sb.AppendLine();
                foreach (var kv in d)
                {
                    sb.Append(string.Format("{0,-20} |", kv.Key));
                    foreach (var v in kv.Value) sb.Append(string.Format(" {0,-10} |", v));
                    sb.AppendLine();
                }
                sb.AppendLine();
            };

            appendDouble("MAX ERROR", max);
            appendDouble("AVG ERROR", avg);
            appendInt("TRIANGLE COUNT", tris);
            appendDouble("RATIO", ratio);
            appendDouble("TIME (ms)", time);

            File.WriteAllText(filePath, sb.ToString());
        }

        /// <summary>
        /// Generates a report file for Uniform subdivision
        /// </summary>
        private void GenerateUniformReportFile(string filePath, List<string> headers,
            Dictionary<string, List<int>> tris, Dictionary<string, List<double>> max,
            Dictionary<string, List<double>> avg, Dictionary<string, List<double>> time)
        {
            StringBuilder sb = new StringBuilder();

            // Header line with run info
            sb.AppendLine($"=== UNIFORM RESULTS (stacked tables) ===");
            sb.AppendLine($"Generated: {DateTime.Now}");
            sb.AppendLine();

            // Helper to append an integer table
            Action<string, Dictionary<string, List<int>>> appendInt = (title, d) =>
            {
                sb.AppendLine($"--- {title} ---");
                sb.Append(string.Format("{0,-25} |", "Model"));
                foreach (var h in headers) sb.Append(string.Format(" {0,-12} |", h));
                sb.AppendLine();
                sb.AppendLine(new string('-', 25 + headers.Count * 15));

                foreach (var kv in d)
                {
                    sb.Append(string.Format("{0,-25} |", kv.Key.Length > 24 ? kv.Key.Substring(0, 21) + "..." : kv.Key));
                    foreach (var v in kv.Value) sb.Append(string.Format(" {0,-12} |", v));
                    sb.AppendLine();
                }
                sb.AppendLine();
            };

            // Helper to append a double table
            Action<string, Dictionary<string, List<double>>> appendDouble = (title, d) =>
            {
                sb.AppendLine($"--- {title} ---");
                sb.Append(string.Format("{0,-25} |", "Model"));
                foreach (var h in headers) sb.Append(string.Format(" {0,-12} |", h));
                sb.AppendLine();
                sb.AppendLine(new string('-', 25 + headers.Count * 15));

                foreach (var kv in d)
                {
                    sb.Append(string.Format("{0,-25} |", kv.Key.Length > 24 ? kv.Key.Substring(0, 21) + "..." : kv.Key));
                    foreach (var v in kv.Value)
                    {
                        string s = (v < 0) ? "Err" : v.ToString("F6");
                        sb.Append(string.Format(" {0,-12} |", s));
                    }
                    sb.AppendLine();
                }
                sb.AppendLine();
            };

            appendInt("TRIANGLE COUNT", tris);
            appendDouble("MAX ERROR", max);
            appendDouble("AVG ERROR", avg);
            appendDouble("TIME (ms)", time);

            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
        }

        /// <summary>
        /// Writes the mesh data to an OBJ file format.
        /// </summary>
        /// <param name="mesh">The mesh to save.</param>
        /// <param name="filePath">The destination path.</param>
        private void SaveMeshToObj(TriangleMesh mesh, string filePath)
        {
            using (StreamWriter writer = new StreamWriter(filePath))
            {
                writer.WriteLine("# Batch Export");
                foreach (var p in mesh.points)
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "v {0} {1} {2}", p.X, p.Y, p.Z));
                foreach (var t in mesh.triangles)
                    writer.WriteLine($"f {t.V1 + 1} {t.V2 + 1} {t.V3 + 1}");
            }
        }
    }
}