using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Framework
{
    /// <summary>
    /// Utility class containing mesh-topology navigation helpers, limit-position
    /// evaluation for the sqrt3 subdivision rules, and several discrete differential
    /// geometry operators (normals, combinatorial/cotan Laplacians, area prep).
    /// </summary>
    public static class MeshAnalysis
    {
        // --- NAVIGATION HELPERS ---
        /// <summary>
        /// Computes the next corner index within the same triangle (0->1->2->0).
        /// </summary>
        /// <param name="c">Corner index.</param>
        /// <returns>Index of next corner in the same triangle.</returns>
        public static int NextCorner(int c) => (c % 3 == 2) ? c - 2 : c + 1;

        /// <summary>
        /// Computes the previous corner index within the same triangle (0<-1<-2<-0).
        /// </summary>
        /// <param name="c">Corner index.</param>
        /// <returns>Index of previous corner in the same triangle.</returns>
        public static int PrevCorner(int c) => (c % 3 == 0) ? c + 2 : c - 1;

        /// <summary>
        /// Returns the triangle index that contains the given corner.
        /// </summary>
        /// <param name="c">Corner index.</param>
        /// <returns>Triangle index (integer division by 3).</returns>
        public static int GetTriangleId(int c) => c / 3;



        // --- LIMIT POSITION LOGIC ---

        /// <summary>
        /// Computes the limit (infinite-subdivision) position for a vertex according to the sqrt3 subdivision rules
        /// Handles feature lines (sharp edges), boundary vertices, and interior vertices.
        /// </summary>
        /// <param name="mesh">Source mesh.</param>
        /// <param name="vertexIndex">Index of the vertex whose limit position is requested.</param>
        /// <returns>Limit position of a vertex.</returns>
        public static Point3D GetLimitPosition(this TriangleMesh mesh, int vertexIndex)
        {
            mesh.EnsureTopology();

            // 1) Feature-lines / sharp edges
            int[] sharpNeighbours = mesh.GetSharpEdgeNeighbours(vertexIndex);

            if (sharpNeighbours != null)
            {
                if (sharpNeighbours.Length == 2) // crease: two sharp adjacent neighbours -> boundary-like rule
                {
                    Point3D p = mesh.points[vertexIndex];
                    Point3D n1 = mesh.points[sharpNeighbours[0]];
                    Point3D n2 = mesh.points[sharpNeighbours[1]];
                    return SubdividerBase.CalculateBoundaryLimitPos(n1, p, n2); // tri-point boundary mask
                }
                else // corner vertex (sharp meets in >2) -> keep original position
                {
                    return mesh.points[vertexIndex];
                }
            }

            // 2) Mesh boundary (non-sharp boundary)
            int[] boundaryNeighbours = mesh.topology.GetBoundaryNeighbours(vertexIndex);
            if (boundaryNeighbours != null)
            {
                Point3D p = mesh.points[vertexIndex];
                Point3D n1 = mesh.points[boundaryNeighbours[0]];
                Point3D n2 = mesh.points[boundaryNeighbours[1]];
                return SubdividerBase.CalculateBoundaryLimitPos(n1, p, n2); // same boundary limit mask
            }

            // 3) Interior vertex: use valence-dependent limit formula
            int[] neighbours = mesh.topology.VVIncidence(vertexIndex);
            int n = neighbours.Length;
            if (n < 2) return mesh.points[vertexIndex]; // degenerate: return original

            Point3D sumNeighbours = new Point3D();
            foreach (int nb in neighbours) sumNeighbours += mesh.points[nb]; // accumulate neighbour positions

            return SubdividerBase.CalculateLimitInteriorPos(mesh.points[vertexIndex], sumNeighbours, n);
        }

        /// <summary>
        /// Returns neighbouring vertices that are connected to a specific vertex via edges marked as sharp.
        /// </summary>
        /// <param name="mesh">Mesh to query (topology required).</param>
        /// <param name="vertexId">Vertex index.</param>
        /// <returns>
        /// The return values follow:
        /// - null: no sharp edge incident
        /// - array of length 2: exactly two sharp neighbours (crease)
        /// - empty array: one or more sharp neighbours but not exactly two (corner)
        /// </returns>
        public static int[] GetSharpEdgeNeighbours(this TriangleMesh mesh, int vertexId)
        {
            mesh.EnsureTopology();
            int[] allNeighbours = mesh.topology.VVIncidence(vertexId);
            List<int> sharpNeighbours = new List<int>();

            foreach (int nb in allNeighbours)
            {
                if (mesh.IsSharpEdge(vertexId, nb)) // test edge marked as sharp in mesh's set
                {
                    sharpNeighbours.Add(nb);
                }
            }

            if (sharpNeighbours.Count == 2) return sharpNeighbours.ToArray(); // crease case
            else if (sharpNeighbours.Count > 0) return new int[0];             // corner or multi-sharp case

            return null; // no incident sharp edges
        }

        /// <summary>
        /// Computes a per-vertex normal intended to approximate the surface normal of the limit surface.
        /// For boundary vertices a two-vector cross product is used; for interior vertices a trigonometric
        /// weighting of neighbour positions is used to produce a robust normal even for irregular valences.
        /// </summary>
        /// <param name="mesh">Mesh to compute normals for (topology required).</param>
        /// <returns>Array of per-vertex normals (unit-length when possible).</returns>
        public static Point3D[] ComputeLimitNormals(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            Point3D[] normals = new Point3D[mesh.points.Length];

            for (int i = 0; i < mesh.points.Length; i++)
            {
                int[] neighbours = mesh.topology.VVIncidence(i);
                int n = neighbours.Length;

                if (n < 2)
                {
                    normals[i] = new Point3D(0, 0, 1); // fallback normal for isolated/degenerate vertices
                    continue;
                }

                int[] boundaryNeighbours = mesh.topology.GetBoundaryNeighbours(i);
                Point3D rawNormal;

                if (boundaryNeighbours != null) // For boundary vertices build two tangent vectors
                {
                    Point3D t1 = mesh.points[boundaryNeighbours[1]] - mesh.points[boundaryNeighbours[0]]; // boundary tangent
                    Point3D internalNeighbour = mesh.points[neighbours[1]]; // pick a neighbour inside fan (assumes ordering)
                    Point3D t2 = internalNeighbour - mesh.points[i];
                    rawNormal = t1.CrossProduct(t2);
                }
                else // For interior vertices compute two trigonometric moment vectors
                {
                    Point3D t1 = new Point3D(0, 0, 0);
                    Point3D t2 = new Point3D(0, 0, 0);

                    for (int j = 0; j < n; j++)
                    {
                        Point3D neighbourP = mesh.points[neighbours[j]];
                        double angle = 2.0 * Math.PI * j / n; // sample angle around vertex (assumes roughly even ordering)
                        t1 += neighbourP * Math.Cos(angle);
                        t2 += neighbourP * Math.Sin(angle);
                    }
                    rawNormal = t1.CrossProduct(t2); // cross-product yields a normal oriented by neighbourhood distribution
                }

                double length = rawNormal.Abs();
                normals[i] = (length > Point3D.EPSILON) ? (rawNormal / length) : new Point3D(0, 0, 1); // normalize or fallback
            }
            return normals;
        }


        
        // --- COMBINATORIAL LAPLACIAN ---

        /// <summary>
        /// Computes the combinatorial (uniform) Laplacian vector.
        /// </summary>
        /// <param name="mesh">Mesh to compute Laplacian for (topology required).</param>
        /// <param name="i">Vertex index.</param>
        /// <returns>Discrete Laplacian vector (point difference).</returns>
        public static Point3D CombinatorialLaplacianVertex(this TriangleMesh mesh, int i)
        {
            mesh.EnsureTopology();
            CornerTable topo = mesh.topology;

            int[] neighbours = topo.VVIncidence(i);
            if (neighbours.Length == 0) return new Point3D(0, 0, 0);

            Point3D originalVertex = mesh.points[i];
            Point3D neighboursSum = new Point3D(0, 0, 0);

            foreach (int neighbourVertexIndex in neighbours)
            {
                neighboursSum += mesh.points[neighbourVertexIndex]; // accumulate neighbour positions
            }

            Point3D average = neighboursSum / (double)neighbours.Length;
            return average - originalVertex; // Laplacian = average - center
        }

        /// <summary>
        /// Computes combinatorial Laplacian for all vertices.
        /// </summary>
        /// <param name="mesh">Mesh to compute Laplacian for.</param>
        /// <returns>Array of Laplacian vectors for each vertex.</returns>
        public static Point3D[] CombinatorialLaplacianAll(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            Point3D[] laplVectors = new Point3D[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                laplVectors[i] = mesh.CombinatorialLaplacianVertex(i);
            }
            return laplVectors;
        }



        // --- COTAN LAPLACIAN ---

        /// <summary>
        /// Computes the cotangent-weighted Laplacian at vertex i using incident triangle areas
        /// </summary>
        /// <param name="mesh">Mesh with corner table topology.</param>
        /// <param name="i">Index of the vertex.</param>
        /// <param name="incidentAreas">Precomputed per-vertex areas.</param>
        /// <returns>Discrete cotan Laplacian vector at vertex i.</returns>
        public static Point3D CotanLaplacianVertex(this TriangleMesh mesh, int vertexId, double[] incidentAreas)
        {
            mesh.EnsureTopology();
            CornerTable topo = mesh.topology;

            int startCorner = topo.vertexFirstCorner[vertexId];
            if (startCorner == -1) return new Point3D(0, 0, 0); // isolated vertex

            // 1) Find the start of the fan (walk clockwise until hitting boundary or completing loop)
            int currCorner = startCorner;
            int fanStartCorner = startCorner;

            while (true)
            {
                int nextCorner = MeshAnalysis.NextCorner(currCorner);
                int oppCorner = topo.cornerOpposite[nextCorner];

                if (oppCorner == -1) { fanStartCorner = currCorner; break; } // boundary encountered -> start here
                if (topo.cornerOpposite[oppCorner] != nextCorner) { fanStartCorner = currCorner; break; } // inconsistent pairing -> stop

                currCorner = MeshAnalysis.NextCorner(oppCorner); // advance to next wedge
                if (currCorner == startCorner) break; // full loop
            }

            // 2) Iterate counter-clockwise from fanStartCorner and accumulate cotangent weights
            Point3D originalVertex = mesh.points[vertexId];
            Point3D laplaceVector = new Point3D(0, 0, 0);

            currCorner = fanStartCorner;
            int loopStart = currCorner;

            do
            {
                int next = MeshAnalysis.NextCorner(currCorner);
                int prev = MeshAnalysis.PrevCorner(currCorner);

                int u_idx = topo.cornerVertex[next]; // neighbour across next corner
                int a_idx = topo.cornerVertex[prev]; // neighbour across previous corner

                Point3D v = originalVertex;
                Point3D u = mesh.points[u_idx];
                Point3D a = mesh.points[a_idx];

                // Compute cotangent of angle at 'a' in triangle (a, v, u)
                Point3D vec_av = v - a;
                Point3D vec_au = u - a;
                double cotAlpha = 0;

                double dotAlpha = vec_av.DotProduct(vec_au);
                double lenCrossAlpha = vec_av.CrossProduct(vec_au).Abs();

                if (lenCrossAlpha > 1e-9)
                    cotAlpha = dotAlpha / lenCrossAlpha; // cot(alpha) = dot / |cross|

                // Similarly compute cotangent of opposite angle if adjacent triangle exists
                double cotBeta = 0;
                int nextOppCorner = topo.cornerOpposite[next];

                if (nextOppCorner != -1 && topo.cornerOpposite[nextOppCorner] == next)
                {
                    int b_idx = topo.cornerVertex[nextOppCorner];
                    Point3D b = mesh.points[b_idx];
                    Point3D vec_bv = v - b;
                    Point3D vec_bu = u - b;

                    double dotBeta = vec_bv.DotProduct(vec_bu);
                    double lenCrossBeta = vec_bv.CrossProduct(vec_bu).Abs();

                    if (lenCrossBeta > 1e-9)
                        cotBeta = dotBeta / lenCrossBeta;
                }

                double weight = 0.5 * (cotAlpha + cotBeta); // as per formula
                laplaceVector += (u - v) * weight; // weighted contribution from neighbour u

                int prevOppCorner = topo.cornerOpposite[prev];

                if (prevOppCorner == -1) break; // reached boundary -> exit
                if (topo.cornerOpposite[prevOppCorner] != prev) break; // inconsistent -> exit

                currCorner = MeshAnalysis.PrevCorner(prevOppCorner); // move to next wedge

            } while (currCorner != loopStart);

            double area = incidentAreas[vertexId];
            if (area < 1e-9) return new Point3D(0, 0, 0);

            return laplaceVector * (1.0 / area); // normalize by dual-area
        }

        /// <summary>
        /// Computes Cotan Laplacian for all vertices.
        /// </summary>
        /// <param name="mesh">Mesh to process.</param>
        /// <returns>Array of cotan Laplacian vectors.</returns>
        public static Point3D[] CotanLaplacianAll(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            double[] areas = PrepareAreas(mesh);
            Point3D[] laplVectors = new Point3D[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                laplVectors[i] = mesh.CotanLaplacianVertex(i, areas);
            }
            return laplVectors;
        }

        /// <summary>
        /// Colorizes mesh vertices based on the magnitude of their discrete Laplacian (curvature approximation).
        /// <param name="mesh">Mesh to be coloured.</param>
        /// </summary>
        public static void ColorizeByLaplacian(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();

            Point3D[] laplacians = mesh.CombinatorialLaplacianAll();

            double[] magnitudes = new double[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                magnitudes[i] = laplacians[i].Abs();
            }

            double[] sortedMagnitudes = (double[])magnitudes.Clone();
            Array.Sort(sortedMagnitudes);

            double median = sortedMagnitudes[sortedMagnitudes.Length / 2];

            // Avoid division by zero (e.g., for a perfectly flat mesh)
            if (median < 1e-9) median = 1.0;

            double scaleInv = 1.0 / (median * 2.0);

            mesh.colors = new ColorRGBA[mesh.points.Length];

            for (int i = 0; i < mesh.points.Length; i++)
            {
                double val = magnitudes[i] * scaleInv;
                if (val > 1.0) val = 1.0;
                if (val < 0.0) val = 0.0;
                mesh.colors[i] = GetHeatMapColor(val);
            }
        }

        /// <summary>
        /// Maps a normalized scalar value [0, 1] to an RGB heat map color (Blue -> Green -> Red).
        /// </summary>
        /// <param name="value">Normalized value between 0.0 (low curvature) and 1.0 (high curvature).</param>
        /// <returns>The corresponding RGBA color.</returns>
        private static ColorRGBA GetHeatMapColor(double value)
        {
            double r = 0, g = 0, b = 0;

            if (value < 0.5)
            {
                // First half: Blue (0.0) -> Green (0.5)
                double t = value * 2.0; // Rescale 0..0.5 to 0..1
                b = 1.0 - t;
                g = t;
            }
            else
            {
                // Second half: Green (0.5) -> Red (1.0)
                double t = (value - 0.5) * 2.0; // Rescale 0.5..1 to 0..1
                g = 1.0 - t;
                r = t;
            }

            // Convert normalized [0..1] double to [0..255] byte
            byte R = (byte)(r * 255);
            byte G = (byte)(g * 255);
            byte B = (byte)(b * 255);
            byte A = 255; // Fully opaque

            return new ColorRGBA(R, G, B, A);
        }



        // --- AREA PREPARATION ---

        /// <summary>
        /// Prepares per-vertex incident area estimates by summing contributions from adjacent triangles.
        /// </summary>
        /// <param name="mesh">Mesh whose triangles are used for area accumulation.</param>
        /// <returns>Array of per-vertex areas.</returns>
        private static double[] PrepareAreas(TriangleMesh mesh)
        {
            double[] incidentAreas = new double[mesh.points.Length];
            for (int i = 0; i < mesh.triangles.Length; i++)
            {
                Triangle t = mesh.triangles[i];
                AddArea(incidentAreas, t, mesh.points[t.V1], mesh.points[t.V2], mesh.points[t.V3]);
            }
            return incidentAreas;
        }

        /// <summary>
        /// Adds the area contributions of a single triangle to the three incident vertices.
        /// The method follows the standard approach: compute edge lengths, barycentric-like weights d1,d2,d3,
        /// detect obtuse cases (negative weight) and fall back to half-triangle distributions when necessary.
        /// </summary>
        /// <param name="incidentAreas">Array to accumulate into (indexed by vertex id).</param>
        /// <param name="t">Triangle (vertex indices used to index into incidentAreas).</param>
        /// <param name="v1">Position of triangle vertex V1.</param>
        /// <param name="v2">Position of triangle vertex V2.</param>
        /// <param name="v3">Position of triangle vertex V3.</param>
        private static void AddArea(double[] incidentAreas, Triangle t, Point3D v1, Point3D v2, Point3D v3)
        {
            Point3D v1v2Half = 0.5 * (v1 + v2); // midpoints used for decomposition
            Point3D v2v3Half = 0.5 * (v2 + v3);
            Point3D v3v1Half = 0.5 * (v3 + v1);

            double aa = (v2 - v3).Abs(); // length opposite v1
            double bb = (v3 - v1).Abs(); // length opposite v2
            double cc = (v2 - v1).Abs(); // length opposite v3
            if (aa < 1e-9 || bb < 1e-9 || cc < 1e-9) return; // degenerate triangle -> ignore

            // Compute barycentric-like weights proportional to edge lengths and angles
            double d1 = aa * (bb + cc - aa);
            double d2 = bb * (cc + aa - bb);
            double d3 = cc * (aa + bb - cc);
            double dSum = d1 + d2 + d3;
            if (Math.Abs(dSum) < 1e-9) return; // degenerate weights -> ignore
            d1 /= dSum; d2 /= dSum; d3 /= dSum; // normalize to sum=1

            // If any di < 0 then triangle is obtuse at that corner; use fallback decomposition
            if (d1 < 0)
            {
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, v2v3Half) + TriangleArea(v1v2Half, v1, v2v3Half);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, v2v3Half);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, v3v1Half);
            }
            else if (d2 < 0)
            {
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, v1v2Half);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, v3v1Half) + TriangleArea(v3v1Half, v2, v2v3Half);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, v3v1Half);
            }
            else if (d3 < 0)
            {
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, v1v2Half);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, v2v3Half);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, v1v2Half) + TriangleArea(v1v2Half, v3, v3v1Half);
            }
            else
            {
                // Non-obtuse case: distribute by circumcenter-based decomposition
                Point3D circumcenter = d1 * v1 + d2 * v2 + d3 * v3; // weighted combination -> circumcenter
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, circumcenter) + TriangleArea(v1v2Half, v1, circumcenter);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, circumcenter) + TriangleArea(v2v3Half, v2, circumcenter);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, circumcenter) + TriangleArea(v3v1Half, v3, circumcenter);
            }
        }

        /// <summary>
        /// Computes the area of triangle (v1,v2,v3) using Heron's formula.
        /// Returns 0 for degenerate or numerically invalid triangles.
        /// </summary>
        /// <param name="v1">First vertex position.</param>
        /// <param name="v2">Second vertex position.</param>
        /// <param name="v3">Third vertex position.</param>
        /// <returns>Triangle area.</returns>
        private static double TriangleArea(Point3D v1, Point3D v2, Point3D v3)
        {
            double a = v1.DistanceTo(v2);
            double b = v2.DistanceTo(v3);
            double c = v3.DistanceTo(v1);
            double sp = (a + b + c) / 2.0; // semiperimeter
            double areaSq = sp * (sp - a) * (sp - b) * (sp - c); // Heron's formula
            if (areaSq <= 0) return 0; // fallback
            return Math.Sqrt(areaSq);
        }
    }
}