using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Framework
{
    public class TriangleMesh
    {
        private Point3D[] points;
        private Triangle[] triangles;
        private Point3D[] normals;
        private ColorRGBA[] colors;
        private Point3D[] vectors;
        
        private BoundingBox boundingBox;

        public int[] cornerVertex; // returns vertex id for corner id
        public int[] cornerOpposite; // returns opposite corner id for corner id, -1 = nonexistent

        #region base
        public BoundingBox BoundingBox
        {
            get {
                if (boundingBox == null)
                    boundingBox = new BoundingBox(this.points);
                return boundingBox; }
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

        public TriangleMesh()
        {
        }

        public override string ToString()
        {
            string str = this.GetType().FullName + ":\r\n";

            if (points != null)
            {
                str += "points: " + points.Length + "\r\n";
            }

            if (triangles != null)
            {
                str += "triangles: " + triangles.Length + "\r\n";
            }
            return str;
        }

        public TriangleMesh DeepCopy()
        {
            TriangleMesh result = new TriangleMesh();
            result.points = (Point3D[])this.points.Clone();
            result.triangles = (Triangle[])this.triangles.Clone();
            return (result);
        }
        #endregion

        #region ct
        public void initDataStructureCT()
        {
            cornerVertex = new int[3 * triangles.Length];
            cornerOpposite = new int[3 * triangles.Length];

            for (int i = 0; i < cornerOpposite.Length; i++)
                cornerOpposite[i] = -1;

            Dictionary<Edge, int> dict = new Dictionary<Edge, int>();

            for (int triangleId = 0; triangleId < triangles.Length; triangleId++)
            {
                Triangle triangle = triangles[triangleId];
                int corner1 = triangleId * 3 + 0;
                int corner2 = triangleId * 3 + 1;
                int corner3 = triangleId * 3 + 2;

                cornerVertex[triangleId * 3 + 0] = triangle.V1;
                cornerVertex[triangleId * 3 + 1] = triangle.V2;
                cornerVertex[triangleId * 3 + 2] = triangle.V3;

                AddCorner(new Edge(triangle.V2, triangle.V3), corner1, dict);
                AddCorner(new Edge(triangle.V3, triangle.V1), corner2, dict);
                AddCorner(new Edge(triangle.V1, triangle.V2), corner3, dict);
            }
        }

        private void AddCorner(Edge baseEdge, int pos, Dictionary<Edge, int> dict)
        {
            if (!dict.ContainsKey(baseEdge))
            {
                Edge oppositeEdge = new Edge(baseEdge.secondVertexId, baseEdge.firstVertexId);
                dict.Add(oppositeEdge, pos);
            }
            else
            {
                int otherCorner = dict[baseEdge];
                cornerOpposite[pos] = otherCorner;
                cornerOpposite[otherCorner] = pos;

                dict.Remove(baseEdge);
            }
        }

        //cv03-2+3
        public int[] VFincidenceCT(int vertexId)
        {
            List<int> incidingFaces = new List<int>();

            int startCorner = -1;
            for (int c = 0; c < cornerVertex.Length; c++)
            {
                if (cornerVertex[c] == vertexId) { startCorner = c; break; }
            }

            incidingFaces.Add(startCorner / 3);

            TraverseFanCT_VF(startCorner, incidingFaces, true);
            TraverseFanCT_VF(startCorner, incidingFaces, false);

            return incidingFaces.ToArray();
        }

        // direction: true = CCW, false = CW
        private void TraverseFanCT_VF(int startCorner, List<int> incidingFaces, bool direction)
        {
            int directionSetter = direction ? 1 : 2;
            int directionSetterOpp = direction ? 2 : 1;

            int currCorner = startCorner;
            int currentFaceId = currCorner / 3;
            int jumpCorner = currentFaceId * 3 + ((currCorner % 3 + directionSetterOpp) % 3);
            int opp = cornerOpposite[jumpCorner];
            if (opp == -1) return;

            currCorner = opp;
            currentFaceId = currCorner / 3;

            while (!incidingFaces.Contains(currentFaceId))
            {
                incidingFaces.Add(currentFaceId);
                jumpCorner = currentFaceId * 3 + ((currCorner % 3 + directionSetter) % 3);

                opp = cornerOpposite[jumpCorner];
                if (opp == -1) break;

                currCorner = opp;
                currentFaceId = currCorner / 3;
            }
        }

        public int[] VVincidenceCT(int vertexId)
        {
            List<int> neighborVertices1 = new List<int>();
            List<int> neighborVertices2 = new List<int>();

            int startCorner = -1;
            for (int c = 0; c < cornerVertex.Length; c++)
            {
                if (cornerVertex[c] == vertexId) { startCorner = c; break; }
            }

            TraverseFanVV_CT(startCorner, neighborVertices1, true);
            TraverseFanVV_CT(startCorner, neighborVertices2, false);

            return neighborVertices1.Concat(neighborVertices2).Distinct().ToArray();
        }

        // direction: true = CCW, false = CW
        private void TraverseFanVV_CT(int startCorner, List<int> neighborVertices, bool direction)
        {
            int directionSetter = direction ? 1 : 2;
            int directionSetterOpp = direction ? 2 : 1;

            int currCorner = startCorner;
            int currentFaceId = startCorner / 3;
            int jumpCorner = currentFaceId * 3 + ((currCorner % 3 + directionSetterOpp) % 3);
            int firstJumpCorner = jumpCorner;
            int neighborVertexId = cornerVertex[jumpCorner];
            int opp = -1;

            do
            {
                neighborVertices.Add(neighborVertexId);

                opp = cornerOpposite[jumpCorner];
                if (opp == -1) // for non-manifold meshes this is necessarry
                {
                    neighborVertexId = cornerVertex[currentFaceId * 3 + ((jumpCorner % 3 + directionSetterOpp) % 3)]; // cant add opp in case theres only one incident face = opp never initialized to anything but -1
                    neighborVertices.Add(neighborVertexId);
                    break;
                }


                currCorner = opp;
                currentFaceId = currCorner / 3;

                jumpCorner = currentFaceId * 3 + ((currCorner % 3 + directionSetter) % 3);

                neighborVertexId = cornerVertex[jumpCorner];
            }
            while (firstJumpCorner != jumpCorner);
        }
        #endregion

        #region sqrt3 subdiv
        public TriangleMesh Sqrt3()
        {
            TriangleMesh result = new TriangleMesh();

            // 1. Alokace paměti
            // Počet vrcholů = Staré vrcholy + 1 těžiště za každý trojúhelník
            result.points = new Point3D[this.points.Length + this.triangles.Length];

            // 2. Přepočet STARÝCH vrcholů (Relaxation step)
            for (int i = 0; i < points.Length; i++)
            {
                // Použijeme modifikovanou metodu oldPoint, která aplikuje Kobbeltův vzorec
                result.points[i] = GetSqrt3RelaxedVertex(i);
            }

            // 3. Výpočet NOVÝCH vrcholů (Centroids)
            // V Sqrt3 vznikají nové body v těžištích trojúhelníků, ne na hranách.
            int newVertexStartIndex = points.Length;

            for (int i = 0; i < triangles.Length; i++)
            {
                Triangle t = triangles[i];
                Point3D p1 = points[t.V1];
                Point3D p2 = points[t.V2];
                Point3D p3 = points[t.V3];

                // Jednoduchý průměr souřadnic
                Point3D centroid = (p1 + p2 + p3) / 3.0;
                result.points[newVertexStartIndex + i] = centroid;
            }

            // 4. Generování nové topologie (Retriangulation)
            // Loop dělí 1->4. Sqrt3 dělí 1->3.
            // Protože používáme CornerTable, můžeme iterovat přes rohy a rovnou spojovat správné body.
            // Výsledný počet trojúhelníků je 3x původní počet (u uzavřené sítě).

            List<Triangle> newTrianglesList = new List<Triangle>();

            for (int c = 0; c < cornerVertex.Length; c++)
            {
                int vIdx = cornerVertex[c];         // Starý vrchol
                int currentFaceIdx = c / 3;         // Index aktuálního trojúhelníka
                int centroidIdx = newVertexStartIndex + currentFaceIdx; // Index jeho těžiště

                // V Corner Table najdeme sousední trojúhelník "proti směru hodinových ručiček"
                // Jdeme na předchozí roh (Previous) a podíváme se na jeho Opposite.
                int prevCorner = (c % 3 == 0) ? c + 2 : c - 1;
                int oppCorner = cornerOpposite[prevCorner];

                if (oppCorner != -1)
                {
                    // Jsme uvnitř sítě (máme souseda)
                    int neighborFaceIdx = oppCorner / 3;
                    int neighborCentroidIdx = newVertexStartIndex + neighborFaceIdx;

                    // Vytvoříme nový trojúhelník: Starý vrchol -> Sousední těžiště -> Aktuální těžiště
                    // Tímto krokem děláme implicitní "Flip" hran.
                    newTrianglesList.Add(new Triangle(vIdx, neighborCentroidIdx, centroidIdx));
                }
                else
                {
                    // Jsme na HRANICI (Border) - Loopův kód by zde selhal, my to ošetříme.
                    // Pokud není soused, nemůžeme se spojit s jeho těžištěm.
                    // Musíme spojit starý vrchol s předchozím vrcholem na hranici a s aktuálním těžištěm.

                    int vPrevIdx = cornerVertex[prevCorner];
                    // Vytvoříme trojúhelník, který vyplní mezeru u hranice
                    newTrianglesList.Add(new Triangle(vIdx, vPrevIdx, centroidIdx));
                }
            }

            result.triangles = newTrianglesList.ToArray();

            // Pro novou síť musíme znovu vybudovat Corner Table strukturu,
            // pokud bychom chtěli dělat další iteraci subdivize.
            result.initDataStructureCT();

            return result;
        }

        // Pomocná metoda pro výpočet nové pozice starého vrcholu (podle článku)
        private Point3D GetSqrt3RelaxedVertex(int vertexId)
        {
            int[] vertexNeighbours = VVincidenceCT(vertexId);
            int n = vertexNeighbours.Length;

            // Pokud je vrchol izolovaný nebo na hranici (nemá uzavřený vějíř), 
            // incidence může vrátit méně sousedů. Pro jednoduchost zde necháme původní pozici,
            // nebo bychom museli implementovat speciální Boundary Rules.
            if (n < 2) return points[vertexId];

            // Výpočet parametru alpha podle Kobbelts (vzorec z článku)
            // alpha = (4 - 2 * cos(2*PI / n)) / 9
            double alpha = (4.0 - 2.0 * Math.Cos(2.0 * Math.PI / n)) / 9.0;

            Point3D sumNeighbors = new Point3D(0, 0, 0);
            for (int i = 0; i < n; i++)
            {
                sumNeighbors += points[vertexNeighbours[i]];
            }

            // Vzorec: (1 - alpha) * P_old + alpha * (Average_of_neighbors)
            // Pozor: V článku je sumNeighbors násobeno (alpha/n)

            Point3D pOld = points[vertexId];
            return pOld * (1.0 - alpha) + sumNeighbors * (alpha / n);
        }
        #endregion
    }
}
