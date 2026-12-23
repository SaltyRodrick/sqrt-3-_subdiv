using System;
using System.Collections.Generic;
using System.Linq;

namespace Framework
{
    /// <summary>
    /// Adaptive √3-subdivision using a generation-balanced triangle hierarchy.
    /// Selectively refines triangles based on an adaptive criterion while keeping boundary
    /// curves smooth via tracked cubic B-spline spans and side-edge flips.
    /// </summary>
    public class Sqrt3AdaptiveSubdivider : Sqrt3SubdividerBase
    {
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

        // --- INNER TYPES ---

        /// <summary>
        /// Stores the 4 cubic B-spline control points (P0, P1, P2, P3) defining a boundary edge (P1 -> P2)
        /// at a specific boundary refinement level (where each level corresponds to 2 √3-steps / 1 tri-section).
        /// Tracking the local span per boundary edge guarantees order-independent, exact cubic B-spline
        /// boundary subdivision even under arbitrary adaptive refinement.
        /// </summary>
        private readonly struct BoundarySpan
        {
            public readonly Point3D P0;
            public readonly Point3D P1;
            public readonly Point3D P2;
            public readonly Point3D P3;
            public readonly int BoundaryLevel;

            /// <summary>
            /// Initializes a new cubic B-spline boundary span from four control points at a given boundary level.
            /// </summary>
            /// <param name="p0">Predecessor control point before the edge start.</param>
            /// <param name="p1">Start control point of the boundary edge.</param>
            /// <param name="p2">End control point of the boundary edge.</param>
            /// <param name="p3">Successor control point after the edge end.</param>
            /// <param name="boundaryLevel">Boundary tri-section level (each level equals two √3 half-steps).</param>
            public BoundarySpan(Point3D p0, Point3D p1, Point3D p2, Point3D p3, int boundaryLevel)
            {
                P0 = p0;
                P1 = p1;
                P2 = p2;
                P3 = p3;
                BoundaryLevel = boundaryLevel;
            }
        }

        /// <summary>
        /// Adaptive vertex record used during adaptive refinement.
        /// </summary>
        private class AdpVertex
        {
            /// <summary>Index into the adaptive vertex list.</summary>
            public int Index;
            /// <summary>The position at insertion time (at CreationSubdivLevel).</summary>
            public Point3D OriginalPos;
            /// <summary>The precomputed limit position on the limit surface.</summary>
            public Point3D LimitPos;
            /// <summary>The √3 subdivision level m when the vertex was created (M_m).</summary>
            public int CreationSubdivLevel;
            /// <summary>Valence-dependent α used for interior multistep relaxation.</summary>
            public double RelaxationAlpha;
            /// <summary>True if the vertex lies on a boundary or sharp crease governed by cubic B-spline tri-section.</summary>
            public bool IsBoundary;

            /// <summary>
            /// Initializes a new adaptive vertex record.
            /// </summary>
            /// <param name="index">Vertex index in the adaptive vertex list.</param>
            /// <param name="original">Position at creation time.</param>
            /// <param name="limit">Precomputed analytical limit position.</param>
            /// <param name="creationSubdivLevel">Subdivision level m when the vertex was created.</param>
            /// <param name="alpha">Valence-dependent relaxation coefficient α (interior vertices).</param>
            /// <param name="isBoundary">True if governed by cubic B-spline boundary rules.</param>
            public AdpVertex(int index, Point3D original, Point3D limit, int creationSubdivLevel, double alpha, bool isBoundary)
            {
                Index = index;
                OriginalPos = original;
                LimitPos = limit;
                CreationSubdivLevel = creationSubdivLevel;
                RelaxationAlpha = alpha;
                IsBoundary = isBoundary;
            }

            /// <summary>
            /// Evaluates the exact vertex position at the requested √3 subdivision level m (M_m).
            /// </summary>
            public Point3D GetPos(int subdivLevel)
            {
                if (IsBoundary)
                {
                    // Boundary vertices advance only on every second √3-step (boundary tri-section)
                    int boundarySteps = (subdivLevel / 2) - (CreationSubdivLevel / 2);
                    if (boundarySteps <= 0) return OriginalPos;

                    double gamma = Math.Pow(1.0 / 9.0, boundarySteps);
                    return OriginalPos * gamma + LimitPos * (1.0 - gamma);
                }
                else
                {
                    // Interior multi-step interpolation toward the limit position
                    int stepsSinceCreation = subdivLevel - CreationSubdivLevel;
                    if (stepsSinceCreation <= 0) return OriginalPos;

                    double gamma = Math.Pow((2.0 / 3.0) - RelaxationAlpha, stepsSinceCreation);
                    return OriginalPos * gamma + LimitPos * (1.0 - gamma);
                }
            }
        }

