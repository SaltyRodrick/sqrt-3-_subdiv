using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Framework
{
    /// <summary>
    /// Distance statistics between two geometric representations, both absolute and normalized by bounding diagonal.
    /// </summary>
    public struct SurfaceDeviationMetrics
    {
        public double Max;
        public double Avg;
        public double Rms;
        public double MaxPercentDiag;
        public double AvgPercentDiag;
        public double RmsPercentDiag;

        public static SurfaceDeviationMetrics FromAbsolute(double max, double avg, double rms, double diagonal)
        {
            double invDiag = (diagonal > 1e-12) ? (100.0 / diagonal) : 0.0;
            return new SurfaceDeviationMetrics
            {
                Max = max,
                Avg = avg,
                Rms = rms,
                MaxPercentDiag = max * invDiag,
                AvgPercentDiag = avg * invDiag,
                RmsPercentDiag = rms * invDiag
            };
        }
    }

    /// <summary>
    /// Element counts, triangle shape quality, and interior vertex valence statistics for a triangle mesh.
    /// </summary>
    public struct MeshQualityMetrics
    {
        public int VertexCount;
        public int TriangleCount;
        public double AvgTriangleQuality;
        public double MinTriangleQuality;
        public double MinAngleDegrees;
        public double AvgMinAngleDegrees;
        public int InteriorVertexCount;
        public double RegularValence6Percent;
        public int MinInteriorValence;
        public int MaxInteriorValence;
    }

    /// <summary>
    /// Complete evaluation record for one subdivision scheme on a given model.
    /// </summary>
    public struct SchemeMetrics
    {
        public string SchemeName;
        public string StepDescription;
        public double MatchedThreshold;
        public double MatchedThresholdPercentDiag;
        public double ExecutionTimeMs;
        public MeshQualityMetrics Quality;
        public SurfaceDeviationMetrics LimitError;
        public SurfaceDeviationMetrics OriginalDeviation;
    }

    /// <summary>
    /// Side-by-side numerical comparison between √3 and Loop subdivision on the same model.
    /// </summary>
    public sealed class SchemeComparisonReport
    {
        public string ModelName { get; set; }
        public string ModeDescription { get; set; }
        public double BoundingDiagonal { get; set; }
        public SchemeMetrics Sqrt3 { get; set; }
        public SchemeMetrics Loop { get; set; }
        public SurfaceDeviationMetrics CrossSchemeDeviation { get; set; }

        public double TriangleCountRatio =>
            (Sqrt3.Quality.TriangleCount > 0)
                ? (double)Loop.Quality.TriangleCount / Sqrt3.Quality.TriangleCount
                : 0.0;

        public double TriangleCountDiffPercent
        {
            get
            {
                int a = Sqrt3.Quality.TriangleCount;
                int b = Loop.Quality.TriangleCount;
                int denom = Math.Max(1, Math.Min(a, b));
                return Math.Abs(a - b) * 100.0 / denom;
            }
        }

        public string LowerLimitErrorWinner
        {
            get
            {
                double a = Sqrt3.LimitError.Avg;
                double b = Loop.LimitError.Avg;
                if (Math.Abs(a - b) <= 1e-12) return "Tie";
                return (a < b) ? "Sqrt(3)" : "Loop";
            }
        }

        public string HigherQualityWinner
        {
            get
            {
                double a = Sqrt3.Quality.AvgTriangleQuality;
                double b = Loop.Quality.AvgTriangleQuality;
                if (Math.Abs(a - b) <= 1e-6) return "Tie";
                return (a > b) ? "Sqrt(3)" : "Loop";
            }
        }

        public string FasterRuntimeWinner
        {
            get
            {
                double a = Sqrt3.ExecutionTimeMs;
                double b = Loop.ExecutionTimeMs;
                if (Math.Abs(a - b) <= 0.05) return "Tie";
                return (a < b) ? "Sqrt(3)" : "Loop";
            }
        }

        /// <summary>Formats a full aligned comparison table for console or text report output.</summary>
        public string FormatConsoleTable()
        {
            var sb = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;

            sb.AppendLine("================================================================================");
            sb.AppendLine($"  SUBDIVISION COMPARISON: Sqrt(3) vs Loop");
            sb.AppendLine($"  Model: {ModelName}   |   Mode: {ModeDescription}   |   Diag: {BoundingDiagonal.ToString("F4", ci)}");
            sb.AppendLine("================================================================================");
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20} | {2,20}", "Metric", "Sqrt(3)", "Loop"));
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20} | {2,20}", "Step / Setup", Sqrt3.StepDescription, Loop.StepDescription));

            if (!double.IsNaN(Sqrt3.MatchedThreshold) || !double.IsNaN(Loop.MatchedThreshold))
            {
                string sThr = double.IsNaN(Sqrt3.MatchedThreshold) ? "-" : Sqrt3.MatchedThreshold.ToString("G4", ci);
                string lThr = double.IsNaN(Loop.MatchedThreshold) ? "-" : Loop.MatchedThreshold.ToString("G4", ci);
                sb.AppendLine(string.Format(ci, "{0,-30} | {1,20} | {2,20}", "Threshold (abs)", sThr, lThr));
            }

            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:N0} | {2,20:N0}", "Triangles", Sqrt3.Quality.TriangleCount, Loop.Quality.TriangleCount));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:N0} | {2,20:N0}", "Vertices", Sqrt3.Quality.VertexCount, Loop.Quality.VertexCount));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F2} | {2,20:F2}", "Time (ms)", Sqrt3.ExecutionTimeMs, Loop.ExecutionTimeMs));
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F6} | {2,20:F6}", "Limit Error Max", Sqrt3.LimitError.Max, Loop.LimitError.Max));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F6} | {2,20:F6}", "Limit Error Avg", Sqrt3.LimitError.Avg, Loop.LimitError.Avg));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F6} | {2,20:F6}", "Limit Error RMS", Sqrt3.LimitError.Rms, Loop.LimitError.Rms));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,19:F4}% | {2,19:F4}%", "Limit Error Avg (% diag)", Sqrt3.LimitError.AvgPercentDiag, Loop.LimitError.AvgPercentDiag));
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F6} | {2,20:F6}", "Orig Mesh Dev Max", Sqrt3.OriginalDeviation.Max, Loop.OriginalDeviation.Max));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F6} | {2,20:F6}", "Orig Mesh Dev Avg", Sqrt3.OriginalDeviation.Avg, Loop.OriginalDeviation.Avg));
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F4} | {2,20:F4}", "Avg Triangle Quality [0..1]", Sqrt3.Quality.AvgTriangleQuality, Loop.Quality.AvgTriangleQuality));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20:F4} | {2,20:F4}", "Min Triangle Quality [0..1]", Sqrt3.Quality.MinTriangleQuality, Loop.Quality.MinTriangleQuality));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,19:F2}° | {2,19:F2}°", "Min Interior Angle", Sqrt3.Quality.MinAngleDegrees, Loop.Quality.MinAngleDegrees));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,19:F2}° | {2,19:F2}°", "Avg Min Angle", Sqrt3.Quality.AvgMinAngleDegrees, Loop.Quality.AvgMinAngleDegrees));
            string sVal6 = Sqrt3.Quality.InteriorVertexCount > 0 ? string.Format(ci, "{0:F2}%", Sqrt3.Quality.RegularValence6Percent) : "N/A";
            string lVal6 = Loop.Quality.InteriorVertexCount > 0 ? string.Format(ci, "{0:F2}%", Loop.Quality.RegularValence6Percent) : "N/A";
            string sValRange = Sqrt3.Quality.InteriorVertexCount > 0 ? $"{Sqrt3.Quality.MinInteriorValence} / {Sqrt3.Quality.MaxInteriorValence}" : "N/A";
            string lValRange = Loop.Quality.InteriorVertexCount > 0 ? $"{Loop.Quality.MinInteriorValence} / {Loop.Quality.MaxInteriorValence}" : "N/A";
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20} | {2,20}", "Interior Valence-6 (%)", sVal6, lVal6));
            sb.AppendLine(string.Format(ci, "{0,-30} | {1,20} | {2,20}", "Interior Valence (Min / Max)", sValRange, lValRange));
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine(string.Format(ci,
                "  Triangle Count Match:   Loop / Sqrt(3) = {0:F3}x  (diff {1:F1}%)",
                TriangleCountRatio, TriangleCountDiffPercent));
            sb.AppendLine(string.Format(ci,
                "  Cross-Scheme Diff:      Max = {0:F6} ({1:F3}% diag), Avg = {2:F6} ({3:F3}% diag), RMS = {4:F6}",
                CrossSchemeDeviation.Max, CrossSchemeDeviation.MaxPercentDiag,
                CrossSchemeDeviation.Avg, CrossSchemeDeviation.AvgPercentDiag,
                CrossSchemeDeviation.Rms));
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine($"  Summary:  Lower Limit Err: {LowerLimitErrorWinner}  |  Higher Quality: {HigherQualityWinner}  |  Faster: {FasterRuntimeWinner}");
            sb.AppendLine("================================================================================");

            return sb.ToString();
        }

        /// <summary>Formats a compact one-line summary suitable for the viewer status bar.</summary>
        public string FormatCompactStatusBar()
        {
            var ci = CultureInfo.InvariantCulture;
            string v6Part = (Sqrt3.Quality.InteriorVertexCount > 0 || Loop.Quality.InteriorVertexCount > 0)
                ? string.Format(ci, "  |  Val-6: {0:F1}% vs {1:F1}%", Sqrt3.Quality.RegularValence6Percent, Loop.Quality.RegularValence6Percent)
                : string.Empty;
            return string.Format(ci,
                "Tris: Sqrt(3) {0:N0} vs Loop {1:N0} ({2:F1}% diff)  |  Limit Avg: {3:F5} vs {4:F5}  |  Cross-Diff Avg: {5:F5}  |  Avg Q: {6:F3} vs {7:F3}{8}  |  Time: {9:F1} ms vs {10:F1} ms",
                Sqrt3.Quality.TriangleCount, Loop.Quality.TriangleCount, TriangleCountDiffPercent,
                Sqrt3.LimitError.Avg, Loop.LimitError.Avg,
                CrossSchemeDeviation.Avg,
                Sqrt3.Quality.AvgTriangleQuality, Loop.Quality.AvgTriangleQuality,
                v6Part,
                Sqrt3.ExecutionTimeMs, Loop.ExecutionTimeMs);
        }
    }

    /// <summary>
    /// Pre-built BVH over a reference triangle mesh (original cage or dense limit surface)
    /// that can be reused across multiple deviation queries on the same model.
    /// </summary>
    public sealed class ReferenceSurface
    {
        internal readonly MeshComparison.TriangleBvh Bvh;
        public int TriangleCount { get; }
        public double Diagonal { get; }

        internal ReferenceSurface(MeshComparison.TriangleBvh bvh, int triangleCount, double diagonal)
        {
            Bvh = bvh;
            TriangleCount = triangleCount;
            Diagonal = diagonal;
        }
    }

    /// <summary>
    /// Evaluates geometric error, triangle shape quality, and BVH-accelerated surface-to-surface
    /// deviations for side-by-side comparison of √3 and Loop subdivision schemes.
    /// </summary>
    public static class MeshComparison
    {
        private const int MaxSurfaceSamples = 8000;

        // --- REFERENCE SURFACE BUILDERS ---

        /// <summary>Builds a reusable BVH reference surface directly from <paramref name="mesh"/>.</summary>
        public static ReferenceSurface BuildReferenceSurface(TriangleMesh mesh, double? diagonalOverride = null)
        {
            double diag = diagonalOverride ?? ComputeBoundingDiagonal(mesh);
            return new ReferenceSurface(new TriangleBvh(mesh), mesh.triangles?.Length ?? 0, diag);
        }

        /// <summary>
        /// Builds a dense √3 reference limit surface (uniformly subdivided up to the triangle budget
        /// and snapped to exact limit positions) for unbiased geometric error evaluation.
        /// </summary>
        public static ReferenceSurface BuildSqrt3ReferenceSurface(
            TriangleMesh originalMesh,
            int maxTris = 350_000)
        {
            double diag = ComputeBoundingDiagonal(originalMesh);
            var sub = new Sqrt3UniformSubdivider();
            TriangleMesh cur = originalMesh.DeepCopy();

            const int maxHalfSteps = 8;
            for (int s = 1; s <= maxHalfSteps; s++)
            {
                if (cur.triangles.Length * 3 > maxTris) break;
                cur = sub.Subdivide(cur, enableBoundarySplit: (s % 2 == 0), performFlip: true);
            }

            cur.SnapSqrt3();
            return new ReferenceSurface(new TriangleBvh(cur), cur.triangles.Length, diag);
        }

        /// <summary>
        /// Builds a dense Loop reference limit surface (uniformly subdivided up to the triangle budget
        /// and snapped to exact limit positions) for unbiased geometric error evaluation.
        /// </summary>
        public static ReferenceSurface BuildLoopReferenceSurface(
            TriangleMesh originalMesh,
            int maxTris = 350_000)
        {
            double diag = ComputeBoundingDiagonal(originalMesh);
            var sub = new LoopUniformSubdivider();
            TriangleMesh cur = originalMesh.DeepCopy();

            const int maxSteps = 6;
            for (int k = 1; k <= maxSteps; k++)
            {
                if (cur.triangles.Length * 4 > maxTris) break;
                cur = sub.Subdivide(cur);
            }

            LoopUniformSubdivider.SnapLoop(cur);
            return new ReferenceSurface(new TriangleBvh(cur), cur.triangles.Length, diag);
        }

        // --- BOUNDING & QUALITY METRICS ---

        /// <summary>Computes the axis-aligned bounding box diagonal of a mesh.</summary>
        public static double ComputeBoundingDiagonal(TriangleMesh mesh)
        {
            if (mesh == null || mesh.points == null || mesh.points.Length == 0)
                return 1.0;

            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

            foreach (var p in mesh.points)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z;
                if (p.Z > maxZ) maxZ = p.Z;
            }

            double dx = maxX - minX;
            double dy = maxY - minY;
            double dz = maxZ - minZ;
            double diag = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return (diag > 1e-12) ? diag : 1.0;
        }

        /// <summary>Computes triangle shape quality and interior angle statistics for a mesh.</summary>
        public static MeshQualityMetrics ComputeQualityMetrics(TriangleMesh mesh)
        {
            if (mesh == null || mesh.points == null || mesh.triangles == null || mesh.triangles.Length == 0)
                return default;

            int triCount = mesh.triangles.Length;
            double sumQuality = 0.0;
            double minQuality = double.MaxValue;
            double minAngleDeg = 180.0;
            double sumMinAngleDeg = 0.0;

            const double qualityScale = 6.928203230275509; // 4 * sqrt(3)
            const double radToDeg = 180.0 / Math.PI;

            for (int i = 0; i < triCount; i++)
            {
                Triangle t = mesh.triangles[i];
                Point3D a = mesh.points[t.V1];
                Point3D b = mesh.points[t.V2];
                Point3D c = mesh.points[t.V3];

                Point3D ab = b - a;
                Point3D bc = c - b;
                Point3D ca = a - c;

                double len2AB = ab.X * ab.X + ab.Y * ab.Y + ab.Z * ab.Z;
                double len2BC = bc.X * bc.X + bc.Y * bc.Y + bc.Z * bc.Z;
                double len2CA = ca.X * ca.X + ca.Y * ca.Y + ca.Z * ca.Z;

                double sumEdgeSq = len2AB + len2BC + len2CA;
                Point3D cross = ab.CrossProduct(c - a);
                double area = 0.5 * cross.Abs();

                double q = (sumEdgeSq > 1e-24) ? Math.Min(1.0, qualityScale * area / sumEdgeSq) : 0.0;
                sumQuality += q;
                if (q < minQuality) minQuality = q;

                double lenAB = Math.Sqrt(len2AB);
                double lenBC = Math.Sqrt(len2BC);
                double lenCA = Math.Sqrt(len2CA);

                double triMinAngle = 0.0;
                if (lenAB > 1e-12 && lenBC > 1e-12 && lenCA > 1e-12)
                {
                    double cosA = ClampUnit(ab.DotProduct(c - a) / (lenAB * lenCA));
                    double cosB = ClampUnit((-ab).DotProduct(bc) / (lenAB * lenBC));
                    double cosC = ClampUnit((-bc).DotProduct(ca) / (lenBC * lenCA));

                    double angA = Math.Acos(cosA) * radToDeg;
                    double angB = Math.Acos(cosB) * radToDeg;
                    double angC = Math.Acos(cosC) * radToDeg;

                    triMinAngle = Math.Min(angA, Math.Min(angB, angC));
                }

                if (triMinAngle < minAngleDeg) minAngleDeg = triMinAngle;
                sumMinAngleDeg += triMinAngle;
            }

            // Compute interior vertex valences via undirected edge incidence counts
            int vCount = mesh.points.Length;
            var edgeCounts = new Dictionary<long, int>(triCount * 3 / 2);
            for (int i = 0; i < triCount; i++)
            {
                Triangle t = mesh.triangles[i];
                AddEdgeCount(edgeCounts, t.V1, t.V2);
                AddEdgeCount(edgeCounts, t.V2, t.V3);
                AddEdgeCount(edgeCounts, t.V3, t.V1);
            }

            int[] valence = new int[vCount];
            bool[] isBoundary = new bool[vCount];

            foreach (var kvp in edgeCounts)
            {
                int u = (int)(kvp.Key >> 32);
                int v = (int)(kvp.Key & 0xFFFFFFFF);
                if (u >= 0 && u < vCount) valence[u]++;
                if (v >= 0 && v < vCount) valence[v]++;

                if (kvp.Value == 1)
                {
                    if (u >= 0 && u < vCount) isBoundary[u] = true;
                    if (v >= 0 && v < vCount) isBoundary[v] = true;
                }
            }

            int interiorCount = 0;
            int valence6Count = 0;
            int minIntVal = int.MaxValue;
            int maxIntVal = 0;

            for (int v = 0; v < vCount; v++)
            {
                if (valence[v] == 0 || isBoundary[v]) continue;
                interiorCount++;
                if (valence[v] == 6) valence6Count++;
                if (valence[v] < minIntVal) minIntVal = valence[v];
                if (valence[v] > maxIntVal) maxIntVal = valence[v];
            }

            return new MeshQualityMetrics
            {
                VertexCount = vCount,
                TriangleCount = triCount,
                AvgTriangleQuality = sumQuality / triCount,
                MinTriangleQuality = minQuality,
                MinAngleDegrees = minAngleDeg,
                AvgMinAngleDegrees = sumMinAngleDeg / triCount,
                InteriorVertexCount = interiorCount,
                RegularValence6Percent = (interiorCount > 0) ? (valence6Count * 100.0 / interiorCount) : 0.0,
                MinInteriorValence = (interiorCount > 0) ? minIntVal : 0,
                MaxInteriorValence = (interiorCount > 0) ? maxIntVal : 0
            };
        }

        private static void AddEdgeCount(Dictionary<long, int> edgeCounts, int a, int b)
        {
            long key = CornerTable.GetEdgeKey(a, b);
            edgeCounts.TryGetValue(key, out int c);
            edgeCounts[key] = c + 1;
        }

        // --- LIMIT SURFACE ERROR METRICS ---

        /// <summary>Evaluates vertex-to-limit-surface deviation under √3 subdivision rules.</summary>
        public static SurfaceDeviationMetrics ComputeSqrt3LimitError(TriangleMesh mesh, double diagonal)
        {
            mesh.EnsureTopology();
            int n = mesh.points.Length;
            if (n == 0) return default;

            double max = 0.0, sum = 0.0, sumSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                double d = mesh.points[i].DistanceTo(mesh.GetLimitPosition(i));
                if (d > max) max = d;
                sum += d;
                sumSq += d * d;
            }

            return SurfaceDeviationMetrics.FromAbsolute(max, sum / n, Math.Sqrt(sumSq / n), diagonal);
        }

        /// <summary>Evaluates vertex-to-limit-surface deviation under Loop subdivision rules.</summary>
        public static SurfaceDeviationMetrics ComputeLoopLimitError(TriangleMesh mesh, double diagonal)
        {
            mesh.EnsureTopology();
            int n = mesh.points.Length;
            if (n == 0) return default;

            double max = 0.0, sum = 0.0, sumSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                double d = mesh.points[i].DistanceTo(LoopUniformSubdivider.GetLimitPosition(mesh, i));
                if (d > max) max = d;
                sum += d;
                sumSq += d * d;
            }

            return SurfaceDeviationMetrics.FromAbsolute(max, sum / n, Math.Sqrt(sumSq / n), diagonal);
        }

        // --- SURFACE-TO-SURFACE DEVIATION (BVH) ---

        /// <summary>Computes one-sided point-to-surface distance from sampled points on <paramref name="queryMesh"/> to <paramref name="referenceSurface"/>.</summary>
        public static SurfaceDeviationMetrics ComputeSurfaceDeviation(TriangleMesh queryMesh, ReferenceSurface referenceSurface)
        {
            if (queryMesh == null || referenceSurface == null ||
                queryMesh.points == null || queryMesh.points.Length == 0 ||
                referenceSurface.TriangleCount == 0)
            {
                return default;
            }

            var samples = CollectSamplePoints(queryMesh, MaxSurfaceSamples);
            EvaluateDirectedDistances(samples, referenceSurface.Bvh, out double max, out double sum, out double sumSq, out int count);

            if (count == 0) return default;
            return SurfaceDeviationMetrics.FromAbsolute(max, sum / count, Math.Sqrt(sumSq / count), referenceSurface.Diagonal);
        }

        /// <summary>Computes one-sided point-to-surface distance from sampled points on <paramref name="queryMesh"/> to <paramref name="referenceMesh"/>.</summary>
        public static SurfaceDeviationMetrics ComputeSurfaceDeviation(TriangleMesh queryMesh, TriangleMesh referenceMesh, double diagonal)
        {
            if (queryMesh == null || referenceMesh == null ||
                queryMesh.points == null || queryMesh.points.Length == 0 ||
                referenceMesh.triangles == null || referenceMesh.triangles.Length == 0)
            {
                return default;
            }

            var bvh = new TriangleBvh(referenceMesh);
            var samples = CollectSamplePoints(queryMesh, MaxSurfaceSamples);
            EvaluateDirectedDistances(samples, bvh, out double max, out double sum, out double sumSq, out int count);

            if (count == 0) return default;
            return SurfaceDeviationMetrics.FromAbsolute(max, sum / count, Math.Sqrt(sumSq / count), diagonal);
        }

        /// <summary>Computes symmetric surface distance (Hausdorff max, mean, and RMS) between two meshes.</summary>
        public static SurfaceDeviationMetrics ComputeSymmetricSurfaceDeviation(TriangleMesh meshA, TriangleMesh meshB, double diagonal)
        {
            if (meshA == null || meshB == null ||
                meshA.triangles == null || meshA.triangles.Length == 0 ||
                meshB.triangles == null || meshB.triangles.Length == 0)
            {
                return default;
            }

            var bvhA = new TriangleBvh(meshA);
            var bvhB = new TriangleBvh(meshB);

            var samplesA = CollectSamplePoints(meshA, MaxSurfaceSamples);
            var samplesB = CollectSamplePoints(meshB, MaxSurfaceSamples);

            EvaluateDirectedDistances(samplesA, bvhB, out double maxAB, out double sumAB, out double sumSqAB, out int countAB);
            EvaluateDirectedDistances(samplesB, bvhA, out double maxBA, out double sumBA, out double sumSqBA, out int countBA);

            int totalCount = countAB + countBA;
            if (totalCount == 0) return default;

            double max = Math.Max(maxAB, maxBA);
            double avg = (sumAB + sumBA) / totalCount;
            double rms = Math.Sqrt((sumSqAB + sumSqBA) / totalCount);

            return SurfaceDeviationMetrics.FromAbsolute(max, avg, rms, diagonal);
        }

        /// <summary>
        /// Builds a complete side-by-side comparison report for a √3 and a Loop result mesh,
        /// measuring unbiased geometric limit-surface deviation against dense reference limit surfaces.
        /// </summary>
        public static SchemeComparisonReport EvaluateComparison(
            string modelName,
            string modeDescription,
            TriangleMesh originalMesh,
            TriangleMesh sqrt3Mesh,
            string sqrt3Desc,
            double sqrt3TimeMs,
            double sqrt3Threshold,
            TriangleMesh loopMesh,
            string loopDesc,
            double loopTimeMs,
            double loopThreshold,
            ReferenceSurface sqrt3RefSurface = null,
            ReferenceSurface loopRefSurface = null,
            ReferenceSurface originalRefSurface = null)
        {
            double diag = ComputeBoundingDiagonal(originalMesh);

            ReferenceSurface origRef = originalRefSurface ?? BuildReferenceSurface(originalMesh, diag);
            int maxRefTris = Math.Max(350_000, Math.Max(sqrt3Mesh.triangles.Length, loopMesh.triangles.Length) * 3);
            ReferenceSurface s3Ref = sqrt3RefSurface ?? BuildSqrt3ReferenceSurface(originalMesh, maxRefTris);
            ReferenceSurface lpRef = loopRefSurface ?? BuildLoopReferenceSurface(originalMesh, maxRefTris);

            var sqrt3Samples = CollectSamplePoints(sqrt3Mesh, MaxSurfaceSamples);
            var loopSamples = CollectSamplePoints(loopMesh, MaxSurfaceSamples);

            // True geometric surface error to each scheme's dense analytical limit surface
            EvaluateDirectedDistances(sqrt3Samples, s3Ref.Bvh, out double sLimMax, out double sLimSum, out double sLimSq, out int sLimN);
            var sqrt3LimitErr = (sLimN > 0)
                ? SurfaceDeviationMetrics.FromAbsolute(sLimMax, sLimSum / sLimN, Math.Sqrt(sLimSq / sLimN), diag)
                : default;

            EvaluateDirectedDistances(loopSamples, lpRef.Bvh, out double lLimMax, out double lLimSum, out double lLimSq, out int lLimN);
            var loopLimitErr = (lLimN > 0)
                ? SurfaceDeviationMetrics.FromAbsolute(lLimMax, lLimSum / lLimN, Math.Sqrt(lLimSq / lLimN), diag)
                : default;

            // Deviation relative to the original coarse control cage
            EvaluateDirectedDistances(sqrt3Samples, origRef.Bvh, out double sOrigMax, out double sOrigSum, out double sOrigSq, out int sOrigN);
            var sqrt3OrigDev = (sOrigN > 0)
                ? SurfaceDeviationMetrics.FromAbsolute(sOrigMax, sOrigSum / sOrigN, Math.Sqrt(sOrigSq / sOrigN), diag)
                : default;

            EvaluateDirectedDistances(loopSamples, origRef.Bvh, out double lOrigMax, out double lOrigSum, out double lOrigSq, out int lOrigN);
            var loopOrigDev = (lOrigN > 0)
                ? SurfaceDeviationMetrics.FromAbsolute(lOrigMax, lOrigSum / lOrigN, Math.Sqrt(lOrigSq / lOrigN), diag)
                : default;

            var crossDev = ComputeSymmetricSurfaceDeviation(sqrt3Mesh, loopMesh, diag);

            double invDiag = (diag > 1e-12) ? (100.0 / diag) : 0.0;

            return new SchemeComparisonReport
            {
                ModelName = modelName,
                ModeDescription = modeDescription,
                BoundingDiagonal = diag,
                Sqrt3 = new SchemeMetrics
                {
                    SchemeName = "Sqrt(3)",
                    StepDescription = sqrt3Desc,
                    MatchedThreshold = sqrt3Threshold,
                    MatchedThresholdPercentDiag = double.IsNaN(sqrt3Threshold) ? double.NaN : sqrt3Threshold * invDiag,
                    ExecutionTimeMs = sqrt3TimeMs,
                    Quality = ComputeQualityMetrics(sqrt3Mesh),
                    LimitError = sqrt3LimitErr,
                    OriginalDeviation = sqrt3OrigDev
                },
                Loop = new SchemeMetrics
                {
                    SchemeName = "Loop",
                    StepDescription = loopDesc,
                    MatchedThreshold = loopThreshold,
                    MatchedThresholdPercentDiag = double.IsNaN(loopThreshold) ? double.NaN : loopThreshold * invDiag,
                    ExecutionTimeMs = loopTimeMs,
                    Quality = ComputeQualityMetrics(loopMesh),
                    LimitError = loopLimitErr,
                    OriginalDeviation = loopOrigDev
                },
                CrossSchemeDeviation = crossDev
            };
        }

        // --- SAMPLING & BVH HELPERS ---

        /// <summary>
        /// Samples vertices, triangle centroids, and edge midpoints so both vertex offsets
        /// (uniform meshes) and chordal interior/edge sag (adaptive meshes) are accurately captured.
        /// </summary>
        private static List<Point3D> CollectSamplePoints(TriangleMesh mesh, int maxSamples)
        {
            int vCount = mesh.points?.Length ?? 0;
            int tCount = mesh.triangles?.Length ?? 0;
            int totalAvailable = vCount + tCount * 4;
            var samples = new List<Point3D>(Math.Min(totalAvailable, maxSamples));

            if (totalAvailable == 0) return samples;

            if (totalAvailable <= maxSamples)
            {
                for (int i = 0; i < vCount; i++)
                    samples.Add(mesh.points[i]);

                for (int i = 0; i < tCount; i++)
                    AddTriangleChordalSamples(mesh, i, samples);

                return samples;
            }

            // Allocate ~25% budget to vertices and ~75% to triangle chordal samples (centroid + 3 edge midpoints)
            int targetVerts = Math.Min(vCount, maxSamples / 4);
            int remaining = maxSamples - targetVerts;
            int targetTris = Math.Min(tCount, Math.Max(1, remaining / 4));

            if (targetVerts > 0)
            {
                double stride = (double)vCount / targetVerts;
                for (int i = 0; i < targetVerts; i++)
                    samples.Add(mesh.points[(int)(i * stride)]);
            }

            if (targetTris > 0 && tCount > 0)
            {
                double stride = (double)tCount / targetTris;
                for (int i = 0; i < targetTris; i++)
                    AddTriangleChordalSamples(mesh, (int)(i * stride), samples);
            }

            return samples;
        }

        private static void AddTriangleChordalSamples(TriangleMesh mesh, int triIdx, List<Point3D> samples)
        {
            Triangle t = mesh.triangles[triIdx];
            Point3D a = mesh.points[t.V1];
            Point3D b = mesh.points[t.V2];
            Point3D c = mesh.points[t.V3];

            samples.Add((a + b + c) / 3.0);
            samples.Add((a + b) * 0.5);
            samples.Add((b + c) * 0.5);
            samples.Add((c + a) * 0.5);
        }

        private static void EvaluateDirectedDistances(
            List<Point3D> samples,
            TriangleBvh targetBvh,
            out double max,
            out double sum,
            out double sumSq,
            out int count)
        {
            max = 0.0;
            sum = 0.0;
            sumSq = 0.0;
            count = samples.Count;

            for (int i = 0; i < samples.Count; i++)
            {
                double distSq = targetBvh.ClosestDistanceSquared(samples[i]);
                double dist = Math.Sqrt(distSq);
                if (dist > max) max = dist;
                sum += dist;
                sumSq += distSq;
            }
        }

        private static double ClampUnit(double v) => (v < -1.0) ? -1.0 : ((v > 1.0) ? 1.0 : v);

        /// <summary>
        /// Binary AABB bounding volume hierarchy for fast exact point-to-triangle distance queries.
        /// </summary>
        internal sealed class TriangleBvh
        {
            private struct TriData
            {
                public Point3D A, B, C;
                public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
                public double CentX, CentY, CentZ;
            }

            private struct Node
            {
                public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
                public int Left;
                public int Right;
                public int Start;
                public int Count;
            }

            private const int LeafThreshold = 8;

            private readonly TriData[] _tris;
            private readonly int[] _indices;
            private readonly List<Node> _nodes;

            public TriangleBvh(TriangleMesh mesh)
            {
                int n = mesh.triangles?.Length ?? 0;
                _tris = new TriData[n];
                _indices = new int[n];
                _nodes = new List<Node>(Math.Max(1, n * 2));

                for (int i = 0; i < n; i++)
                {
                    Triangle t = mesh.triangles[i];
                    Point3D a = mesh.points[t.V1];
                    Point3D b = mesh.points[t.V2];
                    Point3D c = mesh.points[t.V3];

                    _tris[i] = new TriData
                    {
                        A = a,
                        B = b,
                        C = c,
                        MinX = Math.Min(a.X, Math.Min(b.X, c.X)),
                        MinY = Math.Min(a.Y, Math.Min(b.Y, c.Y)),
                        MinZ = Math.Min(a.Z, Math.Min(b.Z, c.Z)),
                        MaxX = Math.Max(a.X, Math.Max(b.X, c.X)),
                        MaxY = Math.Max(a.Y, Math.Max(b.Y, c.Y)),
                        MaxZ = Math.Max(a.Z, Math.Max(b.Z, c.Z)),
                        CentX = (a.X + b.X + c.X) / 3.0,
                        CentY = (a.Y + b.Y + c.Y) / 3.0,
                        CentZ = (a.Z + b.Z + c.Z) / 3.0
                    };
                    _indices[i] = i;
                }

                if (n > 0)
                    BuildNode(0, n);
            }

            private int BuildNode(int start, int count)
            {
                double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
                double cMinX = double.MaxValue, cMinY = double.MaxValue, cMinZ = double.MaxValue;
                double cMaxX = double.MinValue, cMaxY = double.MinValue, cMaxZ = double.MinValue;

                for (int i = start; i < start + count; i++)
                {
                    ref TriData td = ref _tris[_indices[i]];
                    if (td.MinX < minX) minX = td.MinX;
                    if (td.MinY < minY) minY = td.MinY;
                    if (td.MinZ < minZ) minZ = td.MinZ;
                    if (td.MaxX > maxX) maxX = td.MaxX;
                    if (td.MaxY > maxY) maxY = td.MaxY;
                    if (td.MaxZ > maxZ) maxZ = td.MaxZ;

                    if (td.CentX < cMinX) cMinX = td.CentX;
                    if (td.CentY < cMinY) cMinY = td.CentY;
                    if (td.CentZ < cMinZ) cMinZ = td.CentZ;
                    if (td.CentX > cMaxX) cMaxX = td.CentX;
                    if (td.CentY > cMaxY) cMaxY = td.CentY;
                    if (td.CentZ > cMaxZ) cMaxZ = td.CentZ;
                }

                int nodeIdx = _nodes.Count;
                _nodes.Add(new Node
                {
                    MinX = minX,
                    MinY = minY,
                    MinZ = minZ,
                    MaxX = maxX,
                    MaxY = maxY,
                    MaxZ = maxZ,
                    Left = -1,
                    Right = -1,
                    Start = start,
                    Count = count
                });

                if (count <= LeafThreshold)
                    return nodeIdx;

                double ex = cMaxX - cMinX;
                double ey = cMaxY - cMinY;
                double ez = cMaxZ - cMinZ;
                int axis = (ex >= ey && ex >= ez) ? 0 : ((ey >= ez) ? 1 : 2);
                double split = (axis == 0) ? 0.5 * (cMinX + cMaxX) :
                               (axis == 1) ? 0.5 * (cMinY + cMaxY) :
                                             0.5 * (cMinZ + cMaxZ);

                int mid = Partition(start, start + count, axis, split);
                if (mid <= start || mid >= start + count)
                    mid = start + count / 2;

                int leftIdx = BuildNode(start, mid - start);
                int rightIdx = BuildNode(mid, start + count - mid);

                Node node = _nodes[nodeIdx];
                node.Left = leftIdx;
                node.Right = rightIdx;
                node.Count = 0;
                _nodes[nodeIdx] = node;
                return nodeIdx;
            }

            private int Partition(int start, int end, int axis, double split)
            {
                int i = start;
                int j = end - 1;
                while (i <= j)
                {
                    ref TriData td = ref _tris[_indices[i]];
                    double c = (axis == 0) ? td.CentX : ((axis == 1) ? td.CentY : td.CentZ);
                    if (c < split)
                    {
                        i++;
                    }
                    else
                    {
                        int tmp = _indices[i];
                        _indices[i] = _indices[j];
                        _indices[j] = tmp;
                        j--;
                    }
                }
                return i;
            }

            /// <summary>Returns the exact squared Euclidean distance from <paramref name="p"/> to the closest triangle.</summary>
            public double ClosestDistanceSquared(Point3D p)
            {
                if (_nodes.Count == 0) return 0.0;

                double bestDistSq = double.MaxValue;
                int[] stack = new int[64];
                int sp = 0;
                stack[sp++] = 0;

                while (sp > 0)
                {
                    Node node = _nodes[stack[--sp]];
                    if (BoxDistSquared(p, node) >= bestDistSq)
                        continue;

                    if (node.Count > 0)
                    {
                        int end = node.Start + node.Count;
                        for (int i = node.Start; i < end; i++)
                        {
                            ref TriData td = ref _tris[_indices[i]];
                            double dSq = PointToTriangleDistSq(p, td.A, td.B, td.C);
                            if (dSq < bestDistSq) bestDistSq = dSq;
                        }
                    }
                    else
                    {
                        if (sp + 2 >= stack.Length)
                            Array.Resize(ref stack, stack.Length * 2);

                        double dLeft = BoxDistSquared(p, _nodes[node.Left]);
                        double dRight = BoxDistSquared(p, _nodes[node.Right]);

                        // Push farther child first so the closer child is visited first
                        if (dLeft < dRight)
                        {
                            if (dRight < bestDistSq) stack[sp++] = node.Right;
                            if (dLeft < bestDistSq) stack[sp++] = node.Left;
                        }
                        else
                        {
                            if (dLeft < bestDistSq) stack[sp++] = node.Left;
                            if (dRight < bestDistSq) stack[sp++] = node.Right;
                        }
                    }
                }

                return bestDistSq;
            }

            private static double BoxDistSquared(Point3D p, Node b)
            {
                double dx = (p.X < b.MinX) ? (b.MinX - p.X) : ((p.X > b.MaxX) ? (p.X - b.MaxX) : 0.0);
                double dy = (p.Y < b.MinY) ? (b.MinY - p.Y) : ((p.Y > b.MaxY) ? (p.Y - b.MaxY) : 0.0);
                double dz = (p.Z < b.MinZ) ? (b.MinZ - p.Z) : ((p.Z > b.MaxZ) ? (p.Z - b.MaxZ) : 0.0);
                return dx * dx + dy * dy + dz * dz;
            }

            /// <summary>Computes squared distance from point <paramref name="p"/> to triangle (a, b, c).</summary>
            private static double PointToTriangleDistSq(Point3D p, Point3D a, Point3D b, Point3D c)
            {
                Point3D ab = b - a;
                Point3D ac = c - a;
                Point3D ap = p - a;

                double d1 = ab.DotProduct(ap);
                double d2 = ac.DotProduct(ap);
                if (d1 <= 0.0 && d2 <= 0.0) return DistSq(p, a);

                Point3D bp = p - b;
                double d3 = ab.DotProduct(bp);
                double d4 = ac.DotProduct(bp);
                if (d3 >= 0.0 && d4 <= d3) return DistSq(p, b);

                double vc = d1 * d4 - d3 * d2;
                if (vc <= 0.0 && d1 >= 0.0 && d3 <= 0.0)
                {
                    double v = d1 / (d1 - d3);
                    return DistSq(p, a + ab * v);
                }

                Point3D cp = p - c;
                double d5 = ab.DotProduct(cp);
                double d6 = ac.DotProduct(cp);
                if (d6 >= 0.0 && d5 <= d6) return DistSq(p, c);

                double vb = d5 * d2 - d1 * d6;
                if (vb <= 0.0 && d2 >= 0.0 && d6 <= 0.0)
                {
                    double w = d2 / (d2 - d6);
                    return DistSq(p, a + ac * w);
                }

                double va = d3 * d6 - d5 * d4;
                if (va <= 0.0 && (d4 - d3) >= 0.0 && (d5 - d6) >= 0.0)
                {
                    double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                    return DistSq(p, b + (c - b) * w);
                }

                double denom = 1.0 / (va + vb + vc);
                double vBary = vb * denom;
                double wBary = vc * denom;
                return DistSq(p, a + ab * vBary + ac * wBary);
            }

            private static double DistSq(Point3D u, Point3D v)
            {
                double dx = u.X - v.X;
                double dy = u.Y - v.Y;
                double dz = u.Z - v.Z;
                return dx * dx + dy * dy + dz * dz;
            }
        }
    }
}
