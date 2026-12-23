using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Framework;

namespace Client
{
    // --- DATA STRUCTURES ---

    /// <summary>
    /// Encapsulates error metrics for a mesh state relative to its analytical limit surface.
    /// </summary>
    public struct ErrorMetrics
    {
        /// <summary>The maximum Hausdorff-like distance from a mesh vertex to the limit surface.</summary>
        public double MaxError;
        /// <summary>The average distance of mesh vertices to the limit surface.</summary>
        public double AvgError;
    }

    /// <summary>
    /// Represents a single recorded step in the experiment history, used for validation and logging.
    /// </summary>
    public struct ExperimentStep
    {
        public int Iteration;
        public string Description;
        public int TriangleCount;
        public ErrorMetrics Errors;
        public double RatioToPrevious;
    }

    /// <summary>
    /// Holds aligned mesh sequences, labels, and numerical report for a √3 vs Loop comparison run.
    /// </summary>
    public sealed class SchemeComparisonRun
    {
        public List<TriangleMesh> Sqrt3Meshes { get; set; }
        public List<string> Sqrt3Labels { get; set; }
        public List<TriangleMesh> LoopMeshes { get; set; }
        public List<string> LoopLabels { get; set; }
        public SchemeComparisonReport Report { get; set; }
        public int MatchedStepIndex { get; set; }
    }

    // --- EXPERIMENT LOGIC ---

    /// <summary>
    /// Static helper class containing logic for geometric error measurement 
    /// and specific experiment routines (e.g., Efficiency Comparison, Visualization Runs).
    /// </summary>
    public static class Experiments
    {
        /// <summary>
        /// Calculates the geometric error of the current mesh approximation.
        /// It computes the exact Euclidean distance from every vertex to its analytical 
        /// limit position on the smooth surface.
        /// </summary>
        /// <param name="mesh">The mesh to evaluate.</param>
        /// <returns>A struct containing the Max and Average error metrics.</returns>
        public static ErrorMetrics CalculateGeometricErrors(TriangleMesh mesh)
        {
            double maxError = 0;
            double totalError = 0;
            int count = mesh.points.Length;

            for (int i = 0; i < count; i++)
            {
                // Compute the exact limit position for vertex i using the Sqrt3 limit masks
                Point3D limitPos = mesh.GetLimitPosition(i);
                double dist = mesh.points[i].DistanceTo(limitPos);

                if (dist > maxError) maxError = dist;
                totalError += dist;
            }

            return new ErrorMetrics
            {
                MaxError = maxError,
                AvgError = (count > 0) ? totalError / count : 0.0
            };
        }

        /// <summary>
        /// Calculates the geometric error of a mesh relative to its analytical Loop limit surface.
        /// </summary>
        /// <param name="mesh">The mesh to evaluate.</param>
        /// <returns>Max and average Euclidean distance from mesh vertices to their Loop limit positions.</returns>
        public static ErrorMetrics CalculateLoopGeometricErrors(TriangleMesh mesh)
        {
            double maxError = 0;
            double totalError = 0;
            int count = mesh.points.Length;

            for (int i = 0; i < count; i++)
            {
                Point3D limitPos = LoopUniformSubdivider.GetLimitPosition(mesh, i);
                double dist = mesh.points[i].DistanceTo(limitPos);

                if (dist > maxError) maxError = dist;
                totalError += dist;
            }

            return new ErrorMetrics
            {
                MaxError = maxError,
                AvgError = (count > 0) ? totalError / count : 0.0
            };
        }

