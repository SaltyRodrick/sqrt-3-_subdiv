using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Framework;

namespace Client
{
    /// <summary>
    /// Runs comparative batch benchmarks between √3 and Loop subdivision across all loaded models:
    /// uniform matched-triangle comparison, adaptive matched-triangle comparison across all criteria,
    /// and adaptive-vs-uniform efficiency for both schemes.
    /// </summary>
    public class BatchExperimentRunner
    {
        // --- DATA ---

        private const int MaxUniformBatchTriangles = 250_000;

        private readonly Dictionary<string, TriangleMesh> _meshes;
        private readonly string _baseOutputDirectory;

        /// <summary>
        /// Adaptive test parameters per criterion index:
        /// 0 = EdgeLength (fraction of bounding diagonal),
        /// 1 = ApproxError (fraction of bounding diagonal),
        /// 2 = Curvature (angle in degrees, converted to radians).
        /// </summary>
        private readonly Dictionary<int, double[]> _adaptiveParams = new Dictionary<int, double[]>
        {
            { 0, new double[] { 0.10, 0.05, 0.025, 0.01 } },
            { 1, new double[] { 0.005, 0.002, 0.001, 0.0005 } },
            { 2, new double[] { 15.0, 8.0, 4.0, 2.0 } }
        };

        private readonly string[] _criteriaNames = { "EdgeLength", "ApproxError", "Curvature" };

        private sealed class ModelReferences
        {
            public TriangleMesh BaseMesh;
            public ReferenceSurface OriginalRef;
            public ReferenceSurface Sqrt3Ref;
            public ReferenceSurface LoopRef;
        }

        private readonly Dictionary<string, ModelReferences> _modelRefs = new Dictionary<string, ModelReferences>();

        public string OutputDirectory => _baseOutputDirectory;

        // --- CONSTRUCTOR ---

        /// <summary>Initializes the batch runner and prepares a clean output directory.</summary>
        public BatchExperimentRunner(Dictionary<string, TriangleMesh> meshes)
        {
            _meshes = meshes;

            string exePath = AppDomain.CurrentDomain.BaseDirectory;
            string devRunPath = Path.GetFullPath(Path.Combine(exePath, @"..\..\..\..\Run"));

            _baseOutputDirectory = Directory.Exists(devRunPath)
                ? Path.Combine(devRunPath, "output")
                : Path.Combine(exePath, "output");

            if (Directory.Exists(_baseOutputDirectory))
                Directory.Delete(_baseOutputDirectory, true);

            Directory.CreateDirectory(_baseOutputDirectory);
        }

        // --- PUBLIC API ---

        /// <summary>Executes all comparative √3 vs Loop batch suites and writes reports and CSV files.</summary>
        public void RunAll()
        {
            Console.WriteLine("=== BATCH COMPARISON STARTED (Sqrt(3) vs Loop) ===");
            Console.WriteLine($"Output Directory: {_baseOutputDirectory}");

            var uniformReports = new List<SchemeComparisonReport>();
            var adaptiveReports = new List<SchemeComparisonReport>();

            try
            {
                BuildModelReferences();
                RunUniformComparisonBatch(uniformReports);
                RunAdaptiveComparisonBatch(adaptiveReports);
                RunEfficiencyComparisonBatch();
                WriteOverallSummary(uniformReports, adaptiveReports);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CRITICAL BATCH ERROR]: {ex.Message}");
            }

            Console.WriteLine($"=== BATCH COMPARISON FINISHED ===\nResults saved to: {_baseOutputDirectory}");
        }

        /// <summary>Precomputes dense reference limit surfaces once per model for fast, unbiased BVH error evaluation.</summary>
        private void BuildModelReferences()
        {
            Console.WriteLine("\n[0/3] Building dense reference limit surfaces (BVH)...");
            _modelRefs.Clear();

            foreach (var kvp in _meshes)
            {
                string modelName = kvp.Key;
                TriangleMesh meshBase = kvp.Value.DeepCopy();
                meshBase.DetectSharpFeatures(60.0);

                var origRef = MeshComparison.BuildReferenceSurface(meshBase);
                var sqrt3Ref = MeshComparison.BuildSqrt3ReferenceSurface(meshBase);
                var loopRef = MeshComparison.BuildLoopReferenceSurface(meshBase);

                _modelRefs[modelName] = new ModelReferences
                {
                    BaseMesh = meshBase,
                    OriginalRef = origRef,
                    Sqrt3Ref = sqrt3Ref,
                    LoopRef = loopRef
                };

                Console.WriteLine($"  -> {modelName}: Orig={origRef.TriangleCount:N0}, RefSqrt3={sqrt3Ref.TriangleCount:N0}, RefLoop={loopRef.TriangleCount:N0} tris");
            }
        }

