using System;
using System.Collections.Generic;
using System.Linq;

namespace Framework
{
    public class AdaptiveSubdivider : SubdividerBase
    {
        // --- KONSTANTY A SPECIFICKÉ VÝPOČTY PRO ADAPTIVE SUBDIVIDER ---

        // Konstanta Alpha pro ostré hrany (Cubic B-Spline corner cutting)
        private const double SharpAlpha = 8.0 / 27.0;

        /// <summary>
        /// Vypočítá váhový faktor Gamma pro multi-step interpolaci (Rovnice 8).
        /// Gamma(m) = (2/3 - alpha)^m
        /// </summary>
        private static double CalculateGamma(double alpha, int m)
        {
            double gammaBase = (2.0 / 3.0) - alpha;
            return Math.Pow(gammaBase, m);
        }

        /// <summary>
        /// Vypočítá pozici v libovolné iteraci interpolací mezi původní a limitní polohou (Rovnice 8).
        /// Pos = Gamma * Orig + (1 - Gamma) * Limit
        /// </summary>
        private static Point3D InterpolateMultiStepPos(Point3D originalPos, Point3D limitPos, double gamma)
        {
            return originalPos * gamma + limitPos * (1.0 - gamma);
        }

        /// <summary>
        /// Vypočítá pozici nového bodu na hraně při trisectu (pro ostré hrany/hranice).
        /// Maska: 1/27 * (1*Outer + 16*Near + 10*Far)
        /// </summary>
        private static Point3D CalculateTrisectionSplitPos(Point3D pOuter, Point3D pNear, Point3D pFar)
        {
            return (pOuter * 1.0 + pNear * 16.0 + pFar * 10.0) / 27.0;
        }

        // --- VNITŘNÍ TŘÍDA ---

        private class AdaptiveVertex
        {
            public Point3D OriginalPos;
            public Point3D LimitPos;
            public int Valence;
            public int CreationIter;
            public bool IsSharp;

            public AdaptiveVertex(Point3D orig, Point3D limit, int valence, int iter, bool isSharp)
            {
                OriginalPos = orig;
                LimitPos = limit;
                Valence = valence;
                CreationIter = iter;
                IsSharp = isSharp;
            }

            public Point3D GetPos(int currentIter)
            {
                int m = currentIter - CreationIter;
                if (m <= 0) return OriginalPos;

                double alpha;
                if (IsSharp)
                {
                    alpha = SharpAlpha;
                }
                else
                {
                    // Použití sdíleného vzorce z SubdividerBase
                    alpha = SubdividerBase.CalculateAlpha(Valence);
                }

                double gamma = CalculateGamma(alpha, m);
                return InterpolateMultiStepPos(OriginalPos, LimitPos, gamma);
            }
        }

        // --- DATA ---

        private List<AdaptiveVertex> adaptiveVertices;
        private List<Triangle> adaptiveTriangles;
        private List<int> adaptiveGeneration;
        private List<int> adaptiveCornerOpposite;
        private HashSet<long> adaptiveSharpEdges;
        private Dictionary<long, int[]> boundarySplitMap;
        private List<int> vertexIncidentTriangle;

        // --- HLAVNÍ METODA ---

        public TriangleMesh Subdivide(TriangleMesh inputMesh, int criteriaType, double threshold, int maxIterations)
        {
            Initialize(inputMesh);

            for (int iter = 0; iter < maxIterations; iter++)
            {
                HashSet<int> trianglesToSplit = new HashSet<int>();

                for (int i = 0; i < adaptiveTriangles.Count; i++)
                {
                    if (IsTriangleDead(i)) continue;

                    bool shouldSplit = false;
                    switch (criteriaType)
                    {
                        case 0:
                            shouldSplit = CheckEdgeLength(adaptiveTriangles[i], threshold, iter);
                            break;
                        case 1:
                            shouldSplit = CheckLaplacianLocal(i, threshold, iter);
                            break;
                        case 2:
                            shouldSplit = CheckApproximationErrorLocal(i, threshold, iter);
                            break;
                    }

                    if (shouldSplit) trianglesToSplit.Add(i);
                }

                if (trianglesToSplit.Count == 0) break;

                foreach (int tIdx in trianglesToSplit)
                {
                    if (tIdx < adaptiveTriangles.Count && !IsTriangleDead(tIdx))
                    {
                        RecursiveSubdivide(tIdx, iter);
                    }
                }
            }

            return BuildResult(maxIterations);
        }

