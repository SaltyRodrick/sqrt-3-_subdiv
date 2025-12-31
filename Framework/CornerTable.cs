using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Corner table representation of triangle mesh connectivity.
    /// Provides topological queries (vertex->incident corners, opposite corner lookups, fan traversal, VV).
    /// </summary>
    public class CornerTable
    {
        // --- DATA ---
        /// <summary> Maps corner index -> vertex index (length = 3 * triangleCount).</summary>
        public int[] cornerVertex;

        /// <summary> Maps corner index -> opposite corner index (or -1 if boundary).</summary>
        public int[] cornerOpposite;

        /// <summary> For each vertex, stores one incident corner index (or -1 if isolated).</summary>
        public int[] vertexFirstCorner;

        // Internal counters for validation
        private int triangleCount;
        private int vertexCount;



        // --- STATIC UTILS ---
        /// <summary>
        /// Packs an undirected edge (v1, v2) into a single 64-bit key.
        /// The smaller index is placed in the high 32 bits so (v1,v2) == (v2,v1).
        /// </summary>
        public static long GetEdgeKey(int v1, int v2)
        {
            return (v1 < v2) ? ((long)v1 << 32) | (uint)v2 : ((long)v2 << 32) | (uint)v1; // unordered pair encoded to unique long
        }



        // --- CONSTRUCTORS ---
        /// <summary>
        /// Builds a corner table from triangle array and vertex count.
        /// </summary>
        /// <param name="triangles">Array of triangles (each triangle holds 3 vertex indices).</param>
        /// <param name="vCount">Total number of vertices in the mesh.</param>
        public CornerTable(Triangle[] triangles, int vCount)
        {
            this.triangleCount = triangles.Length;
            this.vertexCount = vCount;
            Build(triangles); // construct corner arrays and opposites
        }

        /// <summary>
        /// Creates a corner table from precomputed corner arrays (useful for fast construction).
        /// </summary>
        /// <param name="cornerVertex">Corner->vertex mapping (length must be 3 * triangle count).</param>
        /// <param name="cornerOpposite">Corner->opposite mapping (may contain -1 for boundaries).</param>
        /// <param name="vCount">Total number of vertices.</param>
        public CornerTable(int[] cornerVertex, int[] cornerOpposite, int vCount)
        {
            this.cornerVertex = cornerVertex;
            this.cornerOpposite = cornerOpposite;
            this.vertexCount = vCount;
            this.triangleCount = cornerVertex.Length / 3;

            this.vertexFirstCorner = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++) vertexFirstCorner[i] = -1; // initialize to -1
            for (int i = 0; i < cornerVertex.Length; i++)
            {
                vertexFirstCorner[cornerVertex[i]] = i; // record one corner incident to each vertex
            }
        }

        /// <summary>
        /// Populates cornerVertex, cornerOpposite and vertexFirstCorner arrays from triangle list.
        /// The method pairs directed edges via a temporary dictionary to discover opposite corners;
        /// entries remaining in the dictionary after processing indicate boundary directed edges.
        /// </summary>
        /// <param name="triangles">Array of triangles to build topology from (length = triangleCount).</param>
        private void Build(Triangle[] triangles)
        {
            cornerVertex = new int[3 * triangleCount];
            cornerOpposite = new int[3 * triangleCount];
            vertexFirstCorner = new int[vertexCount];

            for (int i = 0; i < vertexCount; i++) vertexFirstCorner[i] = -1; // init
            for (int i = 0; i < cornerOpposite.Length; i++) cornerOpposite[i] = -1; // init

            Dictionary<long, int> dict = new Dictionary<long, int>(); // map directed edge key -> corner

            for (int tId = 0; tId < triangleCount; tId++)
            {
                Triangle t = triangles[tId];

                cornerVertex[tId * 3 + 0] = t.V1; // corner 0 -> triangle.v1
                cornerVertex[tId * 3 + 1] = t.V2; // corner 1 -> triangle.v2
                cornerVertex[tId * 3 + 2] = t.V3; // corner 2 -> triangle.v3

                vertexFirstCorner[t.V1] = tId * 3 + 0;
                vertexFirstCorner[t.V2] = tId * 3 + 1;
                vertexFirstCorner[t.V3] = tId * 3 + 2;

                int c1 = tId * 3 + 0;
                int c2 = tId * 3 + 1;
                int c3 = tId * 3 + 2;

                AddCornerToDictEdge(t.V2, t.V3, c1, dict); // edge (v2,v3) opposite corner is c1
                AddCornerToDictEdge(t.V3, t.V1, c2, dict); // edge (v3,v1) opposite corner is c2
                AddCornerToDictEdge(t.V1, t.V2, c3, dict); // edge (v1,v2) opposite corner is c3
            }
        }

        /// <summary>
        /// Attempts to pair a directed edge (vStart->vEnd) with its opposite.
        /// </summary>
        /// <param name="vStart">Source vertex of directed edge.</param>
        /// <param name="vEnd">Destination vertex of directed edge.</param>
        /// <param name="pos">Corner index associated with this directed edge (opposite corner candidate).</param>
        /// <param name="dict">Temporary map from directed-edge-key -> corner index used for pairing.</param>
        private void AddCornerToDictEdge(int vStart, int vEnd, int pos, Dictionary<long, int> dict)
        {
            long oppositeEdgeKey = ((long)vEnd << 32) | (uint)vStart; // key for the reverse directed edge

            if (dict.ContainsKey(oppositeEdgeKey))
            {
                int otherCorner = dict[oppositeEdgeKey]; // found mate corner -> set opposites
                cornerOpposite[pos] = otherCorner;
                cornerOpposite[otherCorner] = pos;
                dict.Remove(oppositeEdgeKey); // paired, remove entry
            }
            else
            {
                long myEdgeKey = ((long)vStart << 32) | (uint)vEnd; // key for this directed edge
                if (!dict.ContainsKey(myEdgeKey)) dict.Add(myEdgeKey, pos); // store corner for future mate
            }
        }



        // --- TOPOLOGICAL QUERIES (use MeshAnalysis helpers for corner navigation) ---

        /// <summary>
        /// Rotates around a vertex starting from a corner until a boundary or full loop is reached.
        /// </summary>
        /// <param name="startCorner">Corner index to start the fan swing from.</param>
        /// <param name="clockwise">If true, rotate clockwise; otherwise counter-clockwise.</param>
        /// <param name="hitBoundary">Outputs true when a boundary was encountered.</param>
        /// <returns>Corner index at the boundary or the original startCorner if fan closes.</returns>
        public int SwingFan(int startCorner, bool clockwise, out bool hitBoundary)
        {
            int currCorner = startCorner;
            while (true)
            {
                // 1. Roh odpovídající hraně, kterou chceme překročit
                // CW: Prev, CCW: Next (Toto bylo správně)
                int edgeCorner = clockwise ? MeshAnalysis.PrevCorner(currCorner) : MeshAnalysis.NextCorner(currCorner);

                // 2. Najdeme protější roh v sousedním trojúhelníku
                int oppCorner = cornerOpposite[edgeCorner];

                // Pokud tam soused není, narazili jsme na hranici
                if (oppCorner == -1)
                {
                    hitBoundary = true;
                    return currCorner;
                }

                // Pokud jsme se vrátili na začátek, fan je uzavřený
                // (Kontrola cyklu - stačí porovnat s původním startCorner, ale musíme nejdřív updatovat pivot)

                // 3. POSUN NA PŮVODNÍ VRCHOL V SOUSEDNÍM TROJÚHELNÍKU (ZDE BYLA CHYBA)
                // Když překročíme hranu, musíme na novém trojúhelníku najít roh, který sdílí NÁŠ vrchol (pivot).
                // Pravidlo pro orientaci (0-1-2) je:
                // CW (po směru) -> v sousedovi je pivot na PrevCorner(opp)
                // CCW (proti směru) -> v sousedovi je pivot na NextCorner(opp)

                int nextCornerOnPivot = clockwise ? MeshAnalysis.PrevCorner(oppCorner) : MeshAnalysis.NextCorner(oppCorner);

                // Kontrola uzavření smyčky
                if (nextCornerOnPivot == startCorner)
                {
                    hitBoundary = false;
                    return startCorner;
                }

                currCorner = nextCornerOnPivot; // Pokračujeme v rotaci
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

            int leftLimit = SwingFan(startCorner, true, out bool hitLeft); // swing clockwise to find left boundary corner
            if (!hitLeft) return null; // interior vertex -> no boundary neighbours

            int rightLimit = SwingFan(leftLimit, false, out bool hitRight); // swing counter-clockwise from left limit
            if (!hitRight) return null; // check against full loop

            return new int[] { cornerVertex[MeshAnalysis.NextCorner(leftLimit)], cornerVertex[MeshAnalysis.PrevCorner(rightLimit)] };
        }

        /// <summary>
        /// Returns the list of vertex indices that are 1-ring neighbours of the given vertex.
        /// The ordering is counter-clockwise around the vertex; for boundary vertices the ordering
        /// starts at the boundary and continues inward.
        /// </summary>
        /// <param name="vertexId">Vertex index whose neighbours are requested.</param>
        /// <returns>Array of neighbouring vertex indices (may be empty for isolated vertex).</returns>
        /// <summary>
        /// Returns the list of vertex indices that are 1-ring neighbours of the given vertex.
        /// The ordering is counter-clockwise around the vertex; for boundary vertices the ordering
        /// starts at the boundary and continues inward.
        /// </summary>
        public int[] VVIncidence(int vertexId)
        {
            int startCorner = vertexFirstCorner[vertexId];
            if (startCorner == -1) return new int[0]; // no incident corners -> empty neighbour set

            // 1. Najdeme začátek vějíře (pokud je na hranici, swingneme po směru hodin, kam až to jde)
            int fanStartCorner = SwingFan(startCorner, true, out bool isBoundary);

            List<int> neighbours = new List<int>();
            int currCorner = fanStartCorner;

            // 2. Pokud jsme na hranici, první soused je ten "vlevo" (proti směru hodin od hrany, kde jsme narazili)
            if (isBoundary)
            {
                neighbours.Add(cornerVertex[MeshAnalysis.PrevCorner(currCorner)]); 
            }

            int loopStart = currCorner;
            do
            {
                // 3. Přidáme souseda spojeného hranou "Next"
                neighbours.Add(cornerVertex[MeshAnalysis.NextCorner(currCorner)]);

                // 4. Přechod do dalšího trojúhelníku (CCW - proti směru hodin)
                int nextCorner = MeshAnalysis.NextCorner(currCorner);
                int oppCorner = cornerOpposite[nextCorner];

                if (oppCorner == -1) break; // Narazili jsme na hranici -> konec

                // --- OPRAVA ZDE ---
                // Původně: currCorner = oppCorner; (CHYBA: skok na protější vrchol)
                // Správně: Musíme zůstat na našem 'vertexId'.
                // V sousedním trojúhelníku je náš vrchol na pozici NextCorner(oppCorner),
                // protože přecházíme hranu v CCW směru.
                currCorner = MeshAnalysis.NextCorner(oppCorner);

            } while (currCorner != loopStart);

            return neighbours.ToArray();
        }
    }
}