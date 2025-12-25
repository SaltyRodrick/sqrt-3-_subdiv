using System;

namespace Framework
{
    public static class MeshAnalysis
    {
        // Combinatorial Laplacian
        public static Point3D CombinatorialLaplacianVertex(this TriangleMesh mesh, int i)
        {
            mesh.EnsureTopology();
            CornerTable topo = mesh.topology; 

            int[] neighbours = topo.VVIncidence(i);
            if (neighbours.Length == 0) return new Point3D(0, 0, 0);

            Point3D originalVertex = mesh.points[i];
            Point3D neighboursSum = new Point3D(0, 0, 0);

            foreach (int neighbourVertexIndex in neighbours)
            {
                neighboursSum += mesh.points[neighbourVertexIndex];
            }

            Point3D average = neighboursSum / (double)neighbours.Length;
            return average - originalVertex;
        }

        public static Point3D[] CombinatorialLaplacianAll(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            Point3D[] laplVectors = new Point3D[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                laplVectors[i] = mesh.CombinatorialLaplacianVertex(i);
            }
            return laplVectors;
        }

        // Cotan Laplacian
        public static Point3D CotanLaplacianVertex(this TriangleMesh mesh, int i, double[] incidentAreas)
        {
            mesh.EnsureTopology();
            CornerTable topo = mesh.topology; // Uložení reference

            int startCorner = topo.vertexFirstCorner[i];
            if (startCorner == -1) return new Point3D(0, 0, 0);

            // --- 1. HLEDÁNÍ ZAČÁTKU VĚJÍŘE (CW Swing) ---
            int currCorner = startCorner;
            int fanStartCorner = startCorner;

            while (true)
            {
                // Použití optimalizovaných metod z CornerTable
                int next = topo.NextCorner(currCorner);
                int opp = topo.cornerOpposite[next];

                // A) Hranice sítě
                if (opp == -1)
                {
                    fanStartCorner = currCorner;
                    break;
                }

                // B) SAFETY CHECK
                if (topo.cornerOpposite[opp] != next)
                {
                    fanStartCorner = currCorner;
                    break;
                }

                // C) PIVOT
                currCorner = topo.NextCorner(opp);

                if (currCorner == startCorner) break;
            }

            // --- 2. ITERACE A AKUMULACE (CCW Swing) ---
            Point3D originalVertex = mesh.points[i];
            Point3D laplaceVector = new Point3D(0, 0, 0);

            currCorner = fanStartCorner;
            int loopStart = currCorner;

            do
            {
                int next = topo.NextCorner(currCorner);
                int prev = topo.PrevCorner(currCorner);

                int u_idx = topo.cornerVertex[next];
                int a_idx = topo.cornerVertex[prev];

                Point3D v = originalVertex;
                Point3D u = mesh.points[u_idx];
                Point3D a = mesh.points[a_idx];

                // 
                // Výpočet Cotan Alpha
                Point3D vec_av = v - a;
                Point3D vec_au = u - a;
                double cotAlpha = 0;

                double dotAlpha = vec_av.DotProduct(vec_au);
                double lenCrossAlpha = vec_av.CrossProduct(vec_au).Abs();

                if (lenCrossAlpha > 1e-9)
                    cotAlpha = dotAlpha / lenCrossAlpha;

                // Výpočet Cotan Beta
                double cotBeta = 0;
                int oppNext = topo.cornerOpposite[next];

                if (oppNext != -1 && topo.cornerOpposite[oppNext] == next)
                {
                    int b_idx = topo.cornerVertex[oppNext];
                    Point3D b = mesh.points[b_idx];
                    Point3D vec_bv = v - b;
                    Point3D vec_bu = u - b;

                    double dotBeta = vec_bv.DotProduct(vec_bu);
                    double lenCrossBeta = vec_bv.CrossProduct(vec_bu).Abs();

                    if (lenCrossBeta > 1e-9)
                        cotBeta = dotBeta / lenCrossBeta;
                }

                double weight = 0.5 * (cotAlpha + cotBeta);
                laplaceVector += (u - v) * weight;

                // POSUN NA DALŠÍ TROJÚHELNÍK (CCW)
                int oppPrev = topo.cornerOpposite[prev];

                if (oppPrev == -1) break;
                if (topo.cornerOpposite[oppPrev] != prev) break;

                currCorner = topo.PrevCorner(oppPrev);

            } while (currCorner != loopStart);

            double area = incidentAreas[i];
            if (area < 1e-9) return new Point3D(0, 0, 0);

            return laplaceVector * (1.0 / area);
        }