        private void Initialize(TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            int vCount = mesh.points.Length;

            adaptiveSharpEdges = mesh.GetSharpEdges();
            if (adaptiveSharpEdges == null) adaptiveSharpEdges = new HashSet<long>();

            adaptiveVertices = new List<AdaptiveVertex>(vCount);
            vertexIncidentTriangle = new List<int>(vCount);

            for (int i = 0; i < vCount; i++)
            {
                int valence = mesh.topology.VVIncidence(i).Length;
                if (valence == 0) valence = 6;

                bool isBoundary = mesh.topology.GetBoundaryNeighbors(i) != null;
                bool isSharpVertex = isBoundary;
                List<int> sharpNeighbors = new List<int>();

                if (isBoundary)
                {
                    int[] bNeis = mesh.topology.GetBoundaryNeighbors(i);
                    if (bNeis != null) sharpNeighbors.AddRange(bNeis);
                }
                else
                {
                    int[] allNeis = mesh.topology.VVIncidence(i);
                    foreach (int n in allNeis)
                    {
                        // ZMĚNA: Použití statické metody CornerTable
                        if (adaptiveSharpEdges.Contains(CornerTable.GetEdgeKey(i, n)))
                        {
                            sharpNeighbors.Add(n);
                        }
                    }
                    if (sharpNeighbors.Count >= 2) isSharpVertex = true;
                }

                Point3D limitPos;

                if (isSharpVertex && sharpNeighbors.Count == 2)
                {
                    // Použití sdíleného výpočtu pro limitní pozici na hranici (maska 1-4-1)
                    limitPos = CalculateBoundaryLimitPos(mesh.points[sharpNeighbors[0]], mesh.points[i], mesh.points[sharpNeighbors[1]]);
                }
                else if (isSharpVertex && sharpNeighbors.Count != 2)
                {
                    limitPos = mesh.points[i];
                }
                else
                {
                    limitPos = mesh.GetLimitPosition(i);
                }

                adaptiveVertices.Add(new AdaptiveVertex(mesh.points[i], limitPos, valence, 0, isSharpVertex));
                vertexIncidentTriangle.Add(-1);
            }

            adaptiveTriangles = new List<Triangle>(mesh.triangles);
            adaptiveGeneration = Enumerable.Repeat(0, mesh.triangles.Length).ToList();
            adaptiveCornerOpposite = new List<int>(mesh.topology.cornerOpposite);
            boundarySplitMap = new Dictionary<long, int[]>();

            for (int i = 0; i < adaptiveTriangles.Count; i++)
            {
                Triangle t = adaptiveTriangles[i];
                vertexIncidentTriangle[t.V1] = i;
                vertexIncidentTriangle[t.V2] = i;
                vertexIncidentTriangle[t.V3] = i;
            }
        }

