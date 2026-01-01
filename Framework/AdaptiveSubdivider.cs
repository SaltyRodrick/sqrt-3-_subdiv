using System;
using System.Collections.Generic;
using System.Linq;

namespace Framework
{
    /// <summary>
    /// Adaptive implementation of the √3 subdivision strategy.
    /// 
    /// This class implements the adaptive subdivision algorithm described
    /// in Kobbelt's "√3-Subdivision" paper. The implementation stores an
    /// adaptive triangle/vertex hierarchy (AdpTriangle / AdpVertex) and
    /// performs selective refinement according to an adaptivity criterion.
    /// </summary>
    public class AdaptiveSubdivider : SubdividerBase
    {
        /// <summary>
        /// Relaxation alpha used for vertices on sharp features (crease/boundary).
        /// Matches the sharp-edge alpha used in boundary/crease handling.
        /// </summary>
        private const double SharpAlpha = 8.0 / 27.0;

        /// <summary>
        /// Enumeration of supported adaptive subdivision stopping criteria.
        /// - EdgeLength: subdivide when an edge length exceeds a threshold.
        /// - ApproxError: subdivide based on approximation error to vertex limit positions.
        /// - Curvature: subdivide when discrete curvature (angle between normals) exceeds threshold.
        /// </summary>
        private enum SubdivCriterion
        {
            /// <summary>Criterion based on geometric edge length.</summary>
            EdgeLength = 0,
            /// <summary>Criterion based on max per-vertex approximation error.</summary>
            ApproxError = 1,
            /// <summary>Criterion based on discrete curvature angle (radians).</summary>
            Curvature = 2
        }

        // --- INNER CLASSES ---
        /// <summary>
        /// Adaptive vertex record used during adaptive refinement.
        /// </summary>
        private class AdpVertex
        {
            /// <summary> Index into the adaptive vertex list.</summary>
            public int Index;
            /// <summary> The position at insertion time.</summary>
            public Point3D OriginalPos;
            /// <summary> The precomputed limit position.</summary>
            public Point3D LimitPos;
            /// <summary> Iteration when the vertex was inserted.</summary>
            public int CreationIteration;
            /// <summary> ´Valence-dependent α used for multistep relaxation.</summary>
            public double RelaxationAlpha;

            public AdpVertex(int index, Point3D original, Point3D limit, int creationIter, double alpha)
            {
                Index = index;
                OriginalPos = original;
                LimitPos = limit;
                CreationIteration = creationIter;
                RelaxationAlpha = alpha;
            }

            /// <summary>
            /// Get the vertex position corresponding to a given subdivision iteration.
            /// <param name="currentIteration">The current subdivision iteration index.</param>
            /// <returns>The interpolated vertex position for the requested iteration.</returns>
            public Point3D GetPos(int currentIteration)
            {
                int stepsSinceCreation = currentIteration - CreationIteration;
                if (stepsSinceCreation <= 0) return OriginalPos;

                double baseValue = (2.0 / 3.0) - RelaxationAlpha; // Gamma = (2/3 - alpha)^m  (MULTISTEP RULE)
                double gamma = Math.Pow(baseValue, stepsSinceCreation);

                return OriginalPos * gamma + LimitPos * (1.0 - gamma); // Interpolate between original insertion position and limit position
            }
        }

        /// <summary>
        /// Adaptive triangle record used to represent the subdivision hierarchy.
        /// The class also provides a helper to find the neighbor index for a given triangle.
        /// </summary>
        private class AdpTriangle
        {
            /// <summary> Original triangle id (for reference).</summary>
            public int Id;
            /// <summary> Indices into the AdpVertex list (size 3).</summary>
            public int[] Vertices = new int[3];
            /// <summary> Adjacency references opposite V0,V1,V2 respectively.</summary>
            public AdpTriangle[] Neighbors = new AdpTriangle[3];
            /// <summary> Refinement generation (0 = original).</summary>
            public int Generation = 0;
            /// <summary> True if the triangle is a leaf in the current adaptive hierarchy.</summary>
            public bool IsActive = true;

            /// <summary>
            /// Return which neighbor slot references the supplied triangle, or -1 if not found.
            /// </summary>
            /// <param name="target">Neighbor triangle to locate.</param>
            /// <returns>Index 0..2 of neighbor slot or -1 if not present.</returns>
            public int GetNeighborIndex(AdpTriangle target)
            {
                if (Neighbors[0] == target) return 0;
                if (Neighbors[1] == target) return 1;
                if (Neighbors[2] == target) return 2;
                return -1;
            }
        }

