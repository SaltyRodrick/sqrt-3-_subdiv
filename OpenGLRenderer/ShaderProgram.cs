using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace OpenGLRenderer
{
    /// <summary>
    /// Compiles, links, and manages an OpenGL GLSL shader program via OpenTK.
    /// </summary>
    internal sealed class ShaderProgram : IDisposable
    {
        private readonly Dictionary<string, int> _uniformLocations = new Dictionary<string, int>();
        private int _programId;

        public int Handle => _programId;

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

        public const string MeshVertexShader = @"
#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;

out vec3 vWorldPos;
out vec3 vNormal;

void main()
{
    vec4 worldPos = uModel * vec4(aPos, 1.0);
    vWorldPos = worldPos.xyz;
    vNormal = mat3(uModel) * aNormal;
    gl_Position = uProjection * uView * worldPos;
}
";

        public const string MeshFragmentShader = @"
#version 330 core
in vec3 vWorldPos;
in vec3 vNormal;

uniform vec3 uCameraPos;
uniform vec3 uCameraRight;
uniform vec3 uCameraUp;
uniform vec4 uBaseColor;
uniform int uUseLighting;
uniform int uFlatShading;
uniform int uUseOverrideColor;
uniform vec4 uOverrideColor;

out vec4 FragColor;

void main()
{
    if (uUseOverrideColor != 0)
    {
        FragColor = uOverrideColor;
        return;
    }

    vec3 baseRgb = uBaseColor.rgb;
    float alpha = uBaseColor.a;

    if (uUseLighting == 0)
    {
        FragColor = vec4(baseRgb, alpha);
        return;
    }

    vec3 N;
    if (uFlatShading != 0)
    {
        vec3 dpdx = dFdx(vWorldPos);
        vec3 dpdy = dFdy(vWorldPos);
        float dScale = max(length(dpdx), length(dpdy));
        vec3 fn = (dScale > 0.0) ? cross(dpdx / dScale, dpdy / dScale) : vec3(0.0);
        float len = length(fn);
        if (len > 1e-5)
        {
            N = fn / len;
        }
        else
        {
            float vlen = length(vNormal);
            N = (vlen > 1e-7) ? (vNormal / vlen) : vec3(0.0, 1.0, 0.0);
        }
    }
    else
    {
        float len = length(vNormal);
        N = (len > 1e-7) ? (vNormal / len) : vec3(0.0, 1.0, 0.0);
    }

    vec3 toCam = uCameraPos - vWorldPos;
    float camDist = length(toCam);
    vec3 V = (camDist > 1e-7) ? (toCam / camDist) : vec3(0.0, 0.0, 1.0);
    if (dot(N, V) < 0.0)
        N = -N;

    // 3-point camera-relative studio lighting (balanced to avoid white clipping)
    vec3 L1 = normalize(V + 0.55 * uCameraRight + 0.65 * uCameraUp);
    vec3 L2 = normalize(V - 0.70 * uCameraRight + 0.25 * uCameraUp);
    vec3 L3 = normalize(-V + 0.35 * uCameraUp);

    float diff1 = max(dot(N, L1), 0.0);
    float diff2 = max(dot(N, L2), 0.0);
    float diff3 = max(dot(N, L3), 0.0);

    vec3 H1 = normalize(L1 + V);
    float spec1 = pow(max(dot(N, H1), 0.0), 48.0);

    vec3 ambient = baseRgb * 0.20;
    vec3 diffuse = baseRgb * (0.62 * diff1 + 0.20 * diff2 + 0.10 * diff3);
    vec3 specular = vec3(0.18) * spec1;

    vec3 color = ambient + diffuse + specular;
    FragColor = vec4(clamp(color, 0.0, 1.0), alpha);
}
";

        public const string LineVertexShader = @"
#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aColor;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;

out vec3 vColor;

void main()
{
    vColor = aColor;
    gl_Position = uProjection * uView * uModel * vec4(aPos, 1.0);
}
";

        public const string LineFragmentShader = @"
#version 330 core
in vec3 vColor;
out vec4 FragColor;

void main()
{
    FragColor = vec4(vColor, 1.0);
}
";
    }
}
