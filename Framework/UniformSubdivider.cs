using System;
using System.Collections.Generic;

namespace Framework
{
    public class UniformSubdivider : SubdividerBase
    {
        public TriangleMesh SubdivideMultiStep(TriangleMesh mesh, int doubleSteps)
        {
            TriangleMesh current = mesh;
            for (int i = 0; i < doubleSteps; i++)
            {
                // První krok: Pouze topologický split (bez boundary splitu), relaxace interior
                current = Subdivide(current, enableBoundarySplit: false);
                // Druhý krok: Dokončení tri-adic splitu (zapne boundary split a cubic smoothing)
                current = Subdivide(current, enableBoundarySplit: true);
            }
            return current;
        }

        public TriangleMesh Subdivide(TriangleMesh mesh, bool enableBoundarySplit = false, bool performFlip = true)
        {
            mesh.EnsureTopology();
            CornerTable oldTopo = mesh.topology;
            int nOldVerts = mesh.points.Length;
            int nOldTriangles = mesh.triangles.Length;

            // ---------------------------------------------------------
            // 1. RELAXACE STARÝCH VRCHOLŮ (Double-buffering)
            // ---------------------------------------------------------
            // Odpovídá C++: vertexPosition() -> vBuffer
            List<Point3D> newPointList = new List<Point3D>(nOldVerts + nOldTriangles);
            for (int i = 0; i < nOldVerts; i++)
            {
                // Zde se rozhoduje, zda aplikovat relaxaci (rovnice 2 pro interior, rovnice 9 pro boundary)
                newPointList.Add(GetSqrt3RelaxedVertex(mesh, i, enableBoundarySplit));
            }

            // ---------------------------------------------------------
            // 2. SPLIT FÁZE (Vkládání nových bodů)
            // ---------------------------------------------------------
            // Odpovídá C++: splitFace() / splitFaceOdd()

            // Data struktura: [idx1, idx2, vertexLink1, vertexLink2]
            // Pro boundary (idx1, idx2 jsou nové body na hraně). Pro interior (idx1 je centroid).
            int[][] triangleSplitData = new int[nOldTriangles][];

            for (int i = 0; i < nOldTriangles; i++)
            {
                Triangle t = mesh.triangles[i];
                int boundaryEdgeIdx = -1;

                // Detekce hraniční hrany
                if (enableBoundarySplit)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        if (oldTopo.cornerOpposite[i * 3 + k] == -1)
                        {
                            boundaryEdgeIdx = k;
                            break;
                        }
                    }
                }

                if (boundaryEdgeIdx != -1) // Hraniční trojúhelník (aplikujeme Cubic B-Spline Split)
                {
                    // Identifikace vrcholů hraniční hrany (v1, v2)
                    int v1 = (boundaryEdgeIdx == 0) ? t.V2 : (boundaryEdgeIdx == 1) ? t.V3 : t.V1;
                    int v2 = (boundaryEdgeIdx == 0) ? t.V3 : (boundaryEdgeIdx == 1) ? t.V1 : t.V2;

                    Point3D p1 = mesh.points[v1];
                    Point3D p2 = mesh.points[v2];
                    Point3D m1, m2;

                    // --- CUBIC SPLINE LOGIKA (podle Shengyang Wei / Kobbelt) ---
                    // Potřebujeme 4 body: Outer1 -> V1 -> V2 -> Outer2
                    // V C++ se to děje v `splitFaceOdd` pomocí `h->next()` traversal.

                    int v1_outer = GetOtherBoundaryNeighbour(mesh, v1, v2);
                    int v2_outer = GetOtherBoundaryNeighbour(mesh, v2, v1);

                    if (v1_outer == -1 || v2_outer == -1)
                    {
                        // TOTO JE TEN PROBLÉM - Pokud se toto vypíše, topology je stále rozbitá
                        Console.WriteLine($"WARNING: Linear Split Fallback at triangle {i}! V1_Outer: {v1_outer}, V2_Outer: {v2_outer}");
                    }
                    // Výpočet m1 (bod blíže k v1)
                    // Váhy: 1/27(Outer) + 16/27(Near) + 10/27(Far)
                    if (v1_outer != -1)
                    {
                        m1 = CalculateBoundarySplitPos(mesh.points[v1_outer], p1, p2);
                    }
                    else
                    {
                        m1 = (p1 * 2.0 + p2) / 3.0; // Fallback (např. otevřená křivka bez souseda)
                    }

                    // Výpočet m2 (bod blíže k v2)
                    if (v2_outer != -1)
                    {
                        // Pozor: p2 je Near, p1 je Far, v2_outer je Outer
                        m2 = CalculateBoundarySplitPos(mesh.points[v2_outer], p2, p1);
                    }
                    else
                    {
                        m2 = (p1 + p2 * 2.0) / 3.0; //falback
                    }

                    int idx1 = newPointList.Count; newPointList.Add(m1);
                    int idx2 = newPointList.Count; newPointList.Add(m2);

                    triangleSplitData[i] = new int[] { idx1, idx2, v1, v2 };
                }
                else // Interior (Centroid) - Beze změny
                {
                    Point3D centroid = GetCentroid(mesh.points[t.V1], mesh.points[t.V2], mesh.points[t.V3]);
                    int idx = newPointList.Count;
                    newPointList.Add(centroid);
                    triangleSplitData[i] = new int[] { idx, -1, -1, -1 };
                }
            }

            // ---------------------------------------------------------
            // 3. FLIP FÁZE (Topologická přestavba)
            // ---------------------------------------------------------
            // Tato část zůstává stejná, protože logika propojování se nemění, mění se jen pozice bodů.

