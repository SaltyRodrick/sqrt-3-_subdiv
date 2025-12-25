using System;
using System.Collections.Generic;

namespace Framework
{
    public class TriangleMesh
    {
        // --- DATA ---
        public Point3D[] points;
        public Triangle[] triangles;
        public Point3D[] normals;
        public ColorRGBA[] colors;
        public Point3D[] vectors;
        private BoundingBox boundingBox;

        // --- DATA PRO OSTRÉ HRANY ---
        // Ukládáme unikátní klíče hran, které jsou ostré
        private HashSet<long> sharpEdges = new HashSet<long>();

        // --- TOPOLOGIE ---
        public CornerTable topology;

        // --- PROPERTIES ---
        public BoundingBox BoundingBox
        {
            get
            {
                if (boundingBox == null && points != null)
                    boundingBox = new BoundingBox(this.points);
                return boundingBox;
            }
            set { boundingBox = value; }
        }

        public Point3D[] Vectors
        {
            get { return vectors; }
            set { vectors = value; }
        }

        public Point3D[] Normals
        {
            get { return normals; }
            set { normals = value; }
        }

        public ColorRGBA[] Colors
        {
            get { return colors; }
            set { colors = value; }
        }

        public Point3D[] Points
        {
            get { return points; }
            set { points = value; }
        }

        public Triangle[] Triangles
        {
            get { return triangles; }
            set { triangles = value; }
        }

        // --- KONSTRUKTORY ---
        public TriangleMesh()
        {
        }

        public TriangleMesh DeepCopy()
        {
            TriangleMesh result = new TriangleMesh();
            if (this.points != null) result.points = (Point3D[])this.points.Clone();
            if (this.triangles != null) result.triangles = (Triangle[])this.triangles.Clone();
            if (this.colors != null) result.colors = (ColorRGBA[])this.colors.Clone();

            // Kopie ostrých hran
            result.sharpEdges = new HashSet<long>(this.sharpEdges);

            return result;
        }

        public override string ToString()
        {
            string str = this.GetType().FullName + ":\r\n";
            if (points != null) str += "points: " + points.Length + "\r\n";
            if (triangles != null) str += "triangles: " + triangles.Length + "\r\n";
            return str;
        }

        // --- METODY PRO OSTRÉ HRANY (SHARP EDGES) ---

        // ZMĚNA: Public (nebo internal), aby byla dostupná pro UniformSubdivider
        public static long GetEdgeKey(int v1, int v2)
        {
            int min = Math.Min(v1, v2);
            int max = Math.Max(v1, v2);
            return ((long)min << 32) | (uint)max;
        }

        public void MarkSharpEdge(int v1, int v2)
        {
            sharpEdges.Add(GetEdgeKey(v1, v2));
        }

        public bool IsSharpEdge(int v1, int v2)
        {
            return sharpEdges.Contains(GetEdgeKey(v1, v2));
        }

        public HashSet<long> GetSharpEdges()
        {
            return new HashSet<long>(this.sharpEdges);
        }

        public void SetSharpEdges(HashSet<long> edges)
        {
            this.sharpEdges = edges;
        }

        public int[] GetSharpEdgeNeighbors(int vertexId)
        {
            EnsureTopology();
            int[] allNeighbors = topology.VVIncidence(vertexId);
            List<int> sharpNeighbors = new List<int>();

            foreach (int nb in allNeighbors)
            {
                if (IsSharpEdge(vertexId, nb))
                {
                    sharpNeighbors.Add(nb);
                }
            }

            if (sharpNeighbors.Count == 2)
            {
                return sharpNeighbors.ToArray();
            }
            else if (sharpNeighbors.Count > 0)
            {
                return new int[0];
            }

            return null;
        }

        // --- GEOMETRICKÉ METODY ---

        public void RebuildTopology()
        {
            if (triangles != null && points != null)
                topology = new CornerTable(triangles, points.Length);
        }

        public void EnsureTopology()
        {
            if (topology == null) RebuildTopology();
        }

        public Point3D[] SnapSqrt3()
        {
            EnsureTopology();
            ComputeLimitNormals();

            Point3D[] snappedVerts = new Point3D[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                snappedVerts[i] = GetLimitPosition(i);
            }
            return snappedVerts;
        }

        public Point3D GetLimitPosition(int vertexIndex)
        {
            // 1. Kontrola ostrých hran (Feature Lines)
            int[] sharpNeighbors = GetSharpEdgeNeighbors(vertexIndex);

            if (sharpNeighbors != null)
            {
                if (sharpNeighbors.Length == 2)
                {
                    Point3D p = points[vertexIndex];
                    Point3D n1 = points[sharpNeighbors[0]];
                    Point3D n2 = points[sharpNeighbors[1]];
                    return (p * 4.0 + n1 + n2) / 6.0;
                }
                else
                {
                    return points[vertexIndex];
                }
            }

            // 2. Kontrola hranice sítě (Boundary)
            int[] boundaryNeighbors = topology.GetBoundaryNeighbors(vertexIndex);
            if (boundaryNeighbors != null)
            {
                Point3D p = points[vertexIndex];
                Point3D n1 = points[boundaryNeighbors[0]];
                Point3D n2 = points[boundaryNeighbors[1]];
                return (p * 4.0 + n1 + n2) / 6.0;
            }

            // 3. Vnitřní vrchol (Interior)
            int[] neighbors = topology.VVIncidence(vertexIndex);
            int n = neighbors.Length;
            if (n < 2) return points[vertexIndex];

            double alpha = (4.0 - 2.0 * Math.Cos(2.0 * Math.PI / n)) / 9.0;
            double beta = (3.0 * alpha) / (1.0 + 3.0 * alpha);

            Point3D sumNeighbors = new Point3D();
            foreach (int nb in neighbors) sumNeighbors += points[nb];

            return points[vertexIndex] * (1.0 - beta) + (sumNeighbors / n) * beta;
        }

        public void ComputeLimitNormals()
        {
            EnsureTopology();
            if (normals == null || normals.Length != points.Length)
                normals = new Point3D[points.Length];

            for (int i = 0; i < points.Length; i++)
            {
                int[] neighbors = topology.VVIncidence(i);
                int n = neighbors.Length;

                if (n < 2)
                {
                    normals[i] = new Point3D(0, 0, 1);
                    continue;
                }

                int[] boundaryNeighbors = topology.GetBoundaryNeighbors(i);
                Point3D rawNormal;

                if (boundaryNeighbors != null)
                {
                    Point3D t1 = points[boundaryNeighbors[1]] - points[boundaryNeighbors[0]];
                    Point3D internalNeighbor = points[neighbors[1]];
                    Point3D t2 = internalNeighbor - points[i];
                    rawNormal = t1.CrossProduct(t2);
                }
                else
                {
                    Point3D t1 = new Point3D(0, 0, 0);
                    Point3D t2 = new Point3D(0, 0, 0);

                    for (int j = 0; j < n; j++)
                    {
                        Point3D neighborP = points[neighbors[j]];
                        double angle = 2.0 * Math.PI * j / n;
                        t1 += neighborP * Math.Cos(angle);
                        t2 += neighborP * Math.Sin(angle);
                    }
                    rawNormal = t1.CrossProduct(t2);
                }

                double length = rawNormal.Abs();
                normals[i] = (length > Point3D.EPSILON) ? (rawNormal / length) : new Point3D(0, 0, 1);
            }
        }
    }
}