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
            List<TriangleMesh> meshSeq = new List<TriangleMesh>();
            List<ExperimentStep> history = new List<ExperimentStep>();

            // 1. Initial State
            originalMesh.ColorizeByLaplacian();
            meshSeq.Add(originalMesh);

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

                UniformSubdivider uniform = new UniformSubdivider();
                TriangleMesh current = originalMesh;
                int globalStepCounter = 0;

                for (int i = 0; i < uniLevels; i++)
                {
                    // A. Visual Split (Optional)
                    if (showSplit)
                    {
                        TriangleMesh splitOnly = uniform.Subdivide(current, enableBoundarySplit: false, performFlip: false);
                        splitOnly.ColorizeByLaplacian();
                        meshSeq.Add(splitOnly);
                    }

                    // B. First Half-Step (Rotation)
                    TriangleMesh step1 = uniform.Subdivide(current, enableBoundarySplit: false, performFlip: true);

                    if (showRotated)
                    {
                        step1.ColorizeByLaplacian();
                        meshSeq.Add(step1);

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
                        splitOnly2.ColorizeByLaplacian();
                        meshSeq.Add(splitOnly2);
                    }

                    // D. Second Half-Step (Full Refinement)
                    TriangleMesh step2 = uniform.Subdivide(step1, enableBoundarySplit: true, performFlip: true);
                    step2.ColorizeByLaplacian();
                    meshSeq.Add(step2);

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
                limit.ColorizeByLaplacian();
                meshSeq.Add(limit);
            }
            else
            {
                // --- ADAPTIVE LOGIC ---
                int maxIter = 10;

                Console.WriteLine($"Criteria:   {adpCriteriaName}");
                Console.WriteLine($"Threshold:  {adpThreshold}");
                Console.WriteLine("---------------------------------------------------------");

                Console.WriteLine("1) State BEFORE Adaptive:");
                Console.WriteLine($"   Tris:      {originalMesh.triangles.Length}");
                Console.WriteLine($"   Max Error: {initialErrors.MaxError:F6}");
                Console.WriteLine($"   Avg Error: {initialErrors.AvgError:F6}");

                AdaptiveSubdivider adaptive = new AdaptiveSubdivider();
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

                res.ColorizeByLaplacian();
                meshSeq.Add(res);

                TriangleMesh limit = res.DeepCopy();
                limit.SnapSqrt3();
                limit.ColorizeByLaplacian();
                meshSeq.Add(limit);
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

            // A) RATIO TEST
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

            // B) ERROR MONOTONICITY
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

            // C) THRESHOLD CHECK
            if (!isUniform && criteriaIdx == 2) // 2 = Approximation Error
            {
                bool thresholdMet = history.Last().Errors.MaxError <= threshold;
                Console.WriteLine($"3) Threshold Check (<{threshold}):\t{(thresholdMet ? "PASSED" : "FAILED")}");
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

            UniformSubdivider uniform = new UniformSubdivider();
            AdaptiveSubdivider adaptive = new AdaptiveSubdivider();

            TriangleMesh currentUniform = meshBase;

            // Iterate through 3 levels of Uniform subdivision
            for (int level = 1; level <= 3; level++)
            {
                // Perform one full uniform level (two half-steps internally)
                currentUniform = uniform.SubdivideMultiStep(currentUniform, 1);

                ErrorMetrics targetMetrics = CalculateGeometricErrors(currentUniform);
                int targetTris = currentUniform.triangles.Length;

                // Binary-search-like approach to find the correct adaptive threshold that matches uniform max error
                int criteriaType = 2; // Approximation Error
                int safeMaxIter = 100;

                double currentThreshold = targetMetrics.MaxError; // initial guess
                TriangleMesh bestMesh = null;
                ErrorMetrics bestMetrics = new ErrorMetrics { MaxError = double.MaxValue, AvgError = double.MaxValue };

                int attempts = 0;
                bool success = false;

                while (attempts < 20)
                {
                    TriangleMesh candidate = adaptive.Subdivide(meshBase, criteriaType, currentThreshold, safeMaxIter);
                    ErrorMetrics candidateErr = CalculateGeometricErrors(candidate);

                    bestMesh = candidate;
                    bestMetrics = candidateErr;

                    if (candidateErr.MaxError <= targetMetrics.MaxError * 1.05) // 5% tolerance
                    {
                        success = true;
                        break;
                    }

                    // If adaptive mesh grows too large compared to uniform and still doesn't match, abort attempts
                    if (candidate.triangles.Length > targetTris * 1.2)
                    {
                        break;
                    }

                    currentThreshold *= 0.5; // halve threshold and retry
                    attempts++;
                }

                // Prepare result record
                int adpTris = bestMesh != null ? bestMesh.triangles.Length : -1;
                double adpMax = bestMetrics.MaxError;
                double adpAvg = bestMetrics.AvgError;
                double sizeRatio = targetTris > 0 && adpTris > 0 ? ((double)adpTris / targetTris * 100.0) : -1.0;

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