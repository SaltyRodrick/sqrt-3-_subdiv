using System;
using System.Collections.Generic;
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
        /// Runs "Experiment 3": Efficiency Comparison (Adaptive vs Uniform).
        /// Returns a list of per-level results instead of printing to console.
        /// </summary>
        /// <param name="originalMesh">The base control mesh.</param>
        /// <returns>List of EfficiencyResult for levels 1..3</returns>
        public static List<EfficiencyResult> RunEfficiencyComparison(TriangleMesh originalMesh)
        {
            List<EfficiencyResult> results = new List<EfficiencyResult>();

            TriangleMesh meshBase = originalMesh.DeepCopy();
            meshBase.DetectSharpFeatures(60.0);

            Sqrt3UniformSubdivider uniform = new Sqrt3UniformSubdivider();
            Sqrt3AdaptiveSubdivider adaptive = new Sqrt3AdaptiveSubdivider();

            TriangleMesh currentUniform = meshBase;

            // Iterate through 3 levels of Uniform subdivision
            for (int level = 0; level < 2; level++)
            {
                // Perform one full uniform level (two half-steps internally)
                currentUniform = uniform.SubdivideMultiStep(currentUniform, 1);
                Console.WriteLine("Finished uniform");

                ErrorMetrics targetMetrics = CalculateGeometricErrors(currentUniform);
                int targetTris = currentUniform.triangles.Length;

                // Use uniform's max error directly as the adaptive threshold (no guessing)
                int criteriaType = 2; // Approximation Error
                int safeMaxIter = 10;
                double currentThreshold = targetMetrics.AvgError; // use uniform output directly

                TriangleMesh candidate = adaptive.Subdivide(meshBase, criteriaType, currentThreshold, safeMaxIter);
                ErrorMetrics candidateErr = CalculateGeometricErrors(candidate);
                Console.WriteLine("Finished adaptive");

                // Prepare result record
                TriangleMesh bestMesh = candidate;
                ErrorMetrics bestMetrics = candidateErr;

                int adpTris = bestMesh != null ? bestMesh.triangles.Length : -1;
                double adpMax = bestMetrics.MaxError;
                double adpAvg = bestMetrics.AvgError;
                double sizeRatio = targetTris > 0 && adpTris > 0 ? ((double)adpTris / targetTris * 100.0) : -1.0;

                // Consider a "match" if adaptive max error is within 5% of uniform max error (optional)
                bool success = (adpMax <= targetMetrics.MaxError * 1.05);

                EfficiencyResult r = new EfficiencyResult
                {
                    Level = level,
                    UniformTriangles = targetTris,
                    UniformMax = targetMetrics.MaxError,
                    UniformAvg = targetMetrics.AvgError,
                    AdaptiveTriangles = adpTris,
                    AdaptiveMax = adpMax,
                    AdaptiveAvg = adpAvg,
                    RatioPercent = sizeRatio,
                    Matched = success
                };

                results.Add(r);
            }

            return results;
        }
    }
}