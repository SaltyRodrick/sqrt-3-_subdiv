using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Framework
{
    public class CornerTable
    {
        // --- DATA ---
        public int[] cornerVertex;       // Returns vertex index for given corner index
        public int[] cornerOpposite;     // Returns an index of an opposite corner for given corner index
        public int[] vertexFirstCorner;  // Optimization: Returns index of ONE corner incident to the vertex

        // Internal counters for validation
        private int triangleCount;
        private int vertexCount;

        // --- STATIC UTILS ---
        public static long GetEdgeKey(int v1, int v2)
        {
            // Unikátní klíč nezávislý na směru (vždy menší << 32 | větší)
            return (v1 < v2)
                ? ((long)v1 << 32) | (uint)v2
                : ((long)v2 << 32) | (uint)v1;
        }

        // --- KONSTRUKTORY ---

        public CornerTable(Triangle[] triangles, int vCount)
        {
            this.triangleCount = triangles.Length;
            this.vertexCount = vCount;
            Build(triangles);
        }

        public CornerTable(int[] cornerVertex, int[] cornerOpposite, int vCount)
        {
            this.cornerVertex = cornerVertex;
            this.cornerOpposite = cornerOpposite;
            this.vertexCount = vCount;
            this.triangleCount = cornerVertex.Length / 3;

            // Rychlý výpočet vertexFirstCorner
            this.vertexFirstCorner = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++) vertexFirstCorner[i] = -1;
            for (int i = 0; i < cornerVertex.Length; i++)
            {
                vertexFirstCorner[cornerVertex[i]] = i;
            }
        }

        private void Build(Triangle[] triangles)
        {
            cornerVertex = new int[3 * triangleCount];
            cornerOpposite = new int[3 * triangleCount];
            vertexFirstCorner = new int[vertexCount];

            for (int i = 0; i < vertexCount; i++) vertexFirstCorner[i] = -1;
            for (int i = 0; i < cornerOpposite.Length; i++) cornerOpposite[i] = -1;

            Dictionary<long, int> dict = new Dictionary<long, int>();

            for (int tId = 0; tId < triangleCount; tId++)
            {
                Triangle t = triangles[tId];

                // Set Corner -> Vertex
                cornerVertex[tId * 3 + 0] = t.V1;
                cornerVertex[tId * 3 + 1] = t.V2;
                cornerVertex[tId * 3 + 2] = t.V3;

                // Set Vertex -> Corner (store just one)
                vertexFirstCorner[t.V1] = tId * 3 + 0;
                vertexFirstCorner[t.V2] = tId * 3 + 1;
                vertexFirstCorner[t.V3] = tId * 3 + 2;

                int c1 = tId * 3 + 0;
                int c2 = tId * 3 + 1;
                int c3 = tId * 3 + 2;

                // Register edges to find neighbors
                AddCornerToDictEdge(t.V2, t.V3, c1, dict);
                AddCornerToDictEdge(t.V3, t.V1, c2, dict);
                AddCornerToDictEdge(t.V1, t.V2, c3, dict);
            }
        }

        private void AddCornerToDictEdge(int vStart, int vEnd, int pos, Dictionary<long, int> dict)
        {
            // Zde potřebujeme směrový klíč pro párování (A->B s B->A)
            long oppositeEdgeKey = ((long)vEnd << 32) | (uint)vStart;

            if (dict.ContainsKey(oppositeEdgeKey))
            {
                int otherCorner = dict[oppositeEdgeKey];
                cornerOpposite[pos] = otherCorner;
                cornerOpposite[otherCorner] = pos;
                dict.Remove(oppositeEdgeKey);
            }
            else
            {
                long myEdgeKey = ((long)vStart << 32) | (uint)vEnd;
                if (!dict.ContainsKey(myEdgeKey)) dict.Add(myEdgeKey, pos);
            }
        }

        // --- Topological Queries ---
        public int NextCorner(int c) => (c % 3 == 2) ? c - 2 : c + 1;

        public int PrevCorner(int c) => (c % 3 == 0) ? c + 2 : c - 1;

        public int GetTriangleIdx(int c) => c / 3;

        public int[] GetBoundaryNeighbors(int vertexId)
        {
            int startCorner = vertexFirstCorner[vertexId];
            if (startCorner == -1) return null;

            int currCorner = startCorner;

            // 1. Swing CW (Hledání levé hranice)
            while (true)
            {
                int prev = PrevCorner(currCorner);
                int opp = cornerOpposite[prev];
                if (opp == -1) break; // Hranice nalezena
                currCorner = opp;
                if (currCorner == startCorner) return null; // Vnitřní vrchol
            }

            int firstNeighbor = cornerVertex[NextCorner(currCorner)];
            int ccwStartCorner = currCorner;

            // 2. Swing CCW (Hledání pravé hranice)
            while (true)
            {
                int next = NextCorner(currCorner);
                int opp = cornerOpposite[next];

                if (opp == -1)
                {
                    int secondNeighbor = cornerVertex[PrevCorner(currCorner)];
                    return new int[] { firstNeighbor, secondNeighbor };
                }

                if (opp == ccwStartCorner) return null; // Ochrana proti smyčce
                currCorner = opp;
            }
        }

        public int[] VVIncidence(int vertexId)
        {
            int startCorner = vertexFirstCorner[vertexId];
            if (startCorner == -1) return new int[0];

            int currCorner = startCorner;
            int fanStartCorner = startCorner;
            bool isBoundary = false;

            // Find start of the fan (CW rotation)
            while (true)
            {
                int prev = PrevCorner(currCorner);
                int opp = cornerOpposite[prev];
                if (opp == -1) { isBoundary = true; fanStartCorner = currCorner; break; }
                currCorner = opp;
                if (currCorner == startCorner) break;
            }

            // Collect neighbors (CCW rotation)
            List<int> neighbors = new List<int>();
            currCorner = fanStartCorner;

            if (isBoundary)
            {
                neighbors.Add(cornerVertex[PrevCorner(currCorner)]);
            }

            int loopStart = currCorner;
            do
            {
                neighbors.Add(cornerVertex[NextCorner(currCorner)]);
                int next = NextCorner(currCorner);
                int opp = cornerOpposite[next];
                if (opp == -1) break;
                currCorner = opp;
            } while (currCorner != loopStart);

            return neighbors.ToArray();
        }
    }
}