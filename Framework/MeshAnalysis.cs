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
                    return Sqrt3SubdividerBase.CalculateBoundaryLimitPos(n1, p, n2); // tri-point boundary mask
                }
                else // Corner (>2 edges)
                {
                    int[] neighbourss = mesh.topology.VVIncidence(vertexIndex);
                    int ns = neighbourss.Length;

                    Point3D sumNeighbourss = new Point3D();
                    foreach (int nb in neighbourss) sumNeighbourss += mesh.points[nb];
                    return Sqrt3SubdividerBase.CalculateLimitInteriorPos(mesh.points[vertexIndex], sumNeighbourss, ns);
                }
            }

            // 2) Mesh boundary (non-sharp boundary)
            int[] boundaryNeighbours = mesh.topology.GetBoundaryNeighbours(vertexIndex);
            if (boundaryNeighbours != null)
            {
                Point3D p = mesh.points[vertexIndex];
                Point3D n1 = mesh.points[boundaryNeighbours[0]];
                Point3D n2 = mesh.points[boundaryNeighbours[1]];
                return Sqrt3SubdividerBase.CalculateBoundaryLimitPos(n1, p, n2); // same boundary limit mask
            }

            // 3) Interior vertex: use valence-dependent limit formula
            int[] neighbours = mesh.topology.VVIncidence(vertexIndex);
            int n = neighbours.Length;
            if (n < 2) return mesh.points[vertexIndex]; // degenerate: return original

            Point3D sumNeighbours = new Point3D();
            foreach (int nb in neighbours) sumNeighbours += mesh.points[nb]; // accumulate neighbour positions

            return Sqrt3SubdividerBase.CalculateLimitInteriorPos(mesh.points[vertexIndex], sumNeighbours, n);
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
    }
}