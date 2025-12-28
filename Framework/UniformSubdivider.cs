using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Implements the uniform sqrt3 subdivision scheme for triangle meshes as described by Leif Kobbelt (2000)
    /// in the paper sqrt(3)-Subdivision
    /// 
    /// This scheme refines the mesh by inserting a vertex at the center of every face and, in the general case,
    /// flipping the original edges. This results in a mesh where the number of triangles increases by a factor of 3
    /// in each step (unlike the factor of 4 in dyadic split schemes like Loop).
    /// </summary>
    public class UniformSubdivider : SubdividerBase
    {
        /// <summary>
        /// Applies the subdivision scheme multiple times in pairs of steps.
        /// Applying the sqrt3 operator twice results in a tri-adic split (1-to-9 refinement)
        /// and realigns the grid axes with the original mesh, undoing the 30-degree rotation 
        /// introduced by a single step.
        /// </summary>
        /// <param name="mesh">The input mesh.</param>
        /// <param name="doubleSteps">The number of double-steps (pairs of iterations) to perform.</param>
        /// <returns>The refined mesh.</returns>
        public TriangleMesh SubdivideMultiStep(TriangleMesh mesh, int doubleSteps)
        {
            TriangleMesh current = mesh;
            for (int i = 0; i < doubleSteps; i++)
            {
                current = Subdivide(current, false); // First step: Standard refinement
                current = Subdivide(current, true); // Second step: Completes the tri-adic split, boundary smoothing is enabled here to effect the cubic B-spline averaging on boundary curves
            }
            return current;
        }

        /// <summary>
        /// Performs a single iteration of the subdivision.
        /// </summary>
        /// <param name="mesh">Input mesh.</param>
        /// <param name="enableBoundarySplit">If true, boundary rules are applied fully (used in the second step of a double-step).</param>
        /// <param name="performFlip">If true (default), edges are flipped (standard sqrt3). If false, only 1-to-3 split is performed.</param>
        /// <returns>A new mesh instance with refined geometry and topology.</returns>
        public TriangleMesh Subdivide(TriangleMesh mesh, bool enableBoundarySplit = false, bool performFlip = true)
        {
            mesh.EnsureTopology();
            CornerTable oldTopo = mesh.topology;
            int nOldVerts = mesh.points.Length;
            int nOldTriangles = mesh.triangles.Length;

            Point3D[] newPoints = new Point3D[nOldVerts + nOldTriangles]; // The new mesh contains all relaxed og vertices plus one new vertex per original face
            for (int i = 0; i < nOldVerts; i++) // Calculate new positions for old verts
            {
                newPoints[i] = GetSqrt3RelaxedVertex(mesh, i, enableBoundarySplit);
            }

            for (int i = 0; i < nOldTriangles; i++) // New verts
            {
                Triangle t = mesh.triangles[i];
                newPoints[nOldVerts + i] = GetCentroid(mesh.points[t.V1], mesh.points[t.V2], mesh.points[t.V3]);
            }

            // Topology reconstruction
            int nNewTris = nOldTriangles * 3; // Every old triangle generates 3 new triangles
            Triangle[] newTriangles = new Triangle[nNewTris];

            int[] newCornerVerts = new int[nNewTris * 3];
            int[] newCornerOpp = new int[nNewTris * 3];
            for (int i = 0; i < newCornerOpp.Length; i++) newCornerOpp[i] = -1; // init

            // Helper dictionary to link directed edges to their opposite corners in the new topology
            Dictionary<long, int> edgeLinker = new Dictionary<long, int>(nNewTris); // Key: Packed edge (u, w), value: Corner index in the new mesh
            TriangleMesh result = new TriangleMesh();
            result.points = newPoints;


            for (int triangleId = 0; triangleId < nOldTriangles; triangleId++) // Iterate over every original triangle and construct the 3 new triangles associated with it
            {
                // Index of the new vertex inserted at the center of this triangle.
                int currCenterVertexId = nOldVerts + triangleId;

                for (int k = 0; k < 3; k++) // Process all corners
                {
                    int currentCorner = triangleId * 3 + k;
                    int currOldVertex = oldTopo.cornerVertex[currentCorner];
                    int nextOldVertex = oldTopo.cornerVertex[MeshAnalysis.NextCorner(currentCorner)]; // currOldVertex -> nextOldVertex defines the edge

                    // Identify the edge (currOldVertex, nextOldVertex) and check its properties
                    int prevCorner = MeshAnalysis.PrevCorner(currentCorner);
                    int oppCorner = oldTopo.cornerOpposite[prevCorner];

                    bool isBoundaryEdge = (oppCorner == -1);
                    bool isSharp = mesh.IsSharpEdge(currOldVertex, nextOldVertex);
                    bool shouldFlip = performFlip && !isBoundaryEdge && !isSharp; // Flip the edge unless it's a boundary or sharp feature

                    int newTriangleId = triangleId * 3 + k;
                    int baseC = newTriangleId * 3;
                    int p1, p2, p3;

                    if (!shouldFlip) // 1-to-3 Split (No Flip) - new triangle: (currOldVertex, nextOldVertex, currCenterVertexId)
                    {
                        p1 = currOldVertex;
                        p2 = nextOldVertex;
                        p3 = currCenterVertexId;

                        if (isSharp) // Preserve sharp edge status in the new mesh
                            result.MarkSharpEdge(currOldVertex, nextOldVertex);
                    }
                    else // Flip - edge (currOldVertex, nextOldVertex) is removed
                    {
                        // A new edge is created connecting the center of the current triangle to the center of the neighbour triangle - new triangle: (currOldVertex, cg, cf)
                        int neighbourTriangle = MeshAnalysis.GetTriangleId(oppCorner);
                        int neighbourCenterVertexId = nOldVerts + neighbourTriangle; // Index of neighbour triangle center

                        p1 = currOldVertex;
                        p2 = neighbourCenterVertexId;
                        p3 = currCenterVertexId;
                    }

                    // Store geometry and topology
                    newTriangles[newTriangleId] = new Triangle(p1, p2, p3);
                    newCornerVerts[baseC + 0] = p1;
                    newCornerVerts[baseC + 1] = p2;
                    newCornerVerts[baseC + 2] = p3;

                    // Link internal edges for adjacency
                    Link(edgeLinker, newCornerOpp, p1, p2, baseC + 2);
                    Link(edgeLinker, newCornerOpp, p2, p3, baseC + 0);
                    Link(edgeLinker, newCornerOpp, p3, p1, baseC + 1);
                }
            }

            result.triangles = newTriangles;
            result.topology = new CornerTable(newCornerVerts, newCornerOpp, newPoints.Length);

            return result;
        }

        /// <summary>
        /// Helper method to establish topological adjacency between triangles by pairing half-edges.
        /// </summary>
        /// <param name="edgeLinker">Temporary dictionary mapping undirected edge keys to the index of the first encountered corner.</param>
        /// <param name="newCornerOpp">The array storing opposite corner indices for the new mesh topology.</param>
        /// <param name="u">The start vertex index of the current directed edge.</param>
        /// <param name="w">The end vertex index of the current directed edge.</param>
        /// <param name="cornerId">The index of the current corner associated with edge u->w.</param>
        private void Link(Dictionary<long, int> edgeLinker, int[] newCornerOpp, int u, int w, int cornerId)
        {
            long key = CornerTable.GetEdgeKey(u, w); // Get unique key
            if (edgeLinker.TryGetValue(key, out int oppCorner)) // Mate found, connect
            {
                newCornerOpp[cornerId] = oppCorner;
                newCornerOpp[oppCorner] = cornerId;
            }
            else // save and wait for mate
            {
                edgeLinker[key] = cornerId;
            }
        }

        /// <summary>
        /// Calculates the new position for an old vertex.
        /// Applies the appropriate mask based on whether the vertex is interior, boundary, or sharp.
        /// </summary>
        /// <param name="mesh">Source mesh.</param>
        /// <param name="vertexId">Index of the vertex to relax.</param>
        /// <param name="enableBoundarySmoothing">Whether to apply the smoothing mask to boundaries.</param>
        /// <returns>The new position of the vertex.</returns>
        private Point3D GetSqrt3RelaxedVertex(TriangleMesh mesh, int vertexId, bool enableBoundarySmoothing)
        {
            int[] boundaryNeighbours = mesh.topology.GetBoundaryNeighbours(vertexId);
            if (boundaryNeighbours == null) // Detect if vertex is on a boundary or a sharp crease
                boundaryNeighbours = mesh.GetSharpEdgeNeighbours(vertexId);

            Point3D vertexOld = mesh.points[vertexId];

            if (boundaryNeighbours != null) // It is
            {
                if (enableBoundarySmoothing && boundaryNeighbours.Length == 2)
                {
                    return CalculateBoundarySmoothingPos(mesh.points[boundaryNeighbours[0]], vertexOld, mesh.points[boundaryNeighbours[1]]); // Apply the cubic B-spline derivation mask
                }
                return vertexOld; // Otherwise keep position fixed
            }
            else // Vertex is interior
            {
                int[] neighbours = mesh.topology.VVIncidence(vertexId);
                int n = neighbours.Length;
                if (n < 2) return vertexOld; // Degenerate case

                Point3D sumNeighbours = new Point3D();
                for (int i = 0; i < n; i++) sumNeighbours += mesh.points[neighbours[i]];

                // Apply the interior relaxation rule derived from eigenanalysis of the subdivision matrix.
                double alpha = CalculateAlpha(n);
                return CalculateRelaxedInteriorPos(vertexOld, sumNeighbours, n, alpha);
            }
        }
    }
}