            List<Triangle> newTrianglesList = new List<Triangle>();

            for (int triangleId = 0; triangleId < nOldTriangles; triangleId++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int currentCorner = triangleId * 3 + k;
                    int currOldVertex = oldTopo.cornerVertex[currentCorner];
                    int nextOldVertex = oldTopo.cornerVertex[MeshAnalysis.NextCorner(currentCorner)];
                    int prevCorner = MeshAnalysis.PrevCorner(currentCorner);
                    int oppCorner = oldTopo.cornerOpposite[prevCorner];

                    bool isBoundaryEdge = (oppCorner == -1);
                    bool isSharp = mesh.IsSharpEdge(currOldVertex, nextOldVertex);
                    bool shouldFlip = performFlip && !isBoundaryEdge && !isSharp;

                    int[] myData = triangleSplitData[triangleId];
                    bool amIBoundaryInEven = (myData[1] != -1);

                    // A) Zpracování samotné hraniční hrany
                    if (isBoundaryEdge && amIBoundaryInEven)
                    {
                        int m_curr = (currOldVertex == myData[2]) ? myData[0] : myData[1];
                        int m_next = (nextOldVertex == myData[2]) ? myData[0] : myData[1];
                        int internalVertex = oldTopo.cornerVertex[prevCorner];

                        // OPRAVA: Prohození m_next a m_curr pro zachování CCW windingu
                        // Původně: new Triangle(internalVertex, m_next, m_curr) -> CW (Špatně)
                        // Nově:    new Triangle(internalVertex, m_curr, m_next) -> CCW (Správně)
                        newTrianglesList.Add(new Triangle(internalVertex, m_curr, m_next));

                        continue;
                    }

                    // B) Flip logika
                    int myEffectiveCenter = -1;
                    if (!amIBoundaryInEven)
                    {
                        myEffectiveCenter = myData[0];
                    }
                    else
                    {
                        if (currOldVertex == myData[2] || nextOldVertex == myData[2]) myEffectiveCenter = myData[0];
                        else myEffectiveCenter = myData[1];
                    }

                    if (!shouldFlip)
                    {
                        newTrianglesList.Add(new Triangle(currOldVertex, nextOldVertex, myEffectiveCenter));
                    }
                    else
                    {
                        int neighbourTriangleId = MeshAnalysis.GetTriangleId(oppCorner);
                        int[] neighbourData = triangleSplitData[neighbourTriangleId];
                        bool neighbourIsBoundaryEven = (neighbourData[1] != -1);
                        int targetCenter = -1;

                        if (!neighbourIsBoundaryEven)
                        {
                            targetCenter = neighbourData[0];
                        }
                        else
                        {
                            int nV1 = neighbourData[2];
                            int nV2 = neighbourData[3];
                            if (currOldVertex == nV1 || nextOldVertex == nV1) targetCenter = neighbourData[0];
                            else if (currOldVertex == nV2 || nextOldVertex == nV2) targetCenter = neighbourData[1];
                            else targetCenter = neighbourData[0];
                        }
                        newTrianglesList.Add(new Triangle(currOldVertex, targetCenter, myEffectiveCenter));
                    }
                }
            }

            TriangleMesh result = new TriangleMesh();
            result.points = newPointList.ToArray();
            result.triangles = newTrianglesList.ToArray();
            result.topology = new CornerTable(result.triangles, result.points.Length);

            return result;
        }

        // --- POMOCNÁ METODA PRO TOPOLOGII ---

        /// <summary>
        /// Finds the boundary neighbour of vertexId that is NOT excludedVertexId.
        /// This is crucial for obtaining the 4-point stencil required for cubic B-spline subdivision.
        /// </summary>
        private int GetOtherBoundaryNeighbour(TriangleMesh mesh, int vertexId, int excludedVertexId)
        {
            int[] neighbours = mesh.topology.GetBoundaryNeighbours(vertexId);

            // Pokud vrchol není na hranici nebo je to konec otevřené křivky (má jen 1 souseda)
            if (neighbours == null || neighbours.Length < 2) return -1;

            if (neighbours[0] == excludedVertexId) return neighbours[1];
            if (neighbours[1] == excludedVertexId) return neighbours[0];

            return -1; // Should not happen for consistent boundary topology
        }

        private Point3D GetSqrt3RelaxedVertex(TriangleMesh mesh, int vertexId, bool enableBoundarySmoothing)
        {
            int[] boundaryNeighbours = mesh.topology.GetBoundaryNeighbours(vertexId);
            if (boundaryNeighbours == null)
                boundaryNeighbours = mesh.GetSharpEdgeNeighbours(vertexId);

            Point3D vertexOld = mesh.points[vertexId];
            //return vertexOld;
            if (boundaryNeighbours != null)
            {
                if (enableBoundarySmoothing && boundaryNeighbours.Length == 2)
                {
                    return CalculateBoundarySmoothingPos(mesh.points[boundaryNeighbours[0]], vertexOld, mesh.points[boundaryNeighbours[1]]); ;
                }
                return vertexOld;
            }
            else
            {
                // Interior relaxation (rovnice 2)
                int[] neighbours = mesh.topology.VVIncidence(vertexId);
                int n = neighbours.Length;
                if (n < 2) return vertexOld;

                Point3D sumNeighbours = new Point3D();
                for (int i = 0; i < n; i++) sumNeighbours += mesh.points[neighbours[i]];

                double alpha = CalculateAlpha(n);
                return CalculateRelaxedInteriorPos(vertexOld, sumNeighbours, n, alpha);
            }
        }
    }
}