        private TriangleMesh BuildResult(int currentTotalIter)
        {
            TriangleMesh result = new TriangleMesh();

            result.points = new Point3D[adaptiveVertices.Count];
            for (int i = 0; i < adaptiveVertices.Count; i++)
            {
                result.points[i] = adaptiveVertices[i].GetPos(currentTotalIter);
            }

            List<Triangle> finalTriangles = new List<Triangle>();
            int[] mapOldToNewTriIndex = new int[adaptiveTriangles.Count];
            int validCount = 0;

            for (int i = 0; i < adaptiveTriangles.Count; i++)
            {
                if (!IsTriangleDead(i))
                {
                    finalTriangles.Add(adaptiveTriangles[i]);
                    mapOldToNewTriIndex[i] = validCount;
                    validCount++;
                }
                else
                {
                    mapOldToNewTriIndex[i] = -1;
                }
            }

            result.triangles = finalTriangles.ToArray();

            int totalCorners = validCount * 3;
            int[] finalCornerVertex = new int[totalCorners];
            int[] finalCornerOpposite = new int[totalCorners];

            for (int oldTIdx = 0; oldTIdx < adaptiveTriangles.Count; oldTIdx++)
            {
                int newTIdx = mapOldToNewTriIndex[oldTIdx];
                if (newTIdx == -1) continue;

                Triangle t = adaptiveTriangles[oldTIdx];
                finalCornerVertex[newTIdx * 3 + 0] = t.V1;
                finalCornerVertex[newTIdx * 3 + 1] = t.V2;
                finalCornerVertex[newTIdx * 3 + 2] = t.V3;

                for (int c = 0; c < 3; c++)
                {
                    int oldOppPtr = GetOppositeCornerSafe(oldTIdx * 3 + c);
                    int newOppPtr = -1;

                    if (oldOppPtr != -1)
                    {
                        int oldNeighborT = oldOppPtr / 3;
                        int neighborCorner = oldOppPtr % 3;
                        int newNeighborT = mapOldToNewTriIndex[oldNeighborT];

                        if (newNeighborT != -1)
                        {
                            newOppPtr = newNeighborT * 3 + neighborCorner;
                        }
                    }
                    finalCornerOpposite[newTIdx * 3 + c] = newOppPtr;
                }
            }

            result.topology = new CornerTable(finalCornerVertex, finalCornerOpposite, result.points.Length);
            result.SetSharpEdges(new HashSet<long>(adaptiveSharpEdges));
            return result;
        }

        private void RecursiveSubdivide(int tIdx, int currentGlobalIter)
        {
            if (IsTriangleDead(tIdx)) return;

            int gen = adaptiveGeneration[tIdx];

            if (gen % 2 == 0)
            {
                EnsureOddNeighborsSplit(tIdx, gen, currentGlobalIter);
                if (IsTriangleDead(tIdx)) return;

                Triangle t = adaptiveTriangles[tIdx];

                Point3D p1 = adaptiveVertices[t.V1].GetPos(currentGlobalIter);
                Point3D p2 = adaptiveVertices[t.V2].GetPos(currentGlobalIter);
                Point3D p3 = adaptiveVertices[t.V3].GetPos(currentGlobalIter);

                // Použití sdílené metody Base
                Point3D newOrig = GetCentroid(p1, p2, p3);

                Point3D l1 = adaptiveVertices[t.V1].LimitPos;
                Point3D l2 = adaptiveVertices[t.V2].LimitPos;
                Point3D l3 = adaptiveVertices[t.V3].LimitPos;

                // Použití sdílené metody Base
                Point3D newLimit = GetCentroid(l1, l2, l3);

                int newVertIdx = adaptiveVertices.Count;
                adaptiveVertices.Add(new AdaptiveVertex(newOrig, newLimit, 6, currentGlobalIter, false));
                vertexIncidentTriangle.Add(-1);

                Perform1to3Split(tIdx, newVertIdx, gen + 1);
            }
            else
            {
                int sharedCornerIdx = 2;
                int oppPtr = GetOppositeCornerSafe(tIdx * 3 + sharedCornerIdx);
                int mateIdx = (oppPtr != -1) ? oppPtr / 3 : -1;

                if (mateIdx != -1 && !IsTriangleDead(mateIdx) && adaptiveGeneration[mateIdx] < gen)
                {
                    RecursiveSubdivide(mateIdx, currentGlobalIter);
                    if (IsTriangleDead(tIdx)) return;

                    oppPtr = GetOppositeCornerSafe(tIdx * 3 + sharedCornerIdx);
                    mateIdx = (oppPtr != -1) ? oppPtr / 3 : -1;
                }

                Triangle t = adaptiveTriangles[tIdx];
                bool isRestrictedEdge = (mateIdx == -1) || IsSharp(t.V1, t.V2);

                if (isRestrictedEdge)
                {
                    if ((gen + 1) % 4 == 0)
                    {
                        PerformSharpEdgeTrisection(tIdx, mateIdx, gen + 1, currentGlobalIter);
                    }
                    else
                    {
                        adaptiveGeneration[tIdx]++;
                    }
                }
                else
                {
                    if (mateIdx != -1 && !IsTriangleDead(mateIdx) && adaptiveGeneration[mateIdx] == gen)
                    {
                        PerformEdgeFlip(tIdx, mateIdx);
                    }
                }
            }
        }

