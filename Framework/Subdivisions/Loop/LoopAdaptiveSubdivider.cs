using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Adaptive Loop subdivision built on top of <see cref="RedGreenTriangulation"/>.
    /// Handles Loop multi-step vertex evaluation, boundary/crease cubic B-spline spans,
    /// edge midpoint placement, and adaptive refinement criteria.
    /// </summary>
    public class LoopAdaptiveSubdivider
    {
        // --- INNER TYPES ---

        /// <summary>
        /// Supported adaptive refinement stopping criteria.
        /// </summary>
        private enum SubdivCriterion
        {
            /// <summary>Subdivide when any triangle edge length exceeds threshold.</summary>
            EdgeLength = 0,
            /// <summary>Subdivide when deviation from the Loop limit surface exceeds threshold.</summary>
            ApproxError = 1,
            /// <summary>Subdivide when angle between current and limit face normals exceeds threshold.</summary>
            Curvature = 2
        }

        /// <summary>
        /// Local four-point cubic B-spline control span tracked per boundary or sharp-crease edge,
        /// together with its subdivided child spans once split.
        /// </summary>
        private sealed class EdgeSpanData
        {
            public readonly int VertexA;
            public readonly int VertexB;
            public readonly Point3D P0;
            public readonly Point3D P1;
            public readonly Point3D P2;
            public readonly Point3D P3;
            public readonly bool CornerA;
            public readonly bool CornerB;

            public EdgeSpanData ChildSpanA;
            public EdgeSpanData ChildSpanB;

            /// <summary>
            /// Initializes a cubic B-spline control span for an edge between <paramref name="vertexA"/> and <paramref name="vertexB"/>.
            /// </summary>
            public EdgeSpanData(int vertexA, int vertexB, Point3D p0, Point3D p1, Point3D p2, Point3D p3, bool cornerA, bool cornerB)
            {
                VertexA = vertexA;
                VertexB = vertexB;
                P0 = p0;
                P1 = p1;
                P2 = p2;
                P3 = p3;
                CornerA = cornerA;
                CornerB = cornerB;
            }
        }

        /// <summary>
        /// Adaptive vertex storing creation position, limit position, creation level, and per-level contraction factor.
        /// </summary>
        private sealed class AdpVertex
        {
            public int Index;
            public Point3D OriginalPos;
            public Point3D LimitPos;
            public int CreationLevel;
            public double DecayFactor;
            public bool IsFixed;

            /// <summary>
            /// Initializes an adaptive Loop vertex record.
            /// </summary>
            public AdpVertex(int index, Point3D original, Point3D limit, int creationLevel, double decayFactor, bool isFixed)
            {
                Index = index;
                OriginalPos = original;
                LimitPos = limit;
                CreationLevel = creationLevel;
                DecayFactor = decayFactor;
                IsFixed = isFixed;
            }

            /// <summary>
            /// Evaluates the vertex position at the requested hierarchy <paramref name="level"/>.
            /// </summary>
            public Point3D GetPos(int level)
            {
                if (IsFixed) return OriginalPos;
                int steps = level - CreationLevel;
                if (steps <= 0) return OriginalPos;

                double gamma = Math.Pow(DecayFactor, steps);
                return OriginalPos * gamma + LimitPos * (1.0 - gamma);
            }
        }

        // --- FIELDS ---

        private List<AdpVertex> _vertices;
        private RedGreenTriangulation _triangulation;
        private SubdivCriterion _criterion = SubdivCriterion.EdgeLength;
        private double _threshold;

        // --- PUBLIC API ---

        /// <summary>
        /// Subdivides an input triangle mesh adaptively using Loop subdivision rules
        /// and Red-Green triangulation closure.
        /// </summary>
        /// <param name="originalMesh">Input triangle mesh.</param>
        /// <param name="adpCriteriaIdx">Criterion index (0 = edge length, 1 = approx error, 2 = curvature).</param>
        /// <param name="adpThreshold">Absolute threshold for the selected criterion.</param>
        /// <param name="maxIter">Maximum refinement level.</param>
        /// <returns>Conforming, crack-free triangle mesh evaluated on the Loop limit surface.</returns>
        public TriangleMesh Subdivide(TriangleMesh originalMesh, int adpCriteriaIdx, double adpThreshold, int maxIter)
        {
            originalMesh.EnsureTopology();
            Initialize(originalMesh);

            _criterion = (SubdivCriterion)adpCriteriaIdx;
            _threshold = adpThreshold;

            // Adaptive refinement passes over active Red leaves
            for (int iteration = 0; iteration < maxIter; iteration++)
            {
                bool anySplit = false;
                var leaves = _triangulation.GetRefinableLeaves(maxIter);

                foreach (var tri in leaves)
                {
                    if (!tri.IsRefined && ShouldSubdivide(tri))
                    {
                        _triangulation.RedSplitWithBalance(tri, CreateEdgeMidpoint, PropagateEdgeSpan, OnTriangleRedSplit);
                        anySplit = true;
                    }
                }

                if (!anySplit) break;
            }

            // Close all transitions so every remaining leaf has at most one split edge
            _triangulation.EnforceClosure(CreateEdgeMidpoint, PropagateEdgeSpan, OnTriangleRedSplit);

            return RebuildMesh();
        }

        // --- INITIALIZATION ---

        /// <summary>
        /// Initializes level-0 adaptive vertices, the Red-Green hierarchy, and initial boundary/crease spans.
        /// </summary>
        private void Initialize(TriangleMesh mesh)
        {
            _vertices = new List<AdpVertex>(mesh.points.Length * 2);
            _triangulation = new RedGreenTriangulation(mesh);

            CornerTable topology = mesh.topology;

            // Initialize level-0 vertices with limit positions and multi-step contraction factors
            for (int vIdx = 0; vIdx < mesh.points.Length; vIdx++)
            {
                Point3D orig = mesh.points[vIdx];
                Point3D limit = LoopUniformSubdivider.GetLimitPosition(mesh, vIdx);

                int[] boundaryNbs = topology.GetBoundaryNeighbours(vIdx);
                int[] sharpNbs = mesh.GetSharpEdgeNeighbours(vIdx);

                bool isFixed = false;
                double decay;

                if (boundaryNbs != null)
                {
                    if (boundaryNbs.Length == 2)
                    {
                        decay = 0.25;
                    }
                    else
                    {
                        isFixed = true;
                        decay = 0.0;
                    }
                }
                else if (sharpNbs != null)
                {
                    if (sharpNbs.Length == 2)
                    {
                        decay = 0.25;
                    }
                    else
                    {
                        isFixed = true;
                        decay = 0.0;
                    }
                }
                else
                {
                    int n = topology.VVIncidence(vIdx).Length;
                    if (n >= 3)
                    {
                        double alpha = LoopUniformSubdivider.CalculateLoopAlpha(n);
                        decay = alpha - (3.0 / 8.0);
                    }
                    else
                    {
                        isFixed = true;
                        decay = 0.0;
                    }
                }

                _vertices.Add(new AdpVertex(vIdx, orig, limit, 0, decay, isFixed));
            }

            // Attach initial cubic B-spline spans to level-0 boundary and sharp-crease edges
            foreach (var edge in _triangulation.Edges)
            {
                if (edge.IsBoundary)
                {
                    int vA = edge.V1;
                    int vB = edge.V2;
                    int outerA = GetOtherNeighbour(topology.GetBoundaryNeighbours(vA), vB);
                    int outerB = GetOtherNeighbour(topology.GetBoundaryNeighbours(vB), vA);

                    Point3D pA = mesh.points[vA];
                    Point3D pB = mesh.points[vB];
                    bool cornerA = (outerA == -1);
                    bool cornerB = (outerB == -1);
                    Point3D pOuterA = cornerA ? (pA * 2.0 - pB) : mesh.points[outerA];
                    Point3D pOuterB = cornerB ? (pB * 2.0 - pA) : mesh.points[outerB];

                    edge.UserData = new EdgeSpanData(vA, vB, pOuterA, pA, pB, pOuterB, cornerA, cornerB);
                }
                else if (edge.IsSharp)
                {
                    int vA = edge.V1;
                    int vB = edge.V2;
                    int[] sharpA = mesh.GetSharpEdgeNeighbours(vA);
                    int[] sharpB = mesh.GetSharpEdgeNeighbours(vB);

                    bool isBoundA = topology.GetBoundaryNeighbours(vA) != null;
                    bool isBoundB = topology.GetBoundaryNeighbours(vB) != null;

                    int outerA = (!isBoundA && sharpA != null && sharpA.Length == 2) ? GetOtherNeighbour(sharpA, vB) : -1;
                    int outerB = (!isBoundB && sharpB != null && sharpB.Length == 2) ? GetOtherNeighbour(sharpB, vA) : -1;

                    Point3D pA = mesh.points[vA];
                    Point3D pB = mesh.points[vB];
                    bool cornerA = (outerA == -1);
                    bool cornerB = (outerB == -1);
                    Point3D pOuterA = cornerA ? (pA * 2.0 - pB) : mesh.points[outerA];
                    Point3D pOuterB = cornerB ? (pB * 2.0 - pA) : mesh.points[outerB];

                    edge.UserData = new EdgeSpanData(vA, vB, pOuterA, pA, pB, pOuterB, cornerA, cornerB);
                }
            }
        }

        /// <summary>
        /// Returns the element of a 2-element neighbor pair that differs from <paramref name="excluded"/>, or -1.
        /// </summary>
        private static int GetOtherNeighbour(int[] pair, int excluded)
        {
            if (pair == null || pair.Length != 2) return -1;
            if (pair[0] == excluded) return pair[1];
            if (pair[1] == excluded) return pair[0];
            return -1;
        }

        // --- LOOP GEOMETRY CALLBACKS ---

        /// <summary>
        /// Creates the Loop edge midpoint vertex when an edge is split for the first time.
        /// Applies cubic B-spline subdivision on boundary/sharp edges and Loop's interior edge mask elsewhere.
        /// </summary>
        private int CreateEdgeMidpoint(RedGreenTriangulation.RedEdge edge)
        {
            int k = edge.Level;
            int nextLevel = k + 1;

            if (edge.IsBoundary || edge.IsSharp)
            {
                EdgeSpanData span = edge.UserData as EdgeSpanData;
                if (span == null)
                {
                    Point3D p1 = _vertices[edge.V1].GetPos(k);
                    Point3D p2 = _vertices[edge.V2].GetPos(k);
                    span = new EdgeSpanData(edge.V1, edge.V2, p1 * 2.0 - p2, p1, p2, p2 * 2.0 - p1, true, true);
                    edge.UserData = span;
                }

                // Subdivide the local boundary/crease control polygon and compute the midpoint limit position
                Point3D qm1 = (span.P0 + span.P1) * 0.5;
                Point3D q0 = span.CornerA ? span.P1 : (span.P0 + span.P1 * 6.0 + span.P2) * 0.125;
                Point3D q1 = (span.P1 + span.P2) * 0.5;
                Point3D q2 = span.CornerB ? span.P2 : (span.P1 + span.P2 * 6.0 + span.P3) * 0.125;
                Point3D q3 = (span.P2 + span.P3) * 0.5;

                Point3D limitM = Sqrt3SubdividerBase.CalculateBoundaryLimitPos(q0, q1, q2);

                int midIdx = _vertices.Count;
                _vertices.Add(new AdpVertex(midIdx, q1, limitM, nextLevel, 0.25, isFixed: false));

                edge.MidpointVertex = midIdx;
                span.ChildSpanA = new EdgeSpanData(span.VertexA, midIdx, span.CornerA ? (q0 * 2.0 - q1) : qm1, q0, q1, q2, span.CornerA, false);
                span.ChildSpanB = new EdgeSpanData(midIdx, span.VertexB, q0, q1, q2, span.CornerB ? (q2 * 2.0 - q1) : q3, false, span.CornerB);
                return midIdx;
            }
            else
            {
                Point3D pA = _vertices[edge.V1].GetPos(k);
                Point3D pB = _vertices[edge.V2].GetPos(k);

                Point3D midPos;
                if (edge.TriA != null && edge.TriB != null)
                {
                    Point3D pOppA = _vertices[edge.TriA.Vertices[edge.CornerA]].GetPos(k);
                    Point3D pOppB = _vertices[edge.TriB.Vertices[edge.CornerB]].GetPos(k);
                    midPos = (pA + pB) * (3.0 / 8.0) + (pOppA + pOppB) * (1.0 / 8.0);
                }
                else
                {
                    midPos = (pA + pB) * 0.5;
                }

                // Interior edge vertices always have regular valence 6
                int midIdx = _vertices.Count;
                _vertices.Add(new AdpVertex(midIdx, midPos, midPos, nextLevel, 0.25, isFixed: false));
                edge.MidpointVertex = midIdx;

                RefreshInteriorMidpointLimit(edge);
                return midIdx;
            }
        }

        /// <summary>
        /// Assigns the matching subdivided child boundary/crease span from a parent edge to a child outer edge.
        /// </summary>
        private static void PropagateEdgeSpan(RedGreenTriangulation.RedEdge parentEdge, RedGreenTriangulation.RedEdge childEdge)
        {
            if (childEdge.UserData != null) return;
            if (parentEdge.UserData is EdgeSpanData parentSpan)
            {
                bool matchesA = (childEdge.V1 == parentSpan.VertexA || childEdge.V2 == parentSpan.VertexA);
                childEdge.UserData = matchesA ? parentSpan.ChildSpanA : parentSpan.ChildSpanB;
            }
        }

        /// <summary>
        /// Refreshes interior midpoint limit positions on a triangle's edges after its Red split completes.
        /// </summary>
        private void OnTriangleRedSplit(RedGreenTriangulation.RedTriangle tri)
        {
            for (int slot = 0; slot < 3; slot++)
            {
                var edge = tri.Edges[slot];
                if (!edge.IsBoundary && !edge.IsSharp)
                    RefreshInteriorMidpointLimit(edge);
            }
        }

        /// <summary>
        /// Computes or updates the limit position of an interior edge midpoint from its six surrounding neighbors.
        /// </summary>
        private void RefreshInteriorMidpointLimit(RedGreenTriangulation.RedEdge edge)
        {
            if (edge.MidpointVertex == -1 || edge.TriA == null || edge.TriB == null) return;

            int k = edge.Level;
            int nextLevel = k + 1;

            Point3D sum6 = _vertices[edge.V1].GetPos(nextLevel) + _vertices[edge.V2].GetPos(nextLevel);
            sum6 += PredictOtherTwoMidpointsSum(edge.TriA, edge.CornerA, k);
            sum6 += PredictOtherTwoMidpointsSum(edge.TriB, edge.CornerB, k);

            AdpVertex midVert = _vertices[edge.MidpointVertex];
            midVert.LimitPos = midVert.OriginalPos * 0.5 + (sum6 / 6.0) * 0.5;
        }

        /// <summary>
        /// Sums the predicted or existing midpoint positions of the two other edges of <paramref name="tri"/>.
        /// </summary>
        private Point3D PredictOtherTwoMidpointsSum(RedGreenTriangulation.RedTriangle tri, int edgeCornerSlot, int k)
        {
            int slot1 = (edgeCornerSlot + 1) % 3;
            int slot2 = (edgeCornerSlot + 2) % 3;
            return PredictEdgeMidpointPosition(tri.Edges[slot1], k) +
                   PredictEdgeMidpointPosition(tri.Edges[slot2], k);
        }

        /// <summary>
        /// Returns an edge's already-inserted midpoint position or a look-ahead prediction using Loop's edge mask.
        /// </summary>
        private Point3D PredictEdgeMidpointPosition(RedGreenTriangulation.RedEdge edge, int k)
        {
            if (edge.MidpointVertex != -1)
                return _vertices[edge.MidpointVertex].OriginalPos;

            Point3D p1 = _vertices[edge.V1].GetPos(k);
            Point3D p2 = _vertices[edge.V2].GetPos(k);

            if (edge.IsBoundary || edge.IsSharp || edge.TriA == null || edge.TriB == null)
                return (p1 + p2) * 0.5;

            Point3D pOppA = _vertices[edge.TriA.Vertices[edge.CornerA]].GetPos(k);
            Point3D pOppB = _vertices[edge.TriB.Vertices[edge.CornerB]].GetPos(k);
            return (p1 + p2) * (3.0 / 8.0) + (pOppA + pOppB) * (1.0 / 8.0);
        }

        // --- ADAPTIVE CRITERIA & MESH REBUILD ---

        /// <summary>
        /// Evaluates whether <paramref name="tri"/> exceeds the active adaptive refinement threshold.
        /// </summary>
        private bool ShouldSubdivide(RedGreenTriangulation.RedTriangle tri)
        {
            int k = tri.Level;
            Point3D p0 = _vertices[tri.Vertices[0]].GetPos(k);
            Point3D p1 = _vertices[tri.Vertices[1]].GetPos(k);
            Point3D p2 = _vertices[tri.Vertices[2]].GetPos(k);

            switch (_criterion)
            {
                case SubdivCriterion.EdgeLength:
                    return (p0 - p1).Abs() > _threshold ||
                           (p1 - p2).Abs() > _threshold ||
                           (p2 - p0).Abs() > _threshold;

                case SubdivCriterion.ApproxError:
                    return ComputeTriangleApproxError(tri, k, p0, p1, p2) > _threshold;

                case SubdivCriterion.Curvature:
                    return ComputeTriangleCurvatureAngle(tri, p0, p1, p2) > _threshold;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Estimates approximation error as the maximum deviation of corners and edge midpoints from the limit surface.
        /// </summary>
        private double ComputeTriangleApproxError(RedGreenTriangulation.RedTriangle tri, int k, Point3D p0, Point3D p1, Point3D p2)
        {
            double maxErr = 0.0;

            double e0 = p0.DistanceTo(_vertices[tri.Vertices[0]].LimitPos);
            double e1 = p1.DistanceTo(_vertices[tri.Vertices[1]].LimitPos);
            double e2 = p2.DistanceTo(_vertices[tri.Vertices[2]].LimitPos);
            if (e0 > maxErr) maxErr = e0;
            if (e1 > maxErr) maxErr = e1;
            if (e2 > maxErr) maxErr = e2;

            Point3D[] corners = { p0, p1, p2 };
            for (int slot = 0; slot < 3; slot++)
            {
                Point3D flatMid = (corners[(slot + 1) % 3] + corners[(slot + 2) % 3]) * 0.5;
                Point3D loopMid = PredictEdgeMidpointPosition(tri.Edges[slot], k);
                double d = flatMid.DistanceTo(loopMid);
                if (d > maxErr) maxErr = d;
            }

            return maxErr;
        }

        /// <summary>
        /// Computes discrete local curvature as the maximum dihedral angle (in radians) between
        /// this triangle's face normal and the face normals of its smooth adjacent triangles.
        /// </summary>
        private double ComputeTriangleCurvatureAngle(RedGreenTriangulation.RedTriangle tri, Point3D c0, Point3D c1, Point3D c2)
        {
            Point3D nSelf = (c1 - c0).CrossProduct(c2 - c0);
            double lenSelf = nSelf.Abs();
            const double eps = 1e-12;
            if (lenSelf < eps) return 0.0;

            double maxAngle = 0.0;
            for (int slot = 0; slot < 3; slot++)
            {
                var edge = tri.Edges[slot];
                if (edge == null || edge.IsBoundary || edge.IsSharp) continue;

                var adj = (edge.TriA == tri) ? edge.TriB : edge.TriA;
                if (adj == null) continue;

                int adjLevel = adj.Level;
                Point3D a0 = _vertices[adj.Vertices[0]].GetPos(adjLevel);
                Point3D a1 = _vertices[adj.Vertices[1]].GetPos(adjLevel);
                Point3D a2 = _vertices[adj.Vertices[2]].GetPos(adjLevel);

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
        /// Assembles the final conforming <see cref="TriangleMesh"/> with all vertices placed on the Loop limit surface.
        /// </summary>
        private TriangleMesh RebuildMesh()
        {
            TriangleMesh mesh = new TriangleMesh
            {
                points = new Point3D[_vertices.Count],
                triangles = _triangulation.EmitConformingTriangles()
            };

            for (int i = 0; i < _vertices.Count; i++)
            {
                mesh.points[i] = _vertices[i].LimitPos;
            }

            // Preserve sharp crease edges on unsplit leaf edges for downstream limit evaluation
            HashSet<long> sharpEdges = new HashSet<long>();
            foreach (var edge in _triangulation.Edges)
            {
                if (edge.IsSharp && edge.MidpointVertex == -1)
                    sharpEdges.Add(CornerTable.GetEdgeKey(edge.V1, edge.V2));
            }
            if (sharpEdges.Count > 0)
                mesh.SetSharpEdges(sharpEdges);

            mesh.RebuildTopology();
            mesh.normals = LoopUniformSubdivider.ComputeLimitNormals(mesh);
            return mesh;
        }
    }
}