        // --- UNIFORM COMPARISON BATCH ---

        /// <summary>Compares Uniform √3 and Uniform Loop at matched triangle counts for every model.</summary>
        private void RunUniformComparisonBatch(List<SchemeComparisonReport> collectedReports)
        {
            Console.WriteLine("\n[1/3] Processing Uniform Comparison (Sqrt(3) vs Loop)...");
            string outDir = Path.Combine(_baseOutputDirectory, "UniformComparison");
            Directory.CreateDirectory(outDir);

            var txt = new StringBuilder();
            var csv = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;

            txt.AppendLine("=== UNIFORM SUBDIVISION COMPARISON: Sqrt(3) vs Loop (Matched Triangle Counts) ===");
            txt.AppendLine($"Generated: {DateTime.Now}");
            txt.AppendLine();

            csv.AppendLine(
                "Model,Sqrt3Step,LoopLevel,Sqrt3Tris,LoopTris,TriDiffPercent," +
                "Sqrt3LimitMax,Sqrt3LimitAvg,Sqrt3LimitRms,LoopLimitMax,LoopLimitAvg,LoopLimitRms," +
                "Sqrt3OrigDevAvg,LoopOrigDevAvg,CrossDiffMax,CrossDiffAvg,CrossDiffRms,CrossDiffAvgPctDiag," +
                "Sqrt3AvgQ,LoopAvgQ,Sqrt3MinAngleDeg,LoopMinAngleDeg," +
                "Sqrt3Valence6Pct,LoopValence6Pct,Sqrt3MinVal,Sqrt3MaxVal,LoopMinVal,LoopMaxVal," +
                "Sqrt3TimeMs,LoopTimeMs,LowerLimitErrWinner,HigherQualityWinner,FasterWinner");

            foreach (var kvp in _meshes)
            {
                string modelName = kvp.Key;
                GC.Collect();

                ModelReferences refs = _modelRefs[modelName];
                TriangleMesh meshBase = refs.BaseMesh;
                double diag = refs.OriginalRef.Diagonal;

                Console.WriteLine($"  -> Model: {modelName} (Start Tris: {meshBase.triangles.Length})");

                // Precompute Uniform √3 half-steps up to triangle budget
                var sqrt3Steps = new List<(int HalfSteps, TriangleMesh Mesh, double CumulativeMs)>();
                var sqrt3Sub = new Sqrt3UniformSubdivider();
                TriangleMesh curS = meshBase;
                double accMsS = 0.0;

                for (int s = 1; s <= 6; s++)
                {
                    if (curS.triangles.Length * 3 > MaxUniformBatchTriangles) break;
                    Stopwatch sw = Stopwatch.StartNew();
                    curS = sqrt3Sub.Subdivide(curS, enableBoundarySplit: (s % 2 == 0), performFlip: true);
                    sw.Stop();
                    accMsS += sw.Elapsed.TotalMilliseconds;
                    sqrt3Steps.Add((s, curS, accMsS));
                }

                // Precompute Uniform Loop iterations up to triangle budget
                var loopSteps = new List<(int Level, TriangleMesh Mesh, double CumulativeMs)>();
                var loopSub = new LoopUniformSubdivider();
                TriangleMesh curL = meshBase;
                double accMsL = 0.0;

                for (int k = 1; k <= 4; k++)
                {
                    if (curL.triangles.Length * 4 > MaxUniformBatchTriangles) break;
                    Stopwatch sw = Stopwatch.StartNew();
                    curL = loopSub.Subdivide(curL);
                    sw.Stop();
                    accMsL += sw.Elapsed.TotalMilliseconds;
                    loopSteps.Add((k, curL, accMsL));
                }

                txt.AppendLine(new string('=', 152));
                txt.AppendLine(string.Format(ci, "Model: {0}  (Start Tris: {1}, Diag: {2:F4})", modelName, meshBase.triangles.Length, diag));
                txt.AppendLine(new string('-', 152));
                txt.AppendLine(string.Format(ci,
                    "{0,-14} | {1,9} | {2,9} | {3,6} | {4,10} | {5,10} | {6,10} | {7,7} | {8,7} | {9,7} | {10,7} | {11,8} | {12,8} | {13}",
                    "Pair (S3/Lp)", "S3 Tris", "Lp Tris", "Diff%", "S3 LimAvg", "Lp LimAvg", "CrossAvg", "S3 Q", "Lp Q", "S3 V6%", "Lp V6%", "S3 ms", "Lp ms", "LowerErr"));
                txt.AppendLine(new string('-', 152));

                foreach (var lp in loopSteps)
                {
                    if (sqrt3Steps.Count == 0) break;

                    int targetS = Experiments.GetMatchingSqrt3HalfStepsForLoop(lp.Level);
                    var matchedS = sqrt3Steps.OrderBy(x => Math.Abs(x.HalfSteps - targetS)).First();

                    string sDesc = string.Format(ci, "L{0:F1} ({1}s)", matchedS.HalfSteps * 0.5, matchedS.HalfSteps);
                    string lDesc = $"Loop L{lp.Level}";

                    var report = MeshComparison.EvaluateComparison(
                        modelName,
                        $"Uniform ({sDesc} vs {lDesc})",
                        meshBase,
                        matchedS.Mesh, sDesc, matchedS.CumulativeMs, double.NaN,
                        lp.Mesh, lDesc, lp.CumulativeMs, double.NaN,
                        refs.Sqrt3Ref, refs.LoopRef, refs.OriginalRef);

                    collectedReports.Add(report);

                    string pairLabel = string.Format(ci, "L{0:F1} / L{1}", matchedS.HalfSteps * 0.5, lp.Level);
                    string sV6 = FormatValence6Cell(report.Sqrt3.Quality);
                    string lV6 = FormatValence6Cell(report.Loop.Quality);
                    txt.AppendLine(string.Format(ci,
                        "{0,-14} | {1,9:N0} | {2,9:N0} | {3,5:F1}% | {4,10:F6} | {5,10:F6} | {6,10:F6} | {7,7:F4} | {8,7:F4} | {9,7} | {10,7} | {11,8:F1} | {12,8:F1} | {13}",
                        pairLabel,
                        report.Sqrt3.Quality.TriangleCount, report.Loop.Quality.TriangleCount, report.TriangleCountDiffPercent,
                        report.Sqrt3.LimitError.Avg, report.Loop.LimitError.Avg,
                        report.CrossSchemeDeviation.Avg,
                        report.Sqrt3.Quality.AvgTriangleQuality, report.Loop.Quality.AvgTriangleQuality,
                        sV6, lV6,
                        report.Sqrt3.ExecutionTimeMs, report.Loop.ExecutionTimeMs,
                        report.LowerLimitErrorWinner));

                    AppendComparisonCsvRow(csv, modelName, sDesc, lDesc, report);
                }

                txt.AppendLine();
            }

            File.WriteAllText(Path.Combine(outDir, "Uniform_Comparison_Report.txt"), txt.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(outDir, "Uniform_Comparison.csv"), csv.ToString(), Encoding.UTF8);
        }