        /// <summary>Adaptive vertex list storing all AdpVertex records. </summary>
        private List<AdpVertex> _adpVertices;
        /// <summary>Adaptive triangle list representing the current subdivision hierarchy.</summary>
        private List<AdpTriangle> _adpTriangles;
        /// <summary>Currently selected subdivision criterion controlling adaptive refinement (edge length, approx error, or curvature).</summary>
        private SubdivCriterion _subdivisionCriterion = SubdivCriterion.EdgeLength;
        /// <summary>Threshold value used by the selected subdivision criterion to decide whether a triangle should be split.</summary>
        private double _subdivisionThreshold;

        // --- PUBLIC API ---
        /// <summary>
        /// Subdivide an input triangle mesh adaptively according to a chosen criterion.
        /// <param name="originalMesh">Input mesh to be adaptively subdivided. The mesh's topology will be used.</param>
        /// <param name="adpCriteriaIdx">Index selecting the subdivision criterion (0=edge length,1=approx error,2=curvature).</param>
        /// <param name="adpThreshold">Threshold value used by the chosen criterion.</param>
        /// <param name="maxIter">Maximum number of adaptive refinement iterations (stopping condition).</param>
        /// <returns>A new TriangleMesh representing the adaptively subdivided mesh at the final iteration.</returns>
        public TriangleMesh Subdivide(TriangleMesh originalMesh, int adpCriteriaIdx, double adpThreshold, int maxIter)
        {
            originalMesh.EnsureTopology();
            InitializeAdpMesh(originalMesh);

            _subdivisionCriterion = (SubdivCriterion)adpCriteriaIdx;
            _subdivisionThreshold = adpThreshold;

            for (int iteration = 0; iteration < maxIter; iteration++)
            {
                bool anySplitThisIteration = false;
                var activeLeaves = _adpTriangles.Where(tr => tr.IsActive).ToList();

                foreach (var tri in activeLeaves)
                {
                    if (tri.IsActive && ShouldSubdivide(tri, iteration))
                    {
                        ProcessSplitIterative(tri, iteration);
                        anySplitThisIteration = true;
                    }
                }
                if (!anySplitThisIteration) break;
            }

            return RebuildMesh(maxIter);
        }

        // --- CORE LOGIC ---

        /// <summary>
        /// Initialize the adaptive data structures from the provided mesh.
        /// This builds the AdpVertex list (storing original and limit positions)
        /// and the initial AdpTriangle list with neighbor wiring derived from the
        /// mesh topology (cornerOpposite table).
        /// </summary>
        /// <param name="mesh">Input triangle mesh that must have topology available.</param>
        private void InitializeAdpMesh(TriangleMesh mesh)
        {
            _adpVertices = new List<AdpVertex>();
            _adpTriangles = new List<AdpTriangle>();
            var topology = mesh.topology;

            for (int vertexIndex = 0; vertexIndex < mesh.points.Length; vertexIndex++) // Create AdpVertex entries for every mesh vertex
            {
                Point3D originalPosition = mesh.points[vertexIndex];
                Point3D limitPosition = mesh.GetLimitPosition(vertexIndex);
                int[] oneRing = topology.VVIncidence(vertexIndex);
                bool isBoundaryVertex = topology.GetBoundaryNeighbours(vertexIndex) != null;
                int[] sharpEdgeNeighbours = mesh.GetSharpEdgeNeighbours(vertexIndex);
                bool isSharpFeature = isBoundaryVertex || (sharpEdgeNeighbours != null && sharpEdgeNeighbours.Length >= 2);
                double alphaForVertex = isSharpFeature ? SharpAlpha : CalculateAlpha(oneRing.Length);

                _adpVertices.Add(new AdpVertex(vertexIndex, originalPosition, limitPosition, 0, alphaForVertex));
            }

            for (int triIndex = 0; triIndex < mesh.triangles.Length; triIndex++) // Create AdpTriangle skeletons from mesh triangles
            {
                var sourceTri = mesh.triangles[triIndex];
                var adpTri = new AdpTriangle { Id = triIndex, Generation = 0, IsActive = true };
                adpTri.Vertices[0] = sourceTri.V1; adpTri.Vertices[1] = sourceTri.V2; adpTri.Vertices[2] = sourceTri.V3;
                _adpTriangles.Add(adpTri);
            }

            for (int triIndex = 0; triIndex < _adpTriangles.Count; triIndex++) // Wire neighbor references using cornerOpposite table
            {
                var adpTri = _adpTriangles[triIndex];
                for (int cornerIndex = 0; cornerIndex < 3; cornerIndex++)
                {
                    int cornerId = triIndex * 3 + cornerIndex;
                    int oppositeCorner = topology.cornerOpposite[cornerId];
                    if (oppositeCorner != -1)
                        adpTri.Neighbors[cornerIndex] = _adpTriangles[MeshAnalysis.GetTriangleId(oppositeCorner)];
                }
            }
        }