        /// <summary>
        /// Adaptive triangle record used to represent the subdivision hierarchy.
        /// Generation 2m (even) represents a conforming triangle at √3-level M_m.
        /// Generation 2m+1 (odd) represents an intermediate triangle awaiting an edge flip across Neighbors[0].
        /// </summary>
        private class AdpTriangle
        {
            public int Id;
            public int[] Vertices = new int[3];
            /// <summary>Adjacency references opposite V0 (edge V1->V2), V1 (V2->V0), V2 (V0->V1).</summary>
            public AdpTriangle[] Neighbors = new AdpTriangle[3];
            /// <summary>Optional cubic B-spline span for each slot where Neighbors[k] == null.</summary>
            public BoundarySpan?[] BoundarySpans = new BoundarySpan?[3];
            /// <summary>Refinement generation (0 = original M_0).</summary>
            public int Generation = 0;
            /// <summary>True if the triangle is a leaf in the current adaptive hierarchy.</summary>
            public bool IsActive = true;

            /// <summary>
            /// Returns the local neighbor slot (0..2) pointing to <paramref name="target"/>, or -1 if not found.
            /// </summary>
            /// <param name="target">Adjacent triangle to locate.</param>
            /// <returns>Neighbor slot index 0..2, or -1 if not adjacent.</returns>
            public int GetNeighborIndex(AdpTriangle target)
            {
                if (Neighbors[0] == target) return 0;
                if (Neighbors[1] == target) return 1;
                if (Neighbors[2] == target) return 2;
                return -1;
            }
        }

        // --- FIELDS ---

        private List<AdpVertex> _adpVertices;
        private List<AdpTriangle> _adpTriangles;
        private SubdivCriterion _subdivisionCriterion = SubdivCriterion.EdgeLength;
        private double _subdivisionThreshold;

        // --- PUBLIC API ---

        /// <summary>
        /// Subdivide an input triangle mesh adaptively according to a chosen criterion.
        /// </summary>
        /// <param name="originalMesh">Input mesh to be adaptively subdivided. The mesh's topology will be used.</param>
        /// <param name="adpCriteriaIdx">Index selecting the subdivision criterion (0=edge length,1=approx error,2=curvature).</param>
        /// <param name="adpThreshold">Threshold value used by the chosen criterion.</param>
        /// <param name="maxIter">Maximum generation / iteration bound controlling maximum refinement depth.</param>
        /// <returns>A new TriangleMesh representing the adaptively subdivided mesh evaluated on the limit surface.</returns>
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
                    if (tri.IsActive && tri.Generation < maxIter && ShouldSubdivide(tri))
                    {
                        ProcessSplitIterative(tri);
                        anySplitThisIteration = true;
                    }
                }

