using System;
using OpenTK.Mathematics;

namespace OpenGLRenderer
{
    public enum CameraMode
    {
        Orbit,
        Free
    }

    /// <summary>
    /// Camera supporting two modes:
    /// - Orbit: orbits around the mesh center (LMB drag + wheel zoom).
    /// - Free: flies freely through space with WSAD and rotates look direction with RMB drag.
    /// </summary>
    public sealed class OrbitCamera
    {
        private Vector3 _modelCenter = Vector3.Zero;
        private float _boundingRadius = 1.0f;

        // Orbit state
        public Vector3 Target { get; set; } = Vector3.Zero;
        public float Distance { get; set; } = 3.0f;
        public float Yaw { get; set; } = 0.6f;
        public float Pitch { get; set; } = 0.35f;

        // Free-fly state
        private Vector3 _freePosition = new Vector3(0f, 0f, 3f);
        private float _freeYaw = -MathF.PI * 0.5f; // looking along -Z when 0 offset
        private float _freePitch = 0f;

        public CameraMode Mode { get; private set; } = CameraMode.Orbit;
        public float FovYDegrees { get; set; } = 45.0f;

        public void FrameBounds(Vector3 center, float diagonal)
        {
            _modelCenter = center;
            _boundingRadius = Math.Max(diagonal * 0.5f, 1e-3f);
            float fovRad = MathHelper.DegreesToRadians(FovYDegrees);

            Target = center;
            Distance = (_boundingRadius / MathF.Sin(fovRad * 0.5f)) * 0.78f;
            Yaw = 0.6f;
            Pitch = 0.35f;

            SyncFreeFromOrbit();
        }

        public void SetMode(CameraMode newMode)
        {
            if (newMode == Mode) return;

            if (newMode == CameraMode.Free)
            {
                SyncFreeFromOrbit();
            }
            else
            {
                SyncOrbitFromFree();
            }

            Mode = newMode;
        }

        private void SyncFreeFromOrbit()
        {
            _freePosition = GetOrbitPosition();
            Vector3 forward = Vector3.Normalize(Target - _freePosition);
            _freePitch = MathF.Asin(Math.Clamp(forward.Y, -0.999f, 0.999f));
            _freeYaw = MathF.Atan2(forward.X, forward.Z);
        }

        private void SyncOrbitFromFree()
        {
            Target = _modelCenter;
            Vector3 offset = _freePosition - Target;
            float dist = offset.Length;
            float minDist = Math.Max(_boundingRadius * 0.05f, 1e-4f);
            float maxDist = Math.Max(_boundingRadius * 40.0f, 100.0f);

            if (dist < 1e-5f)
            {
                Distance = Math.Max(_boundingRadius * 2.0f, minDist);
                Yaw = 0.6f;
                Pitch = 0.35f;
                return;
            }

            Distance = Math.Clamp(dist, minDist, maxDist);
            Vector3 dir = offset / dist;
            float maxPitch = MathF.PI * 0.495f;
            Pitch = Math.Clamp(MathF.Asin(Math.Clamp(dir.Y, -1f, 1f)), -maxPitch, maxPitch);
            Yaw = MathF.Atan2(dir.X, dir.Z);
        }

        public void Orbit(float deltaX, float deltaY)
        {
            const float sensitivity = 0.008f;
            Yaw -= deltaX * sensitivity;
            Pitch += deltaY * sensitivity;

            float maxPitch = MathF.PI * 0.495f;
            Pitch = Math.Clamp(Pitch, -maxPitch, maxPitch);
        }

        public void Zoom(float wheelNotches)
        {
            float factor = MathF.Pow(0.88f, wheelNotches);
            Distance *= factor;

            float minDist = Math.Max(_boundingRadius * 0.05f, 1e-4f);
            float maxDist = Math.Max(_boundingRadius * 40.0f, 100.0f);
            Distance = Math.Clamp(Distance, minDist, maxDist);
        }

        public void FreeLook(float deltaX, float deltaY)
        {
            const float sensitivity = 0.006f;
            _freeYaw -= deltaX * sensitivity;
            _freePitch -= deltaY * sensitivity;

            float maxPitch = MathF.PI * 0.495f;
            _freePitch = Math.Clamp(_freePitch, -maxPitch, maxPitch);
        }

        public void MoveFree(float forwardInput, float rightInput, float deltaTimeSeconds)
        {
            GetBasis(out Vector3 forward, out Vector3 right, out _);
            Vector3 moveDir = forward * forwardInput + right * rightInput;
            if (moveDir.LengthSquared < 1e-6f) return;

            moveDir.Normalize();
            float speed = Math.Max(_boundingRadius * 1.8f, 0.25f);
            _freePosition += moveDir * (speed * deltaTimeSeconds);
        }

        private Vector3 GetOrbitPosition()
        {
            float cosPitch = MathF.Cos(Pitch);
            float sinPitch = MathF.Sin(Pitch);
            float cosYaw = MathF.Cos(Yaw);
            float sinYaw = MathF.Sin(Yaw);

            Vector3 offset = new Vector3(
                Distance * cosPitch * sinYaw,
                Distance * sinPitch,
                Distance * cosPitch * cosYaw);

            return Target + offset;
        }

        private Vector3 GetFreeForward()
        {
            float cosPitch = MathF.Cos(_freePitch);
            float sinPitch = MathF.Sin(_freePitch);
            float cosYaw = MathF.Cos(_freeYaw);
            float sinYaw = MathF.Sin(_freeYaw);

            return Vector3.Normalize(new Vector3(
                cosPitch * sinYaw,
                sinPitch,
                cosPitch * cosYaw));
        }

        public Vector3 GetPosition()
        {
            return (Mode == CameraMode.Orbit) ? GetOrbitPosition() : _freePosition;
        }

        public void GetBasis(out Vector3 forward, out Vector3 right, out Vector3 up)
        {
            if (Mode == CameraMode.Orbit)
            {
                Vector3 eye = GetOrbitPosition();
                forward = Vector3.Normalize(Target - eye);
            }
            else
            {
                forward = GetFreeForward();
            }

            right = Vector3.Cross(forward, Vector3.UnitY);
            if (right.LengthSquared < 1e-6f)
                right = Vector3.UnitX;
            else
                right.Normalize();
            up = Vector3.Normalize(Vector3.Cross(right, forward));
        }

        public Matrix4 GetViewMatrix()
        {
            if (Mode == CameraMode.Orbit)
            {
                return Matrix4.LookAt(GetOrbitPosition(), Target, Vector3.UnitY);
            }
            else
            {
                Vector3 forward = GetFreeForward();
                return Matrix4.LookAt(_freePosition, _freePosition + forward, Vector3.UnitY);
            }
        }

        public Matrix4 GetProjectionMatrix(float aspect)
        {
            if (aspect < 1e-5f) aspect = 1f;
            float fovRad = MathHelper.DegreesToRadians(FovYDegrees);
            float refDist = (Mode == CameraMode.Orbit)
                ? Distance
                : Math.Max((_freePosition - _modelCenter).Length, _boundingRadius);

            // Keep near plane very tight relative to normalized model radius while preserving 24-bit depth precision
            float zNear = (Mode == CameraMode.Orbit)
                ? Math.Max(Math.Min(Distance * 0.002f, _boundingRadius * 0.002f), 1e-5f)
                : Math.Max(_boundingRadius * 0.001f, 1e-5f);
            float zFar = Math.Max(refDist + _boundingRadius * 12.0f, zNear * 20000.0f);
            return Matrix4.CreatePerspectiveFieldOfView(fovRad, aspect, zNear, zFar);
        }
    }
}
