using System;
using System.Collections.Generic;
using System.Drawing;

namespace Framework
{
    /// <summary>
    /// Uniform √3-subdivision scheme for triangle meshes.
    /// Each pass inserts face centroids (or boundary split points on second half-steps)
    /// and flips interior edges.
    /// </summary>
    public class Sqrt3UniformSubdivider : Sqrt3SubdividerBase
    {
        // --- PUBLIC API ---

        /// <summary>
        /// Perform repeated double-pass subdivision steps.
        /// </summary>
        /// <param name="mesh">Input mesh to be subdivided.</param>
        /// <param name="doubleSteps">Number of double-steps to perform (each double-step contains two Subdivide calls).</param>
        /// <returns>Subdivided TriangleMesh after the requested number of double-steps.</returns>
        public TriangleMesh SubdivideMultiStep(TriangleMesh mesh, int doubleSteps)
        {
            TriangleMesh current = mesh;
            for (int step = 0; step < doubleSteps; step++)
            {
                current = Subdivide(current, enableBoundarySplit: false); // First pass: topological split without boundary cubic step
                current = Subdivide(current, enableBoundarySplit: true); // Second pass: finish tri-adic split and apply cubic smoothing on boundaries
            }
            return current;
        }

        /// <summary>
        /// Perform a single uniform √3 subdivision pass.
        /// <param name="mesh">Input triangle mesh (topology must be available).</param>
        /// <param name="enableBoundarySplit">When true, boundary triangles produce two cubic split points instead of a centroid.</param>
        /// <param name="performFlip">When true, perform edge-flip balancing for interior edges (disabled for sharp or boundary edges).</param>
        /// <returns>A new TriangleMesh containing subdivided geometry and updated topology.</returns>
        public TriangleMesh Subdivide(TriangleMesh mesh, bool enableBoundarySplit = false, bool performFlip = true)
        {
            mesh.EnsureTopology();
            CornerTable oldTopology = mesh.topology;
            int oldVertexCount = mesh.points.Length;
            int oldTriangleCount = mesh.triangles.Length;

            List<Point3D> newPoints = new List<Point3D>(oldVertexCount + oldTriangleCount); // Relax existing vertices but store new positions for old vertices first
            for (int vertexIndex = 0; vertexIndex < oldVertexCount; vertexIndex++)
            {
                newPoints.Add(GetSqrt3RelaxedVertex(mesh, vertexIndex, enableBoundarySplit)); // Relaxation step
            }

            // splitData remembers the link to old vertices and new vertices for each original triangle
            int[][] splitData = new int[oldTriangleCount][];  // For centroid [i]{centroidIdx,-1,-1,-1}, for boundary triangle [i]{m1,m2,v1,v2} (all on the original edge)

            for (int triIndex = 0; triIndex < oldTriangleCount; triIndex++)
            {
                Triangle tri = mesh.triangles[triIndex];
                int boundaryEdgeCorner = -1;

                if (enableBoundarySplit) // Detect if triangle has boundary edge (only when boundary splits are enabled)
                {
                    for (int corner = 0; corner < 3; corner++)
                    {
                        if (oldTopology.cornerOpposite[triIndex * 3 + corner] == -1)
                        {
                            boundaryEdgeCorner = corner;
                            break;
                        }
                    }
                }

                if (boundaryEdgeCorner != -1) // Boundary triangle, create two cubic spline split points
                {
                    // Map corner index to boundary vertex pair (vNear, vFar) consistent with original orientation
                    GetBoundaryVertices(tri, boundaryEdgeCorner, out int vertexNear, out int vertexFar);
                    Point3D posNear = mesh.points[vertexNear];
                    Point3D posFar = mesh.points[vertexFar];

                    // Find outer neighbors along the boundary chain required by cubic mask
                    int outerForNear = GetOtherBoundaryNeighbour(mesh, vertexNear, vertexFar);
                    int outerForFar = GetOtherBoundaryNeighbour(mesh, vertexFar, vertexNear);

                    // Compute insertion points using cubic tri-adic weights if outer neighbors exist
                    Point3D splitPointNear = CalculateBoundarySplitPos(mesh.points[outerForNear], posNear, posFar);
                    Point3D splitPointFar = CalculateBoundarySplitPos(mesh.points[outerForFar], posFar, posNear);

                    int idxNear = AppendPoint(newPoints, splitPointNear);
                    int idxFar = AppendPoint(newPoints, splitPointFar);

                    splitData[triIndex] = new int[] { idxNear, idxFar, vertexNear, vertexFar }; // Store {m1,m2,v1,v2}
                }
                else // Interior triangle, insert centroid
                {
                    Point3D centroid = GetCentroid(mesh.points[tri.V1], mesh.points[tri.V2], mesh.points[tri.V3]);
                    int centroidIdx = AppendPoint(newPoints, centroid);
                    splitData[triIndex] = new int[] { centroidIdx, -1, -1, -1 };
                }
            }

            // Flip phase, produce new triangles using splitData and perform flips where appropriate
            List<Triangle> newTriangleList = new List<Triangle>();

            for (int triangleId = 0; triangleId < oldTriangleCount; triangleId++)
            {
                for (int cornerIndex = 0; cornerIndex < 3; cornerIndex++)
                {
                    int currentCorner = triangleId * 3 + cornerIndex;
                    int currVertex = oldTopology.cornerVertex[currentCorner];
                    int nextVertex = oldTopology.cornerVertex[MeshAnalysis.NextCorner(currentCorner)];
                    int prevCorner = MeshAnalysis.PrevCorner(currentCorner);
                    int oppositeCorner = oldTopology.cornerOpposite[prevCorner];

                    bool isBoundaryEdge = (oppositeCorner == -1); // True if this edge is on mesh boundary
                    bool isSharpEdge = mesh.IsSharpEdge(currVertex, nextVertex);
                    bool shouldFlipEdge = performFlip && !isBoundaryEdge && !isSharpEdge;

                    int[] currTriData = splitData[triangleId];
                    bool isBoundaryInEvenPass = (currTriData[1] != -1); // true if this triangle had boundary split

                    if (isBoundaryEdge && isBoundaryInEvenPass) // Boundary, construct triangle using the two boundary insertions
                    {
                        // Pick which split vertex corresponds to curr/next based on stored near/far mapping
                        int splitIndexForCurr = (currVertex == currTriData[2]) ? currTriData[0] : currTriData[1];
                        int splitIndexForNext = (nextVertex == currTriData[2]) ? currTriData[0] : currTriData[1];
                        int internalVertex = oldTopology.cornerVertex[prevCorner];

                        newTriangleList.Add(new Triangle(internalVertex, splitIndexForCurr, splitIndexForNext)); // CCW winding
                        continue;
                    }

                    int effectiveCenterIdx = ResolveMyEffectiveCenter(currTriData, currVertex, nextVertex); // Either centroid or appropriate boundary split point

                    if (!shouldFlipEdge) // No flip — simple triangle
                    {
                        newTriangleList.Add(new Triangle(currVertex, nextVertex, effectiveCenterIdx));
                    }
                    else // Edge flip required — pick neighbor's appropriate center as flip target
                    {
                        int neighborTriId = MeshAnalysis.GetTriangleId(oppositeCorner);
                        int[] neighborTriData = splitData[neighborTriId];
                        int neighborTargetCenter = ResolveNeighbourTargetCenter(neighborTriData, currVertex, nextVertex);
                        newTriangleList.Add(new Triangle(currVertex, neighborTargetCenter, effectiveCenterIdx));
                    }
                }
            }

            TriangleMesh result = new TriangleMesh(); // Fill result
            result.points = newPoints.ToArray();
            result.triangles = newTriangleList.ToArray();
            result.topology = new CornerTable(result.triangles, result.points.Length);

            return result;
        }