        /// <summary>
        /// Iterative split processor (DFS) that enforces ordering constraints from the multi-step rule.
        /// <param name="startTriangle">Triangle to start processing from (active leaf).</param>
        /// <param name="currentIteration">Current adaptation iteration index (used for vertex timestamps).</param>
        /// </summary>
        private void ProcessSplitIterative(AdpTriangle startTriangle, int currentIteration)
        {
            Stack<AdpTriangle> processingStack = new Stack<AdpTriangle>();
            processingStack.Push(startTriangle);

            while (processingStack.Count > 0)
            {
                AdpTriangle currentTriangle = processingStack.Peek();

                if (!currentTriangle.IsActive)
                {
                    processingStack.Pop();
                    continue;
                }

                if (currentTriangle.Generation % 2 == 0) // Even-generation triangles, trisection via centroid
                {
                    AdpTriangle olderActiveNeighbor = FindOlderActiveNeighbor(currentTriangle);
                    if (olderActiveNeighbor != null)
                    {
                        // If an adjacent odd triangle is older, split it first (look-ahead requirement)
                        processingStack.Push(olderActiveNeighbor);
                        continue;
                    }

                    Perform1to3Split(currentTriangle, currentIteration);
                    processingStack.Pop();
                }
                else // Odd-generation triangles, edge-flip balancing or boundary split if on boundary
                {
                    AdpTriangle neighborAcrossBase = currentTriangle.Neighbors[0]; // Base neighbor (opposite V0)
                    if (neighborAcrossBase == null) // Boundary, split boundary edge
                    {
                        SplitBoundaryEdge(currentTriangle, 0, currentIteration);
                        processingStack.Pop();
                        continue;
                    }

                    if (neighborAcrossBase.Generation < currentTriangle.Generation) // Ensure neighbor generation is not older than current
                    {
                        processingStack.Push(neighborAcrossBase);
                        continue;
                    }

                    PerformEdgeFlip(currentTriangle, neighborAcrossBase);
                    processingStack.Pop();
                }
            }
        }

        /// <summary>
        /// Return an adjacent neighbor that is active and has smaller generation (older).
        /// </summary>
        /// <param name="triangle">Triangle whose neighbors to query.</param>
        /// <returns>Older active neighbor triangle or null when none found.</returns>
        private AdpTriangle FindOlderActiveNeighbor(AdpTriangle triangle)
        {
            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                var neighborTri = triangle.Neighbors[neighborIndex];
                if (neighborTri != null && neighborTri.IsActive && neighborTri.Generation < triangle.Generation)
                    return neighborTri;
            }
            return null;
        }

        /// <summary>
        /// Append a new adaptive vertex to the vertex list.
        /// </summary>
        /// <param name="originalPosition">Insertion/original position for the vertex.</param>
        /// <param name="limitPosition">Precomputed limit position of the vertex.</param>
        /// <param name="creationIteration">Iteration index when vertex is created.</param>
        /// <param name="relaxationAlpha">Per-vertex relaxation alpha used by the multi-step rule.</param>
        /// <returns>Index of the newly added adaptive vertex.</returns>
        private int AddVertex(Point3D originalPosition, Point3D limitPosition, int creationIteration, double relaxationAlpha)
        {
            int newIndex = _adpVertices.Count;
            _adpVertices.Add(new AdpVertex(newIndex, originalPosition, limitPosition, creationIteration, relaxationAlpha));
            return newIndex;
        }

        /// <summary>
        /// Compute the centroid of a triangle using the vertex positions at a given iteration.
        /// This is used to predict neighbor centers (look-ahead) when inserting a triangle centroid.
        /// </summary>
        /// <param name="triangle">Adaptive triangle whose centroid to compute.</param>
        /// <param name="iterTime">Iteration at which to evaluate vertex positions.</param>
        /// <returns>Centroid position as Point3D.</returns>
        private Point3D ComputeTriangleCenter(AdpTriangle triangle, int iterTime)
        {
            Point3D pos0 = _adpVertices[triangle.Vertices[0]].GetPos(iterTime);
            Point3D pos1 = _adpVertices[triangle.Vertices[1]].GetPos(iterTime);
            Point3D pos2 = _adpVertices[triangle.Vertices[2]].GetPos(iterTime);
            return GetCentroid(pos0, pos1, pos2);
        }

        /// <summary>
        /// Factory helper to create a new AdpTriangle with the provided generation and vertex indices.
        /// </summary>
        private AdpTriangle CreateTriangle(int generation, int vertexIndex0, int vertexIndex1, int vertexIndex2)
        {
            var tri = new AdpTriangle { Generation = generation };
            tri.Vertices = new int[] { vertexIndex0, vertexIndex1, vertexIndex2 };
            return tri;
        }

