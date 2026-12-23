using System;
using Framework;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace OpenGLRenderer
{
    /// <summary>
    /// GPU mesh buffers (VAO/VBO/EBO) and lazy normal-vector overlay for a <see cref="TriangleMesh"/>.
    /// </summary>
    internal sealed class GpuMesh : IDisposable
    {
        // --- CONSTANTS & FIELDS ---

        private const int FloatsPerVertex = 6;
        private const int StrideBytes = FloatsPerVertex * sizeof(float);

        private int _vao;
        private int _vbo;
        private int _ebo;

        private int _normalsVao;
        private int _normalsVbo;
        private int _normalsVertexCount;

        private float[] _positions;
        private float[] _normals;

        // --- PROPERTIES ---

        public int VertexCount { get; }
        public int TriangleCount { get; }
        public int IndexCount { get; }
        public Vector3 BoundsMin { get; }
        public Vector3 BoundsMax { get; }
        public Vector3 BoundsCenter { get; }
        public float BoundsDiagonal { get; }

        // --- CONSTRUCTOR ---

        /// <summary>Uploads mesh geometry to GPU buffers and computes bounding metrics.</summary>
        public GpuMesh(TriangleMesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));

            Point3D[] pts = mesh.points ?? Array.Empty<Point3D>();
            Triangle[] tris = mesh.triangles ?? Array.Empty<Triangle>();

            VertexCount = pts.Length;
            TriangleCount = tris.Length;
            IndexCount = tris.Length * 3;

            if (pts.Length > 0)
            {
                double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
                for (int i = 0; i < pts.Length; i++)
                {
                    double x = pts[i].X, y = pts[i].Y, z = pts[i].Z;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                }
                BoundsMin = new Vector3((float)minX, (float)minY, (float)minZ);
                BoundsMax = new Vector3((float)maxX, (float)maxY, (float)maxZ);
                BoundsCenter = (BoundsMin + BoundsMax) * 0.5f;
                BoundsDiagonal = Math.Max((BoundsMax - BoundsMin).Length, 1e-4f);
            }
            else
            {
                BoundsMin = Vector3.Zero;
                BoundsMax = Vector3.Zero;
                BoundsCenter = Vector3.Zero;
                BoundsDiagonal = 1.0f;
            }

            if (VertexCount == 0)
                return;

            Point3D[] srcNormals = (mesh.normals != null && mesh.normals.Length == pts.Length)
                ? mesh.normals
                : ComputeSmoothVertexNormals(pts, tris);

            _positions = new float[VertexCount * 3];
            _normals = new float[VertexCount * 3];

            float[] vertexData = new float[VertexCount * FloatsPerVertex];

            for (int i = 0; i < VertexCount; i++)
            {
                float px = (float)pts[i].X;
                float py = (float)pts[i].Y;
                float pz = (float)pts[i].Z;

                double nxD = srcNormals[i].X;
                double nyD = srcNormals[i].Y;
                double nzD = srcNormals[i].Z;
                double nLen = Math.Sqrt(nxD * nxD + nyD * nyD + nzD * nzD);
                float nx, ny, nz;
                if (nLen > 1e-8)
                {
                    nx = (float)(nxD / nLen);
                    ny = (float)(nyD / nLen);
                    nz = (float)(nzD / nLen);
                }
                else
                {
                    nx = 0f; ny = 1f; nz = 0f;
                }

                _positions[i * 3 + 0] = px;
                _positions[i * 3 + 1] = py;
                _positions[i * 3 + 2] = pz;

                _normals[i * 3 + 0] = nx;
                _normals[i * 3 + 1] = ny;
                _normals[i * 3 + 2] = nz;

                int o = i * FloatsPerVertex;
                vertexData[o + 0] = px;
                vertexData[o + 1] = py;
                vertexData[o + 2] = pz;
                vertexData[o + 3] = nx;
                vertexData[o + 4] = ny;
                vertexData[o + 5] = nz;
            }

            uint[] indices = new uint[IndexCount];
            int validIndices = 0;
            for (int i = 0; i < tris.Length; i++)
            {
                int v1 = tris[i].V1;
                int v2 = tris[i].V2;
                int v3 = tris[i].V3;
                if ((uint)v1 < (uint)VertexCount && (uint)v2 < (uint)VertexCount && (uint)v3 < (uint)VertexCount)
                {
                    indices[validIndices++] = (uint)v1;
                    indices[validIndices++] = (uint)v2;
                    indices[validIndices++] = (uint)v3;
                }
            }
            if (validIndices != indices.Length)
            {
                Array.Resize(ref indices, validIndices);
                IndexCount = validIndices;
            }

            _vao = GL.GenVertexArray();
            _vbo = GL.GenBuffer();
            _ebo = GL.GenBuffer();

            GL.BindVertexArray(_vao);

            GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            GL.BufferData(BufferTarget.ArrayBuffer, vertexData.Length * sizeof(float), vertexData, BufferUsageHint.StaticDraw);

            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), indices, BufferUsageHint.StaticDraw);

            // location 0: position (vec3)
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, StrideBytes, 0);

            // location 1: normal (vec3)
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, StrideBytes, 3 * sizeof(float));

            GL.BindVertexArray(0);
        }

        // --- NORMALS & DRAWING ---

        /// <summary>Fallback area-weighted vertex normals when the mesh provides none.</summary>
        private static Point3D[] ComputeSmoothVertexNormals(Point3D[] pts, Triangle[] tris)
        {
            double[] accX = new double[pts.Length];
            double[] accY = new double[pts.Length];
            double[] accZ = new double[pts.Length];

            for (int i = 0; i < tris.Length; i++)
            {
                int i1 = tris[i].V1, i2 = tris[i].V2, i3 = tris[i].V3;
                if ((uint)i1 >= (uint)pts.Length || (uint)i2 >= (uint)pts.Length || (uint)i3 >= (uint)pts.Length)
                    continue;

                Point3D p1 = pts[i1];
                Point3D p2 = pts[i2];
                Point3D p3 = pts[i3];

                double ux = p2.X - p1.X, uy = p2.Y - p1.Y, uz = p2.Z - p1.Z;
                double vx = p3.X - p1.X, vy = p3.Y - p1.Y, vz = p3.Z - p1.Z;

                double nx = uy * vz - uz * vy;
                double ny = uz * vx - ux * vz;
                double nz = ux * vy - uy * vx;

                accX[i1] += nx; accY[i1] += ny; accZ[i1] += nz;
                accX[i2] += nx; accY[i2] += ny; accZ[i2] += nz;
                accX[i3] += nx; accY[i3] += ny; accZ[i3] += nz;
            }

            Point3D[] normals = new Point3D[pts.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                double len = Math.Sqrt(accX[i] * accX[i] + accY[i] * accY[i] + accZ[i] * accZ[i]);
                if (len > 1e-12)
                    normals[i] = new Point3D(accX[i] / len, accY[i] / len, accZ[i] / len);
                else
                    normals[i] = new Point3D(0, 1, 0);
            }
            return normals;
        }

        public void DrawTriangles()
        {
            if (_vao == 0 || IndexCount == 0) return;
            GL.BindVertexArray(_vao);
            GL.DrawElements(PrimitiveType.Triangles, IndexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
            GL.BindVertexArray(0);
        }

        /// <summary>Draws vertex normal lines (built lazily on first use).</summary>
        public void DrawNormals()
        {
            if (VertexCount == 0) return;

            if (_normalsVao == 0)
                BuildNormalsBuffers();

            if (_normalsVao == 0 || _normalsVertexCount == 0) return;
            GL.BindVertexArray(_normalsVao);
            GL.DrawArrays(PrimitiveType.Lines, 0, _normalsVertexCount);
            GL.BindVertexArray(0);
        }

        /// <summary>Builds normal-vector line segments (subsampled for very large meshes).</summary>
        private void BuildNormalsBuffers()
        {
            if (_positions == null || _normals == null) return;

            float scale = BoundsDiagonal * 0.025f;
            int stride = Math.Max(1, VertexCount / 150000);
            int count = (VertexCount + stride - 1) / stride;
            _normalsVertexCount = count * 2;

            float[] lineData = new float[_normalsVertexCount * 6];
            int dst = 0;
            for (int i = 0; i < VertexCount; i += stride)
            {
                float px = _positions[i * 3 + 0];
                float py = _positions[i * 3 + 1];
                float pz = _positions[i * 3 + 2];

                float nx = _normals[i * 3 + 0];
                float ny = _normals[i * 3 + 1];
                float nz = _normals[i * 3 + 2];

                lineData[dst++] = px;
                lineData[dst++] = py;
                lineData[dst++] = pz;
                lineData[dst++] = 1.0f;
                lineData[dst++] = 0.72f;
                lineData[dst++] = 0.20f;

                lineData[dst++] = px + nx * scale;
                lineData[dst++] = py + ny * scale;
                lineData[dst++] = pz + nz * scale;
                lineData[dst++] = 0.25f;
                lineData[dst++] = 0.90f;
                lineData[dst++] = 1.0f;
            }

            _normalsVao = GL.GenVertexArray();
            _normalsVbo = GL.GenBuffer();

            GL.BindVertexArray(_normalsVao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, _normalsVbo);
            GL.BufferData(BufferTarget.ArrayBuffer, lineData.Length * sizeof(float), lineData, BufferUsageHint.StaticDraw);

            int lineStride = 6 * sizeof(float);
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, lineStride, 0);
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, lineStride, 3 * sizeof(float));

            GL.BindVertexArray(0);
        }

        public void Dispose()
        {
            if (_ebo != 0) { GL.DeleteBuffer(_ebo); _ebo = 0; }
            if (_vbo != 0) { GL.DeleteBuffer(_vbo); _vbo = 0; }
            if (_vao != 0) { GL.DeleteVertexArray(_vao); _vao = 0; }
            if (_normalsVbo != 0) { GL.DeleteBuffer(_normalsVbo); _normalsVbo = 0; }
            if (_normalsVao != 0) { GL.DeleteVertexArray(_normalsVao); _normalsVao = 0; }
            _positions = null;
            _normals = null;
        }
    }
}