        public static Point3D[] CotanLaplacianAll(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            double[] areas = PrepareAreas(mesh);
            Point3D[] laplVectors = new Point3D[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                laplVectors[i] = mesh.CotanLaplacianVertex(i, areas);
            }
            return laplVectors;
        }

        // Visualization
        public static void ColorizeByLaplacian(this TriangleMesh mesh)
        {
            mesh.EnsureTopology();
            Point3D[] laplacians = mesh.CotanLaplacianAll();

            double[] magnitudes = new double[laplacians.Length];
            double sum = 0;
            double validCount = 0;
            double trueMax = 0;

            for (int i = 0; i < laplacians.Length; i++)
            {
                double mag = laplacians[i].Abs();
                if (double.IsNaN(mag) || double.IsInfinity(mag)) mag = 0;
                magnitudes[i] = mag;
                if (mag > trueMax) trueMax = mag;
                sum += mag;
                validCount++;
            }

            double average = (validCount > 0) ? sum / validCount : 0;
            double mappingMax = (average > 1e-12) ? average * 3.0 : 1.0;
            if (trueMax < mappingMax && trueMax > 1e-12) mappingMax = trueMax;

            //Console.WriteLine($"[Visualization] Max: {trueMax:F4}, Avg: {average:F4}, MapMax: {mappingMax:F4}");

            mesh.colors = new ColorRGBA[mesh.points.Length];
            for (int i = 0; i < mesh.points.Length; i++)
            {
                double val = magnitudes[i] / mappingMax;
                if (val > 1) val = 1;

                float r = 0, g = 0, b = 0;
                if (val < 0.5) { b = (float)(1 - 2 * val); g = (float)(2 * val); }
                else { g = (float)(2 * (1 - val)); r = (float)(2 * (val - 0.5)); }

                mesh.colors[i] = new ColorRGBA(r, g, b, 1.0f);
            }
        }

        // Helpers
        private static double[] PrepareAreas(TriangleMesh mesh)
        {
            double[] incidentAreas = new double[mesh.points.Length];
            for (int i = 0; i < mesh.triangles.Length; i++)
            {
                Triangle t = mesh.triangles[i];
                AddVoronoiArea(incidentAreas, t, mesh.points[t.V1], mesh.points[t.V2], mesh.points[t.V3]);
            }
            return incidentAreas;
        }

        private static void AddVoronoiArea(double[] incidentAreas, Triangle t, Point3D v1, Point3D v2, Point3D v3)
        {
            Point3D v1v2Half = 0.5 * (v1 + v2);
            Point3D v2v3Half = 0.5 * (v2 + v3);
            Point3D v3v1Half = 0.5 * (v3 + v1);
            double aa = (v2 - v3).Abs();
            double bb = (v3 - v1).Abs();
            double cc = (v2 - v1).Abs();
            if (aa < 1e-9 || bb < 1e-9 || cc < 1e-9) return;
            double d1 = aa * (bb + cc - aa);
            double d2 = bb * (cc + aa - bb);
            double d3 = cc * (aa + bb - cc);
            double dSum = d1 + d2 + d3;
            if (Math.Abs(dSum) < 1e-9) return;
            d1 /= dSum; d2 /= dSum; d3 /= dSum;

            if (d1 < 0)
            {
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, v2v3Half) + TriangleArea(v1v2Half, v1, v2v3Half);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, v2v3Half);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, v3v1Half);
            }
            else if (d2 < 0)
            {
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, v1v2Half);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, v3v1Half) + TriangleArea(v3v1Half, v2, v2v3Half);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, v3v1Half);
            }
            else if (d3 < 0)
            {
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, v1v2Half);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, v2v3Half);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, v1v2Half) + TriangleArea(v1v2Half, v3, v3v1Half);
            }
            else
            {
                Point3D circumcenter = d1 * v1 + d2 * v2 + d3 * v3;
                incidentAreas[t.V1] += TriangleArea(v3v1Half, v1, circumcenter) + TriangleArea(v1v2Half, v1, circumcenter);
                incidentAreas[t.V2] += TriangleArea(v1v2Half, v2, circumcenter) + TriangleArea(v2v3Half, v2, circumcenter);
                incidentAreas[t.V3] += TriangleArea(v2v3Half, v3, circumcenter) + TriangleArea(v3v1Half, v3, circumcenter);
            }
        }

        private static double TriangleArea(Point3D v1, Point3D v2, Point3D v3)
        {
            double a = v1.DistanceTo(v2);
            double b = v2.DistanceTo(v3);
            double c = v3.DistanceTo(v1);
            double sp = (a + b + c) / 2.0;
            double areaSq = sp * (sp - a) * (sp - b) * (sp - c);
            if (areaSq <= 0) return 0;
            return Math.Sqrt(areaSq);
        }
    }
}