        /// <summary>
        /// Find which corner (0..2) of the triangle matches the provided global/adaptive vertex index.
        /// </summary>
        /// <param name="tri">Triangle to inspect.</param>
        /// <param name="globalVertexIndex">Adaptive vertex index to find.</param>
        /// <returns>Local corner index 0..2 or -1 when not found.</returns>
        private int FindVertexIndex(AdpTriangle tri, int globalVertexIndex)
        {
            for (int i = 0; i < 3; i++) if (tri.Vertices[i] == globalVertexIndex) return i;
            return -1;
        }

        /// <summary>
        /// Perform the 1-to-3 split for an even-generation triangle.
        /// </summary>
        /// <param name="triangle">Triangle to subdivide (must be active and even generation).</param>
        /// <param name="iterTime">Current iteration/time used for evaluating dynamic vertex positions.</param>
        private void Perform1to3Split(AdpTriangle triangle, int iterTime)
        {
            // get vertex positions at current iteration
            Point3D posA = _adpVertices[triangle.Vertices[0]].GetPos(iterTime);
            Point3D posB = _adpVertices[triangle.Vertices[1]].GetPos(iterTime);
            Point3D posC = _adpVertices[triangle.Vertices[2]].GetPos(iterTime);
            Point3D triangleCentroid = GetCentroid(posA, posB, posC);

            // Neighbor centers (or look-ahead), include triangle centroid plus centers of adjacent triangles
            Point3D neighborCentersSum = posA + posB + posC;
            int targetValence = 3; // starts with 3 (the three corner vertices)
            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                var adjacentTri = triangle.Neighbors[neighborIndex];
                if (adjacentTri != null)
                {
                    // Compute neighbor triangle center (either existing or current prediction)
                    Point3D adjacentCenter = ComputeTriangleCenter(adjacentTri, iterTime);
                    neighborCentersSum += adjacentCenter;
                    targetValence++;
                }
            }

            // Compute limit position assuming final valence (usually 6 for interior insertion)
            Point3D centerLimit = CalculateLimitInteriorPos(triangleCentroid, neighborCentersSum, targetValence);
            double alphaForNewVertex = CalculateAlpha(targetValence);
            int centerVertexIndex = AddVertex(triangleCentroid, centerLimit, iterTime, alphaForNewVertex);

            // Create child triangles with neighbor references
            AdpTriangle child0 = CreateTriangle(triangle.Generation + 1, centerVertexIndex, triangle.Vertices[1], triangle.Vertices[2]);
            AdpTriangle child1 = CreateTriangle(triangle.Generation + 1, centerVertexIndex, triangle.Vertices[2], triangle.Vertices[0]);
            AdpTriangle child2 = CreateTriangle(triangle.Generation + 1, centerVertexIndex, triangle.Vertices[0], triangle.Vertices[1]);

            // Wire children neighbors - inherit outer neighbor and reference siblings
            child0.Neighbors[0] = triangle.Neighbors[0]; child0.Neighbors[1] = child1; child0.Neighbors[2] = child2;
            child1.Neighbors[0] = triangle.Neighbors[1]; child1.Neighbors[1] = child2; child1.Neighbors[2] = child0;
            child2.Neighbors[0] = triangle.Neighbors[2]; child2.Neighbors[1] = child0; child2.Neighbors[2] = child1;

            // Update neighbors that referenced the original triangle to now reference appropriate child
            UpdateNeighborReference(triangle, 0, child0);
            UpdateNeighborReference(triangle, 1, child1);
            UpdateNeighborReference(triangle, 2, child2);

