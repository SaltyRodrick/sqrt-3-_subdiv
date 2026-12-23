#version 440 core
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
