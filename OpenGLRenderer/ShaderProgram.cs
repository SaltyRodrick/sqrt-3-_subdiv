using System;
using System.Collections.Generic;
using System.IO;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace OpenGLRenderer
{
    /// <summary>
    /// GLSL shader program wrapper with cached uniform locations.
    /// </summary>
    internal sealed class ShaderProgram : IDisposable
    {
        // --- FIELDS & PROPERTIES ---

        private readonly Dictionary<string, int> _uniformLocations = new Dictionary<string, int>();
        private int _programId;

        public int Handle => _programId;

        // --- CONSTRUCTOR ---

        /// <summary>Compiles and links vertex and fragment GLSL sources.</summary>
        public ShaderProgram(string vertexSource, string fragmentSource)
        {
            int vs = CompileShader(ShaderType.VertexShader, vertexSource, "Vertex");
            int fs = 0;
            try
            {
                fs = CompileShader(ShaderType.FragmentShader, fragmentSource, "Fragment");

                _programId = GL.CreateProgram();
                GL.AttachShader(_programId, vs);
                GL.AttachShader(_programId, fs);
                GL.LinkProgram(_programId);

                GL.GetProgram(_programId, GetProgramParameterName.LinkStatus, out int status);
                if (status == 0)
                {
                    string log = GL.GetProgramInfoLog(_programId);
                    GL.DeleteProgram(_programId);
                    _programId = 0;
                    throw new InvalidOperationException($"GLSL program link error:\n{log}");
                }
            }
            finally
            {
                if (vs != 0) GL.DeleteShader(vs);
                if (fs != 0) GL.DeleteShader(fs);
            }
        }

        /// <summary>Loads vertex and fragment GLSL sources from disk and compiles the program.</summary>
        public static ShaderProgram LoadFromFiles(string vertexPath, string fragmentPath)
        {
            string fullVertexPath = Path.IsPathRooted(vertexPath)
                ? vertexPath
                : Path.Combine(AppContext.BaseDirectory, vertexPath);
            string fullFragmentPath = Path.IsPathRooted(fragmentPath)
                ? fragmentPath
                : Path.Combine(AppContext.BaseDirectory, fragmentPath);

            if (!File.Exists(fullVertexPath))
                throw new FileNotFoundException($"Vertex shader file not found: {fullVertexPath}", fullVertexPath);
            if (!File.Exists(fullFragmentPath))
                throw new FileNotFoundException($"Fragment shader file not found: {fullFragmentPath}", fullFragmentPath);

            return new ShaderProgram(File.ReadAllText(fullVertexPath), File.ReadAllText(fullFragmentPath));
        }

        // --- COMPILATION & UNIFORMS ---

        private static int CompileShader(ShaderType shaderType, string source, string label)
        {
            int shader = GL.CreateShader(shaderType);
            GL.ShaderSource(shader, source);
            GL.CompileShader(shader);

            GL.GetShader(shader, ShaderParameter.CompileStatus, out int status);
            if (status == 0)
            {
                string log = GL.GetShaderInfoLog(shader);
                GL.DeleteShader(shader);
                throw new InvalidOperationException($"{label} shader compilation error:\n{log}");
            }

            return shader;
        }

        public void Use() => GL.UseProgram(_programId);

        private int GetLocation(string name)
        {
            if (!_uniformLocations.TryGetValue(name, out int loc))
            {
                loc = GL.GetUniformLocation(_programId, name);
                _uniformLocations[name] = loc;
            }
            return loc;
        }

        public void SetInt(string name, int value)
        {
            int loc = GetLocation(name);
            if (loc >= 0) GL.Uniform1(loc, value);
        }

        public void SetVector3(string name, Vector3 v)
        {
            int loc = GetLocation(name);
            if (loc >= 0) GL.Uniform3(loc, v);
        }

        public void SetVector4(string name, float x, float y, float z, float w)
        {
            int loc = GetLocation(name);
            if (loc >= 0) GL.Uniform4(loc, x, y, z, w);
        }

        public void SetMatrix4(string name, Matrix4 m)
        {
            int loc = GetLocation(name);
            if (loc >= 0) GL.UniformMatrix4(loc, false, ref m);
        }

        public void Dispose()
        {
            if (_programId != 0)
            {
                GL.DeleteProgram(_programId);
                _programId = 0;
            }
        }
    }
}
