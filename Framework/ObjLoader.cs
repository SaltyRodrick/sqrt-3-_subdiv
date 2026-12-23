using System;
using System.IO;
using System.Globalization;
using System.ComponentModel;

namespace Framework
{
    /// <summary>
    /// Wavefront OBJ triangle mesh file loader.
    /// Parses vertex positions and triangular/quad faces (triangulating quads automatically).
    /// </summary>
    public class ObjLoader
    {
        // --- FIELDS ---

        private bool reload = false;
        private bool flipNormals = false;
        private bool setDataSame = true;
        private string fileName = "mesh.obj";
        private TriangleMesh output;
        private string trianglesCellName = "triangles";
        private bool loadNormals = true;
        private bool loadTextureCoordinates = false;

        // --- PROPERTIES ---

        /// <summary>
        /// Gets or sets whether data is reloaded on every execution.
        /// </summary>
        [Description("Determines whether to reload data each time the module is asked for a result.")]
        public bool Reload
        {
            get { return reload; }
            set { reload = value; }
        }

        /// <summary>
        /// Gets or sets whether triangle winding order is reversed when parsing faces.
        /// </summary>
        public bool FlipNormals
        {
            get { return flipNormals; }
            set { flipNormals = value; }
        }

        /// <summary>
        /// Gets or sets whether shared data arrays are reused across loads.
        /// </summary>
        public bool SetDataSame
        {
            get { return setDataSame; }
            set { setDataSame = value; }
        }

        /// <summary>
        /// Gets or sets the cell identifier of triangles in the output <see cref="TriangleMesh"/>.
        /// </summary>
        [Description("Sets the identifier for the triangle cells in the output TriangleMesh.")]
        public string TrianglesCellName
        {
            get { return trianglesCellName; }
            set
            {
                if (value == "")
                    throw new Exception("Cell identifier of triangle in the ObjLoader module cannot be an empty string.");
                this.trianglesCellName = value;
            }
        }

        /// <summary>
        /// Gets or sets whether vertex normal records are considered when parsing.
        /// </summary>
        public bool LoadNormals
        {
            get { return loadNormals; }
            set { loadNormals = value; }
        }

        /// <summary>
        /// Gets or sets the default input OBJ file path.
        /// </summary>
        [Description("File to load data from in Wavefront .obj format.")]
        public string FileName
        {
            get { return fileName; }
            set
            {
                if (value == "")
                    throw new Exception("FileName property cannot be set to an empty string!");
                fileName = value;
            }
        }

        /// <summary>
        /// Gets or sets whether texture coordinates are considered when parsing.
        /// </summary>
        public bool LoadTextureCoordinates
        {
            get { return loadTextureCoordinates; }
            set { loadTextureCoordinates = value; }
        }

        // --- PUBLIC API ---

        /// <summary>
        /// Loads a Wavefront OBJ file and constructs a <see cref="TriangleMesh"/>.
        /// Uses a two-pass scan: the first pass counts vertices and triangles, and the second pass populates arrays.
        /// </summary>
        /// <param name="fn">Absolute or relative path to the .obj file.</param>
        /// <returns>The loaded <see cref="TriangleMesh"/> containing vertices and triangles.</returns>
        public TriangleMesh Execute(string fn)
        {
            // First pass: count vertices and triangles (splitting 4-vertex quads into 2 triangles)
            int triangleCount = 0;
            int vertexCount = 0;

            using (StreamReader sr = OpenReader(fn))
            {
                string line = sr.ReadLine();
                while (line != null)
                {
                    line = line.Trim();

                    if (line.StartsWith("v ")) vertexCount++;
                    if (line.StartsWith("f ") || line.StartsWith("fo ") || line.StartsWith("f\t"))
                    {
                        triangleCount++;
                        if (line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length == 5)
                            triangleCount++;
                    }
                    line = sr.ReadLine();
                }
            }

            // Second pass: parse vertex coordinates and face index lists
            Point3D[] vertices = new Point3D[vertexCount];
            Triangle[] triangles = new Triangle[triangleCount];

            int vi = 0;
            int ti = 0;
            NumberFormatInfo nfi = new NumberFormatInfo
            {
                NumberDecimalSeparator = ".",
                NumberGroupSeparator = ","
            };

            using (StreamReader sr = OpenReader(fn))
            {
                string line = sr.ReadLine();
                while (line != null)
                {
                    line = line.Trim();

                    // Parse vertex position record ("v x y z")
                    if (line.StartsWith("v "))
                    {
                        string[] coords = line.Split(new char[] { ' ' }, 4, StringSplitOptions.RemoveEmptyEntries);
                        double c1 = double.Parse(coords[1], nfi);
                        double c2 = double.Parse(coords[2], nfi);
                        double c3 = double.Parse(coords[3], nfi);

                        vertices[vi++] = new Point3D(c1, c2, -c3);
                    }

                    // Parse face record ("f v1/vt1/vn1 v2/... v3/... [v4/...]")
                    if (line.StartsWith("f ") || line.StartsWith("fo ") || line.StartsWith("f\t"))
                    {
                        string[] indices = line.Split(new char[] { ' ', '\t' }, 5, StringSplitOptions.RemoveEmptyEntries);

                        int v1 = ParseFaceVertexIndex(indices[1]);
                        int v2 = ParseFaceVertexIndex(indices[2]);
                        int v3 = ParseFaceVertexIndex(indices[3]);

                        Triangle firstTri = flipNormals ? new Triangle(v1, v3, v2) : new Triangle(v1, v2, v3);

                        if (indices.Length == 4)
                        {
                            triangles[ti++] = firstTri;
                        }
                        else if (indices.Length == 5)
                        {
                            triangles[ti++] = firstTri;

                            int v4 = ParseFaceVertexIndex(indices[4]);
                            triangles[ti++] = flipNormals ? new Triangle(v1, v4, v3) : new Triangle(v1, v3, v4);
                        }
                    }

                    line = sr.ReadLine();
                }
            }

            output = new TriangleMesh
            {
                Points = vertices,
                Triangles = triangles
            };
            return output;
        }

        // --- PRIVATE HELPERS ---

        /// <summary>
        /// Opens a <see cref="StreamReader"/> for the given file path, wrapping missing-file errors.
        /// </summary>
        /// <param name="fn">Path to the file.</param>
        /// <returns>An open <see cref="StreamReader"/>.</returns>
        private static StreamReader OpenReader(string fn)
        {
            try
            {
                return new StreamReader(fn);
            }
            catch (FileNotFoundException fnfe)
            {
                throw new Exception(fnfe.Message);
            }
        }

        /// <summary>
        /// Extracts the zero-based vertex index from an OBJ face token such as "12", "12/3", or "12/3/4".
        /// </summary>
        /// <param name="token">Face vertex token.</param>
        /// <returns>Zero-based vertex index.</returns>
        private static int ParseFaceVertexIndex(string token)
        {
            string[] parts = token.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            return int.Parse(parts[0]) - 1;
        }
    }
}
