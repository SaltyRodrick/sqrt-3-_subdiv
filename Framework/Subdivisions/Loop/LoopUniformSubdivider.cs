using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Uniform Loop subdivision scheme for triangle meshes.
    /// Each iteration splits every triangle 1-to-4 by inserting edge vertices and relaxing
    /// existing vertices, with special handling for open boundaries and sharp creases.
    /// </summary>
    public class LoopUniformSubdivider
    {
        // --- LOOP COEFFICIENTS ---

        /// <summary>
        /// Computes the Loop vertex retention weight for a given valence.
        /// </summary>
        /// <param name="n">Vertex valence.</param>
        /// <returns>Retention weight for the original vertex position.</returns>
        public static double CalculateLoopAlpha(int n)
        {
            if (n < 3) return 1.0;
            double term = (3.0 / 8.0) + (1.0 / 4.0) * Math.Cos(2.0 * Math.PI / n);
            return term * term + (3.0 / 8.0);
        }

        /// <summary>
        /// Computes the limit-surface weight corresponding to a vertex retention weight.
        /// </summary>
        /// <param name="alpha">Vertex retention weight.</param>
        /// <returns>Weight used when projecting onto the limit surface.</returns>
        public static double CalculateLoopLimitBeta(double alpha)
        {
            return 3.0 / (11.0 - 8.0 * alpha);
        }

        // --- PUBLIC API ---

        /// <summary>
        /// Performs multiple iterations of uniform Loop subdivision.
        /// </summary>
        /// <param name="mesh">Input triangle mesh.</param>
        /// <param name="iterations">Number of uniform 1-to-4 refinement steps.</param>
        /// <returns>Subdivided TriangleMesh after the requested number of iterations.</returns>
        public TriangleMesh SubdivideMultiStep(TriangleMesh mesh, int iterations)
        {
            TriangleMesh current = mesh;
            for (int i = 0; i < iterations; i++)
            {
                current = Subdivide(current);
            }
            return current;
        }

        /// <summary>
        /// Performs a single uniform Loop subdivision pass (1-to-4 refinement).
        /// </summary>
        /// <param name="mesh">Input triangle mesh.</param>
        /// <returns>New TriangleMesh containing refined geometry, topology, and propagated sharp edges.</returns>
        public TriangleMesh Subdivide(TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            CornerTable oldTopology = mesh.topology;
            int oldVertexCount = mesh.points.Length;
            int oldTriangleCount = mesh.triangles.Length;

            List<Point3D> newPoints = new List<Point3D>(oldVertexCount + oldTriangleCount * 3 / 2);

            // 1. Relax existing (even) vertices
            for (int vIdx = 0; vIdx < oldVertexCount; vIdx++)
            {
                newPoints.Add(ComputeUpdatedVertex(mesh, vIdx));
            }

            // 2. Insert new edge (odd) vertices, one per unique edge
            Dictionary<long, int> edgeToNewVertex = new Dictionary<long, int>(oldTriangleCount * 3 / 2);
            HashSet<long> newSharpEdges = new HashSet<long>();

            // Map each triangle corner to the midpoint vertex of its opposite edge
            int[] triEdgeMidpoint = new int[oldTriangleCount * 3];

            for (int triIdx = 0; triIdx < oldTriangleCount; triIdx++)
            {
                for (int localCorner = 0; localCorner < 3; localCorner++)
                {
                    int corner = triIdx * 3 + localCorner;
                    int v1 = oldTopology.cornerVertex[MeshAnalysis.NextCorner(corner)];
                    int v2 = oldTopology.cornerVertex[MeshAnalysis.PrevCorner(corner)];
                    long edgeKey = CornerTable.GetEdgeKey(v1, v2);

                    if (!edgeToNewVertex.TryGetValue(edgeKey, out int midIdx))
                    {
                        int oppCorner = oldTopology.cornerOpposite[corner];
                        bool isBoundaryEdge = (oppCorner == -1);
                        bool isSharpEdge = mesh.IsSharpEdge(v1, v2);

                        Point3D midPos;
                        if (isBoundaryEdge || isSharpEdge)
                        {
                            // Midpoint on boundary or sharp crease
                            midPos = (mesh.points[v1] + mesh.points[v2]) * 0.5;
                        }
                        else
                        {
                            // Weighted interior edge point from edge endpoints and opposite vertices
                            int vOpp1 = oldTopology.cornerVertex[corner];
                            int vOpp2 = oldTopology.cornerVertex[oppCorner];
                            midPos = (mesh.points[v1] + mesh.points[v2]) * (3.0 / 8.0) +
                                     (mesh.points[vOpp1] + mesh.points[vOpp2]) * (1.0 / 8.0);
                        }

                        midIdx = newPoints.Count;
                        newPoints.Add(midPos);
                        edgeToNewVertex.Add(edgeKey, midIdx);

                        if (isSharpEdge)
                        {
                            newSharpEdges.Add(CornerTable.GetEdgeKey(v1, midIdx));
                            newSharpEdges.Add(CornerTable.GetEdgeKey(midIdx, v2));
                        }
                    }

                    triEdgeMidpoint[corner] = midIdx;
                }
            }

            // 3. Build 4 child triangles per original triangle preserving CCW winding
            Triangle[] newTriangles = new Triangle[oldTriangleCount * 4];
            for (int triIdx = 0; triIdx < oldTriangleCount; triIdx++)
            {
                Triangle t = mesh.triangles[triIdx];
                int v0 = t.V1;
                int v1 = t.V2;
                int v2 = t.V3;

                // Corner 0 is opposite edge (v1, v2); corner 1 opposite (v2, v0); corner 2 opposite (v0, v1)
                int e12 = triEdgeMidpoint[triIdx * 3 + 0];
                int e20 = triEdgeMidpoint[triIdx * 3 + 1];
                int e01 = triEdgeMidpoint[triIdx * 3 + 2];

                int dst = triIdx * 4;
                newTriangles[dst + 0] = new Triangle(v0, e01, e20);
                newTriangles[dst + 1] = new Triangle(e01, v1, e12);
                newTriangles[dst + 2] = new Triangle(e20, e12, v2);
                newTriangles[dst + 3] = new Triangle(e01, e12, e20);
            }

            TriangleMesh result = new TriangleMesh
            {
                points = newPoints.ToArray(),
                triangles = newTriangles
            };
            result.SetSharpEdges(newSharpEdges);
            result.RebuildTopology();
            return result;
        }

        // --- VERTEX UPDATE, LIMIT POSITION & LIMIT NORMALS ---

        /// <summary>
        /// Computes the relaxed position of an existing vertex for one Loop step,
        /// handling open boundaries, sharp creases, pinned corners, and smooth interiors.
        /// </summary>
        /// <param name="mesh">Source mesh.</param>
        /// <param name="vertexId">Vertex index to update.</param>
        /// <returns>Updated vertex position.</returns>
        private static Point3D ComputeUpdatedVertex(TriangleMesh mesh, int vertexId)
        {
            Point3D v = mesh.points[vertexId];

            // 1. Mesh boundary
            int[] boundaryNeighbors = mesh.topology.GetBoundaryNeighbours(vertexId);
            if (boundaryNeighbors != null)
            {
                if (boundaryNeighbors.Length == 2)
                {
                    return (mesh.points[boundaryNeighbors[0]] + v * 6.0 + mesh.points[boundaryNeighbors[1]]) * 0.125;
                }
                return v;
            }

            // 2. Sharp feature edges (crease vs corner)
            int[] sharpNeighbors = mesh.GetSharpEdgeNeighbours(vertexId);
            if (sharpNeighbors != null)
            {
                if (sharpNeighbors.Length == 2)
                {
                    return (mesh.points[sharpNeighbors[0]] + v * 6.0 + mesh.points[sharpNeighbors[1]]) * 0.125;
                }
                // Corner (>2 sharp edges or single sharp endpoint) -> keep fixed
                return v;
            }

            // Smooth interior vertex relaxation
            int[] oneRing = mesh.topology.VVIncidence(vertexId);
            int n = oneRing.Length;
            if (n < 3) return v;

            Point3D sum = new Point3D();
            for (int i = 0; i < n; i++)
                sum += mesh.points[oneRing[i]];

            Point3D q = sum / n;
            double alpha = CalculateLoopAlpha(n);
            return v * alpha + q * (1.0 - alpha);
        }

        /// <summary>
        /// Computes the limit surface position for a vertex under Loop subdivision.
        /// </summary>
        /// <param name="mesh">Source mesh.</param>
        /// <param name="vertexIndex">Vertex index to evaluate.</param>
        /// <returns>Limit position of the vertex.</returns>
        public static Point3D GetLimitPosition(TriangleMesh mesh, int vertexIndex)
        {
            mesh.EnsureTopology();
            Point3D v = mesh.points[vertexIndex];

            int[] boundaryNeighbors = mesh.topology.GetBoundaryNeighbours(vertexIndex);
            if (boundaryNeighbors != null)
            {
                if (boundaryNeighbors.Length == 2)
                    return Sqrt3SubdividerBase.CalculateBoundaryLimitPos(
                        mesh.points[boundaryNeighbors[0]], v, mesh.points[boundaryNeighbors[1]]);
                return v;
            }

            int[] sharpNeighbors = mesh.GetSharpEdgeNeighbours(vertexIndex);
            if (sharpNeighbors != null)
            {
                if (sharpNeighbors.Length == 2)
                    return Sqrt3SubdividerBase.CalculateBoundaryLimitPos(
                        mesh.points[sharpNeighbors[0]], v, mesh.points[sharpNeighbors[1]]);
                return v;
            }

            int[] oneRing = mesh.topology.VVIncidence(vertexIndex);
            int n = oneRing.Length;
            if (n < 3) return v;

            Point3D sum = new Point3D();
            for (int i = 0; i < n; i++)
                sum += mesh.points[oneRing[i]];

            Point3D q = sum / n;
            double alpha = CalculateLoopAlpha(n);
            double beta = CalculateLoopLimitBeta(alpha);
            return v * beta + q * (1.0 - beta);
        }

        /// <summary>
        /// Computes unit-length per-vertex limit normals from local tangent vectors.
        /// </summary>
        /// <param name="mesh">Mesh to compute normals for.</param>
        /// <returns>Array of per-vertex limit normals.</returns>
        public static Point3D[] ComputeLimitNormals(TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            Point3D[] normals = new Point3D[mesh.points.Length];

            for (int i = 0; i < mesh.points.Length; i++)
            {
                int[] neighbors = mesh.topology.VVIncidence(i);
                int n = neighbors.Length;
                if (n < 2)
                {
                    normals[i] = new Point3D(0, 0, 1);
                    continue;
                }

                int[] boundaryNeighbors = mesh.topology.GetBoundaryNeighbours(i);
                Point3D rawNormal;
                if (boundaryNeighbors != null)
                {
                    Point3D t1 = mesh.points[boundaryNeighbors[1]] - mesh.points[boundaryNeighbors[0]];
                    Point3D t2 = mesh.points[neighbors[Math.Min(1, n - 1)]] - mesh.points[i];
                    rawNormal = t1.CrossProduct(t2);
                }
                else
                {
                    Point3D t1 = new Point3D();
                    Point3D t2 = new Point3D();
                    for (int j = 0; j < n; j++)
                    {
                        double angle = 2.0 * Math.PI * j / n;
                        Point3D p = mesh.points[neighbors[j]];
                        t1 += p * Math.Cos(angle);
                        t2 += p * Math.Sin(angle);
                    }
                    rawNormal = t1.CrossProduct(t2);
                }

                double len = rawNormal.Abs();
                normals[i] = (len > Point3D.EPSILON) ? (rawNormal / len) : new Point3D(0, 0, 1);
            }

            return normals;
        }

        /// <summary>
        /// Projects all vertices of the mesh onto their Loop limit positions
        /// and recomputes limit normals without modifying connectivity.
        /// </summary>
        /// <param name="mesh">Mesh whose vertices and normals are updated in place.</param>
        public static void SnapLoop(TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            Point3D[] newPoints = new Point3D[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                newPoints[i] = GetLimitPosition(mesh, i);
            }
            mesh.points = newPoints;
            mesh.normals = ComputeLimitNormals(mesh);
        }
    }
}
