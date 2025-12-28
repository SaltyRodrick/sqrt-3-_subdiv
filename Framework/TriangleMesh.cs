using System;
using System.Collections.Generic;

namespace Framework
{
    /// <summary>
    /// Represents a triangular surface mesh with optional per-vertex attributes,
    /// explicit topology (Corner Table), and support for sharp feature edges.
    /// 
    /// This class acts as the central geometric data structure used by subdivision,
    /// limit position evaluation, Laplacian operators, and visualization utilities.
    /// </summary>
    public class TriangleMesh
    {
        // --- GEOMETRIC DATA ---

        /// <summary> Array of vertex positions.</summary>
        public Point3D[] points;

        /// <summary> Array of triangular faces defined by vertex indices.</summary>
        public Triangle[] triangles;

        /// <summary> Per-vertex normals, typically used for visualization of limit surfaces.</summary>
        public Point3D[] normals;

        /// <summary> Per-vertex colors, used e.g. for curvature or Laplacian visualization.</summary>
        public ColorRGBA[] colors;

        /// <summary> Auxiliary per-vertex vectors used for visualization</summary>
        public Point3D[] vectors;

        /// <summary> Cached axis-aligned bounding box of the mesh. </summary>
        private BoundingBox boundingBox;



        // --- SHARP EDGE DATA ---

        /// <summary> Set of sharp (feature) edges stored as unordered vertex index pairs. These edges affect subdivision and limit position evaluation.</summary>
        private HashSet<long> sharpEdges = new HashSet<long>();



        // --- TOPOLOGY ---

        /// <summary> Corner table representation of mesh connectivity. Must be rebuilt when topology changes. </summary>
        public CornerTable topology;



        // --- PROPERTIES ---

        /// <summary>
        /// Gets or sets the axis-aligned bounding box of the mesh.
        /// If not explicitly set, it is computed from vertex positions on demand.
        /// </summary>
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

        /// <summary>
        /// Gets or sets vertex positions.
        /// </summary>
        public Point3D[] Points { get { return points; } set { points = value; } }

        /// <summary>
        /// Gets or sets triangle indices.
        /// </summary>
        public Triangle[] Triangles { get { return triangles; } set { triangles = value; } }

        /// <summary>
        /// Gets or sets per-vertex colors.
        /// </summary>
        public ColorRGBA[] Colors { get { return colors; } set { colors = value; } }

        /// <summary>
        /// Gets or sets per-vertex normals.
        /// </summary>
        public Point3D[] Normals { get { return normals; } set { normals = value; } }

        /// <summary>
        /// Gets or sets auxiliary per-vertex vectors.
        /// </summary>
        public Point3D[] Vectors { get { return vectors; } set { vectors = value; } }



        // --- CONSTRUCTORS ---

        /// <summary>
        /// Creates an empty mesh.
        /// </summary>
        public TriangleMesh() { }

        /// <summary>
        /// Creates a deep copy of the mesh geometry and sharp edge data.
        /// Topology and derived data are not copied and must be rebuilt if needed.
        /// </summary>
        /// <returns>A new independent <see cref="TriangleMesh"/> instance.</returns>
        public TriangleMesh DeepCopy()
        {
            TriangleMesh result = new TriangleMesh();
            if (this.points != null) result.points = (Point3D[])this.points.Clone();
            if (this.triangles != null) result.triangles = (Triangle[])this.triangles.Clone();
            if (this.colors != null) result.colors = (ColorRGBA[])this.colors.Clone();
            result.sharpEdges = new HashSet<long>(this.sharpEdges);
            return result;
        }

        /// <summary>
        /// Returns a concise textual description of the mesh.
        /// </summary>
        public override string ToString()
        {
            return $"{this.GetType().FullName}: points: {points?.Length ?? 0}, triangles: {triangles?.Length ?? 0}";
        }



        // --- SHARP EDGE MANAGEMENT ---

        /// <summary>
        /// Marks an undirected edge between two vertices as sharp.
        /// </summary>
        /// <param name="v1">First vertex index.</param>
        /// <param name="v2">Second vertex index.</param>
        public void MarkSharpEdge(int v1, int v2) => sharpEdges.Add(CornerTable.GetEdgeKey(v1, v2));

        /// <summary>
        /// Determines whether the edge between two vertices is marked as sharp.
        /// </summary>
        /// <param name="v1">First vertex index.</param>
        /// <param name="v2">Second vertex index.</param>
        /// <returns>True if the edge is sharp; otherwise false.</returns>
        public bool IsSharpEdge(int v1, int v2) => sharpEdges.Contains(CornerTable.GetEdgeKey(v1, v2));