        // --- ADAPTIVE COMPARISON BATCH ---

        /// <summary>
        /// Compares Adaptive √3 against Adaptive Loop at matched triangle counts across all criteria and thresholds.
        /// </summary>
        private void RunAdaptiveComparisonBatch(List<SchemeComparisonReport> collectedReports)
        {
            Console.WriteLine("\n[2/3] Processing Adaptive Comparison (Sqrt(3) vs Loop, matched triangles)...");
            string outDir = Path.Combine(_baseOutputDirectory, "AdaptiveComparison");
            Directory.CreateDirectory(outDir);

            var ci = CultureInfo.InvariantCulture;

            foreach (var criteriaEntry in _adaptiveParams)
            {
                int criteriaIdx = criteriaEntry.Key;
                double[] paramValues = criteriaEntry.Value;
                string criteriaName = _criteriaNames[criteriaIdx];

                Console.WriteLine($"  -> Criterion: {criteriaName}");

                var txt = new StringBuilder();
                var csv = new StringBuilder();

                txt.AppendLine($"=== ADAPTIVE SUBDIVISION COMPARISON ({criteriaName}): Sqrt(3) vs Loop (Matched Triangles) ===");
                txt.AppendLine($"Generated: {DateTime.Now}");
                txt.AppendLine();

                csv.AppendLine(
                    "Model,CriteriaParam,Sqrt3Threshold,LoopMatchedThreshold,Sqrt3Tris,LoopTris,TriDiffPercent," +
                    "Sqrt3LimitMax,Sqrt3LimitAvg,Sqrt3LimitRms,LoopLimitMax,LoopLimitAvg,LoopLimitRms," +
                    "Sqrt3OrigDevAvg,LoopOrigDevAvg,CrossDiffMax,CrossDiffAvg,CrossDiffRms,CrossDiffAvgPctDiag," +
                    "Sqrt3AvgQ,LoopAvgQ,Sqrt3MinAngleDeg,LoopMinAngleDeg," +
                    "Sqrt3Valence6Pct,LoopValence6Pct,Sqrt3MinVal,Sqrt3MaxVal,LoopMinVal,LoopMaxVal," +
                    "Sqrt3TimeMs,LoopTimeMs,LowerLimitErrWinner,HigherQualityWinner,FasterWinner");

                foreach (var kvp in _meshes)
                {
                    string modelName = kvp.Key;
                    Console.Write($"     Model: {modelName} ... ");
                    GC.Collect();

                    ModelReferences refs = _modelRefs[modelName];
                    TriangleMesh meshBase = refs.BaseMesh;
                    double diag = refs.OriginalRef.Diagonal;
                    int maxIterS = Experiments.GetSafeMaxAdaptiveIterations(meshBase.triangles.Length, isLoop: false);

                    txt.AppendLine(new string('=', 156));
                    txt.AppendLine(string.Format(ci, "Model: {0}  (Start Tris: {1}, Diag: {2:F4})", modelName, meshBase.triangles.Length, diag));
                    txt.AppendLine(new string('-', 156));
                    txt.AppendLine(string.Format(ci,
                        "{0,-10} | {1,9} | {2,9} | {3,6} | {4,10} | {5,10} | {6,10} | {7,7} | {8,7} | {9,7} | {10,7} | {11,8} | {12,8} | {13}",
                        "Param", "S3 Tris", "Lp Tris", "Diff%", "S3 LimAvg", "Lp LimAvg", "CrossAvg", "S3 Q", "Lp Q", "S3 V6%", "Lp V6%", "S3 ms", "Lp ms", "LowerErr"));
                    txt.AppendLine(new string('-', 156));

                    foreach (double param in paramValues)
                    {
                        double absThreshold = (criteriaIdx == 2)
                            ? param * Math.PI / 180.0
                            : param * diag;
                        string paramLabel = (criteriaIdx == 2)
                            ? string.Format(ci, "{0:F1}deg", param)
                            : string.Format(ci, "{0:F2}%", param * 100.0);

                        try
                        {
                            Stopwatch swS = Stopwatch.StartNew();
                            TriangleMesh sqrt3Mesh = new Sqrt3AdaptiveSubdivider().Subdivide(meshBase, criteriaIdx, absThreshold, maxIterS);
                            swS.Stop();

                            TriangleMesh loopMesh = Experiments.FindMatchedAdaptiveCounterpart(
                                meshBase,
                                targetIsLoop: true,
                                criteriaIdx,
                                absThreshold,
                                sqrt3Mesh.triangles.Length,
                                out double matchedLoopThr,
                                out double loopTimeMs);

                            var report = MeshComparison.EvaluateComparison(
                                modelName,
                                $"Adaptive {criteriaName} ({paramLabel})",
                                meshBase,
                                sqrt3Mesh, paramLabel, swS.Elapsed.TotalMilliseconds, absThreshold,
                                loopMesh, "Matched", loopTimeMs, matchedLoopThr,
                                refs.Sqrt3Ref, refs.LoopRef, refs.OriginalRef);

                            collectedReports.Add(report);

                            string sV6 = FormatValence6Cell(report.Sqrt3.Quality);
                            string lV6 = FormatValence6Cell(report.Loop.Quality);
                            txt.AppendLine(string.Format(ci,
                                "{0,-10} | {1,9:N0} | {2,9:N0} | {3,5:F1}% | {4,10:F6} | {5,10:F6} | {6,10:F6} | {7,7:F4} | {8,7:F4} | {9,7} | {10,7} | {11,8:F1} | {12,8:F1} | {13}",
                                paramLabel,
                                report.Sqrt3.Quality.TriangleCount, report.Loop.Quality.TriangleCount, report.TriangleCountDiffPercent,
                                report.Sqrt3.LimitError.Avg, report.Loop.LimitError.Avg,
                                report.CrossSchemeDeviation.Avg,
                                report.Sqrt3.Quality.AvgTriangleQuality, report.Loop.Quality.AvgTriangleQuality,
                                sV6, lV6,
                                report.Sqrt3.ExecutionTimeMs, report.Loop.ExecutionTimeMs,
                                report.LowerLimitErrorWinner));

                            csv.AppendLine(string.Format(ci,
                                "{0},{1},{2:G6},{3:G6},{4},{5},{6:F2}," +
                                "{7:F6},{8:F6},{9:F6},{10:F6},{11:F6},{12:F6}," +
                                "{13:F6},{14:F6},{15:F6},{16:F6},{17:F6},{18:F4}," +
                                "{19:F4},{20:F4},{21:F2},{22:F2}," +
                                "{23:F2},{24:F2},{25},{26},{27},{28}," +
                                "{29:F2},{30:F2},{31},{32},{33}",
                                EscapeCsv(modelName), EscapeCsv(paramLabel), absThreshold, matchedLoopThr,
                                report.Sqrt3.Quality.TriangleCount, report.Loop.Quality.TriangleCount, report.TriangleCountDiffPercent,
                                report.Sqrt3.LimitError.Max, report.Sqrt3.LimitError.Avg, report.Sqrt3.LimitError.Rms,
                                report.Loop.LimitError.Max, report.Loop.LimitError.Avg, report.Loop.LimitError.Rms,
                                report.Sqrt3.OriginalDeviation.Avg, report.Loop.OriginalDeviation.Avg,
                                report.CrossSchemeDeviation.Max, report.CrossSchemeDeviation.Avg, report.CrossSchemeDeviation.Rms,
                                report.CrossSchemeDeviation.AvgPercentDiag,
                                report.Sqrt3.Quality.AvgTriangleQuality, report.Loop.Quality.AvgTriangleQuality,
                                report.Sqrt3.Quality.MinAngleDegrees, report.Loop.Quality.MinAngleDegrees,
                                report.Sqrt3.Quality.RegularValence6Percent, report.Loop.Quality.RegularValence6Percent,
                                report.Sqrt3.Quality.MinInteriorValence, report.Sqrt3.Quality.MaxInteriorValence,
                                report.Loop.Quality.MinInteriorValence, report.Loop.Quality.MaxInteriorValence,
                                report.Sqrt3.ExecutionTimeMs, report.Loop.ExecutionTimeMs,
                                report.LowerLimitErrorWinner, report.HigherQualityWinner, report.FasterRuntimeWinner));
                        }
                        catch (Exception ex)
                        {
                            txt.AppendLine($"{paramLabel,-10} | ERROR: {ex.Message}");
                        }
                    }

                    txt.AppendLine();
                    Console.WriteLine("Done.");
                }

                File.WriteAllText(Path.Combine(outDir, $"Adaptive_{criteriaName}_Comparison_Report.txt"), txt.ToString(), Encoding.UTF8);
                File.WriteAllText(Path.Combine(outDir, $"Adaptive_{criteriaName}_Comparison.csv"), csv.ToString(), Encoding.UTF8);
            }
        }

