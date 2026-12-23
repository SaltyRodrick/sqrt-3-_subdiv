using System;
using OpenTK.Mathematics;

namespace OpenGLRenderer
{
    /// <summary>
    /// Supported camera interaction modes in the OpenGL viewport.
    /// </summary>
    public enum CameraMode
    {
        /// <summary>Spherical orbit around the model center.</summary>
        Orbit,
        /// <summary>Free-fly navigation using WSAD movement and RMB look.</summary>
        Free
    }

    /// <summary>
    /// Camera supporting two modes:
    /// - Orbit: orbits around the mesh center (LMB drag + wheel zoom).
    /// - Free: flies freely through space with WSAD and rotates look direction with RMB drag.
    /// </summary>
    public sealed class OrbitCamera
    {
        // --- FIELDS & PROPERTIES ---

        private Vector3 _modelCenter = Vector3.Zero;
        private float _boundingRadius = 1.0f;

        /// <summary>Target point orbited in <see cref="CameraMode.Orbit"/>.</summary>
        public Vector3 Target { get; set; } = Vector3.Zero;
        /// <summary>Orbit distance from <see cref="Target"/>.</summary>
        public float Distance { get; set; } = 3.0f;
        /// <summary>Orbit azimuth angle in radians.</summary>
        public float Yaw { get; set; } = 0.6f;
        /// <summary>Orbit elevation angle in radians.</summary>
        public float Pitch { get; set; } = 0.35f;

        // Free-fly state
        private Vector3 _freePosition = new Vector3(0f, 0f, 3f);
        private float _freeYaw = -MathF.PI * 0.5f;
        private float _freePitch = 0f;

        /// <summary>Gets the active camera navigation mode.</summary>
        public CameraMode Mode { get; private set; } = CameraMode.Orbit;
        /// <summary>Gets or sets the vertical field of view in degrees.</summary>
        public float FovYDegrees { get; set; } = 45.0f;

        // --- FRAMING & MODE SWITCHING ---

        /// <summary>
        /// Frames the camera around a bounding sphere centered at <paramref name="center"/> with diameter <paramref name="diagonal"/>.
        /// </summary>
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

        /// <summary>
        /// Switches between <see cref="CameraMode.Orbit"/> and <see cref="CameraMode.Free"/> while keeping the viewpoint continuous.
        /// </summary>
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

        /// <summary>Initializes free-fly position and orientation from the current orbit pose.</summary>
        private void SyncFreeFromOrbit()
        {
            _freePosition = GetOrbitPosition();
            Vector3 forward = Vector3.Normalize(Target - _freePosition);
            _freePitch = MathF.Asin(Math.Clamp(forward.Y, -0.999f, 0.999f));
            _freeYaw = MathF.Atan2(forward.X, forward.Z);
        }

        /// <summary>Recomputes orbit spherical coordinates around the model center from the current free-fly position.</summary>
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

        // --- CAMERA CONTROLS ---

        /// <summary>Rotates the orbit camera around <see cref="Target"/> from mouse drag deltas.</summary>
        public void Orbit(float deltaX, float deltaY)
        {
            const float sensitivity = 0.008f;
            Yaw -= deltaX * sensitivity;
            Pitch += deltaY * sensitivity;

            float maxPitch = MathF.PI * 0.495f;
            Pitch = Math.Clamp(Pitch, -maxPitch, maxPitch);
        }

        /// <summary>Zooms the orbit camera exponentially based on mouse wheel notches.</summary>
        public void Zoom(float wheelNotches)
        {
            float factor = MathF.Pow(0.88f, wheelNotches);
            Distance *= factor;

            float minDist = Math.Max(_boundingRadius * 0.05f, 1e-4f);
            float maxDist = Math.Max(_boundingRadius * 40.0f, 100.0f);
            Distance = Math.Clamp(Distance, minDist, maxDist);
        }

        /// <summary>Rotates the free-fly camera look direction from right-mouse drag deltas.</summary>
        public void FreeLook(float deltaX, float deltaY)
        {
            const float sensitivity = 0.006f;
            _freeYaw -= deltaX * sensitivity;
            _freePitch -= deltaY * sensitivity;

            float maxPitch = MathF.PI * 0.495f;
            _freePitch = Math.Clamp(_freePitch, -maxPitch, maxPitch);
        }

        /// <summary>Moves the free-fly camera along its forward and right axes scaled by <paramref name="deltaTimeSeconds"/>.</summary>
        public void MoveFree(float forwardInput, float rightInput, float deltaTimeSeconds)
        {
            GetBasis(out Vector3 forward, out Vector3 right, out _);
            Vector3 moveDir = forward * forwardInput + right * rightInput;
            if (moveDir.LengthSquared < 1e-6f) return;

            moveDir.Normalize();
            float speed = Math.Max(_boundingRadius * 1.8f, 0.25f);
            _freePosition += moveDir * (speed * deltaTimeSeconds);
        }

        // --- MATRICES & BASIS ---

        /// <summary>Computes the camera world position from orbit spherical coordinates.</summary>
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

        /// <summary>Computes the normalized forward direction vector for free-fly mode.</summary>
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

        /// <summary>Returns the current world-space eye position of the camera.</summary>
        public Vector3 GetPosition()
        {
            return (Mode == CameraMode.Orbit) ? GetOrbitPosition() : _freePosition;
        }

        /// <summary>Computes the orthonormal camera basis vectors (forward, right, up).</summary>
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

        /// <summary>Builds the OpenGL view matrix for the active camera mode.</summary>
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

        /// <summary>Builds the perspective projection matrix with tight near/far planes for the given viewport aspect ratio.</summary>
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