        private void EnsureOddNeighborsSplit(int tIdx, int myGen, int iter)
        {
            for (int c = 0; c < 3; c++)
            {
                int oppPtr = GetOppositeCornerSafe(tIdx * 3 + c);
                if (oppPtr != -1)
                {
                    int neighborIdx = oppPtr / 3;
                    if (!IsTriangleDead(neighborIdx))
                    {
                        int nGen = adaptiveGeneration[neighborIdx];
                        if (nGen % 2 != 0 && nGen < myGen)
                        {
                            RecursiveSubdivide(neighborIdx, iter);
                            if (IsTriangleDead(tIdx)) return;
                        }
                    }
                }
            }
        }

        private void Perform1to3Split(int tIdx, int C, int newGen)
        {
            Triangle t = adaptiveTriangles[tIdx];
            int v0 = t.V1, v1 = t.V2, v2 = t.V3;

            int n0 = GetOppositeCornerSafe(tIdx * 3 + 0);
            int n1 = GetOppositeCornerSafe(tIdx * 3 + 1);
            int n2 = GetOppositeCornerSafe(tIdx * 3 + 2);

            int tNew0 = adaptiveTriangles.Count;
            int tNew1 = tNew0 + 1;
            int tNew2 = tNew0 + 2;

            adaptiveTriangles.Add(new Triangle(v1, v2, C));
            adaptiveTriangles.Add(new Triangle(v2, v0, C));
            adaptiveTriangles.Add(new Triangle(v0, v1, C));

            adaptiveGeneration.Add(newGen); adaptiveGeneration.Add(newGen); adaptiveGeneration.Add(newGen);
            for (int k = 0; k < 9; k++) adaptiveCornerOpposite.Add(-1);

            vertexIncidentTriangle[v1] = tNew0;
            vertexIncidentTriangle[v2] = tNew0;
            vertexIncidentTriangle[v0] = tNew1;
            vertexIncidentTriangle[C] = tNew0;

            Link(tNew0, 0, tNew1, 1);
            Link(tNew1, 0, tNew2, 1);
            Link(tNew2, 0, tNew0, 1);

            LinkAndFixNeighbor(tNew0, 2, n0);
            LinkAndFixNeighbor(tNew1, 2, n1);
            LinkAndFixNeighbor(tNew2, 2, n2);

            adaptiveTriangles[tIdx] = new Triangle(-1, -1, -1);
        }