        // --- EFFICIENCY COMPARISON BATCH ---

        /// <summary>Compares Adaptive vs Uniform triangle savings for both √3 and Loop on every model.</summary>
        private void RunEfficiencyComparisonBatch()
        {
            Console.WriteLine("\n[3/3] Processing Adaptive-vs-Uniform Efficiency (Sqrt(3) & Loop)...");
            string outDir = Path.Combine(_baseOutputDirectory, "EfficiencyComparison");
            Directory.CreateDirectory(outDir);

            var txt = new StringBuilder();
            var csv = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;

            txt.AppendLine("=== ADAPTIVE vs UNIFORM EFFICIENCY (Both Sqrt(3) and Loop) ===");
            txt.AppendLine($"Generated: {DateTime.Now}");
            txt.AppendLine();

            csv.AppendLine("Model,Scheme,Level,UniformTris,UniformMaxErr,UniformAvgErr,AdaptiveTris,AdaptiveMaxErr,AdaptiveAvgErr,RatioPercent,Matched");

            foreach (var kvp in _meshes)
            {
                string modelName = kvp.Key;
                Console.WriteLine($"  -> Model: {modelName}");

                try
                {
                    ModelReferences refs = _modelRefs[modelName];
                    TriangleMesh meshBase = refs.BaseMesh;

                    var sqrt3Results = Experiments.RunEfficiencyComparison(meshBase, refs.Sqrt3Ref);
                    var loopResults = Experiments.RunLoopEfficiencyComparison(meshBase, refs.LoopRef);

                    txt.AppendLine(new string('=', 96));
                    txt.AppendLine(string.Format(ci, "Model: {0}  (Diag: {1:F4})", modelName, MeshComparison.ComputeBoundingDiagonal(meshBase)));
                    txt.AppendLine(new string('-', 96));
                    txt.AppendLine(string.Format(ci,
                        "{0,-10} | {1,-6} | {2,10} | {3,12} | {4,10} | {5,12} | {6,8} | {7}",
                        "Scheme", "Level", "UniTris", "UniAvgErr", "AdpTris", "AdpAvgErr", "Ratio%", "Matched"));
                    txt.AppendLine(new string('-', 96));

                    AppendEfficiencyRows(txt, csv, modelName, "Sqrt(3)", sqrt3Results);
                    AppendEfficiencyRows(txt, csv, modelName, "Loop", loopResults);

                    txt.AppendLine();
                }
                catch (Exception ex)
                {
                    txt.AppendLine($"Error for {modelName}: {ex.Message}");
                }
            }

            File.WriteAllText(Path.Combine(outDir, "Efficiency_Comparison_Report.txt"), txt.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(outDir, "Efficiency_Comparison.csv"), csv.ToString(), Encoding.UTF8);
        }

