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
                current = Subdivide(current, false);
                current = Subdivide(current, true);
            }
            return current;
        }

        public TriangleMesh Subdivide(TriangleMesh mesh, bool enableBoundarySplit = false)
        {
            mesh.EnsureTopology();
            CornerTable oldTopo = mesh.topology;
            int nOldVerts = mesh.points.Length;
            int nOldTris = mesh.triangles.Length;

            // --- 1. PŘED-ALOKACE GEOMETRIE ---
            Point3D[] newPoints = new Point3D[nOldVerts + nOldTris];
            ColorRGBA[] newColors = (mesh.colors != null && mesh.colors.Length == nOldVerts)
                                    ? new ColorRGBA[nOldVerts + nOldTris] : null;

            // A) Relaxace původních vrcholů
            for (int i = 0; i < nOldVerts; i++)
            {
                newPoints[i] = GetSqrt3RelaxedVertex(mesh, i, enableBoundarySplit);
                if (newColors != null) newColors[i] = mesh.colors[i];
            }

            // B) Centroidy (nové vrcholy)
            for (int i = 0; i < nOldTris; i++)
            {
                Triangle t = mesh.triangles[i];

                newPoints[nOldVerts + i] = GetCentroid(mesh.points[t.V1], mesh.points[t.V2], mesh.points[t.V3]);

                if (newColors != null)
                {
                    newColors[nOldVerts + i] = GetAverageColor(mesh.colors[t.V1], mesh.colors[t.V2], mesh.colors[t.V3]);
                }
            }

            // --- 2. KONSTRUKCE TOPOLOGIE ---
            int nNewTris = nOldTris * 3;
            Triangle[] newTriangles = new Triangle[nNewTris];

            int[] newCornerVerts = new int[nNewTris * 3];
            int[] newCornerOpp = new int[nNewTris * 3];
            for (int i = 0; i < newCornerOpp.Length; i++) newCornerOpp[i] = -1;

            Dictionary<long, int> edgeLinker = new Dictionary<long, int>(nNewTris);

            void Link(int u, int w, int cornerIdx)
            {
                long key = CornerTable.GetEdgeKey(u, w);
                if (edgeLinker.TryGetValue(key, out int oppCorner))
                {
                    newCornerOpp[cornerIdx] = oppCorner;
                    newCornerOpp[oppCorner] = cornerIdx;
                }
                else
                {
                    edgeLinker[key] = cornerIdx;
                }
            }

            TriangleMesh result = new TriangleMesh();
            result.points = newPoints;

            for (int f = 0; f < nOldTris; f++)
            {
                int cf = nOldVerts + f;

                for (int k = 0; k < 3; k++)
                {
                    int currentCorner = f * 3 + k;

                    // Použití metod CornerTable pro získání vrcholů a navigaci
                    int v = oldTopo.cornerVertex[currentCorner];
                    int vn = oldTopo.cornerVertex[oldTopo.NextCorner(currentCorner)];

                    // Ekvivalent původního: f * 3 + ((k + 2) % 3)
                    int prevCorner = oldTopo.PrevCorner(currentCorner);
                    int neighborOpp = oldTopo.cornerOpposite[prevCorner];

                    bool isBoundaryEdge = (neighborOpp == -1);
                    bool isSharp = mesh.IsSharpEdge(v, vn);
                    bool shouldFlip = !isBoundaryEdge && !isSharp;

                    int newTriIdx = f * 3 + k;
                    int baseC = newTriIdx * 3;
                    int p1, p2, p3;

                    if (!shouldFlip)
                    {
                        p1 = v;
                        p2 = vn;
                        p3 = cf;
                        if (isSharp) result.MarkSharpEdge(v, vn);
                    }
                    else
                    {
                        int neighborFace = oldTopo.GetTriangleIdx(neighborOpp);
                        int cg = nOldVerts + neighborFace;
                        p1 = v;
                        p2 = cg;
                        p3 = cf;
                    }

                    newTriangles[newTriIdx] = new Triangle(p1, p2, p3);
                    newCornerVerts[baseC + 0] = p1;
                    newCornerVerts[baseC + 1] = p2;
                    newCornerVerts[baseC + 2] = p3;

                    Link(p1, p2, baseC + 0);
                    Link(p2, p3, baseC + 1);
                    Link(p3, p1, baseC + 2);
                }
            }

            result.triangles = newTriangles;
            result.colors = newColors;
            result.topology = new CornerTable(newCornerVerts, newCornerOpp, newPoints.Length);

            return result;
        }

        private Point3D GetSqrt3RelaxedVertex(TriangleMesh mesh, int vertexId, bool enableBoundarySmoothing)
        {
            int[] boundaryNeighbors = mesh.topology.GetBoundaryNeighbors(vertexId);
            if (boundaryNeighbors == null) boundaryNeighbors = mesh.GetSharpEdgeNeighbors(vertexId);

            Point3D vertexOld = mesh.points[vertexId];

            if (boundaryNeighbors != null)
            {
                if (enableBoundarySmoothing && boundaryNeighbors.Length == 2)
                {
                    return CalculateBoundarySmoothingPos(
                        mesh.points[boundaryNeighbors[0]],
                        vertexOld,
                        mesh.points[boundaryNeighbors[1]]);
                }
                return vertexOld;
            }
            else
            {
                int[] neighbors = mesh.topology.VVIncidence(vertexId);
                int n = neighbors.Length;
                if (n < 2) return vertexOld;

                Point3D sumNeighbors = new Point3D();
                for (int i = 0; i < n; i++) sumNeighbors += mesh.points[neighbors[i]];

                return CalculateRelaxedInteriorPos(vertexOld, sumNeighbors, n);
            }
        }
    }
}