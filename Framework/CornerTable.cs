using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Corner table representation of triangle mesh connectivity.
    /// Provides topological queries (vertex->incident corners, opposite corner lookups, fan traversal, VV).
    /// Public API (cornerVertex, cornerOpposite, vertexFirstCorner) preserved.
    /// </summary>
    public class CornerTable
    {
        // --- PUBLIC DATA (ke zbytku systému) ---
        /// <summary> Maps corner index -> vertex index (length = 3 * triangleCount).</summary>
        public int[] cornerVertex;

        /// <summary> Maps corner index -> opposite corner index (or -1 if boundary).</summary>
        public int[] cornerOpposite;

        /// <summary> For each vertex, stores one incident corner index (or -1 if isolated).</summary>
        public int[] vertexFirstCorner;

        // --- INTERNAL COUNTERS (more descriptive private names) ---
        private int _triangleCount;   // number of original triangles in the source mesh
        private int _vertexCount;     // number of vertices in the source mesh



        // --- STATIC UTILS ---
        /// <summary>
        /// Packs an undirected edge (v1, v2) into a single 64-bit key.
        /// The smaller index is placed in the high 32 bits so (v1,v2) == (v2,v1).
        /// </summary>
        public static long GetEdgeKey(int v1, int v2)
        {
            return (v1 < v2) ? ((long)v1 << 32) | (uint)v2 : ((long)v2 << 32) | (uint)v1;
        }



        // --- CONSTRUCTORS ---
        /// <summary>
        /// Builds a corner table from triangle array and vertex count.
        /// </summary>
        /// <param name="triangles">Array of triangles (each triangle holds 3 vertex indices).</param>
        /// <param name="vCount">Total number of vertices in the mesh.</param>
        public CornerTable(Triangle[] triangles, int vCount)
        {
            _triangleCount = triangles.Length;
            _vertexCount = vCount;
            Build(triangles);
        }

        /// <summary>
        /// Creates a corner table from precomputed corner arrays (useful for fast construction).
        /// Public constructor preserves array shapes expected by other code.
        /// </summary>
        /// <param name="cornerVertex">Corner->vertex mapping (length must be 3 * triangle count).</param>
        /// <param name="cornerOpposite">Corner->opposite mapping (may contain -1 for boundaries).</param>
        /// <param name="vCount">Total number of vertices.</param>
        public CornerTable(int[] cornerVertex, int[] cornerOpposite, int vCount)
        {
            this.cornerVertex = cornerVertex;
            this.cornerOpposite = cornerOpposite;
            this._vertexCount = vCount;
            this._triangleCount = cornerVertex.Length / 3;

            this.vertexFirstCorner = new int[_vertexCount];
            for (int i = 0; i < _vertexCount; i++) vertexFirstCorner[i] = -1; // Init to -1
            for (int cornerIdx = 0; cornerIdx < cornerVertex.Length; cornerIdx++)
            {
                vertexFirstCorner[cornerVertex[cornerIdx]] = cornerIdx; // Record one corner incident to each vertex (may be overwritten multiple times)
            }
        }

        /// <summary>
        /// Populates cornerVertex, cornerOpposite and vertexFirstCorner arrays from triangle list.
        /// Uses a temporary dictionary to pair directed edges and detect boundaries.
        /// </summary>
        /// <param name="triangles">Array of triangles to build topology from (length = triangleCount).</param>
        private void Build(Triangle[] triangles)
        {
            cornerVertex = new int[3 * _triangleCount];
            cornerOpposite = new int[3 * _triangleCount];
            vertexFirstCorner = new int[_vertexCount];

            for (int i = 0; i < _vertexCount; i++) vertexFirstCorner[i] = -1; // Init vertex to corner mapping
            for (int i = 0; i < cornerOpposite.Length; i++) cornerOpposite[i] = -1; // Init default no-opposite on boundary

            Dictionary<long, int> directedEdgeToCorner = new Dictionary<long, int>(); // Map from directed-edge key -> corner index (store directed edges until mate appears)

            for (int triIndex = 0; triIndex < _triangleCount; triIndex++)
            {
                Triangle tri = triangles[triIndex];

                int corner0 = triIndex * 3 + 0;
                int corner1 = triIndex * 3 + 1;
                int corner2 = triIndex * 3 + 2;

                // Assign corner -> vertex
                cornerVertex[corner0] = tri.V1; // corner 0 -> triangle.v1
                cornerVertex[corner1] = tri.V2; // corner 1 -> triangle.v2
                cornerVertex[corner2] = tri.V3; // corner 2 -> triangle.v3

                // Record one incident corner for each triangle vertex (used as start corner for fan traversals)
                vertexFirstCorner[tri.V1] = corner0;
                vertexFirstCorner[tri.V2] = corner1;
                vertexFirstCorner[tri.V3] = corner2;

                // Each corner is opposite the edge formed by the other two vertices
                AddCornerToDictEdge(tri.V2, tri.V3, corner0, directedEdgeToCorner); // Edge (v2->v3) opposite corner0
                AddCornerToDictEdge(tri.V3, tri.V1, corner1, directedEdgeToCorner); // Edge (v3->v1) opposite corner1
                AddCornerToDictEdge(tri.V1, tri.V2, corner2, directedEdgeToCorner); // Edge (v1->v2) opposite corner2
            }
        }

        /// <summary>
        /// Attempts to pair a directed edge (vStart->vEnd) with its opposite directed edge (vEnd->vStart).
        /// If mate found, set both cornerOpposite entries. Otherwise store this directed edge for future pairing.
        /// </summary>
        /// <param name="vStart">Source vertex of directed edge.</param>
        /// <param name="vEnd">Destination vertex of directed edge.</param>
        /// <param name="cornerIndex">Corner index associated with this directed edge (opposite corner candidate).</param>
        /// <param name="directedEdgeToCorner">Temporary map from directed-edge-key -> corner index used for pairing.</param>
        private void AddCornerToDictEdge(int vStart, int vEnd, int cornerIndex, Dictionary<long, int> directedEdgeToCorner)
        {
            long reverseEdgeKey = ((long)vEnd << 32) | (uint)vStart; // Create key for reverse directed edge (vEnd -> vStart)

            if (directedEdgeToCorner.ContainsKey(reverseEdgeKey))
            {
                int oppositeCorner = directedEdgeToCorner[reverseEdgeKey]; // Found mate corner -> set opposites
                cornerOpposite[cornerIndex] = oppositeCorner;
                cornerOpposite[oppositeCorner] = cornerIndex;
                directedEdgeToCorner.Remove(reverseEdgeKey); // Paired, remove entry
            }
            else
            {
                long myEdgeKey = ((long)vStart << 32) | (uint)vEnd;
                if (!directedEdgeToCorner.ContainsKey(myEdgeKey)) directedEdgeToCorner.Add(myEdgeKey, cornerIndex); // Store this directed edge (vStart->vEnd) for later pairing
            }
        }



        // --- TOPOLOGICAL QUERIES (use MeshAnalysis helpers for corner navigation) ---

        /// <summary>
        /// Rotates around a vertex (fan swing) starting from a corner until a boundary or full loop is reached.
        /// Returns the corner at the boundary or the original startCorner if the fan closes.
        /// </summary>
        /// <param name="startCorner">Corner index to start the fan swing from.</param>
        /// <param name="clockwise">If true, rotate clockwise; otherwise counter-clockwise.</param>
        /// <param name="hitBoundary">Outputs true when a boundary was encountered.</param>
        /// <returns>Corner index at the boundary or the original startCorner if fan closes.</returns>
        public int SwingFan(int startCorner, bool clockwise, out bool hitBoundary)
        {
            int currentCorner = startCorner;
            while (true)
            {
                // choose which adjacent corner corresponds to the edge we cross:
                // if clockwise swing, we cross PrevCorner(current); otherwise NextCorner(current)
                int edgeCornerToCross = clockwise ? MeshAnalysis.PrevCorner(currentCorner) : MeshAnalysis.NextCorner(currentCorner);

                // look up the opposite corner across that edge
                int oppositeCorner = cornerOpposite[edgeCornerToCross];

                // if no opposite, we hit an open boundary
                if (oppositeCorner == -1)
                {
                    hitBoundary = true;
                    return currentCorner;
                }

                // compute the corner in the neighbor triangle that corresponds to the same pivot vertex
                // rule: when crossing an edge, the pivot is at PrevCorner(opposite) for clockwise,
                //       and at NextCorner(opposite) for counter-clockwise.
                int nextCornerOnPivot = clockwise ? MeshAnalysis.PrevCorner(oppositeCorner) : MeshAnalysis.NextCorner(oppositeCorner);

                // if we returned to the start corner, the fan is closed (no boundary)
                if (nextCornerOnPivot == startCorner)
                {
                    hitBoundary = false;
                    return startCorner;
                }

                currentCorner = nextCornerOnPivot; // continue swinging around the pivot vertex
            }
        }


        /// <summary>
        /// If vertex is on boundary returns the two adjacent boundary neighbour vertex indices {left, right}.
        /// Returns null for interior vertices.
        /// </summary>
        /// <param name="vertexId">Vertex index to query.</param>
        /// <returns>Two-element array with neighbour vertex indices or null if vertex is interior.</returns>
        public int[] GetBoundaryNeighbours(int vertexId)
        {
            int startCorner = vertexFirstCorner[vertexId];
            if (startCorner == -1) return null; // isolated vertex

            // Swing CW to find left-most boundary corner (if any)
            int leftBoundaryCorner = SwingFan(startCorner, true, out bool hitLeftBoundary);
            if (!hitLeftBoundary) return null; // interior vertex -> no boundary neighbours

            // From left boundary corner, swing CCW to find the right boundary corner
            int rightBoundaryCorner = SwingFan(leftBoundaryCorner, false, out bool hitRightBoundary);
            if (!hitRightBoundary) return null; // safety: should not happen if left was boundary

            // Return adjacent vertex indices - next of leftCorner (vertex after left along fan), prev of rightCorner
            int leftNeighbourVertex = cornerVertex[MeshAnalysis.NextCorner(leftBoundaryCorner)];
            int rightNeighbourVertex = cornerVertex[MeshAnalysis.PrevCorner(rightBoundaryCorner)];
            return new int[] { leftNeighbourVertex, rightNeighbourVertex };
        }


        /// <summary>
        /// Returns the list of vertex indices that are 1-ring neighbours of the given vertex.
        /// The ordering is counter-clockwise around the vertex; for boundary vertices the ordering
        /// starts at the boundary and continues inward.
        /// </summary>
        /// <param name="vertexId">Vertex index whose neighbours are requested.</param>
        /// <returns>Array of neighbouring vertex indices (may be empty for isolated vertex).</returns>
        public int[] VVIncidence(int vertexId)
        {
            int startCorner = vertexFirstCorner[vertexId];
            if (startCorner == -1) return new int[0];

            int fanStartCorner = SwingFan(startCorner, true, out bool isBoundaryVertex); // Find the fan start, swing CW to the boundary (or leave as is if interior)
            List<int> neighbourList = new List<int>();
            int currCorner = fanStartCorner;
            if (isBoundaryVertex) // If vertex is on boundary, add the 'left' neighbour (the prev corner's vertex) first
            {
                neighbourList.Add(cornerVertex[MeshAnalysis.PrevCorner(currCorner)]);
            }

            int loopStartCorner = currCorner;
            do
            {
                // Add the neighbouring vertex reached by the Next corner along the fan
                neighbourList.Add(cornerVertex[MeshAnalysis.NextCorner(currCorner)]);

                // Move to the next triangle across the Next edge in CCW direction
                int nextEdgeCorner = MeshAnalysis.NextCorner(currCorner);
                int oppositeAcrossNext = cornerOpposite[nextEdgeCorner];

                if (oppositeAcrossNext == -1) break; // hit boundary -> done

                // When traversing into adjacent triangle must remain on the same pivot vertex
                // In the neighbor triangle the pivot vertex is located at NextCorner(oppositeAcrossNext)
                currCorner = MeshAnalysis.NextCorner(oppositeAcrossNext);

            } while (currCorner != loopStartCorner);

            return neighbourList.ToArray();
        }

        /// <summary>
        /// Returns indices of triangles adjacent to the given triangle.
        /// A triangle can have at most 3 neighbours. Boundary edges result in fewer neighbours.
        /// </summary>
        /// <param name="triangleId">The index of the triangle.</param>
        /// <returns>Array of adjacent triangle indices.</returns>
        public int[] GetTriangleNeighbours(int triangleId)
        {
            List<int> neighbours = new List<int>(3);

            // The three corners of the triangle are 3*t, 3*t+1, 3*t+2
            int baseCorner = triangleId * 3;

            for (int i = 0; i < 3; i++)
            {
                int currentCorner = baseCorner + i;
                int oppositeCorner = cornerOpposite[currentCorner];

                // If oppositeCorner is not -1, there is a neighbour across this edge
                if (oppositeCorner != -1)
                {
                    // Calculate triangle index from corner index: triIndex = cornerIndex / 3
                    neighbours.Add(oppositeCorner / 3);
                }
            }

            return neighbours.ToArray();
        }
    }
}