        // --- SUMMARY & CSV HELPERS ---

        /// <summary>Writes aggregate win counts and mean metrics across all uniform and adaptive comparisons.</summary>
        private void WriteOverallSummary(
            List<SchemeComparisonReport> uniformReports,
            List<SchemeComparisonReport> adaptiveReports)
        {
            var sb = new StringBuilder();
            sb.AppendLine("================================================================================");
            sb.AppendLine("              BATCH COMPARISON OVERALL SUMMARY: Sqrt(3) vs Loop                 ");
            sb.AppendLine("================================================================================");
            sb.AppendLine($"Generated: {DateTime.Now}");
            sb.AppendLine($"Models evaluated: {_meshes.Count}");
            sb.AppendLine();

            AppendSummarySection(sb, "UNIFORM COMPARISON (Matched Triangle Counts)", uniformReports);
            AppendSummarySection(sb, "ADAPTIVE COMPARISON (Matched Triangle Counts)", adaptiveReports);

            string summaryText = sb.ToString();
            File.WriteAllText(Path.Combine(_baseOutputDirectory, "Batch_Comparison_Summary.txt"), summaryText, Encoding.UTF8);

            Console.WriteLine();
            Console.WriteLine(summaryText);
        }

        private static void AppendSummarySection(StringBuilder sb, string title, List<SchemeComparisonReport> reports)
        {
            var ci = CultureInfo.InvariantCulture;
            sb.AppendLine($"--- {title} ---");

            if (reports.Count == 0)
            {
                sb.AppendLine("  No comparisons recorded.");
                sb.AppendLine();
                return;
            }

            int errS3 = reports.Count(r => r.LowerLimitErrorWinner == "Sqrt(3)");
            int errLp = reports.Count(r => r.LowerLimitErrorWinner == "Loop");
            int qS3 = reports.Count(r => r.HigherQualityWinner == "Sqrt(3)");
            int qLp = reports.Count(r => r.HigherQualityWinner == "Loop");
            int tS3 = reports.Count(r => r.FasterRuntimeWinner == "Sqrt(3)");
            int tLp = reports.Count(r => r.FasterRuntimeWinner == "Loop");

            double avgTriDiff = reports.Average(r => r.TriangleCountDiffPercent);
            var matchedSubset = reports.Where(r => r.TriangleCountDiffPercent <= 50.0).ToList();
            double matchedAvgTriDiff = matchedSubset.Count > 0 ? matchedSubset.Average(r => r.TriangleCountDiffPercent) : avgTriDiff;
            double avgCrossPct = reports.Average(r => r.CrossSchemeDeviation.AvgPercentDiag);
            double avgLimS3Pct = reports.Average(r => r.Sqrt3.LimitError.AvgPercentDiag);
            double avgLimLpPct = reports.Average(r => r.Loop.LimitError.AvgPercentDiag);
            double avgQS3 = reports.Average(r => r.Sqrt3.Quality.AvgTriangleQuality);
            double avgQLp = reports.Average(r => r.Loop.Quality.AvgTriangleQuality);
            var valS3Reports = reports.Where(r => r.Sqrt3.Quality.InteriorVertexCount > 0).ToList();
            var valLpReports = reports.Where(r => r.Loop.Quality.InteriorVertexCount > 0).ToList();
            double avgVal6S3 = valS3Reports.Count > 0 ? valS3Reports.Average(r => r.Sqrt3.Quality.RegularValence6Percent) : 0.0;
            double avgVal6Lp = valLpReports.Count > 0 ? valLpReports.Average(r => r.Loop.Quality.RegularValence6Percent) : 0.0;
            double avgTimeS3 = reports.Average(r => r.Sqrt3.ExecutionTimeMs);
            double avgTimeLp = reports.Average(r => r.Loop.ExecutionTimeMs);

            sb.AppendLine(string.Format(ci, "  Comparisons:             {0}  (matched within 50% tris: {1})", reports.Count, matchedSubset.Count));
            sb.AppendLine(string.Format(ci, "  Mean Tri Count Diff:     {0:F2}%  (well-matched subset: {1:F2}%)", avgTriDiff, matchedAvgTriDiff));
            sb.AppendLine(string.Format(ci, "  Mean Limit Err (% diag): Sqrt(3) = {0:F4}%   vs   Loop = {1:F4}%", avgLimS3Pct, avgLimLpPct));
            sb.AppendLine(string.Format(ci, "  Mean Cross-Scheme Diff:  {0:F4}% of bounding diagonal", avgCrossPct));
            sb.AppendLine(string.Format(ci, "  Mean Triangle Quality:   Sqrt(3) = {0:F4}   vs   Loop = {1:F4}", avgQS3, avgQLp));
            sb.AppendLine(string.Format(ci, "  Mean Interior Val-6 (%): Sqrt(3) = {0:F2}%   vs   Loop = {1:F2}%", avgVal6S3, avgVal6Lp));
            sb.AppendLine(string.Format(ci, "  Mean Execution Time:     Sqrt(3) = {0:F2} ms   vs   Loop = {1:F2} ms", avgTimeS3, avgTimeLp));
            sb.AppendLine(string.Format(ci, "  Lower Limit Error Wins:  Sqrt(3) = {0}   |   Loop = {1}   |   Tie = {2}", errS3, errLp, reports.Count - errS3 - errLp));
            sb.AppendLine(string.Format(ci, "  Higher Quality Wins:     Sqrt(3) = {0}   |   Loop = {1}   |   Tie = {2}", qS3, qLp, reports.Count - qS3 - qLp));
            sb.AppendLine(string.Format(ci, "  Faster Runtime Wins:     Sqrt(3) = {0}   |   Loop = {1}   |   Tie = {2}", tS3, tLp, reports.Count - tS3 - tLp));
            sb.AppendLine();
        }