                if (!anySplitThisIteration) break;
            }

            return RebuildMesh();
        }

        // --- CORE LOGIC ---

        /// <summary>
        /// Initialize the adaptive data structures from the provided mesh.
        /// </summary>
        private void InitializeAdpMesh(TriangleMesh mesh)
        {
            _adpVertices = new List<AdpVertex>();
            _adpTriangles = new List<AdpTriangle>();
            var topology = mesh.topology;

            for (int vertexIndex = 0; vertexIndex < mesh.points.Length; vertexIndex++)
            {
                Point3D originalPosition = mesh.points[vertexIndex];
                Point3D limitPosition = mesh.GetLimitPosition(vertexIndex);
                int[] oneRing = topology.VVIncidence(vertexIndex);
                bool isBoundaryVertex = topology.GetBoundaryNeighbours(vertexIndex) != null;
                int[] sharpEdgeNeighbours = mesh.GetSharpEdgeNeighbours(vertexIndex);
                bool isBoundaryOrCrease = isBoundaryVertex || (sharpEdgeNeighbours != null && sharpEdgeNeighbours.Length == 2);
                double alphaForVertex = isBoundaryOrCrease ? 0.0 : CalculateAlpha(oneRing.Length);

                _adpVertices.Add(new AdpVertex(vertexIndex, originalPosition, limitPosition, 0, alphaForVertex, isBoundaryOrCrease));
            }

            for (int triIndex = 0; triIndex < mesh.triangles.Length; triIndex++)
            {
                var sourceTri = mesh.triangles[triIndex];
                var adpTri = new AdpTriangle { Id = triIndex, Generation = 0, IsActive = true };
                adpTri.Vertices[0] = sourceTri.V1;
                adpTri.Vertices[1] = sourceTri.V2;
                adpTri.Vertices[2] = sourceTri.V3;
                _adpTriangles.Add(adpTri);
            }

            for (int triIndex = 0; triIndex < _adpTriangles.Count; triIndex++)
            {
                var adpTri = _adpTriangles[triIndex];
                for (int cornerIndex = 0; cornerIndex < 3; cornerIndex++)
                {
                    int cornerId = triIndex * 3 + cornerIndex;
                    int oppositeCorner = topology.cornerOpposite[cornerId];
                    if (oppositeCorner != -1)
                    {
                        adpTri.Neighbors[cornerIndex] = _adpTriangles[MeshAnalysis.GetTriangleId(oppositeCorner)];
                    }
                    else
                    {
                        // Initialize cubic B-spline control span (P0, P1, P2, P3) for this boundary edge (A -> B)
                        int vA = adpTri.Vertices[(cornerIndex + 1) % 3];
                        int vB = adpTri.Vertices[(cornerIndex + 2) % 3];
                        int outerA = GetInitialOtherBoundaryNeighbour(topology, vA, vB);
                        int outerB = GetInitialOtherBoundaryNeighbour(topology, vB, vA);

                        Point3D pA = mesh.points[vA];
                        Point3D pB = mesh.points[vB];
                        Point3D pOuterA = (outerA != -1) ? mesh.points[outerA] : (pA * 2.0 - pB);
                        Point3D pOuterB = (outerB != -1) ? mesh.points[outerB] : (pB * 2.0 - pA);

                        adpTri.BoundarySpans[cornerIndex] = new BoundarySpan(pOuterA, pA, pB, pOuterB, 0);
                    }
                }
            }
        }

        /// <summary>
        /// Finds the boundary neighbor of <paramref name="vertexId"/> other than <paramref name="excludedVertexId"/>
        /// in the initial level-0 corner table.
        /// </summary>
        /// <param name="topology">Initial mesh corner table.</param>
        /// <param name="vertexId">Target boundary vertex index.</param>
        /// <param name="excludedVertexId">Adjacent boundary partner to exclude.</param>
        /// <returns>The other boundary neighbor index, or -1 if unavailable.</returns>
        private static int GetInitialOtherBoundaryNeighbour(CornerTable topology, int vertexId, int excludedVertexId)
        {
            int[] bNbs = topology.GetBoundaryNeighbours(vertexId);
            if (bNbs == null || bNbs.Length < 2) return -1;
            if (bNbs[0] == excludedVertexId) return bNbs[1];
            if (bNbs[1] == excludedVertexId) return bNbs[0];
            return -1;
        }

        /// <summary>
        /// Iteratively splits a triangle and any older neighbors required to maintain hierarchy balance.
        /// Handles 1-to-3 centroid splits, boundary tri-sections on second half-steps, and edge flips.
        /// </summary>
        private void ProcessSplitIterative(AdpTriangle startTriangle)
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

                if (currentTriangle.Generation % 2 == 0)
                {
                    AdpTriangle olderActiveNeighbor = FindOlderActiveNeighbor(currentTriangle);
                    if (olderActiveNeighbor != null)
                    {
                        processingStack.Push(olderActiveNeighbor);
                        continue;
                    }

                    int boundarySlot = (currentTriangle.Generation % 4 == 2)
                        ? FindBoundarySlot(currentTriangle)
                        : -1;

                    if (boundarySlot != -1)
                        SplitBoundaryEdge(currentTriangle, boundarySlot);
                    else
                        Perform1to3Split(currentTriangle);

                    processingStack.Pop();
                }
                else
                {
                    AdpTriangle neighborAcrossBase = currentTriangle.Neighbors[0];
                    if (neighborAcrossBase == null)
                    {
                        // Boundary base cannot be flipped; promote to next even generation
                        currentTriangle.Generation++;
                        processingStack.Pop();
                        continue;
                    }

                    if (neighborAcrossBase.Generation < currentTriangle.Generation)
                    {
                        processingStack.Push(neighborAcrossBase);
                        continue;
                    }

                    if (neighborAcrossBase.Generation == currentTriangle.Generation)
                    {
                        PerformEdgeFlip(currentTriangle, neighborAcrossBase);
                    }
                    processingStack.Pop();
                }
            }
        }

        // --- TOPOLOGY & GEOMETRY HELPERS ---

        /// <summary>
        /// Finds the strictly oldest active neighbor of <paramref name="triangle"/> (smallest generation &lt; triangle.Generation).
        /// </summary>
        /// <param name="triangle">Triangle whose adjacent neighbors are inspected.</param>
        /// <returns>Oldest active neighbor with strictly smaller generation, or null if balanced.</returns>
        private static AdpTriangle FindOlderActiveNeighbor(AdpTriangle triangle)
        {
            AdpTriangle oldest = null;
            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                var neighborTri = triangle.Neighbors[neighborIndex];
                if (neighborTri != null && neighborTri.IsActive && neighborTri.Generation < triangle.Generation)
                {
                    if (oldest == null || neighborTri.Generation < oldest.Generation)
                        oldest = neighborTri;
                }
            }
            return oldest;
        }

        /// <summary>
        /// Returns the first local edge slot (0..2) on <paramref name="triangle"/> that lies on an open boundary, or -1 if interior.
        /// </summary>
        /// <param name="triangle">Triangle to inspect.</param>
        /// <returns>Boundary slot index 0..2, or -1 if no boundary edge exists.</returns>
        private static int FindBoundarySlot(AdpTriangle triangle)
        {
            for (int i = 0; i < 3; i++)
            {
                if (triangle.Neighbors[i] == null) return i;
            }
            return -1;
        }

        /// <summary>
        /// Appends a new <see cref="AdpVertex"/> to the adaptive vertex list and returns its assigned index.
        /// </summary>
        /// <param name="originalPosition">Position at creation time.</param>
        /// <param name="limitPosition">Precomputed analytical limit position.</param>
        /// <param name="creationSubdivLevel">Subdivision level m when created.</param>
        /// <param name="relaxationAlpha">Interior relaxation coefficient α.</param>
        /// <param name="isBoundary">True if governed by cubic B-spline boundary rules.</param>
        /// <returns>Index of the newly added vertex.</returns>
        private int AddVertex(Point3D originalPosition, Point3D limitPosition, int creationSubdivLevel, double relaxationAlpha, bool isBoundary)
        {
            int newIndex = _adpVertices.Count;
            _adpVertices.Add(new AdpVertex(newIndex, originalPosition, limitPosition, creationSubdivLevel, relaxationAlpha, isBoundary));
            return newIndex;
        }

        /// <summary>
        /// Computes the geometric centroid of <paramref name="triangle"/> with vertices evaluated at <paramref name="subdivLevel"/>.
        /// </summary>
        /// <param name="triangle">Triangle to evaluate.</param>
        /// <param name="subdivLevel">Subdivision level m at which to query vertex positions.</param>
        /// <returns>Centroid position.</returns>
        private Point3D ComputeTriangleCenter(AdpTriangle triangle, int subdivLevel)
        {
            Point3D pos0 = _adpVertices[triangle.Vertices[0]].GetPos(subdivLevel);
            Point3D pos1 = _adpVertices[triangle.Vertices[1]].GetPos(subdivLevel);
            Point3D pos2 = _adpVertices[triangle.Vertices[2]].GetPos(subdivLevel);
            return GetCentroid(pos0, pos1, pos2);
        }

        /// <summary>
        /// Factory helper that creates an active <see cref="AdpTriangle"/> with the given generation and vertex indices.
        /// </summary>
        /// <param name="generation">Refinement generation index.</param>
        /// <param name="v0">First vertex index.</param>
        /// <param name="v1">Second vertex index.</param>
        /// <param name="v2">Third vertex index.</param>
        /// <returns>Newly constructed active triangle.</returns>
        private static AdpTriangle CreateTriangle(int generation, int v0, int v1, int v2)
        {
            var tri = new AdpTriangle { Generation = generation };
            tri.Vertices[0] = v0;
            tri.Vertices[1] = v1;
            tri.Vertices[2] = v2;
            return tri;
        }

        /// <summary>
        /// Returns the local corner index (0..2) inside <paramref name="tri"/> matching <paramref name="globalVertexIndex"/>, or -1.
        /// </summary>
        /// <param name="tri">Triangle to search.</param>
        /// <param name="globalVertexIndex">Adaptive vertex index to locate.</param>
        /// <returns>Local corner slot 0..2, or -1 if absent.</returns>
        private static int FindVertexIndex(AdpTriangle tri, int globalVertexIndex)
        {
            for (int i = 0; i < 3; i++)
                if (tri.Vertices[i] == globalVertexIndex) return i;
            return -1;
        }

        /// <summary>
        /// Evaluates the expected 1-ring neighbor sum and limit position for a centroid inserted
        /// into an even-generation triangle at subdivision level m = triangle.Generation / 2.
        /// </summary>
        private Point3D EvaluateCentroidLimitPos(AdpTriangle triangle, int subdivLevel, out Point3D centroidPos, out int targetValence)
        {
            int nextLevel = subdivLevel + 1;

            // Centroid is placed using the 3 corners at the current level
            Point3D posA_m = _adpVertices[triangle.Vertices[0]].GetPos(subdivLevel);
            Point3D posB_m = _adpVertices[triangle.Vertices[1]].GetPos(subdivLevel);
            Point3D posC_m = _adpVertices[triangle.Vertices[2]].GetPos(subdivLevel);
            centroidPos = GetCentroid(posA_m, posB_m, posC_m);

            // In level m+1, the centroid's 1-ring consists of the 3 corners relaxed to level m+1
            // plus the neighbor triangle centers (each inserted at level m+1)
            Point3D neighborSum =
                _adpVertices[triangle.Vertices[0]].GetPos(nextLevel) +
                _adpVertices[triangle.Vertices[1]].GetPos(nextLevel) +
                _adpVertices[triangle.Vertices[2]].GetPos(nextLevel);
            targetValence = 3;

            for (int neighborIndex = 0; neighborIndex < 3; neighborIndex++)
            {
                var adj = triangle.Neighbors[neighborIndex];
                if (adj == null) continue;

                Point3D adjCenter;
                if (adj.Generation == triangle.Generation + 1)
                {
                    // Adjacent triangle was already split (1-to-3 or boundary tri-section):
                    // its Vertices[0] is the exact opposite vertex that will become our 1-ring neighbor after the flip.
                    adjCenter = _adpVertices[adj.Vertices[0]].GetPos(nextLevel);
                }
                else
                {
                    // Adjacent triangle is still at level m (unsplit): look ahead to its centroid
                    adjCenter = ComputeTriangleCenter(adj, subdivLevel);
                }

                neighborSum += adjCenter;
                targetValence++;
            }

            return CalculateLimitInteriorPos(centroidPos, neighborSum, targetValence);
        }

        /// <summary>
        /// Perform the 1-to-3 split for an even-generation triangle (g = 2m).
        /// Immediately flips any child whose opposite neighbor already has generation g+1,
        /// and promotes boundary children in the 1st half-step (g % 4 == 0) to generation g+2.
        /// </summary>
        private void Perform1to3Split(AdpTriangle triangle)
        {
            int g = triangle.Generation;
            int subdivLevel = g / 2;

            Point3D centerLimit = EvaluateCentroidLimitPos(triangle, subdivLevel, out Point3D triangleCentroid, out int targetValence);
            double alphaForNewVertex = CalculateAlpha(targetValence);
            int centerVertexIndex = AddVertex(triangleCentroid, centerLimit, subdivLevel + 1, alphaForNewVertex, isBoundary: false);

            AdpTriangle child0 = CreateTriangle(g + 1, centerVertexIndex, triangle.Vertices[1], triangle.Vertices[2]);
            AdpTriangle child1 = CreateTriangle(g + 1, centerVertexIndex, triangle.Vertices[2], triangle.Vertices[0]);
            AdpTriangle child2 = CreateTriangle(g + 1, centerVertexIndex, triangle.Vertices[0], triangle.Vertices[1]);

            child0.Neighbors[0] = triangle.Neighbors[0]; child0.Neighbors[1] = child1; child0.Neighbors[2] = child2;
            child1.Neighbors[0] = triangle.Neighbors[1]; child1.Neighbors[1] = child2; child1.Neighbors[2] = child0;
            child2.Neighbors[0] = triangle.Neighbors[2]; child2.Neighbors[1] = child0; child2.Neighbors[2] = child1;

            child0.BoundarySpans[0] = triangle.BoundarySpans[0];
            child1.BoundarySpans[0] = triangle.BoundarySpans[1];
            child2.BoundarySpans[0] = triangle.BoundarySpans[2];

            UpdateNeighborReference(triangle.Neighbors[0], triangle, child0);
            UpdateNeighborReference(triangle.Neighbors[1], triangle, child1);
            UpdateNeighborReference(triangle.Neighbors[2], triangle, child2);

            _adpTriangles.Add(child0);
            _adpTriangles.Add(child1);
            _adpTriangles.Add(child2);
            triangle.IsActive = false;

            // Handle each child: promote boundary children in 1st half-step, or flip paired odd neighbors
            AdpTriangle[] children = { child0, child1, child2 };
            for (int i = 0; i < 3; i++)
            {
                AdpTriangle child = children[i];
                if (!child.IsActive) continue;

                AdpTriangle mate = child.Neighbors[0];
                if (mate == null)
                {
                    // In the 1st half-step the boundary polygon is not split yet
                    child.Generation = g + 2;
                }
                else if (mate.IsActive && mate.Generation == g + 1)
                {
                    PerformEdgeFlip(child, mate);
                }
            }
        }

        /// <summary>
        /// Perform an edge-flip balancing operation between two active odd-generation triangles
        /// sharing their base edge (triangle.Neighbors[0] == neighborTriangle).
        /// Preserves any BoundarySpan metadata on the 4 outer edges of the quad.
        /// </summary>
        private void PerformEdgeFlip(AdpTriangle triangle, AdpTriangle neighborTriangle)
        {
            int pivotVertexIndex = triangle.Vertices[0];
            int vertexAIndex = triangle.Vertices[1];
            int vertexBIndex = triangle.Vertices[2];

            int neighborOppositeIndex = neighborTriangle.GetNeighborIndex(triangle);
            if (neighborOppositeIndex == -1) return;
            int oppositeVertexIndex = neighborTriangle.Vertices[neighborOppositeIndex];

            int idxBInNeighbor = FindVertexIndex(neighborTriangle, vertexBIndex);
            int idxAInNeighbor = FindVertexIndex(neighborTriangle, vertexAIndex);
            if (idxAInNeighbor == -1 || idxBInNeighbor == -1) return;

            int nextGen = triangle.Generation + 1;
            AdpTriangle newTri1 = CreateTriangle(nextGen, pivotVertexIndex, vertexAIndex, oppositeVertexIndex);
            AdpTriangle newTri2 = CreateTriangle(nextGen, pivotVertexIndex, oppositeVertexIndex, vertexBIndex);

            // Outer neighbors & boundary spans around quad (P -> A -> Q -> B -> P)
            AdpTriangle nAQ = neighborTriangle.Neighbors[idxBInNeighbor];
            BoundarySpan? sAQ = neighborTriangle.BoundarySpans[idxBInNeighbor];

            AdpTriangle nQB = neighborTriangle.Neighbors[idxAInNeighbor];
            BoundarySpan? sQB = neighborTriangle.BoundarySpans[idxAInNeighbor];

            AdpTriangle nPA = triangle.Neighbors[2];
            BoundarySpan? sPA = triangle.BoundarySpans[2];

            AdpTriangle nBP = triangle.Neighbors[1];
            BoundarySpan? sBP = triangle.BoundarySpans[1];

            // newTri1 = (P, A, Q): slot0 = A->Q (nAQ), slot1 = Q->P (newTri2), slot2 = P->A (nPA)
            newTri1.Neighbors[0] = nAQ;     newTri1.BoundarySpans[0] = sAQ;
            newTri1.Neighbors[1] = newTri2;
            newTri1.Neighbors[2] = nPA;     newTri1.BoundarySpans[2] = sPA;

            // newTri2 = (P, Q, B): slot0 = Q->B (nQB), slot1 = B->P (nBP), slot2 = P->Q (newTri1)
            newTri2.Neighbors[0] = nQB;     newTri2.BoundarySpans[0] = sQB;
            newTri2.Neighbors[1] = nBP;     newTri2.BoundarySpans[1] = sBP;
            newTri2.Neighbors[2] = newTri1;

            UpdateNeighborReference(nAQ, neighborTriangle, newTri1);
            UpdateNeighborReference(nPA, triangle, newTri1);
            UpdateNeighborReference(nQB, neighborTriangle, newTri2);
            UpdateNeighborReference(nBP, triangle, newTri2);

            _adpTriangles.Add(newTri1);
            _adpTriangles.Add(newTri2);
            triangle.IsActive = false;
            neighborTriangle.IsActive = false;
        }

        /// <summary>
        /// Splits a boundary triangle on the second half-step via cubic B-spline tri-section,
        /// producing one completed center boundary triangle and two side triangles ready for edge flips.
        /// </summary>
        private void SplitBoundaryEdge(AdpTriangle triangle, int boundarySlot)
        {
            int g = triangle.Generation;
            int pCorner = boundarySlot;
            int aCorner = (boundarySlot + 1) % 3;
            int bCorner = (boundarySlot + 2) % 3;

            int pIdx = triangle.Vertices[pCorner];
            int aIdx = triangle.Vertices[aCorner];
            int bIdx = triangle.Vertices[bCorner];

            BoundarySpan span;
            if (triangle.BoundarySpans[boundarySlot].HasValue)
            {
                span = triangle.BoundarySpans[boundarySlot].Value;
            }
            else
            {
                // Fallback should not normally occur if initialized properly
                int level = g / 2;
                Point3D pA = _adpVertices[aIdx].GetPos(level);
                Point3D pB = _adpVertices[bIdx].GetPos(level);
                span = new BoundarySpan(pA * 2.0 - pB, pA, pB, pB * 2.0 - pA, level / 2);
            }

            // Subdivide the local boundary span to obtain child control points and limit positions
            Point3D qm1 = CalculateBoundarySplitPos(span.P2, span.P1, span.P0);    // predecessor of A'
            Point3D q0  = CalculateBoundarySmoothingPos(span.P0, span.P1, span.P2); // A'
            Point3D q1  = CalculateBoundarySplitPos(span.P0, span.P1, span.P2);    // SA
            Point3D q2  = CalculateBoundarySplitPos(span.P3, span.P2, span.P1);    // SB
            Point3D q3  = CalculateBoundarySmoothingPos(span.P1, span.P2, span.P3); // B'
            Point3D q4  = CalculateBoundarySplitPos(span.P1, span.P2, span.P3);    // successor of B'

            Point3D limitSA = CalculateBoundaryLimitPos(q0, q1, q2);
            Point3D limitSB = CalculateBoundaryLimitPos(q1, q2, q3);

            int nextBoundaryLevel = span.BoundaryLevel + 1;
            int nextSubdivLevel = nextBoundaryLevel * 2;

            int saIdx = AddVertex(q1, limitSA, nextSubdivLevel, 0.0, isBoundary: true);
            int sbIdx = AddVertex(q2, limitSB, nextSubdivLevel, 0.0, isBoundary: true);

            BoundarySpan spanLeft  = new BoundarySpan(qm1, q0, q1, q2, nextBoundaryLevel); // A -> SA
            BoundarySpan spanMid   = new BoundarySpan(q0,  q1, q2, q3, nextBoundaryLevel); // SA -> SB
            BoundarySpan spanRight = new BoundarySpan(q1,  q2, q3, q4, nextBoundaryLevel); // SB -> B

            AdpTriangle nPA = triangle.Neighbors[bCorner];
            BoundarySpan? sPA = triangle.BoundarySpans[bCorner];
            AdpTriangle nBP = triangle.Neighbors[aCorner];
            BoundarySpan? sBP = triangle.BoundarySpans[aCorner];

            // Center boundary triangle is complete at generation g+2
            AdpTriangle tMid   = CreateTriangle(g + 2, pIdx, saIdx, sbIdx);
            // Side triangles sit at odd generation g+1 with base on P->A and B->P so they flip cleanly with neighbors
            AdpTriangle tLeft  = CreateTriangle(g + 1, saIdx, pIdx, aIdx);
            AdpTriangle tRight = CreateTriangle(g + 1, sbIdx, bIdx, pIdx);

            // tMid = (P, SA, SB): slot0 = SA->SB (boundary), slot1 = SB->P (tRight), slot2 = P->SA (tLeft)
            tMid.Neighbors[0] = null;   tMid.BoundarySpans[0] = spanMid;
            tMid.Neighbors[1] = tRight;
            tMid.Neighbors[2] = tLeft;

            // tLeft = (SA, P, A): slot0 = P->A (nPA), slot1 = A->SA (boundary), slot2 = SA->P (tMid)
            tLeft.Neighbors[0] = nPA;   tLeft.BoundarySpans[0] = sPA;
            tLeft.Neighbors[1] = null;  tLeft.BoundarySpans[1] = spanLeft;
            tLeft.Neighbors[2] = tMid;

            // tRight = (SB, B, P): slot0 = B->P (nBP), slot1 = P->SB (tMid), slot2 = SB->B (boundary)
            tRight.Neighbors[0] = nBP;  tRight.BoundarySpans[0] = sBP;
            tRight.Neighbors[1] = tMid;
            tRight.Neighbors[2] = null; tRight.BoundarySpans[2] = spanRight;

            UpdateNeighborReference(nPA, triangle, tLeft);
            UpdateNeighborReference(nBP, triangle, tRight);

            _adpTriangles.Add(tMid);
            _adpTriangles.Add(tLeft);
            _adpTriangles.Add(tRight);
            triangle.IsActive = false;

            // Complete side-edge flips immediately if the neighbor across P->A or B->P is already at g+1
            if (nPA == null)
                tLeft.Generation = g + 2;
            else if (nPA.IsActive && nPA.Generation == g + 1)
                PerformEdgeFlip(tLeft, nPA);

            if (nBP == null)
                tRight.Generation = g + 2;
            else if (nBP.IsActive && nBP.Generation == g + 1)
                PerformEdgeFlip(tRight, nBP);
        }

        // --- MESH REBUILD & ADAPTIVE CRITERIA ---

        /// <summary>
        /// Rebuild a TriangleMesh from current active adaptive triangles with vertices evaluated on the limit surface.
        /// </summary>
        private TriangleMesh RebuildMesh()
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
            }

            mesh.triangles = finalTriangles.ToArray();
            mesh.RebuildTopology();
            mesh.normals = MeshAnalysis.ComputeLimitNormals(mesh);

            return mesh;
        }

        /// <summary>
        /// Compute the approximation error as the maximum deviation of triangle corners and the flat
        /// triangle centroid (at its local subdivision level) from their predicted limit surface positions.
        /// </summary>
        private double ComputeTriangleApproxError(AdpTriangle triangle, int subdivLevel)
        {
            Point3D limitSurfacePoint = EvaluateCentroidLimitPos(triangle, subdivLevel, out Point3D currentFlatCenter, out _);
            double maxErr = (currentFlatCenter - limitSurfacePoint).Abs();

            for (int i = 0; i < 3; i++)
            {
                AdpVertex v = _adpVertices[triangle.Vertices[i]];
                double cornerErr = v.GetPos(subdivLevel).DistanceTo(v.LimitPos);
                if (cornerErr > maxErr) maxErr = cornerErr;
            }

            return maxErr;
        }

        /// <summary>
        /// Compute discrete local curvature as the maximum dihedral angle (in radians) between
        /// this triangle's face normal and the face normals of its adjacent active triangles.
        /// </summary>
        private double ComputeTriangleCurvatureAngle(AdpTriangle triangle, int subdivLevel)
        {
            Point3D c0 = _adpVertices[triangle.Vertices[0]].GetPos(subdivLevel);
            Point3D c1 = _adpVertices[triangle.Vertices[1]].GetPos(subdivLevel);
            Point3D c2 = _adpVertices[triangle.Vertices[2]].GetPos(subdivLevel);

            Point3D nSelf = (c1 - c0).CrossProduct(c2 - c0);
            double lenSelf = nSelf.Abs();
            const double eps = 1e-12;
            if (lenSelf < eps) return 0.0;

            double maxAngle = 0.0;
            for (int i = 0; i < 3; i++)
            {
                AdpTriangle adj = triangle.Neighbors[i];
                if (adj == null || !adj.IsActive) continue;

                int adjLevel = adj.Generation / 2;
                Point3D a0 = _adpVertices[adj.Vertices[0]].GetPos(adjLevel);
                Point3D a1 = _adpVertices[adj.Vertices[1]].GetPos(adjLevel);
                Point3D a2 = _adpVertices[adj.Vertices[2]].GetPos(adjLevel);

                Point3D nAdj = (a1 - a0).CrossProduct(a2 - a0);
                double lenAdj = nAdj.Abs();
                if (lenAdj < eps) continue;

                double cos = nSelf.DotProduct(nAdj) / (lenSelf * lenAdj);
                if (cos > 1.0) cos = 1.0;
                if (cos < -1.0) cos = -1.0;

                double angle = Math.Acos(cos);
                if (angle > maxAngle) maxAngle = angle;
            }

            return maxAngle;
        }

        /// <summary>
        /// Determine whether a given adaptive triangle should be subdivided based on its local subdivision level.
        /// </summary>
        private bool ShouldSubdivide(AdpTriangle triangle)
        {
            int subdivLevel = triangle.Generation / 2;
            Point3D pos0 = _adpVertices[triangle.Vertices[0]].GetPos(subdivLevel);
            Point3D pos1 = _adpVertices[triangle.Vertices[1]].GetPos(subdivLevel);
            Point3D pos2 = _adpVertices[triangle.Vertices[2]].GetPos(subdivLevel);

            switch (_subdivisionCriterion)
            {
                case SubdivCriterion.EdgeLength:
                    return (pos0 - pos1).Abs() > _subdivisionThreshold ||
                           (pos1 - pos2).Abs() > _subdivisionThreshold ||
                           (pos2 - pos0).Abs() > _subdivisionThreshold;

                case SubdivCriterion.ApproxError:
                    return ComputeTriangleApproxError(triangle, subdivLevel) > _subdivisionThreshold;

                case SubdivCriterion.Curvature:
                    return ComputeTriangleCurvatureAngle(triangle, subdivLevel) > _subdivisionThreshold;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Replaces any neighbor pointer on <paramref name="sourceTriangle"/> referencing <paramref name="oldTarget"/>
        /// with <paramref name="newTarget"/>.
        /// </summary>
        /// <param name="sourceTriangle">Triangle whose neighbor slots are updated (may be null).</param>
        /// <param name="oldTarget">Previous neighbor reference to replace.</param>
        /// <param name="newTarget">Replacement neighbor reference.</param>
        private static void UpdateNeighborReference(AdpTriangle sourceTriangle, AdpTriangle oldTarget, AdpTriangle newTarget)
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