            _adpTriangles.Add(child0); _adpTriangles.Add(child1); _adpTriangles.Add(child2);
            triangle.IsActive = false;
        }

        /// <summary>
        /// Perform an edge-flip balancing operation for an odd-generation triangle paired with a neighbor.
        /// The flip re-triangulates the quad formed by the two triangles and creates two child triangles
        /// at the next generation, updating neighbor references accordingly.
        /// </summary>
        /// <param name="triangle">Odd-generation triangle to be flipped.</param>
        /// <param name="neighborTriangle">Neighbor triangle across the base edge (must be present).</param>
        private void PerformEdgeFlip(AdpTriangle triangle, AdpTriangle neighborTriangle)
        {
            int pivotVertexIndex = triangle.Vertices[0];
            int vertexAIndex = triangle.Vertices[1];
            int vertexBIndex = triangle.Vertices[2];

            int neighborOppositeIndex = neighborTriangle.GetNeighborIndex(triangle);
            int oppositeVertexIndex = neighborTriangle.Vertices[neighborOppositeIndex];

            AdpTriangle newTri1 = CreateTriangle(triangle.Generation + 1, pivotVertexIndex, vertexAIndex, oppositeVertexIndex);
            AdpTriangle newTri2 = CreateTriangle(triangle.Generation + 1, pivotVertexIndex, oppositeVertexIndex, vertexBIndex);

            int idxBInNeighbor = FindVertexIndex(neighborTriangle, vertexBIndex);
            int idxAInNeighbor = FindVertexIndex(neighborTriangle, vertexAIndex);

            AdpTriangle neighborOppositeOfMQ = neighborTriangle.Neighbors[idxBInNeighbor];
            AdpTriangle neighborOppositeOfMB = neighborTriangle.Neighbors[idxAInNeighbor];
            AdpTriangle triNeighborTA = triangle.Neighbors[2];
            AdpTriangle triNeighborTB = triangle.Neighbors[1];

            newTri1.Neighbors[0] = neighborOppositeOfMQ; newTri1.Neighbors[1] = newTri2; newTri1.Neighbors[2] = triNeighborTA;
            newTri2.Neighbors[0] = neighborOppositeOfMB; newTri2.Neighbors[1] = triNeighborTB; newTri2.Neighbors[2] = newTri1;

            UpdateNeighborReference(neighborOppositeOfMQ, neighborTriangle, newTri1);
            UpdateNeighborReference(triNeighborTA, triangle, newTri1);
            UpdateNeighborReference(neighborOppositeOfMB, neighborTriangle, newTri2);
            UpdateNeighborReference(triNeighborTB, triangle, newTri2);

            _adpTriangles.Add(newTri1); _adpTriangles.Add(newTri2);
            triangle.IsActive = false; neighborTriangle.IsActive = false;
        }

        /// <summary>
        /// Split a boundary triangle by inserting two vertices along the boundary edge (tri-adic / cubic split).
        /// <param name="triangle">Boundary triangle to split.</param>
        /// <param name="edgeCornerIndex">Index of the interior corner (opposite the boundary edge).</param>
        /// <param name="iterTime">Current iteration/time used to evaluate positions.</param>
        private void SplitBoundaryEdge(AdpTriangle triangle, int edgeCornerIndex, int iterTime)
        {
            int interiorCornerIndex = edgeCornerIndex;                // index of P (interior corner)
            int boundaryCornerAIndex = (edgeCornerIndex + 1) % 3;     // index of A (boundary)
            int boundaryCornerBIndex = (edgeCornerIndex + 2) % 3;     // index of B (boundary)

            int interiorVertexIndex = triangle.Vertices[interiorCornerIndex];
            int boundaryAIndex = triangle.Vertices[boundaryCornerAIndex];
            int boundaryBIndex = triangle.Vertices[boundaryCornerBIndex];

            Point3D posBoundaryA = _adpVertices[boundaryAIndex].GetPos(iterTime);
            Point3D posBoundaryB = _adpVertices[boundaryBIndex].GetPos(iterTime);

            // Find outer boundary neighbors (predecessor/successor) along boundary chain
            int boundaryOuterNeighborForA = GetBoundaryPredecessor(triangle, boundaryAIndex);
            int boundaryOuterNeighborForB = GetBoundarySuccessor(triangle, boundaryBIndex);
            Point3D posOuterForA = _adpVertices[boundaryOuterNeighborForA].GetPos(iterTime);
            Point3D posOuterForB = _adpVertices[boundaryOuterNeighborForB].GetPos(iterTime);

            // Compute cubic split points (outer, near, far)
            Point3D splitPointNearA = CalculateBoundarySplitPos(posOuterForA, posBoundaryA, posBoundaryB);
            Point3D splitPointNearB = CalculateBoundarySplitPos(posOuterForB, posBoundaryB, posBoundaryA);

            // compute limit positions for these newly inserted points using boundary limit mask
            Point3D splitLimitNearA = CalculateBoundaryLimitPos(posBoundaryA, splitPointNearA, splitPointNearB);
            Point3D splitLimitNearB = CalculateBoundaryLimitPos(splitPointNearA, splitPointNearB, posBoundaryB);

            // Insert new vertices into adaptive vertex list
            int splitVertexIdxA = AddVertex(splitPointNearA, splitLimitNearA, iterTime, SharpAlpha);
            int splitVertexIdxB = AddVertex(splitPointNearB, splitLimitNearB, iterTime, SharpAlpha);

            // Create children triangles from the original boundary triangle
            AdpTriangle childTri1 = CreateTriangle(triangle.Generation + 1, interiorVertexIndex, boundaryAIndex, splitVertexIdxA);
            AdpTriangle childTri2 = CreateTriangle(triangle.Generation + 1, interiorVertexIndex, splitVertexIdxA, splitVertexIdxB);
            AdpTriangle childTri3 = CreateTriangle(triangle.Generation + 1, interiorVertexIndex, splitVertexIdxB, boundaryBIndex);

            // Neighbors opposite edges, inherited from original triangle
            AdpTriangle neighborOppositeEdgePA = triangle.Neighbors[boundaryCornerBIndex];
            AdpTriangle neighborOppositeEdgeBP = triangle.Neighbors[boundaryCornerAIndex];

            // Wire children neighbors - inherit outer neighbor and reference siblings
            childTri1.Neighbors[0] = null; childTri1.Neighbors[1] = childTri2; childTri1.Neighbors[2] = neighborOppositeEdgePA;
            childTri2.Neighbors[0] = null; childTri2.Neighbors[1] = childTri3; childTri2.Neighbors[2] = childTri1;
            childTri3.Neighbors[0] = null; childTri3.Neighbors[1] = neighborOppositeEdgeBP; childTri3.Neighbors[2] = childTri2;

            UpdateNeighborReference(neighborOppositeEdgePA, triangle, childTri1);
            UpdateNeighborReference(neighborOppositeEdgeBP, triangle, childTri3);

            _adpTriangles.Add(childTri1); _adpTriangles.Add(childTri2); _adpTriangles.Add(childTri3);
            triangle.IsActive = false;
        }

        /// <summary>
        /// Walk along the boundary to find the successor vertex index for the given pivot.
        /// <param name="startTriangle">Triangle to start the boundary walk from.</param>
        /// <param name="pivotVertexIndex">Adaptive vertex index acting as pivot along the boundary.</param>
        /// <returns>Adaptive vertex index of the next boundary vertex or -1 if not found.</returns>
        private int GetBoundarySuccessor(AdpTriangle startTriangle, int pivotVertexIndex)
        {
            AdpTriangle currentTriangle = startTriangle;
            int stepsSafetyCounter = 0;
            while (currentTriangle != null && stepsSafetyCounter++ < 100)
            {
                int localPivotIndex = GetLocalPivotIndex(currentTriangle, pivotVertexIndex);
                if (localPivotIndex == -1) return -1;

                AdpTriangle adjacentTriangle = currentTriangle.Neighbors[(localPivotIndex + 2) % 3];

                if (adjacentTriangle == null) // Reached boundary, return next on boundary edge
                {
                    // boundary found: return the next vertex on the boundary edge
                    return currentTriangle.Vertices[(localPivotIndex + 1) % 3];
                }
                if (adjacentTriangle == startTriangle) return -1;
                currentTriangle = adjacentTriangle;
            }
            return -1;
        }

        /// <summary>
        /// Walk along the boundary to find the predecessor vertex index for the given pivot.
        /// </summary>
        /// <param name="startTriangle">Triangle to start the walk from.</param>
        /// <param name="pivotVertexIndex">Adaptive vertex index acting as pivot along the boundary.</param>
        /// <returns>Adaptive vertex index of the previous boundary vertex or -1 if not found.</returns>
        private int GetBoundaryPredecessor(AdpTriangle startTriangle, int pivotVertexIndex)
        {
            AdpTriangle currentTriangle = startTriangle;
            int stepsSafetyCounter = 0;

            while (currentTriangle != null && stepsSafetyCounter++ < 100)
            {
                int localPivotIndex = GetLocalPivotIndex(currentTriangle, pivotVertexIndex);
                if (localPivotIndex == -1) return -1;

                AdpTriangle adjacentTriangle = currentTriangle.Neighbors[(localPivotIndex + 1) % 3];

                if (adjacentTriangle == null) // Reached boundary, return prev on boundary edge
                {
                    int prevVertexIdx = currentTriangle.Vertices[(localPivotIndex + 2) % 3];
                    return prevVertexIdx;
                }

                if (adjacentTriangle == startTriangle) return -1;
                currentTriangle = adjacentTriangle;
            }
            return -1;
        }

        /// <summary>
        /// Return the local corner index (0..2) inside tri matching pivotVertexIndex, or -1.
        /// </summary>
        /// <param name="tri">Triangle to query.</param>
        /// <param name="pivotVertexIndex">Adaptive vertex index.</param>
        /// <returns>Local corner index or -1.</returns>
        private int GetLocalPivotIndex(AdpTriangle tri, int pivotVertexIndex)
        {
            if (tri.Vertices[0] == pivotVertexIndex) return 0;
            if (tri.Vertices[1] == pivotVertexIndex) return 1;
            if (tri.Vertices[2] == pivotVertexIndex) return 2;
            return -1;
        }

        /// <summary>
        /// Rebuild a TriangleMesh from current active adaptive triangles and evaluate final vertex positions at the provided total iteration.
        /// <param name="currentTotalIteration">Iteration index used to evaluate vertex positions when building the final mesh.</param>
        /// <returns>Constructed TriangleMesh with updated points, triangles, topology and normals.</returns>
        private TriangleMesh RebuildMesh(int currentTotalIteration)
        {
            List<Triangle> finalTriangles = new List<Triangle>();
            foreach (var tri in _adpTriangles)
            {
                if (tri.IsActive)
                    finalTriangles.Add(new Triangle(tri.Vertices[0], tri.Vertices[1], tri.Vertices[2]));
            }

            TriangleMesh mesh = new TriangleMesh();
            mesh.points = new Point3D[_adpVertices.Count];

            for (int vIdx = 0; vIdx < _adpVertices.Count; vIdx++)
            {
                mesh.points[vIdx] = _adpVertices[vIdx].LimitPos;
                //mesh.points[vIdx] = _adpVertices[vIdx].GetPos(currentTotalIteration);
            }

            mesh.triangles = finalTriangles.ToArray();
            mesh.RebuildTopology();
            mesh.normals = MeshAnalysis.ComputeLimitNormals(mesh);

            return mesh;
        }

        /// <summary>
        /// Predicts the limit position of the new vertex that would be created 
        /// at the center of the triangle if we subdivided it now.
        /// <param name="triangle">Triangle to measure.</param>
        /// <param name="iterTime">Current iteration time.</param>
        /// </summary>
        private Point3D PredictCenterLimitPos(AdpTriangle triangle, int iterTime)
        {
            Point3D posA = _adpVertices[triangle.Vertices[0]].GetPos(iterTime);
            Point3D posB = _adpVertices[triangle.Vertices[1]].GetPos(iterTime);
            Point3D posC = _adpVertices[triangle.Vertices[2]].GetPos(iterTime);

            Point3D triangleCentroid = GetCentroid(posA, posB, posC); // Centroid of the current flat triangle
            Point3D neighborCentersSum = posA + posB + posC; // Collect neighbor centers (Look-ahead logic), start with corners
            int targetValence = 3;

            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                var adjacentTri = triangle.Neighbors[neighborIndex];
                if (adjacentTri != null)
                {
                    Point3D adjacentCenter = ComputeTriangleCenter(adjacentTri, iterTime); // Compute neighbor triangle center
                    neighborCentersSum += adjacentCenter;
                    targetValence++;
                }
            }

            return CalculateLimitInteriorPos(triangleCentroid, neighborCentersSum, targetValence); // Calculate the Limit Position using the mask
        }

        /// <summary>
        /// Compute the approximation error as the distance between the current 
        /// flat triangle centroid and the limit surface at that location.
        /// </summary>
        /// <param name="triangle">Triangle to measure.</param>
        /// <param name="iteration">Iteration at which to evaluate current positions.</param>
        /// <returns>The approximation error.</returns>
        private double ComputeTriangleApproxError(AdpTriangle triangle, int iteration)
        {
            // Current geometric center
            Point3D p0 = _adpVertices[triangle.Vertices[0]].GetPos(iteration);
            Point3D p1 = _adpVertices[triangle.Vertices[1]].GetPos(iteration);
            Point3D p2 = _adpVertices[triangle.Vertices[2]].GetPos(iteration);
            Point3D currentFlatCenter = (p0 + p1 + p2) / 3.0;

            Point3D limitSurfacePoint = PredictCenterLimitPos(triangle, iteration); // Predicted point on the limit surface

            return (currentFlatCenter - limitSurfacePoint).Abs(); // Error is the Euclidean distance
        }

        /// <summary>
        /// Compute a discrete curvature measurement as the angle between the current triangle normal
        /// and the triangle normal computed from limit positions (in radians).
        /// </summary>
        /// <param name="triangle">Triangle to evaluate.</param>
        /// <param name="iteration">Iteration at which to evaluate current positions.</param>
        /// <returns>Absolute angle between current and limit normals (radians).</returns>
        private double ComputeTriangleCurvatureAngle(AdpTriangle triangle, int iteration)
        {
            // Curr positions
            Point3D c0 = _adpVertices[triangle.Vertices[0]].GetPos(iteration);
            Point3D c1 = _adpVertices[triangle.Vertices[1]].GetPos(iteration);
            Point3D c2 = _adpVertices[triangle.Vertices[2]].GetPos(iteration);

            // Limit positions
            Point3D l0 = _adpVertices[triangle.Vertices[0]].LimitPos;
            Point3D l1 = _adpVertices[triangle.Vertices[1]].LimitPos;
            Point3D l2 = _adpVertices[triangle.Vertices[2]].LimitPos;

            // Compute normals as cross products
            double ux = c1.X - c0.X, uy = c1.Y - c0.Y, uz = c1.Z - c0.Z;
            double vx = c2.X - c0.X, vy = c2.Y - c0.Y, vz = c2.Z - c0.Z;
            double nx = uy * vz - uz * vy;
            double ny = uz * vx - ux * vz;
            double nz = ux * vy - uy * vx;
            double lenN = Math.Sqrt(nx * nx + ny * ny + nz * nz);

            double uxL = l1.X - l0.X, uyL = l1.Y - l0.Y, uzL = l1.Z - l0.Z;
            double vxL = l2.X - l0.X, vyL = l2.Y - l0.Y, vzL = l2.Z - l0.Z;
            double nxL = uyL * vzL - uzL * vyL;
            double nyL = uzL * vxL - uxL * vzL;
            double nzL = uxL * vyL - uyL * vxL;
            double lenNL = Math.Sqrt(nxL * nxL + nyL * nyL + nzL * nzL);

            const double eps = 1e-12;
            if (lenN < eps || lenNL < eps) return 0.0; // Degenerate - no reliable curvature

            // Dot and angle
            double dot = nx * nxL + ny * nyL + nz * nzL;
            double cos = dot / (lenN * lenNL);
            // Clamp numeric noise
            if (cos > 1.0) cos = 1.0;
            if (cos < -1.0) cos = -1.0;
            double angle = Math.Acos(cos);
            return Math.Abs(angle);
        }

        /// <summary>
        /// Determine whether a given adaptive triangle should be subdivided at the current iteration.
        /// <param name="triangle">Adaptive triangle to test.</param>
        /// <param name="iteration">Current iteration index used for dynamic position evaluation.</param>
        /// <returns>True if the triangle should be subdivided.</returns>
        private bool ShouldSubdivide(AdpTriangle triangle, int iteration)
        {
            Point3D pos0 = _adpVertices[triangle.Vertices[0]].GetPos(iteration);
            Point3D pos1 = _adpVertices[triangle.Vertices[1]].GetPos(iteration);
            Point3D pos2 = _adpVertices[triangle.Vertices[2]].GetPos(iteration);

            switch (_subdivisionCriterion)
            {
                case SubdivCriterion.EdgeLength: // Subdivide if any edge length (in current metric) exceeds threshold
                    return (pos0 - pos1).Abs() > _subdivisionThreshold ||
                           (pos1 - pos2).Abs() > _subdivisionThreshold ||
                           (pos2 - pos0).Abs() > _subdivisionThreshold;

                case SubdivCriterion.ApproxError:
                    {
                        double err = ComputeTriangleApproxError(triangle, iteration); // Max distance between current vertex pos and its LimitPos
                        return err > _subdivisionThreshold;
                    }

                case SubdivCriterion.Curvature:
                    {
                        double angle = ComputeTriangleCurvatureAngle(triangle, iteration); // Angle between current triangle normal and limit triangle normal (radians)
                        return angle > _subdivisionThreshold;
                    }

                default:
                    return false;
            }
        }

        /// <summary>
        /// Update neighbor references on sourceTriangle: replace the neighbor at index with newTarget.
        /// 
        /// This helper recursively updates the opposite triangle's neighbor pointers if necessary.
        /// </summary>
        /// <param name="sourceTriangle">Triangle containing the neighbor slot to update (may be null).</param>
        /// <param name="index">Neighbor slot index 0..2 to set.</param>
        /// <param name="newTarget">New neighbor triangle to reference (may be null).</param>
        private void UpdateNeighborReference(AdpTriangle sourceTriangle, int index, AdpTriangle newTarget)
        {
            if (sourceTriangle == null) return;
            if (sourceTriangle.Neighbors[index] != null)
            {
                UpdateNeighborReference(sourceTriangle.Neighbors[index], sourceTriangle, newTarget);
            }
            sourceTriangle.Neighbors[index] = newTarget;
        }

        /// <summary>
        /// Update neighbor references by replacing occurrences of oldTarget with newTarget in sourceTriangle's neighbor list.
        /// </summary>
        /// <param name="sourceTriangle">Triangle whose neighbor pointers are scanned.</param>
        /// <param name="oldTarget">Old neighbor to replace.</param>
        /// <param name="newTarget">New neighbor to set where the old was referenced.</param>
        private void UpdateNeighborReference(AdpTriangle sourceTriangle, AdpTriangle oldTarget, AdpTriangle newTarget)
        {
            if (sourceTriangle == null) return;
            for (int i = 0; i < 3; i++)
            {
                if (sourceTriangle.Neighbors[i] == oldTarget)
                {
                    sourceTriangle.Neighbors[i] = newTarget;
                    return;
                }
            }
        }
    }
}