        private static string FormatValence6Cell(MeshQualityMetrics q)
        {
            return (q.InteriorVertexCount > 0)
                ? string.Format(CultureInfo.InvariantCulture, "{0:F1}%", q.RegularValence6Percent)
                : "N/A";
        }

        private static void AppendComparisonCsvRow(
            StringBuilder csv,
            string modelName,
            string sqrt3Step,
            string loopStep,
            SchemeComparisonReport report)
        {
            var ci = CultureInfo.InvariantCulture;
            csv.AppendLine(string.Format(ci,
                "{0},{1},{2},{3},{4},{5:F2}," +
                "{6:F6},{7:F6},{8:F6},{9:F6},{10:F6},{11:F6}," +
                "{12:F6},{13:F6},{14:F6},{15:F6},{16:F6},{17:F4}," +
                "{18:F4},{19:F4},{20:F2},{21:F2}," +
                "{22:F2},{23:F2},{24},{25},{26},{27}," +
                "{28:F2},{29:F2},{30},{31},{32}",
                EscapeCsv(modelName), EscapeCsv(sqrt3Step), EscapeCsv(loopStep),
                report.Sqrt3.Quality.TriangleCount, report.Loop.Quality.TriangleCount, report.TriangleCountDiffPercent,
                report.Sqrt3.LimitError.Max, report.Sqrt3.LimitError.Avg, report.Sqrt3.LimitError.Rms,
                report.Loop.LimitError.Max, report.Loop.LimitError.Avg, report.Loop.LimitError.Rms,
                report.Sqrt3.OriginalDeviation.Avg, report.Loop.OriginalDeviation.Avg,
                report.CrossSchemeDeviation.Max, report.CrossSchemeDeviation.Avg, report.CrossSchemeDeviation.Rms,
                report.CrossSchemeDeviation.AvgPercentDiag,
                report.Sqrt3.Quality.AvgTriangleQuality, report.Loop.Quality.AvgTriangleQuality,
                report.Sqrt3.Quality.MinAngleDegrees, report.Loop.Quality.MinAngleDegrees,
                report.Sqrt3.Quality.RegularValence6Percent, report.Loop.Quality.RegularValence6Percent,
                report.Sqrt3.Quality.MinInteriorValence, report.Sqrt3.Quality.MaxInteriorValence,
                report.Loop.Quality.MinInteriorValence, report.Loop.Quality.MaxInteriorValence,
                report.Sqrt3.ExecutionTimeMs, report.Loop.ExecutionTimeMs,
                report.LowerLimitErrorWinner, report.HigherQualityWinner, report.FasterRuntimeWinner));
        }