        private void PerformSharpEdgeTrisection(int tIdx, int mateIdx, int newGen, int iter)
        {
            Triangle t = adaptiveTriangles[tIdx];
            int v1 = t.V1;
            int v2 = t.V2;
            int tip = t.V3;

            // ZMĚNA: Použití statické metody CornerTable
            long edgeKey = CornerTable.GetEdgeKey(v1, v2);
            int vaIdx, vbIdx;

            if (boundarySplitMap.ContainsKey(edgeKey))
            {
                int[] cached = boundarySplitMap[edgeKey];
                bool forward = (v1 < v2);
                vaIdx = forward ? cached[0] : cached[1];
                vbIdx = forward ? cached[1] : cached[0];
            }
            else
            {
                Point3D pMin = adaptiveVertices[Math.Min(v1, v2)].GetPos(iter);
                Point3D pMax = adaptiveVertices[Math.Max(v1, v2)].GetPos(iter);
                int vMinIdx = Math.Min(v1, v2);
                int vMaxIdx = Math.Max(v1, v2);

                int vOuterMin = FindOtherSharpNeighbor(vMinIdx, vMaxIdx);
                int vOuterMax = FindOtherSharpNeighbor(vMaxIdx, vMinIdx);
                Point3D pPrev = adaptiveVertices[vOuterMin].GetPos(iter);
                Point3D pNext = adaptiveVertices[vOuterMax].GetPos(iter);

                Point3D posA = CalculateTrisectionSplitPos(pPrev, pMin, pMax);
                Point3D posB = CalculateTrisectionSplitPos(pNext, pMax, pMin);

                Point3D pMin_new = CalculateBoundarySmoothingPos(pPrev, pMin, pMax);
                Point3D pMax_new = CalculateBoundarySmoothingPos(pMin, pMax, pNext);

                Point3D limA = CalculateBoundaryLimitPos(pMin_new, posA, posB);
                Point3D limB = CalculateBoundaryLimitPos(posA, posB, pMax_new);

                int idxA = adaptiveVertices.Count;
                adaptiveVertices.Add(new AdaptiveVertex(posA, limA, 4, iter, true));
                vertexIncidentTriangle.Add(-1);

                int idxB = adaptiveVertices.Count;
                adaptiveVertices.Add(new AdaptiveVertex(posB, limB, 4, iter, true));
                vertexIncidentTriangle.Add(-1);

                boundarySplitMap[edgeKey] = new int[] { idxA, idxB };

                bool forward = (v1 < v2);
                vaIdx = forward ? idxA : idxB;
                vbIdx = forward ? idxB : idxA;

                // ZMĚNA: Použití statické metody CornerTable
                adaptiveSharpEdges.Add(CornerTable.GetEdgeKey(v1, idxA));
                adaptiveSharpEdges.Add(CornerTable.GetEdgeKey(idxA, idxB));
                adaptiveSharpEdges.Add(CornerTable.GetEdgeKey(idxB, v2));
            }

            int tA = adaptiveTriangles.Count;
            int tB = tA + 1;
            int tC = tA + 2;

            adaptiveTriangles.Add(new Triangle(v1, vaIdx, tip));
            adaptiveTriangles.Add(new Triangle(vaIdx, vbIdx, tip));
            adaptiveTriangles.Add(new Triangle(vbIdx, v2, tip));

            vertexIncidentTriangle[v1] = tA;
            vertexIncidentTriangle[vaIdx] = tA;
            vertexIncidentTriangle[vbIdx] = tC;
            vertexIncidentTriangle[v2] = tC;
            vertexIncidentTriangle[tip] = tA;

            adaptiveGeneration.Add(newGen);
            adaptiveGeneration.Add(newGen);
            adaptiveGeneration.Add(newGen);
            for (int k = 0; k < 9; k++) adaptiveCornerOpposite.Add(-1);

            int n_side1 = GetOppositeCornerSafe(tIdx * 3 + 1);
            int n_side0 = GetOppositeCornerSafe(tIdx * 3 + 0);

            Link(tA, 0, tB, 2);
            LinkAndFixNeighbor(tA, 2, n_side1);

            Link(tB, 0, tC, 2);
            Link(tB, 2, tA, 0);

            LinkAndFixNeighbor(tC, 1, n_side0);
            Link(tC, 2, tB, 0);

            adaptiveTriangles[tIdx] = new Triangle(-1, -1, -1);
        }

        private int FindOtherSharpNeighbor(int startVertex, int excludeVertex)
        {
            int startTIdx = vertexIncidentTriangle[startVertex];
            if (startTIdx == -1 || IsTriangleDead(startTIdx)) return startVertex;

            Triangle t = adaptiveTriangles[startTIdx];
            int startCIdx = -1;
            if (t.V1 == startVertex) startCIdx = 0;
            else if (t.V2 == startVertex) startCIdx = 1;
            else if (t.V3 == startVertex) startCIdx = 2;

            if (startCIdx == -1) return startVertex;

            int currT = startTIdx;
            int currC = startCIdx;
            int startAbs = currT * 3 + currC;

            do
            {
                int nextC = (currC + 1) % 3;
                int prevC = (currC + 2) % 3;
                int neighborV = GetVertexId(adaptiveTriangles[currT], nextC);

                if (neighborV != excludeVertex && IsSharp(startVertex, neighborV))
                {
                    return neighborV;
                }

                int oppPtr = GetOppositeCornerSafe(currT * 3 + prevC);
                if (oppPtr == -1) break;

                currT = oppPtr / 3;
                currC = oppPtr % 3;

            } while (currT * 3 + currC != startAbs);

            currT = startTIdx;
            currC = startCIdx;
            do
            {
                int prevC = (currC + 2) % 3;
                int neighborV = GetVertexId(adaptiveTriangles[currT], prevC);

                if (neighborV != excludeVertex && IsSharp(startVertex, neighborV))
                {
                    return neighborV;
                }

                int nextC = (currC + 1) % 3;
                int oppPtr = GetOppositeCornerSafe(currT * 3 + nextC);
                if (oppPtr == -1) break;

                currT = oppPtr / 3;
                currC = oppPtr % 3;
            } while (currT * 3 + currC != startAbs);

            return startVertex;
        }