        // --- PRIVATE HELPERS ---

        /// <summary>
        /// Append a new Point3D to the list and return its index.
        /// </summary>
        /// <param name="list">Target list of points to append to.</param>
        /// <param name="point">Point to append.</param>
        /// <returns>Index of the appended point in the list.</returns>
        private int AppendPoint(List<Point3D> list, Point3D point)
        {
            int index = list.Count;
            list.Add(point);
            return index;
        }

        /// <summary>
        /// Map a boundary edge corner id into the two vertex indices (near, far) along that boundary edge.
        /// The mapping preserves the original triangle orientation.
        /// </summary>
        /// <param name="tri">Triangle containing the boundary edge.</param>
        /// <param name="boundaryEdgeCorner">Index of the corner opposite the boundary edge (0..2).</param>
        /// <param name="vertexNear">Output: vertex index closer to the corner ordering.</param>
        /// <param name="vertexFar">Output: other vertex index on the boundary edge.</param>
        private void GetBoundaryVertices(Triangle tri, int boundaryEdgeCorner, out int vertexNear, out int vertexFar)
        {
            if (boundaryEdgeCorner == 0) { vertexNear = tri.V2; vertexFar = tri.V3; return; }
            if (boundaryEdgeCorner == 1) { vertexNear = tri.V3; vertexFar = tri.V1; return; }
            vertexNear = tri.V1; vertexFar = tri.V2;
        }

