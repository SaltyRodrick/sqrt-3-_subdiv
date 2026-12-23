using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Manages a 1-level balanced Red-Green triangulation hierarchy for adaptive 1-to-4 mesh refinement.
    /// Maintains the permanent Red quadtree and level-indexed edge table, enforces 1-level restriction
    /// and Red-Green closure, and emits conforming Red (1-to-4) and Green (1-to-2) triangles without T-junctions.
    /// </summary>
    internal sealed class RedGreenTriangulation
    {
        // --- INNER TYPES ---

        /// <summary>
        /// Undirected edge at a specific Red hierarchy level connecting up to two same-level triangles.
        /// </summary>
        public sealed class RedEdge
        {
            /// <summary>Hierarchy level of this edge.</summary>
            public int Level;
            /// <summary>Smaller endpoint vertex index.</summary>
            public int V1;
            /// <summary>Larger endpoint vertex index.</summary>
            public int V2;
            /// <summary>First incident triangle at this level.</summary>
            public RedTriangle TriA;
            /// <summary>Corner slot opposite this edge in <see cref="TriA"/>.</summary>
            public int CornerA = -1;
            /// <summary>Second incident triangle at this level, or null if boundary or coarser neighbor.</summary>
            public RedTriangle TriB;
            /// <summary>Corner slot opposite this edge in <see cref="TriB"/>.</summary>
            public int CornerB = -1;
            /// <summary>True if the edge lies on an open mesh boundary.</summary>
            public bool IsBoundary;
            /// <summary>True if the edge is an interior sharp crease.</summary>
            public bool IsSharp;
            /// <summary>Inserted midpoint vertex index, or -1 if unsplit.</summary>
            public int MidpointVertex = -1;
            /// <summary>Optional caller-owned metadata attached to this edge (e.g., boundary curve span).</summary>
            public object UserData;

            /// <summary>
            /// Returns the adjacent same-level triangle across this edge from <paramref name="self"/>, or null.
            /// </summary>
            public RedTriangle GetOtherTriangle(RedTriangle self)
            {
                if (TriA == self) return TriB;
                if (TriB == self) return TriA;
                return null;
            }

            /// <summary>
            /// Returns the opposite corner slot in the neighboring triangle, or -1 if unavailable.
            /// </summary>
            public int GetOtherCorner(RedTriangle self)
            {
                if (TriA == self) return CornerB;
                if (TriB == self) return CornerA;
                return -1;
            }

            /// <summary>
            /// Registers an incident triangle and its opposite corner slot on this edge.
            /// </summary>
            public void RegisterTriangle(RedTriangle tri, int oppositeCorner)
            {
                if (TriA == null)
                {
                    TriA = tri;
                    CornerA = oppositeCorner;
                }
                else if (TriA != tri && TriB == null)
                {
                    TriB = tri;
                    CornerB = oppositeCorner;
                }
            }
        }

        /// <summary>
        /// Node in the permanent Red 1-to-4 triangle quadtree.
        /// Edges[k] is opposite Vertices[k].
        /// </summary>
        public sealed class RedTriangle
        {
            /// <summary>Refinement level (0 = input mesh).</summary>
            public int Level;
            /// <summary>Three corner vertex indices in CCW order.</summary>
            public int[] Vertices = new int[3];
            /// <summary>Three edges opposite each respective vertex slot.</summary>
            public RedEdge[] Edges = new RedEdge[3];
            /// <summary>Parent triangle in the Red quadtree, or null for root triangles.</summary>
            public RedTriangle Parent;
            /// <summary>Child slot within parent (0..2 = corner child, 3 = center child, -1 = root).</summary>
            public int ChildSlot = -1;
            /// <summary>Four child triangles once Red-split, or null if this node is a leaf.</summary>
            public RedTriangle[] Children;

            /// <summary>True if this triangle has been Red-split into four children.</summary>
            public bool IsRefined => Children != null;

            /// <summary>
            /// Determines whether <paramref name="edgeSlot"/> lies on one of the parent's outer edges.
            /// </summary>
            public bool IsOuterEdgeFromParent(int edgeSlot)
            {
                if (Parent == null || ChildSlot == 3 || ChildSlot == -1) return false;
                return edgeSlot != ChildSlot;
            }

            /// <summary>
            /// Counts how many of this triangle's three edges currently have an inserted midpoint vertex.
            /// </summary>
            public int CountSplitEdges()
            {
                int count = 0;
                if (Edges[0].MidpointVertex != -1) count++;
                if (Edges[1].MidpointVertex != -1) count++;
                if (Edges[2].MidpointVertex != -1) count++;
                return count;
            }
        }

        // --- FIELDS & PROPERTIES ---

        private readonly List<RedTriangle> _allTriangles;
        private readonly Dictionary<(int level, long edgeKey), RedEdge> _edgeMap;

        /// <summary>All triangles in the Red hierarchy (both refined parents and active leaves).</summary>
        public IReadOnlyList<RedTriangle> Triangles => _allTriangles;

        /// <summary>All edges registered across all hierarchy levels.</summary>
        public IEnumerable<RedEdge> Edges => _edgeMap.Values;

        // --- CONSTRUCTOR ---

        /// <summary>
        /// Builds the initial level-0 Red triangles and level-0 edge table from an input <see cref="TriangleMesh"/>.
        /// </summary>
        /// <param name="mesh">Input triangle mesh.</param>
        public RedGreenTriangulation(TriangleMesh mesh)
        {
            _allTriangles = new List<RedTriangle>(mesh.triangles.Length * 2);
            _edgeMap = new Dictionary<(int, long), RedEdge>(mesh.triangles.Length * 3);

            // Create level-0 triangles and wire their edges
            for (int tIdx = 0; tIdx < mesh.triangles.Length; tIdx++)
            {
                Triangle t = mesh.triangles[tIdx];
                RedTriangle rt = new RedTriangle { Level = 0, ChildSlot = -1 };
                rt.Vertices[0] = t.V1;
                rt.Vertices[1] = t.V2;
                rt.Vertices[2] = t.V3;

                for (int k = 0; k < 3; k++)
                {
                    int vA = rt.Vertices[(k + 1) % 3];
                    int vB = rt.Vertices[(k + 2) % 3];
                    RedEdge edge = GetOrCreateEdge(0, vA, vB);
                    edge.RegisterTriangle(rt, k);
                    rt.Edges[k] = edge;
                }

                _allTriangles.Add(rt);
            }

            // Mark open boundaries and interior sharp creases
            foreach (var edge in _edgeMap.Values)
            {
                edge.IsBoundary = (edge.TriB == null);
                edge.IsSharp = !edge.IsBoundary && mesh.IsSharpEdge(edge.V1, edge.V2);
            }
        }

        // --- PUBLIC REFINEMENT API ---

        /// <summary>
        /// Collects all currently unrefined Red leaves below <paramref name="maxLevel"/>.
        /// </summary>
        /// <param name="maxLevel">Exclusive upper bound on leaf refinement level.</param>
        /// <returns>Snapshot list of eligible leaf triangles.</returns>
        public List<RedTriangle> GetRefinableLeaves(int maxLevel)
        {
            List<RedTriangle> leaves = new List<RedTriangle>();
            for (int i = 0; i < _allTriangles.Count; i++)
            {
                RedTriangle tri = _allTriangles[i];
                if (!tri.IsRefined && tri.Level < maxLevel)
                    leaves.Add(tri);
            }
            return leaves;
        }

        /// <summary>
        /// Performs a 1-to-4 Red split on <paramref name="target"/>, recursively splitting any coarser
        /// adjacent triangles first so the 1-level restriction invariant always holds.
        /// </summary>
        /// <param name="target">Leaf triangle to Red-split.</param>
        /// <param name="createEdgeMidpoint">Callback that creates and returns the midpoint vertex index for an unsplit edge.</param>
        /// <param name="propagateEdgeData">Optional callback to propagate metadata from a parent edge to a child outer edge.</param>
        /// <param name="onTriangleSplit">Optional callback invoked after a triangle has been split into four children.</param>
        public void RedSplitWithBalance(
            RedTriangle target,
            Func<RedEdge, int> createEdgeMidpoint,
            Action<RedEdge, RedEdge> propagateEdgeData = null,
            Action<RedTriangle> onTriangleSplit = null)
        {
            Stack<RedTriangle> stack = new Stack<RedTriangle>();
            stack.Push(target);

            while (stack.Count > 0)
            {
                RedTriangle tri = stack.Peek();
                if (tri.IsRefined)
                {
                    stack.Pop();
                    continue;
                }

                // Ensure every adjacent non-boundary triangle is at least at the same level before splitting
                RedTriangle coarserNeighbor = FindCoarserNeighbor(tri);
                if (coarserNeighbor != null)
                {
                    stack.Push(coarserNeighbor);
                    continue;
                }

                PerformRedSplit(tri, createEdgeMidpoint, propagateEdgeData, onTriangleSplit);
                stack.Pop();
            }
        }

        /// <summary>
        /// Enforces the Red-Green closure invariant by promoting any unrefined leaf with two or more
        /// split edges to a full Red (1-to-4) split until every remaining leaf has at most one split edge.
        /// </summary>
        /// <param name="createEdgeMidpoint">Callback creating midpoint vertices for newly split edges.</param>
        /// <param name="propagateEdgeData">Optional callback propagating metadata to child outer edges.</param>
        /// <param name="onTriangleSplit">Optional callback invoked after each promoted Red split.</param>
        public void EnforceClosure(
            Func<RedEdge, int> createEdgeMidpoint,
            Action<RedEdge, RedEdge> propagateEdgeData = null,
            Action<RedTriangle> onTriangleSplit = null)
        {
            Queue<RedTriangle> queue = new Queue<RedTriangle>();
            for (int i = 0; i < _allTriangles.Count; i++)
            {
                RedTriangle tri = _allTriangles[i];
                if (!tri.IsRefined && tri.CountSplitEdges() >= 2)
                    queue.Enqueue(tri);
            }

            while (queue.Count > 0)
            {
                RedTriangle tri = queue.Dequeue();
                if (tri.IsRefined || tri.CountSplitEdges() < 2)
                    continue;

                int prevCount = _allTriangles.Count;
                RedSplitWithBalance(tri, createEdgeMidpoint, propagateEdgeData, onTriangleSplit);

                // Re-check neighbors of all newly split parents in case their split-edge count reached 2
                for (int i = prevCount; i < _allTriangles.Count; i += 4)
                {
                    RedTriangle parent = _allTriangles[i].Parent;
                    if (parent == null) continue;

                    for (int s = 0; s < 3; s++)
                    {
                        RedTriangle nb = parent.Edges[s].GetOtherTriangle(parent);
                        if (nb != null && !nb.IsRefined && nb.CountSplitEdges() >= 2)
                            queue.Enqueue(nb);
                    }
                }
            }

            // Safety pass ensuring no unrefined leaf with >= 2 split edges remains after cascading balances
            bool changed;
            do
            {
                changed = false;
                for (int i = 0; i < _allTriangles.Count; i++)
                {
                    RedTriangle tri = _allTriangles[i];
                    if (!tri.IsRefined && tri.CountSplitEdges() >= 2)
                    {
                        RedSplitWithBalance(tri, createEdgeMidpoint, propagateEdgeData, onTriangleSplit);
                        changed = true;
                    }
                }
            } while (changed);
        }

        /// <summary>
        /// Emits the final conforming triangle list from all unrefined Red leaves,
        /// bisecting any leaf with one split edge into two Green transition triangles.
        /// </summary>
        /// <returns>Watertight array of conforming triangles.</returns>
        public Triangle[] EmitConformingTriangles()
        {
            List<Triangle> result = new List<Triangle>();

            for (int i = 0; i < _allTriangles.Count; i++)
            {
                RedTriangle tri = _allTriangles[i];
                if (tri.IsRefined) continue;

                int splitSlot = -1;
                for (int slot = 0; slot < 3; slot++)
                {
                    if (tri.Edges[slot].MidpointVertex != -1)
                    {
                        splitSlot = slot;
                        break;
                    }
                }

                if (splitSlot == -1)
                {
                    // Regular Red leaf (0 split edges)
                    result.Add(new Triangle(tri.Vertices[0], tri.Vertices[1], tri.Vertices[2]));
                }
                else
                {
                    // Green transition bisection (1 split edge -> 2 triangles)
                    int vOpp = tri.Vertices[splitSlot];
                    int vA = tri.Vertices[(splitSlot + 1) % 3];
                    int vB = tri.Vertices[(splitSlot + 2) % 3];
                    int vMid = tri.Edges[splitSlot].MidpointVertex;

                    result.Add(new Triangle(vOpp, vA, vMid));
                    result.Add(new Triangle(vOpp, vMid, vB));
                }
            }

            return result.ToArray();
        }

        // --- PRIVATE TOPOLOGY HELPERS ---

        /// <summary>
        /// Retrieves or creates the unique <see cref="RedEdge"/> for an undirected vertex pair at a given level.
        /// </summary>
        private RedEdge GetOrCreateEdge(int level, int v1, int v2)
        {
            long key = CornerTable.GetEdgeKey(v1, v2);
            if (!_edgeMap.TryGetValue((level, key), out RedEdge edge))
            {
                edge = new RedEdge
                {
                    Level = level,
                    V1 = Math.Min(v1, v2),
                    V2 = Math.Max(v1, v2)
                };
                _edgeMap[(level, key)] = edge;
            }
            return edge;
        }

        /// <summary>
        /// Finds an unrefined neighbor at level k-1 that must be split before <paramref name="tri"/> can split.
        /// </summary>
        private static RedTriangle FindCoarserNeighbor(RedTriangle tri)
        {
            if (tri.Parent == null) return null;

            for (int slot = 0; slot < 3; slot++)
            {
                RedEdge edge = tri.Edges[slot];
                if (edge.IsBoundary) continue;

                if (edge.GetOtherTriangle(tri) == null && tri.IsOuterEdgeFromParent(slot))
                {
                    RedEdge parentEdge = tri.Parent.Edges[slot];
                    RedTriangle parentNeighbor = parentEdge.GetOtherTriangle(tri.Parent);
                    if (parentNeighbor != null && !parentNeighbor.IsRefined)
                        return parentNeighbor;
                }
            }
            return null;
        }

        /// <summary>
        /// Splits a balanced Red triangle into four child triangles at the next level and wires child edges.
        /// </summary>
        private void PerformRedSplit(
            RedTriangle tri,
            Func<RedEdge, int> createEdgeMidpoint,
            Action<RedEdge, RedEdge> propagateEdgeData,
            Action<RedTriangle> onTriangleSplit)
        {
            int[] midIdx = new int[3];
            for (int slot = 0; slot < 3; slot++)
            {
                RedEdge edge = tri.Edges[slot];
                midIdx[slot] = (edge.MidpointVertex != -1) ? edge.MidpointVertex : createEdgeMidpoint(edge);
            }

            int v0 = tri.Vertices[0];
            int v1 = tri.Vertices[1];
            int v2 = tri.Vertices[2];
            int e12 = midIdx[0];
            int e20 = midIdx[1];
            int e01 = midIdx[2];

            RedTriangle c0 = CreateChildTriangle(tri, 0, v0, e01, e20);
            RedTriangle c1 = CreateChildTriangle(tri, 1, e01, v1, e12);
            RedTriangle c2 = CreateChildTriangle(tri, 2, e20, e12, v2);
            RedTriangle c3 = CreateChildTriangle(tri, 3, e01, e12, e20);

            tri.Children = new[] { c0, c1, c2, c3 };
            _allTriangles.Add(c0);
            _allTriangles.Add(c1);
            _allTriangles.Add(c2);
            _allTriangles.Add(c3);

            RegisterChildEdges(c0, tri, propagateEdgeData);
            RegisterChildEdges(c1, tri, propagateEdgeData);
            RegisterChildEdges(c2, tri, propagateEdgeData);
            RegisterChildEdges(c3, tri, propagateEdgeData);

            onTriangleSplit?.Invoke(tri);
        }

        /// <summary>
        /// Creates a child <see cref="RedTriangle"/> node at parent.Level + 1.
        /// </summary>
        private static RedTriangle CreateChildTriangle(RedTriangle parent, int childSlot, int v0, int v1, int v2)
        {
            RedTriangle child = new RedTriangle
            {
                Level = parent.Level + 1,
                Parent = parent,
                ChildSlot = childSlot
            };
            child.Vertices[0] = v0;
            child.Vertices[1] = v1;
            child.Vertices[2] = v2;
            return child;
        }

        /// <summary>
        /// Registers a child's edges at the child level and propagates boundary/sharp flags and metadata on outer edges.
        /// </summary>
        private void RegisterChildEdges(RedTriangle child, RedTriangle parent, Action<RedEdge, RedEdge> propagateEdgeData)
        {
            int nextLevel = child.Level;
            for (int slot = 0; slot < 3; slot++)
            {
                int vA = child.Vertices[(slot + 1) % 3];
                int vB = child.Vertices[(slot + 2) % 3];
                RedEdge childEdge = GetOrCreateEdge(nextLevel, vA, vB);
                childEdge.RegisterTriangle(child, slot);
                child.Edges[slot] = childEdge;

                if (child.IsOuterEdgeFromParent(slot))
                {
                    RedEdge parentEdge = parent.Edges[slot];
                    childEdge.IsBoundary = parentEdge.IsBoundary;
                    childEdge.IsSharp = parentEdge.IsSharp;
                    propagateEdgeData?.Invoke(parentEdge, childEdge);
                }
            }
        }
    }
}