        private void PerformEdgeFlip(int tA, int tB)
        {
            int vA_0 = adaptiveTriangles[tA].V1;
            int vA_1 = adaptiveTriangles[tA].V2;
            int TipA = adaptiveTriangles[tA].V3;
            int TipB = adaptiveTriangles[tB].V3;

            int nA_0 = GetOppositeCornerSafe(tA * 3 + 0);
            int nA_1 = GetOppositeCornerSafe(tA * 3 + 1);
            int nB_0 = GetOppositeCornerSafe(tB * 3 + 0);
            int nB_1 = GetOppositeCornerSafe(tB * 3 + 1);

            adaptiveTriangles[tA] = new Triangle(TipA, TipB, vA_1);
            adaptiveTriangles[tB] = new Triangle(TipB, TipA, vA_0);

            vertexIncidentTriangle[TipA] = tA;
            vertexIncidentTriangle[TipB] = tA;
            vertexIncidentTriangle[vA_0] = tB;
            vertexIncidentTriangle[vA_1] = tA;

            adaptiveGeneration[tA]++;
            adaptiveGeneration[tB]++;

            LinkAndFixNeighbor(tA, 0, nB_1);
            LinkAndFixNeighbor(tA, 1, nA_0);
            Link(tA, 2, tB, 2);

            LinkAndFixNeighbor(tB, 0, nA_1);
            LinkAndFixNeighbor(tB, 1, nB_0);
        }

        private bool CheckLaplacianLocal(int tIdx, double threshold, int currentIter)
        {
            Triangle t = adaptiveTriangles[tIdx];
            double m1 = ComputeVertexLaplacianMagnitude(t.V1, tIdx, 0, currentIter);
            double m2 = ComputeVertexLaplacianMagnitude(t.V2, tIdx, 1, currentIter);
            double m3 = ComputeVertexLaplacianMagnitude(t.V3, tIdx, 2, currentIter);
            return m1 > threshold || m2 > threshold || m3 > threshold;
        }