        /// <summary>
        /// Resolve which split-center (centroid or one of two boundary split points) belongs to the current corner.
        /// </summary>
        /// <param name="triSplitData">Split data for the triangle: either {centroidIdx,-1,-1,-1} or {m1,m2,vNear,vFar}.</param>
        /// <param name="currOldVertex">Current vertex id on the original triangle corner.</param>
        /// <param name="nextOldVertex">Next vertex id in corner order.</param>
        /// <returns>Index of the effective center for the current corner.</returns>
        private int ResolveMyEffectiveCenter(int[] triSplitData, int currOldVertex, int nextOldVertex)
        {
            if (triSplitData[1] == -1) return triSplitData[0]; // interior centroid
            // if boundary-even: decide which of the two split points is the "center" for this corner
            return (currOldVertex == triSplitData[2] || nextOldVertex == triSplitData[2]) ? triSplitData[0] : triSplitData[1];
        }

        /// <summary>
        /// Determine which center from a neighbor triangle to use during an edge flip.
        /// The choice ensures consistent mapping of near/far split points across the shared edge.
        /// </summary>
        /// <param name="neighbourSplitData">Split data for the neighbor triangle.</param>
        /// <param name="currOldVertex">Current corner vertex of the evaluated edge.</param>
        /// <param name="nextOldVertex">Next corner vertex of the evaluated edge.</param>
        /// <returns>Index of the neighbor's center to be used as the flip target.</returns>
        private int ResolveNeighbourTargetCenter(int[] neighbourSplitData, int currOldVertex, int nextOldVertex)
        {
            bool neighbourHasBoundarySplit = (neighbourSplitData[1] != -1);
            if (!neighbourHasBoundarySplit) return neighbourSplitData[0];

            int neighborNear = neighbourSplitData[2];
            int neighborFar = neighbourSplitData[3];
            if (currOldVertex == neighborNear || nextOldVertex == neighborNear) return neighbourSplitData[0];
            if (currOldVertex == neighborFar || nextOldVertex == neighborFar) return neighbourSplitData[1];
            return neighbourSplitData[0];
        }

        /// <summary>
        /// Finds the other boundary neighbour of vertex 'vertexId' that is not 'excludedVertexId'.
        /// Returns -1 if not found (vertex is not a boundary endpoint or insufficient boundary neighbours).
        /// </summary>
        /// <param name="mesh">Mesh providing corner table/topology.</param>
        /// <param name="vertexId">Vertex id on the boundary.</param>
        /// <param name="excludedVertexId">The adjacent boundary vertex to exclude (the 'far' or 'near' partner).</param>
        /// <returns>Index of the other boundary neighbor or -1 if not available.</returns>
        private int GetOtherBoundaryNeighbour(TriangleMesh mesh, int vertexId, int excludedVertexId)
        {
            int[] boundaryNeighbors = mesh.topology.GetBoundaryNeighbours(vertexId);
            if (boundaryNeighbors == null || boundaryNeighbors.Length < 2) return -1;
            if (boundaryNeighbors[0] == excludedVertexId) return boundaryNeighbors[1];
            if (boundaryNeighbors[1] == excludedVertexId) return boundaryNeighbors[0];
            return -1;
        }

        /// <summary>
        /// Compute the sqrt3 relaxation result for an existing vertex.
        /// Uses a 3-point boundary smoothing mask for boundary/crease vertices when enabled,
        /// otherwise applies the interior relaxation mask based on valence α.
        /// </summary>
        /// <param name="mesh">Source mesh providing neighbor information.</param>
        /// <param name="vertexId">Vertex index to relax.</param>
        /// <param name="enableBoundarySmoothing">When true, apply boundary smoothing mask for boundary vertices.</param>
        /// <returns>Relaxed vertex position as Point3D.</returns>
        private Point3D GetSqrt3RelaxedVertex(TriangleMesh mesh, int vertexId, bool enableBoundarySmoothing)
        {
            int[] boundaryNeighbors = mesh.topology.GetBoundaryNeighbours(vertexId);
            if (boundaryNeighbors == null)
                boundaryNeighbors = mesh.GetSharpEdgeNeighbours(vertexId);

            Point3D currentPosition = mesh.points[vertexId];
            if (boundaryNeighbors != null)
            {
                if (enableBoundarySmoothing && boundaryNeighbors.Length == 2) // If boundary smoothing enabled and vertex has exactly two boundary neighbours, use 3-point boundary mask
                {
                    return CalculateBoundarySmoothingPos(mesh.points[boundaryNeighbors[0]], currentPosition, mesh.points[boundaryNeighbors[1]]);
                }
                // otherwise leave boundary/crease vertex unchanged in relaxation pass
                return currentPosition;
            }
            else  // Interior relaxation - average 1-ring neighbors
            {
                int[] oneRing = mesh.topology.VVIncidence(vertexId);
                int valence = oneRing.Length;
                if (valence < 2) return currentPosition;

                Point3D sumNeighbors = new Point3D();
                for (int n = 0; n < valence; n++) sumNeighbors += mesh.points[oneRing[n]];

                double alpha = CalculateAlpha(valence);
                return CalculateRelaxedInteriorPos(currentPosition, sumNeighbors, valence, alpha);
            }
        }
    }
}