        /// <summary>
        /// Returns a copy of the set of sharp edges.
        /// </summary>
        public HashSet<long> GetSharpEdges() => new HashSet<long>(this.sharpEdges);

        /// <summary>
        /// Replaces the current sharp edge set.
        /// </summary>
        /// <param name="edges">New set of sharp edges.</param>
        public void SetSharpEdges(HashSet<long> edges)
            => this.sharpEdges = edges;

        /// <summary>
        /// Analyzes the mesh geometry and automatically marks edges as sharp if the angle between 
        /// adjacent triangle normals exceeds the specified threshold.
        /// </summary>
        /// <param name="angleThresholdDegrees">Threshold angle in degrees (e.g., 60).</param>
        public void DetectSharpFeatures(double angleThresholdDegrees)
        {
            EnsureTopology();
            sharpEdges.Clear();

            Point3D[] faceNormals = new Point3D[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
            {
                Triangle t = triangles[i];
                Point3D v1 = points[t.V1];
                Point3D v2 = points[t.V2];
                Point3D v3 = points[t.V3];

                Point3D u = v2 - v1;
                Point3D v = v3 - v1;
                Point3D normal = u.CrossProduct(v);
                double len = normal.Abs();
                if (len > 1e-9) normal /= len;
                faceNormals[i] = normal;
            }

            double thresholdRad = angleThresholdDegrees * (Math.PI / 180.0);
            // If angle > threshold, then cos(angle) < cos(threshold)
            double dotThreshold = Math.Cos(thresholdRad);

            for (int corner = 0; corner < topology.cornerOpposite.Length; corner++) // Iterate over all corners to find internal edges
            {
                int oppCorner = topology.cornerOpposite[corner];
                if (oppCorner != -1) // If oppCorner is -1, it's a boundary
                {
                    if (corner < oppCorner) // Ensure we check each edge only once
                    {
                        int triA = MeshAnalysis.GetTriangleId(corner);
                        int triB = MeshAnalysis.GetTriangleId(oppCorner);

                        Point3D nA = faceNormals[triA];
                        Point3D nB = faceNormals[triB];

                        double dot = nA.DotProduct(nB);

                        // Clamp for numerical stability
                        if (dot > 1.0) dot = 1.0;
                        if (dot < -1.0) dot = -1.0;

                        if (dot < dotThreshold) // If dot product is less than cosine of threshold, the angle is larger -> Sharp
                        {
                            int v1 = topology.cornerVertex[corner];
                            int v2 = topology.cornerVertex[MeshAnalysis.NextCorner(corner)];
                            MarkSharpEdge(v1, v2);
                        }
                    }
                }
            }
        }


        // --- TOPOLOGY MANAGEMENT ---

        /// <summary>
        /// Rebuilds the corner table topology from current triangles and vertices.
        /// Must be called after any topological modification.
        /// </summary>
        public void RebuildTopology()
        {
            if (triangles != null && points != null)
                topology = new CornerTable(triangles, points.Length);
        }

        /// <summary>
        /// Ensures that a valid corner table topology exists.
        /// Rebuilds it if necessary.
        /// </summary>
        public void EnsureTopology()
        {
            if (topology == null) RebuildTopology();
        }




        // --- LIMIT SURFACE EVALUATION ---

        /// <summary>
        /// Snaps all vertices to their limit positions according to the sqrt3 subdivision scheme.
        /// This method does not modify connectivity, only vertex positions and normals.
        /// </summary>
        public void SnapSqrt3()
        {
            EnsureTopology();

            Point3D[] newPoints = new Point3D[points.Length]; // Compute limit positions independently for each vertex
            for (int i = 0; i < points.Length; i++)
            {
                newPoints[i] = MeshAnalysis.GetLimitPosition(this, i);
            }

            this.points = newPoints;
            this.normals = MeshAnalysis.ComputeLimitNormals(this); // Recompute limit normals for visualization
        }

        /// <summary>
        /// Removes topological data (CornerTable, SharpEdges) and auxiliary structures 
        /// to free up memory before passing the mesh to the renderer.
        /// The renderer only needs Points, Normals, Colors, and Triangles.
        /// </summary>
        public void CompactForVisualization()
        {
            this.topology = null;
            this.sharpEdges = null;
            this.boundingBox = null;
        }
    }
}