        /// <summary>
        /// Runs the uniform Loop subdivision experiment sequence (1-to-4 refinement per step).
        /// </summary>
        /// <param name="originalMesh">Starting control mesh.</param>
        /// <param name="modelName">Model name used for console logging.</param>
        /// <param name="levels">Number of uniform Loop iterations to perform.</param>
        /// <param name="stepLabels">Outputs descriptive labels for each generated mesh step.</param>
        /// <returns>List of meshes representing each subdivision step plus the limit surface.</returns>
        public static List<TriangleMesh> RunLoopExperiment(
            TriangleMesh originalMesh,
            string modelName,
            int levels,
            out List<string> stepLabels)
        {
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();
            stepLabels = new List<string>();
            List<ExperimentStep> history = new List<ExperimentStep>();

            meshSeq.Add(originalMesh);
            stepLabels.Add("Original");

            ErrorMetrics initialErrors = CalculateLoopGeometricErrors(originalMesh);
            history.Add(new ExperimentStep
            {
                Iteration = 0,
                Description = "Original",
                TriangleCount = originalMesh.triangles.Length,
                Errors = initialErrors,
                RatioToPrevious = 0
            });

            Console.WriteLine("\n=========================================================");
            Console.WriteLine("             STARTING UNIFORM LOOP EXPERIMENT            ");
            Console.WriteLine("=========================================================");
            Console.WriteLine($"Model:      {modelName}");
            Console.WriteLine($"Mode:       Uniform Loop Subdivision");
            Console.WriteLine($"Iterations: {levels} (Note: 1 Iteration = 1-to-4 split)");
            Console.WriteLine("-----------------------------------------------------------------------------");
            Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10} | {3,-15} | {4,-15}",
                "Step", "Tris", "Ratio", "Max Error", "Avg Error"));
            Console.WriteLine("-----------------------------------------------------------------------------");
            Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10:F2} | {3,-15:F6} | {4,-15:F6}",
                "Original", originalMesh.triangles.Length, 0.0, initialErrors.MaxError, initialErrors.AvgError));

            LoopUniformSubdivider loop = new LoopUniformSubdivider();
            TriangleMesh current = originalMesh;

            for (int i = 1; i <= levels; i++)
            {
                current = loop.Subdivide(current);
                meshSeq.Add(current);
                stepLabels.Add($"Loop L{i}");

                ErrorMetrics err = CalculateLoopGeometricErrors(current);
                double ratio = (double)current.triangles.Length / history.Last().TriangleCount;

                history.Add(new ExperimentStep
                {
                    Iteration = i,
                    Description = $"L{i}",
                    TriangleCount = current.triangles.Length,
                    Errors = err,
                    RatioToPrevious = ratio
                });

                Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10:F2} | {3,-15:F6} | {4,-15:F6}",
                    $"L{i}", current.triangles.Length, ratio, err.MaxError, err.AvgError));
            }

            TriangleMesh limit = current.DeepCopy();
            LoopUniformSubdivider.SnapLoop(limit);
            meshSeq.Add(limit);
            stepLabels.Add("Limit Surface");

            LogMeshValenceStats("Final Uniform Loop", current);
            RunLoopValidation(history);

            return meshSeq;
        }

        /// <summary>
        /// Runs the adaptive Loop subdivision experiment (with Red-Green triangulation closure).
        /// </summary>
        /// <param name="originalMesh">Starting control mesh.</param>
        /// <param name="modelName">Model name used for console logging.</param>
        /// <param name="adpCriteriaIdx">Adaptive criterion index (0 = edge length, 1 = approx error, 2 = curvature).</param>
        /// <param name="adpCriteriaName">Display name of the chosen adaptive criterion.</param>
        /// <param name="adpThreshold">Absolute threshold value for the chosen criterion.</param>
        /// <param name="stepLabels">Outputs descriptive labels for each generated mesh step.</param>
        /// <returns>List containing the original mesh, adaptive result, and snapped limit surface.</returns>
        public static List<TriangleMesh> RunLoopAdaptiveExperiment(
            TriangleMesh originalMesh,
            string modelName,
            int adpCriteriaIdx,
            string adpCriteriaName,
            double adpThreshold,
            out List<string> stepLabels)
        {
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();
            stepLabels = new List<string>();

            meshSeq.Add(originalMesh);
            stepLabels.Add("Original");

            ErrorMetrics initialErrors = CalculateLoopGeometricErrors(originalMesh);

            int maxIter = 5;

            Console.WriteLine("\n=========================================================");
            Console.WriteLine("            STARTING ADAPTIVE LOOP EXPERIMENT            ");
            Console.WriteLine("=========================================================");
            Console.WriteLine($"Model:      {modelName}");
            Console.WriteLine($"Mode:       Adaptive Loop Subdivision (Red-Green)");
            Console.WriteLine($"Criteria:   {adpCriteriaName}");
            Console.WriteLine($"Threshold:  {adpThreshold}");
            Console.WriteLine("---------------------------------------------------------");

            Console.WriteLine("1) State BEFORE Adaptive:");
            Console.WriteLine($"   Tris:      {originalMesh.triangles.Length}");
            Console.WriteLine($"   Max Error: {initialErrors.MaxError:F6}");
            Console.WriteLine($"   Avg Error: {initialErrors.AvgError:F6}");

            LoopAdaptiveSubdivider adaptive = new LoopAdaptiveSubdivider();
            TriangleMesh res = adaptive.Subdivide(originalMesh, adpCriteriaIdx, adpThreshold, maxIter);

            ErrorMetrics finalErrors = CalculateLoopGeometricErrors(res);
            double ratio = (double)res.triangles.Length / originalMesh.triangles.Length;

            Console.WriteLine("\n2) State AFTER Adaptive:");
            Console.WriteLine($"   Tris:      {res.triangles.Length} (Ratio: {ratio:F2}x)");
            Console.WriteLine($"   Max Error: {finalErrors.MaxError:F6}");
            Console.WriteLine($"   Avg Error: {finalErrors.AvgError:F6}");
            LogMeshValenceStats("Adaptive Loop", res);

            bool decreased = finalErrors.MaxError < initialErrors.MaxError;
            Console.WriteLine("\n=========================================================");
            Console.WriteLine("                 VALIDATION & CONCLUSION                 ");
            Console.WriteLine("=========================================================");
            Console.WriteLine($"1) Error Reduction Test:\t{(decreased ? "PASSED" : "FAILED")}");
            Console.WriteLine($"   (Initial: {initialErrors.MaxError:F6} -> Final: {finalErrors.MaxError:F6})");
            Console.WriteLine("---------------------------------------------------------");

            meshSeq.Add(res);
            stepLabels.Add($"Adaptive Loop ({adpCriteriaName})");

            TriangleMesh limit = res.DeepCopy();
            LoopUniformSubdivider.SnapLoop(limit);
            meshSeq.Add(limit);
            stepLabels.Add("Limit Surface");

            return meshSeq;
        }

        /// <summary>
        /// Runs validation checks (4x triangle ratio and error monotonicity) on uniform Loop history.
        /// </summary>
        /// <param name="history">Recorded per-step experiment metrics.</param>
        private static void RunLoopValidation(List<ExperimentStep> history)
        {
            Console.WriteLine("\n=========================================================");
            Console.WriteLine("                 VALIDATION & CONCLUSION                 ");
            Console.WriteLine("=========================================================");

            bool assumptionRatio = true;
            bool assumptionError = true;
            const double expectedRatio = 4.0;
            const double tolerance = 0.01;

            for (int i = 1; i < history.Count; i++)
            {
                if (Math.Abs(history[i].RatioToPrevious - expectedRatio) > tolerance)
                {
                    assumptionRatio = false;
                    Console.WriteLine($"[!] Ratio mismatch at {history[i].Description}. Got {history[i].RatioToPrevious:F2}, expected {expectedRatio:F2}.");
                }
            }
            Console.WriteLine($"1) Ratio Test (~{expectedRatio:F1}x):\t\t{(assumptionRatio ? "PASSED" : "FAILED")}");

            for (int i = 1; i < history.Count; i++)
            {
                if (history[i].Errors.MaxError > history[i - 1].Errors.MaxError + 1e-6)
                {
                    assumptionError = false;
                    Console.WriteLine($"[!] Error increased at {history[i].Description}!");
                }
            }
            Console.WriteLine($"2) Error Monotonicity:\t\t{(assumptionError ? "PASSED" : "FAILED")}");
            Console.WriteLine("---------------------------------------------------------");
        }

        /// <summary>
        /// Runs the main visual experiment sequence (used by the GUI "Run" button).
        /// Handles the subdivision logic (Uniform or Adaptive), console logging, 
        /// history tracking, and validation checks.
        /// </summary>
        /// <param name="originalMesh">The starting mesh.</param>
        /// <param name="modelName">Name of the model for logging.</param>
        /// <param name="isUniform">True for uniform subdivision, False for adaptive.</param>
        /// <param name="uniLevels">Number of levels for uniform mode.</param>
        /// <param name="showRotated">Whether to show intermediate rotated steps (uniform).</param>
        /// <param name="showSplit">Whether to show split-only steps (uniform).</param>
        /// <param name="adpCriteriaIdx">Index of the adaptive criteria (0, 1, or 2).</param>
        /// <param name="adpCriteriaName">Name of the adaptive criteria for logging.</param>
        /// <param name="adpThreshold">Threshold value for adaptive subdivision.</param>
        /// <returns>A list of TriangleMeshes representing the animation sequence.</returns>
        public static List<TriangleMesh> RunDetailedExperiment(
            TriangleMesh originalMesh,
            string modelName,
            bool isUniform,
            int uniLevels,
            bool showRotated,
            bool showSplit,
            int adpCriteriaIdx,
            string adpCriteriaName,
            double adpThreshold)
        {
            return RunDetailedExperiment(
                originalMesh, modelName, isUniform, uniLevels,
                showRotated, showSplit, adpCriteriaIdx, adpCriteriaName, adpThreshold,
                out _);
        }

        /// <summary>
        /// Runs the √3 subdivision visual experiment sequence and returns per-step display labels.
        /// </summary>
        /// <param name="originalMesh">The starting mesh.</param>
        /// <param name="modelName">Name of the model for logging.</param>
        /// <param name="isUniform">True for uniform √3 subdivision, false for adaptive √3 subdivision.</param>
        /// <param name="uniLevels">Number of double-step levels for uniform mode.</param>
        /// <param name="showRotated">Whether to include intermediate rotated half-steps (uniform).</param>
        /// <param name="showSplit">Whether to include pre-flip split steps (uniform).</param>
        /// <param name="adpCriteriaIdx">Index of the adaptive criterion (0, 1, or 2).</param>
        /// <param name="adpCriteriaName">Display name of the adaptive criterion.</param>
        /// <param name="adpThreshold">Absolute threshold value for adaptive subdivision.</param>
        /// <param name="stepLabels">Outputs descriptive labels for each mesh in the returned sequence.</param>
        /// <returns>A list of meshes representing the subdivision sequence.</returns>
        public static List<TriangleMesh> RunDetailedExperiment(
            TriangleMesh originalMesh,
            string modelName,
            bool isUniform,
            int uniLevels,
            bool showRotated,
            bool showSplit,
            int adpCriteriaIdx,
            string adpCriteriaName,
            double adpThreshold,
            out List<string> stepLabels)
        {
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();
            stepLabels = new List<string>();
            List<ExperimentStep> history = new List<ExperimentStep>();

            // 1. Initial State
            meshSeq.Add(originalMesh);
            stepLabels.Add("Original");

            ErrorMetrics initialErrors = CalculateGeometricErrors(originalMesh);
            history.Add(new ExperimentStep
            {
                Iteration = 0,
                Description = "Original",
                TriangleCount = originalMesh.triangles.Length,
                Errors = initialErrors,
                RatioToPrevious = 0
            });

            // --- HEADER LOGGING ---
            Console.WriteLine("\n=========================================================");
            Console.WriteLine("                    STARTING EXPERIMENT                    ");
            Console.WriteLine("=========================================================");
            Console.WriteLine($"Model:      {modelName}");
            Console.WriteLine($"Mode:       {(isUniform ? "Uniform Subdivision" : "Adaptive Subdivision")}");

            if (isUniform)
            {
                // --- UNIFORM LOGIC ---
                Console.WriteLine($"Levels:     {uniLevels} (Note: 1 Level = 2x Sqrt3 Steps)");
                Console.WriteLine($"Show Inter: {(showRotated ? "YES (Rotation shown)" : "NO (Only full levels)")}");
                Console.WriteLine("-----------------------------------------------------------------------------");
                Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10} | {3,-15} | {4,-15}",
                    "Step", "Tris", "Ratio", "Max Error", "Avg Error"));
                Console.WriteLine("-----------------------------------------------------------------------------");

                Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10:F2} | {3,-15:F6} | {4,-15:F6}",
                    "Original", originalMesh.triangles.Length, 0.0, initialErrors.MaxError, initialErrors.AvgError));

                Sqrt3UniformSubdivider uniform = new Sqrt3UniformSubdivider();
                TriangleMesh current = originalMesh;
                int globalStepCounter = 0;

                for (int i = 0; i < uniLevels; i++)
                {
                    // A. Visual Split (Optional)
                    if (showSplit)
                    {
                        TriangleMesh splitOnly = uniform.Subdivide(current, enableBoundarySplit: false, performFlip: false);
                        meshSeq.Add(splitOnly);
                        stepLabels.Add($"L{i}.0 Split");
                    }

                    // B. First Half-Step (Rotation)
                    TriangleMesh step1 = uniform.Subdivide(current, enableBoundarySplit: false, performFlip: true);

                    if (showRotated)
                    {
                        meshSeq.Add(step1);
                        stepLabels.Add($"L{i}.5 (Rotated)");

                        globalStepCounter++;
                        ErrorMetrics err1 = CalculateGeometricErrors(step1);
                        double ratio = (double)step1.triangles.Length / history.Last().TriangleCount;

                        history.Add(new ExperimentStep
                        {
                            Iteration = globalStepCounter,
                            Description = $"L{i}.5 (Rot)",
                            TriangleCount = step1.triangles.Length,
                            Errors = err1,
                            RatioToPrevious = ratio
                        });

                        Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10:F2} | {3,-15:F6} | {4,-15:F6}",
                            $"L{i}.5", step1.triangles.Length, ratio, err1.MaxError, err1.AvgError));
                    }

                    // C. Visual Split 2 (Optional)
                    if (showSplit)
                    {
                        TriangleMesh splitOnly2 = uniform.Subdivide(step1, enableBoundarySplit: true, performFlip: false);
                        meshSeq.Add(splitOnly2);
                        stepLabels.Add($"L{i}.5 Split");
                    }

                    // D. Second Half-Step (Full Refinement)
                    TriangleMesh step2 = uniform.Subdivide(step1, enableBoundarySplit: true, performFlip: true);
                    meshSeq.Add(step2);
                    stepLabels.Add($"L{i + 1}.0 (Full)");

                    current = step2;
                    globalStepCounter++;

                    ErrorMetrics err2 = CalculateGeometricErrors(current);
                    double ratio2 = (double)current.triangles.Length / history.Last().TriangleCount;

                    history.Add(new ExperimentStep
                    {
                        Iteration = globalStepCounter,
                        Description = $"L{i + 1}.0 (Full)",
                        TriangleCount = current.triangles.Length,
                        Errors = err2,
                        RatioToPrevious = ratio2
                    });

                    Console.WriteLine(String.Format("{0,-10} | {1,-10} | {2,-10:F2} | {3,-15:F6} | {4,-15:F6}",
                            $"L{i + 1}.0", current.triangles.Length, ratio2, err2.MaxError, err2.AvgError));
                }

                // E. Limit Surface
                TriangleMesh limit = current.DeepCopy();
                limit.SnapSqrt3();
                meshSeq.Add(limit);
                stepLabels.Add("Limit Surface");

                LogMeshValenceStats("Final Uniform Sqrt(3)", current);
            }
            else
            {
                // --- ADAPTIVE LOGIC ---
                int maxIter = 11;

                Console.WriteLine($"Criteria:   {adpCriteriaName}");
                Console.WriteLine($"Threshold:  {adpThreshold}");
                Console.WriteLine("---------------------------------------------------------");

                Console.WriteLine("1) State BEFORE Adaptive:");
                Console.WriteLine($"   Tris:      {originalMesh.triangles.Length}");
                Console.WriteLine($"   Max Error: {initialErrors.MaxError:F6}");
                Console.WriteLine($"   Avg Error: {initialErrors.AvgError:F6}");

                Sqrt3AdaptiveSubdivider adaptive = new Sqrt3AdaptiveSubdivider();
                TriangleMesh res = adaptive.Subdivide(originalMesh, adpCriteriaIdx, adpThreshold, maxIter);

                ErrorMetrics finalErrors = CalculateGeometricErrors(res);
                double ratio = (double)res.triangles.Length / originalMesh.triangles.Length;

                history.Add(new ExperimentStep
                {
                    Iteration = 1,
                    Description = "Adaptive Result",
                    TriangleCount = res.triangles.Length,
                    Errors = finalErrors,
                    RatioToPrevious = ratio
                });

                Console.WriteLine("\n2) State AFTER Adaptive:");
                Console.WriteLine($"   Tris:      {res.triangles.Length} (Ratio: {ratio:F2}x)");
                Console.WriteLine($"   Max Error: {finalErrors.MaxError:F6}");
                Console.WriteLine($"   Avg Error: {finalErrors.AvgError:F6}");
                LogMeshValenceStats("Adaptive Sqrt(3)", res);

                meshSeq.Add(res);
                stepLabels.Add($"Adaptive ({adpCriteriaName})");

                TriangleMesh limit = res.DeepCopy();
                limit.SnapSqrt3();
                meshSeq.Add(limit);
                stepLabels.Add("Limit Surface");
            }

            // --- VALIDATION AND CONCLUSION ---
            RunValidation(history, isUniform, showRotated, adpCriteriaIdx, adpThreshold);

            return meshSeq;
        }

        /// <summary>Prints interior vertex valence-6 percentage and min/max interior valence to the console.</summary>
        private static void LogMeshValenceStats(string label, TriangleMesh mesh)
        {
            var q = MeshComparison.ComputeQualityMetrics(mesh);
            if (q.InteriorVertexCount > 0)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "   Valence ({0}): {1:F2}% regular valence-6 ({2:N0} interior verts, min={3}, max={4})",
                    label, q.RegularValence6Percent, q.InteriorVertexCount, q.MinInteriorValence, q.MaxInteriorValence));
            }
            else
            {
                Console.WriteLine($"   Valence ({label}): N/A (no interior vertices)");
            }
        }

        /// <summary>
        /// Runs internal validation checks on the experiment history (Ratio test, Monotonicity test)
        /// and prints the results to the console.
        /// </summary>
        /// <param name="history">The list of recorded steps to validate.</param>
        /// <param name="isUniform">True if uniform mode was used.</param>
        /// <param name="showRotated">True if intermediate rotation steps were recorded (affects ratio expectations).</param>
        /// <param name="criteriaIdx">The index of the adaptive criteria used (if applicable).</param>
        /// <param name="threshold">The threshold value used (for checking if adaptive goal was met).</param>
        private static void RunValidation(List<ExperimentStep> history, bool isUniform, bool showRotated, int criteriaIdx, double threshold)
        {
            Console.WriteLine("\n=========================================================");
            Console.WriteLine("                 VALIDATION & CONCLUSION                 ");
            Console.WriteLine("=========================================================");

            bool assumptionRatio = true;
            bool assumptionError = true;

            // RATIO TEST
            if (isUniform)
            {
                double expectedRatio = showRotated ? 3.0 : 9.0;
                double tolerance = 0.5;

                for (int i = 1; i < history.Count; i++)
                {
                    if (Math.Abs(history[i].RatioToPrevious - expectedRatio) > tolerance)
                    {
                        assumptionRatio = false;
                        Console.WriteLine($"[!] Ratio mismatch at {history[i].Description}. Got {history[i].RatioToPrevious:F2}, expected ~{expectedRatio}.");
                    }
                }
                Console.WriteLine($"1) Ratio Test (~{expectedRatio}x):\t\t{(assumptionRatio ? "PASSED" : "FAILED")}");
            }
            else
            {
                Console.WriteLine("1) Ratio Test:\t\t\tN/A (Adaptive)");
            }

            // ERROR MONOTONICITY
            if (isUniform)
            {
                for (int i = 1; i < history.Count; i++)
                {
                    if (history[i].Errors.MaxError > history[i - 1].Errors.MaxError + 1e-6) // Allow tiny float tolerance
                    {
                        assumptionError = false;
                        Console.WriteLine($"[!] Error increased at {history[i].Description}!");
                    }
                }
                Console.WriteLine($"2) Error Monotonicity:\t\t{(assumptionError ? "PASSED" : "FAILED")}");
            }
            else
            {
                double startErr = history[0].Errors.MaxError;
                double endErr = history.Last().Errors.MaxError;
                bool decreased = endErr < startErr;

                Console.WriteLine($"2) Error Reduction Test:\t{(decreased ? "PASSED" : "FAILED")}");
                Console.WriteLine($"   (Initial: {startErr:F6} -> Final: {endErr:F6})");
            }

            Console.WriteLine("---------------------------------------------------------");
        }

        /// <summary>
        /// Structure describing per-level results of the efficiency comparison.
        /// </summary>
        public struct EfficiencyResult
        {
            public int Level;
            public int UniformTriangles;
            public double UniformMax;
            public double UniformAvg;
            public int AdaptiveTriangles;
            public double AdaptiveMax;
            public double AdaptiveAvg;
            public double RatioPercent; // Adaptive / Uniform * 100
            public bool Matched; // whether adaptive met the target (within tolerance)
        }

        /// <summary>
        /// Runs Adaptive vs Uniform efficiency comparison for √3 subdivision against a dense
        /// √3 reference limit surface, finding the coarsest adaptive mesh matching each uniform level's max surface error.
        /// </summary>
        public static List<EfficiencyResult> RunEfficiencyComparison(
            TriangleMesh originalMesh,
            ReferenceSurface sqrt3Ref = null)
        {
            List<EfficiencyResult> results = new List<EfficiencyResult>();

            TriangleMesh meshBase = originalMesh.DeepCopy();
            meshBase.DetectSharpFeatures(60.0);

            ReferenceSurface refSurf = sqrt3Ref ?? MeshComparison.BuildSqrt3ReferenceSurface(meshBase);
            Sqrt3UniformSubdivider uniform = new Sqrt3UniformSubdivider();
            TriangleMesh currentUniform = meshBase;

            for (int level = 1; level <= 2; level++)
            {
                if (currentUniform.triangles.Length * 9 > refSurf.TriangleCount / 2) break;
                currentUniform = uniform.SubdivideMultiStep(currentUniform, 1);

                var uniErr = MeshComparison.ComputeSurfaceDeviation(currentUniform, refSurf);
                int targetTris = currentUniform.triangles.Length;

                TriangleMesh adpMesh = FindAdaptiveMatchingSurfaceError(
                    meshBase, isLoop: false, refSurf, uniErr.Avg, targetTris, out var adpErr);

                int adpTris = adpMesh != null ? adpMesh.triangles.Length : -1;
                double sizeRatio = (targetTris > 0 && adpTris > 0) ? ((double)adpTris / targetTris * 100.0) : -1.0;
                bool matched = (adpErr.Avg <= uniErr.Avg * 1.05 + 1e-9);

                results.Add(new EfficiencyResult
                {
                    Level = level,
                    UniformTriangles = targetTris,
                    UniformMax = uniErr.Max,
                    UniformAvg = uniErr.Avg,
                    AdaptiveTriangles = adpTris,
                    AdaptiveMax = adpErr.Max,
                    AdaptiveAvg = adpErr.Avg,
                    RatioPercent = sizeRatio,
                    Matched = matched
                });
            }

            return results;
        }

        /// <summary>
        /// Runs Adaptive vs Uniform efficiency comparison for Loop subdivision against a dense
        /// Loop reference limit surface, finding the coarsest adaptive mesh matching each uniform level's avg surface error.
        /// </summary>
        public static List<EfficiencyResult> RunLoopEfficiencyComparison(
            TriangleMesh originalMesh,
            ReferenceSurface loopRef = null)
        {
            List<EfficiencyResult> results = new List<EfficiencyResult>();

            TriangleMesh meshBase = originalMesh.DeepCopy();
            meshBase.DetectSharpFeatures(60.0);

            ReferenceSurface refSurf = loopRef ?? MeshComparison.BuildLoopReferenceSurface(meshBase);
            LoopUniformSubdivider uniform = new LoopUniformSubdivider();
            TriangleMesh currentUniform = meshBase;
            int maxLevels = (meshBase.triangles.Length > 2000) ? 2 : 3;

            for (int level = 1; level <= maxLevels; level++)
            {
                if (currentUniform.triangles.Length * 4 > refSurf.TriangleCount / 2) break;
                currentUniform = uniform.Subdivide(currentUniform);

                var uniErr = MeshComparison.ComputeSurfaceDeviation(currentUniform, refSurf);
                int targetTris = currentUniform.triangles.Length;

                TriangleMesh adpMesh = FindAdaptiveMatchingSurfaceError(
                    meshBase, isLoop: true, refSurf, uniErr.Avg, targetTris, out var adpErr);

                int adpTris = adpMesh != null ? adpMesh.triangles.Length : -1;
                double sizeRatio = (targetTris > 0 && adpTris > 0) ? ((double)adpTris / targetTris * 100.0) : -1.0;
                bool matched = (adpErr.Avg <= uniErr.Avg * 1.05 + 1e-9);

                results.Add(new EfficiencyResult
                {
                    Level = level,
                    UniformTriangles = targetTris,
                    UniformMax = uniErr.Max,
                    UniformAvg = uniErr.Avg,
                    AdaptiveTriangles = adpTris,
                    AdaptiveMax = adpErr.Max,
                    AdaptiveAvg = adpErr.Avg,
                    RatioPercent = sizeRatio,
                    Matched = matched
                });
            }

            return results;
        }

        /// <summary>
        /// Searches in log-threshold space (ApproxError criterion) for the coarsest adaptive mesh
        /// whose average surface error against <paramref name="refSurf"/> does not exceed <paramref name="targetAvgError"/> (within 5%).
        /// </summary>
        private static TriangleMesh FindAdaptiveMatchingSurfaceError(
            TriangleMesh meshBase,
            bool isLoop,
            ReferenceSurface refSurf,
            double targetAvgError,
            int uniformTris,
            out SurfaceDeviationMetrics bestMetrics)
        {
            int maxIter = GetSafeMaxAdaptiveIterations(meshBase.triangles.Length, isLoop);
            double allowedAvg = targetAvgError * 1.05 + 1e-9;
            int maxSearchTris = Math.Min(250_000, Math.Max(uniformTris * 2, meshBase.triangles.Length * 8));

            if (targetAvgError <= 1e-9)
            {
                TriangleMesh m0 = isLoop
                    ? new LoopAdaptiveSubdivider().Subdivide(meshBase, 1, 1e-6, maxIter)
                    : new Sqrt3AdaptiveSubdivider().Subdivide(meshBase, 1, 1e-6, maxIter);
                bestMetrics = MeshComparison.ComputeSurfaceDeviation(m0, refSurf);
                return m0;
            }

            TriangleMesh Evaluate(double thr, out SurfaceDeviationMetrics err)
            {
                TriangleMesh m = isLoop
                    ? new LoopAdaptiveSubdivider().Subdivide(meshBase, 1, thr, maxIter)
                    : new Sqrt3AdaptiveSubdivider().Subdivide(meshBase, 1, thr, maxIter);
                err = MeshComparison.ComputeSurfaceDeviation(m, refSurf);
                return m;
            }

            double curThr = Math.Max(targetAvgError * 4.0, 1e-8);
            TriangleMesh bestMesh = Evaluate(curThr, out SurfaceDeviationMetrics bestErr);
            bool bestMeets = bestErr.Avg <= allowedAvg;

            void Consider(TriangleMesh m, SurfaceDeviationMetrics err)
            {
                bool meets = err.Avg <= allowedAvg;
                if (meets && !bestMeets)
                {
                    bestMesh = m;
                    bestErr = err;
                    bestMeets = true;
                }
                else if (meets && bestMeets)
                {
                    if (m.triangles.Length < bestMesh.triangles.Length ||
                        (m.triangles.Length == bestMesh.triangles.Length && err.Avg < bestErr.Avg))
                    {
                        bestMesh = m;
                        bestErr = err;
                    }
                }
                else if (!bestMeets && err.Avg < bestErr.Avg)
                {
                    bestMesh = m;
                    bestErr = err;
                }
            }

            double lowThr = curThr;
            double highThr = curThr;
            double lowErr = bestErr.Avg;
            double highErr = bestErr.Avg;

            // Phase 1: Bracket allowedAvg (smaller threshold => smaller error, larger threshold => larger error)
            const int maxBracketSteps = 6;
            if (bestErr.Avg > allowedAvg)
            {
                // Error too high: tighten threshold
                highThr = curThr;
                highErr = bestErr.Avg;
                for (int i = 0; i < maxBracketSteps; i++)
                {
                    lowThr *= 0.5;
                    if (lowThr < 1e-9) break;
                    TriangleMesh m = Evaluate(lowThr, out var err);
                    Consider(m, err);
                    lowErr = err.Avg;
                    if (err.Avg <= allowedAvg || m.triangles.Length >= maxSearchTris) break;
                    highThr = lowThr;
                    highErr = err.Avg;
                }
            }
            else
            {
                // Already meets target: relax threshold to save triangles
                lowThr = curThr;
                lowErr = bestErr.Avg;
                for (int i = 0; i < maxBracketSteps; i++)
                {
                    highThr *= 2.0;
                    TriangleMesh m = Evaluate(highThr, out var err);
                    Consider(m, err);
                    highErr = err.Avg;
                    if (err.Avg > allowedAvg || m.triangles.Length <= meshBase.triangles.Length) break;
                    lowThr = highThr;
                    lowErr = err.Avg;
                }
            }

            // Phase 2: Log-space bisection to maximize triangle savings while keeping error <= allowedAvg
            if (lowThr < highThr && lowErr <= allowedAvg && highErr > allowedAvg)
            {
                const int maxBisectionSteps = 7;
                for (int i = 0; i < maxBisectionSteps; i++)
                {
                    if (highThr / lowThr < 1.03) break;
                    double midThr = Math.Sqrt(lowThr * highThr);
                    TriangleMesh m = Evaluate(midThr, out var err);
                    Consider(m, err);

                    if (err.Avg <= allowedAvg)
                    {
                        lowThr = midThr;
                        lowErr = err.Avg;
                    }
                    else
                    {
                        highThr = midThr;
                        highErr = err.Avg;
                    }
                }
            }

            bestMetrics = bestErr;
            return bestMesh;
        }

        // --- SCHEME COMPARISON (SQRT(3) VS LOOP) ---

        /// <summary>
        /// Computes the Loop uniform iteration count whose triangle multiplier (4^k) best matches 3^s.
        /// </summary>
        public static int GetMatchingLoopLevelsForSqrt3(int sqrt3HalfSteps)
        {
            double exact = sqrt3HalfSteps * (Math.Log(3.0) / Math.Log(4.0));
            return Math.Max(1, (int)Math.Round(exact));
        }

        /// <summary>
        /// Computes the √3 single-step count whose triangle multiplier (3^s) best matches 4^k.
        /// </summary>
        public static int GetMatchingSqrt3HalfStepsForLoop(int loopLevels)
        {
            double exact = loopLevels * (Math.Log(4.0) / Math.Log(3.0));
            return Math.Max(1, (int)Math.Round(exact));
        }

        /// <summary>
        /// Computes a safe maximum adaptive iteration depth based on the initial triangle count.
        /// </summary>
        public static int GetSafeMaxAdaptiveIterations(int initialTris, bool isLoop)
        {
            if (isLoop)
            {
                if (initialTris <= 50) return 6;
                if (initialTris <= 500) return 5;
                if (initialTris <= 2000) return 4;
                return 3;
            }
            else
            {
                if (initialTris <= 50) return 10;
                if (initialTris <= 500) return 8;
                if (initialTris <= 2000) return 6;
                return 5;
            }
        }

        /// <summary>
        /// Runs Uniform √3 vs Uniform Loop at matched triangle counts, computes numerical deviations,
        /// logs the comparison table, and returns aligned mesh sequences for synchronized visualization.
        /// </summary>
        public static SchemeComparisonRun RunUniformComparison(
            TriangleMesh originalMesh,
            string modelName,
            bool primaryIsLoop,
            int primaryLevels)
        {
            int sqrt3HalfSteps = primaryIsLoop
                ? GetMatchingSqrt3HalfStepsForLoop(primaryLevels)
                : primaryLevels * 2;
            int loopLevels = primaryIsLoop
                ? primaryLevels
                : GetMatchingLoopLevelsForSqrt3(sqrt3HalfSteps);

            // 1. Run Uniform √3 single half-steps (1..sqrt3HalfSteps)
            var sqrt3RawMeshes = new List<TriangleMesh> { originalMesh };
            var sqrt3RawLabels = new List<string> { "Original" };
            var sqrt3Sub = new Sqrt3UniformSubdivider();

            Stopwatch swSqrt3 = Stopwatch.StartNew();
            TriangleMesh curS = originalMesh;
            for (int s = 1; s <= sqrt3HalfSteps; s++)
            {
                bool isSecondHalf = (s % 2 == 0);
                curS = sqrt3Sub.Subdivide(curS, enableBoundarySplit: isSecondHalf, performFlip: true);
                sqrt3RawMeshes.Add(curS);
                sqrt3RawLabels.Add(string.Format(CultureInfo.InvariantCulture, "L{0:F1}", s * 0.5));
            }
            swSqrt3.Stop();

            // 2. Run Uniform Loop iterations (1..loopLevels)
            var loopRawMeshes = new List<TriangleMesh> { originalMesh };
            var loopRawLabels = new List<string> { "Original" };
            var loopSub = new LoopUniformSubdivider();

            Stopwatch swLoop = Stopwatch.StartNew();
            TriangleMesh curL = originalMesh;
            for (int k = 1; k <= loopLevels; k++)
            {
                curL = loopSub.Subdivide(curL);
                loopRawMeshes.Add(curL);
                loopRawLabels.Add($"Loop L{k}");
            }
            swLoop.Stop();

            // 3. Evaluate numerical comparison on matched final subdivision meshes
            string sDesc = string.Format(CultureInfo.InvariantCulture, "L{0:F1} ({1} steps)", sqrt3HalfSteps * 0.5, sqrt3HalfSteps);
            string lDesc = $"Loop L{loopLevels}";
            string modeDesc = primaryIsLoop
                ? $"Uniform Comparison (Primary: Loop L{loopLevels})"
                : $"Uniform Comparison (Primary: Sqrt(3) L{primaryLevels}.0)";

            var report = MeshComparison.EvaluateComparison(
                modelName,
                modeDesc,
                originalMesh,
                curS, sDesc, swSqrt3.Elapsed.TotalMilliseconds, double.NaN,
                curL, lDesc, swLoop.Elapsed.TotalMilliseconds, double.NaN);

            Console.WriteLine();
            Console.WriteLine(report.FormatConsoleTable());

            // 4. Align step sequences so both viewports step cleanly from Original to Matched Final and Limit
            BuildAlignedUniformSequences(
                sqrt3RawMeshes, sqrt3RawLabels,
                loopRawMeshes, loopRawLabels,
                out var alignedSqrt3Meshes, out var alignedSqrt3Labels,
                out var alignedLoopMeshes, out var alignedLoopLabels);

            int matchedIndex = alignedSqrt3Meshes.Count - 1;

            TriangleMesh sqrt3Limit = curS.DeepCopy();
            sqrt3Limit.SnapSqrt3();
            alignedSqrt3Meshes.Add(sqrt3Limit);
            alignedSqrt3Labels.Add("Limit Surface");

            TriangleMesh loopLimit = curL.DeepCopy();
            LoopUniformSubdivider.SnapLoop(loopLimit);
            alignedLoopMeshes.Add(loopLimit);
            alignedLoopLabels.Add("Limit Surface");

            return new SchemeComparisonRun
            {
                Sqrt3Meshes = alignedSqrt3Meshes,
                Sqrt3Labels = alignedSqrt3Labels,
                LoopMeshes = alignedLoopMeshes,
                LoopLabels = alignedLoopLabels,
                Report = report,
                MatchedStepIndex = matchedIndex
            };
        }

        /// <summary>
        /// Runs Adaptive √3 vs Adaptive Loop by binary-searching the counterpart's threshold
        /// to match the primary scheme's triangle count as closely as possible.
        /// </summary>
        public static SchemeComparisonRun RunAdaptiveComparison(
            TriangleMesh originalMesh,
            string modelName,
            bool primaryIsLoop,
            int adpCriteriaIdx,
            string adpCriteriaName,
            double primaryThreshold)
        {
            TriangleMesh sqrt3Mesh;
            TriangleMesh loopMesh;
            double sqrt3TimeMs;
            double loopTimeMs;
            double sqrt3Threshold;
            double loopThreshold;

            if (!primaryIsLoop)
            {
                int maxIterS = GetSafeMaxAdaptiveIterations(originalMesh.triangles.Length, isLoop: false);
                var sqrt3Sub = new Sqrt3AdaptiveSubdivider();

                Stopwatch swS = Stopwatch.StartNew();
                sqrt3Mesh = sqrt3Sub.Subdivide(originalMesh, adpCriteriaIdx, primaryThreshold, maxIterS);
                swS.Stop();

                sqrt3TimeMs = swS.Elapsed.TotalMilliseconds;
                sqrt3Threshold = primaryThreshold;

                loopMesh = FindMatchedAdaptiveCounterpart(
                    originalMesh,
                    targetIsLoop: true,
                    adpCriteriaIdx,
                    primaryThreshold,
                    sqrt3Mesh.triangles.Length,
                    out loopThreshold,
                    out loopTimeMs);
            }
            else
            {
                int maxIterL = GetSafeMaxAdaptiveIterations(originalMesh.triangles.Length, isLoop: true);
                var loopSub = new LoopAdaptiveSubdivider();

                Stopwatch swL = Stopwatch.StartNew();
                loopMesh = loopSub.Subdivide(originalMesh, adpCriteriaIdx, primaryThreshold, maxIterL);
                swL.Stop();

                loopTimeMs = swL.Elapsed.TotalMilliseconds;
                loopThreshold = primaryThreshold;

                sqrt3Mesh = FindMatchedAdaptiveCounterpart(
                    originalMesh,
                    targetIsLoop: false,
                    adpCriteriaIdx,
                    primaryThreshold,
                    loopMesh.triangles.Length,
                    out sqrt3Threshold,
                    out sqrt3TimeMs);
            }

            string modeDesc = $"Adaptive Comparison ({adpCriteriaName})";
            string sDesc = primaryIsLoop ? "Matched Adaptive" : "Primary Adaptive";
            string lDesc = primaryIsLoop ? "Primary Adaptive" : "Matched Adaptive";

            var report = MeshComparison.EvaluateComparison(
                modelName,
                modeDesc,
                originalMesh,
                sqrt3Mesh, sDesc, sqrt3TimeMs, sqrt3Threshold,
                loopMesh, lDesc, loopTimeMs, loopThreshold);

            Console.WriteLine();
            Console.WriteLine(report.FormatConsoleTable());

            TriangleMesh sqrt3Limit = sqrt3Mesh.DeepCopy();
            sqrt3Limit.SnapSqrt3();

            TriangleMesh loopLimit = loopMesh.DeepCopy();
            LoopUniformSubdivider.SnapLoop(loopLimit);

            return new SchemeComparisonRun
            {
                Sqrt3Meshes = new List<TriangleMesh> { originalMesh, sqrt3Mesh, sqrt3Limit },
                Sqrt3Labels = new List<string> { "Original", $"Adaptive Sqrt(3) ({adpCriteriaName})", "Limit Surface" },
                LoopMeshes = new List<TriangleMesh> { originalMesh, loopMesh, loopLimit },
                LoopLabels = new List<string> { "Original", $"Adaptive Loop ({adpCriteriaName})", "Limit Surface" },
                Report = report,
                MatchedStepIndex = 1
            };
        }

        /// <summary>
        /// Searches in log-threshold space for a counterpart adaptive threshold that matches
        /// <paramref name="targetTris"/> as closely as possible.
        /// </summary>
        public static TriangleMesh FindMatchedAdaptiveCounterpart(
            TriangleMesh originalMesh,
            bool targetIsLoop,
            int criteriaIdx,
            double initialThreshold,
            int targetTris,
            out double matchedThreshold,
            out double executionTimeMs)
        {
            int maxIter = GetSafeMaxAdaptiveIterations(originalMesh.triangles.Length, targetIsLoop);
            int baseTris = originalMesh.triangles.Length;
            int tolerance = Math.Max(4, (int)Math.Round(targetTris * 0.03));

            TriangleMesh Evaluate(double thr, out double elapsedMs)
            {
                Stopwatch sw = Stopwatch.StartNew();
                TriangleMesh res = targetIsLoop
                    ? new LoopAdaptiveSubdivider().Subdivide(originalMesh, criteriaIdx, thr, maxIter)
                    : new Sqrt3AdaptiveSubdivider().Subdivide(originalMesh, criteriaIdx, thr, maxIter);
                sw.Stop();
                elapsedMs = sw.Elapsed.TotalMilliseconds;
                return res;
            }

            double curThr = Math.Max(initialThreshold, 1e-9);
            TriangleMesh bestMesh = Evaluate(curThr, out double bestTime);
            double bestThr = curThr;
            int bestDiff = Math.Abs(bestMesh.triangles.Length - targetTris);

            if (bestDiff <= tolerance || targetTris <= baseTris)
            {
                matchedThreshold = bestThr;
                executionTimeMs = bestTime;
                return bestMesh;
            }

            double lowThr = curThr;
            double highThr = curThr;
            int lowTris = bestMesh.triangles.Length;
            int highTris = bestMesh.triangles.Length;

            // Phase 1: Bracket targetTris (smaller threshold => more triangles, larger => fewer)
            const int maxBracketSteps = 7;
            if (bestMesh.triangles.Length < targetTris)
            {
                // Need more triangles: decrease threshold
                highThr = curThr;
                highTris = bestMesh.triangles.Length;
                for (int i = 0; i < maxBracketSteps; i++)
                {
                    lowThr *= 0.5;
                    if (lowThr < 1e-9) break;

                    TriangleMesh m = Evaluate(lowThr, out double tMs);
                    int tris = m.triangles.Length;
                    int diff = Math.Abs(tris - targetTris);
                    if (diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestMesh = m;
                        bestThr = lowThr;
                        bestTime = tMs;
                    }

                    lowTris = tris;
                    if (bestDiff <= tolerance || tris >= targetTris)
                        break;

                    // Stop if further halving no longer increases triangle count (maxIter cap reached)
                    if (tris == highTris && i >= 2)
                        break;
                    highThr = lowThr;
                    highTris = tris;
                }
            }
            else
            {
                // Need fewer triangles: increase threshold
                lowThr = curThr;
                lowTris = bestMesh.triangles.Length;
                for (int i = 0; i < maxBracketSteps; i++)
                {
                    highThr *= 2.0;
                    TriangleMesh m = Evaluate(highThr, out double tMs);
                    int tris = m.triangles.Length;
                    int diff = Math.Abs(tris - targetTris);
                    if (diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestMesh = m;
                        bestThr = highThr;
                        bestTime = tMs;
                    }

                    highTris = tris;
                    if (bestDiff <= tolerance || tris <= targetTris)
                        break;

                    if (tris <= baseTris)
                        break;
                    lowThr = highThr;
                    lowTris = tris;
                }
            }

            // Phase 2: Log-space bisection within the bracket [lowThr, highThr]
            if (bestDiff > tolerance && lowThr < highThr && lowTris > targetTris && highTris < targetTris)
            {
                const int maxBisectionSteps = 8;
                for (int i = 0; i < maxBisectionSteps; i++)
                {
                    if (highThr / lowThr < 1.005) break;

                    double midThr = Math.Sqrt(lowThr * highThr);
                    TriangleMesh m = Evaluate(midThr, out double tMs);
                    int tris = m.triangles.Length;
                    int diff = Math.Abs(tris - targetTris);

                    if (diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestMesh = m;
                        bestThr = midThr;
                        bestTime = tMs;
                    }

                    if (bestDiff <= tolerance)
                        break;

                    if (tris > targetTris)
                    {
                        lowThr = midThr;
                        lowTris = tris;
                    }
                    else
                    {
                        highThr = midThr;
                        highTris = tris;
                    }
                }
            }

            matchedThreshold = bestThr;
            executionTimeMs = bestTime;
            return bestMesh;
        }

        /// <summary>
        /// Aligns two uniform subdivision sequences of different lengths by pairing each step
        /// of the longer sequence with the closest-triangle-count step from the shorter sequence.
        /// </summary>
        private static void BuildAlignedUniformSequences(
            List<TriangleMesh> sqrt3Meshes, List<string> sqrt3Labels,
            List<TriangleMesh> loopMeshes, List<string> loopLabels,
            out List<TriangleMesh> outSqrt3Meshes, out List<string> outSqrt3Labels,
            out List<TriangleMesh> outLoopMeshes, out List<string> outLoopLabels)
        {
            outSqrt3Meshes = new List<TriangleMesh>();
            outSqrt3Labels = new List<string>();
            outLoopMeshes = new List<TriangleMesh>();
            outLoopLabels = new List<string>();

            bool sqrt3IsLonger = sqrt3Meshes.Count >= loopMeshes.Count;
            int totalSteps = Math.Max(sqrt3Meshes.Count, loopMeshes.Count);

            for (int i = 0; i < totalSteps; i++)
            {
                int sIdx, lIdx;
                if (i == 0)
                {
                    sIdx = 0;
                    lIdx = 0;
                }
                else if (i == totalSteps - 1)
                {
                    sIdx = sqrt3Meshes.Count - 1;
                    lIdx = loopMeshes.Count - 1;
                }
                else if (sqrt3IsLonger)
                {
                    sIdx = i;
                    lIdx = FindClosestStepIndexByTris(loopMeshes, sqrt3Meshes[sIdx].triangles.Length);
                }
                else
                {
                    lIdx = i;
                    sIdx = FindClosestStepIndexByTris(sqrt3Meshes, loopMeshes[lIdx].triangles.Length);
                }

                outSqrt3Meshes.Add(sqrt3Meshes[sIdx]);
                outSqrt3Labels.Add(sqrt3Labels[sIdx]);
                outLoopMeshes.Add(loopMeshes[lIdx]);
                outLoopLabels.Add(loopLabels[lIdx]);
            }
        }

        private static int FindClosestStepIndexByTris(List<TriangleMesh> meshes, int targetTris)
        {
            int bestIdx = 0;
            double bestLogDiff = double.MaxValue;
            double logTarget = Math.Log(Math.Max(1, targetTris));

            for (int i = 0; i < meshes.Count; i++)
            {
                double logDiff = Math.Abs(Math.Log(Math.Max(1, meshes[i].triangles.Length)) - logTarget);
                if (logDiff < bestLogDiff)
                {
                    bestLogDiff = logDiff;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }
    }
}