        private double ComputeVertexLaplacianMagnitude(int vertexIdx, int startTriIdx, int startCornerIdx, int currentIter)
        {
            Point3D sum = new Point3D(0, 0, 0);
            int count = 0;

            int currT = startTriIdx;
            int currC = startCornerIdx;
            int startC_abs = currT * 3 + currC;

            while (true)
            {
                int prevC = (currC + 2) % 3;
                int currentCornerAbs = currT * 3 + prevC;
                int oppPtr = GetOppositeCornerSafe(currentCornerAbs);

                if (oppPtr == -1) break;
                if (GetOppositeCornerSafe(oppPtr) != currentCornerAbs) break;

                int nextT = oppPtr / 3;
                if (IsTriangleDead(nextT)) break;

                currT = nextT;
                currC = oppPtr % 3;

                if (currT * 3 + currC == startC_abs) break;
            }

            int fanStartT = currT;
            int fanStartC = currC;

            int prevOfStart = (fanStartC + 2) % 3;
            int prevOpp = GetOppositeCornerSafe(fanStartT * 3 + prevOfStart);

            bool isBoundaryStart = (prevOpp == -1) ||
                                   (prevOpp != -1 && IsTriangleDead(prevOpp / 3)) ||
                                   (prevOpp != -1 && GetOppositeCornerSafe(prevOpp) != fanStartT * 3 + prevOfStart);

            if (isBoundaryStart)
            {
                int prevVertexIdx = GetVertexId(adaptiveTriangles[fanStartT], prevOfStart);
                if (prevVertexIdx >= 0 && prevVertexIdx < adaptiveVertices.Count)
                {
                    sum += adaptiveVertices[prevVertexIdx].GetPos(currentIter);
                    count++;
                }
            }

            currT = fanStartT;
            currC = fanStartC;

            do
            {
                int nextC = (currC + 1) % 3;
                int nextVertexIdx = GetVertexId(adaptiveTriangles[currT], nextC);

                if (nextVertexIdx >= 0 && nextVertexIdx < adaptiveVertices.Count)
                {
                    sum += adaptiveVertices[nextVertexIdx].GetPos(currentIter);
                    count++;
                }

                int currentCornerAbs = currT * 3 + nextC;
                int oppPtr = GetOppositeCornerSafe(currentCornerAbs);

                if (oppPtr == -1) break;
                if (GetOppositeCornerSafe(oppPtr) != currentCornerAbs) break;

                int nextT = oppPtr / 3;
                if (IsTriangleDead(nextT)) break;

                currT = nextT;
                currC = oppPtr % 3;

            } while (currT * 3 + currC != fanStartT * 3 + fanStartC);

            if (count == 0) return 0;
            if (vertexIdx < 0 || vertexIdx >= adaptiveVertices.Count) return 0;

            Point3D myPos = adaptiveVertices[vertexIdx].GetPos(currentIter);
            Point3D avg = sum / (double)count;

            return (avg - myPos).Abs();
        }

        private bool CheckApproximationErrorLocal(int tIdx, double threshold, int currentIter)
        {
            Triangle t = adaptiveTriangles[tIdx];
            double d1 = adaptiveVertices[t.V1].GetPos(currentIter).DistanceTo(adaptiveVertices[t.V1].LimitPos);
            double d2 = adaptiveVertices[t.V2].GetPos(currentIter).DistanceTo(adaptiveVertices[t.V2].LimitPos);
            double d3 = adaptiveVertices[t.V3].GetPos(currentIter).DistanceTo(adaptiveVertices[t.V3].LimitPos);
            return (d1 > threshold || d2 > threshold || d3 > threshold);
        }

        private bool CheckEdgeLength(Triangle t, double maxLen, int iter)
        {
            Point3D p1 = adaptiveVertices[t.V1].GetPos(iter);
            Point3D p2 = adaptiveVertices[t.V2].GetPos(iter);
            Point3D p3 = adaptiveVertices[t.V3].GetPos(iter);
            return p1.DistanceTo(p2) > maxLen || p2.DistanceTo(p3) > maxLen || p3.DistanceTo(p1) > maxLen;
        }

        private int GetOppositeCornerSafe(int cIdx)
        {
            if (cIdx < 0 || cIdx >= adaptiveCornerOpposite.Count) return -1;
            return adaptiveCornerOpposite[cIdx];
        }

        private void LinkAndFixNeighbor(int tIdx, int cIdx, int neighborCornerPtr)
        {
            adaptiveCornerOpposite[tIdx * 3 + cIdx] = neighborCornerPtr;
            if (neighborCornerPtr != -1) adaptiveCornerOpposite[neighborCornerPtr] = tIdx * 3 + cIdx;
        }

        private void Link(int t1, int c1, int t2, int c2)
        {
            adaptiveCornerOpposite[t1 * 3 + c1] = t2 * 3 + c2;
            adaptiveCornerOpposite[t2 * 3 + c2] = t1 * 3 + c1;
        }

        private bool IsTriangleDead(int tIdx) => adaptiveTriangles[tIdx].V1 == -1;

        private bool IsSharp(int v1, int v2)
        {
            if (adaptiveSharpEdges == null) return false;
            // ZMĚNA: Použití statické metody CornerTable
            return adaptiveSharpEdges.Contains(CornerTable.GetEdgeKey(v1, v2));
        }

        private int GetVertexId(Triangle t, int n)
        {
            return n == 0 ? t.V1 : (n == 1 ? t.V2 : t.V3);
        }
    }
}