        private static void AppendEfficiencyRows(
            StringBuilder txt,
            StringBuilder csv,
            string modelName,
            string schemeName,
            List<Experiments.EfficiencyResult> results)
        {
            var ci = CultureInfo.InvariantCulture;
            foreach (var r in results)
            {
                txt.AppendLine(string.Format(ci,
                    "{0,-10} | {1,-6} | {2,10:N0} | {3,12:F6} | {4,10:N0} | {5,12:F6} | {6,7:F1}% | {7}",
                    schemeName, r.Level, r.UniformTriangles, r.UniformAvg,
                    r.AdaptiveTriangles, r.AdaptiveAvg, r.RatioPercent, r.Matched ? "Yes" : "No"));

                csv.AppendLine(string.Format(ci,
                    "{0},{1},{2},{3},{4:F6},{5:F6},{6},{7:F6},{8:F6},{9:F2},{10}",
                    EscapeCsv(modelName), EscapeCsv(schemeName), r.Level,
                    r.UniformTriangles, r.UniformMax, r.UniformAvg,
                    r.AdaptiveTriangles, r.AdaptiveMax, r.AdaptiveAvg,
                    r.RatioPercent, r.Matched));
            }
        }

        private static string EscapeCsv(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.Contains(',') || value.Contains('"'))
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }
    }
}
