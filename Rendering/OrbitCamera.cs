using OpenTK.Mathematics;

namespace FCAD3DViewer.Rendering;

public enum CameraPreset
{
    Isometric,
    Front,
    Back,
    Right,
    Left,
    Top,
    Bottom
}

public sealed class OrbitCamera
{
    public Vector3 Target { get; set; } = Vector3.Zero;
    public float Distance { get; set; } = 5f;
    public float Yaw { get; set; } = MathHelper.DegreesToRadians(45f);
    public float Pitch { get; set; } = MathHelper.DegreesToRadians(28f);
    public float FovDegrees { get; set; } = 42f;
    public bool IsOrthographic { get; set; }
    public bool IsZUp { get; set; }

    private Vector3 _defaultTarget = Vector3.Zero;
    private float _defaultDistance = 5f;
    private float _modelRadius = 1f;

    public float ModelRadius => _modelRadius;

    public void FrameBounds(System.Numerics.Vector3 min, System.Numerics.Vector3 max, bool isZUp)
    {
        IsZUp = isZUp;
        var c = (min + max) * 0.5f;
        var half = (max - min) * 0.5f;
        _modelRadius = MathF.Max(half.Length(), 1e-4f);

        _defaultTarget = new Vector3(c.X, c.Y, c.Z);
        float halfFov = MathHelper.DegreesToRadians(FovDegrees * 0.5f);
        _defaultDistance = (_modelRadius / MathF.Sin(halfFov)) * 1.15f;

        Target = _defaultTarget;
        Distance = _defaultDistance;
        SetPreset(CameraPreset.Isometric);
    }

    public void Reset()
    {
        Target = _defaultTarget;
        Distance = _defaultDistance;
        SetPreset(CameraPreset.Isometric);
    }

    public void SetPreset(CameraPreset preset)
    {
        Target = _defaultTarget;
        switch (preset)
        {
            case CameraPreset.Isometric:
                Yaw = MathHelper.DegreesToRadians(45f);
                Pitch = MathHelper.DegreesToRadians(28f);
                break;
            case CameraPreset.Front:
                Yaw = 0f;
                Pitch = 0f;
                break;
            case CameraPreset.Back:
                Yaw = MathHelper.Pi;
                Pitch = 0f;
                break;
            case CameraPreset.Right:
                Yaw = MathHelper.PiOver2;
                Pitch = 0f;
                break;
            case CameraPreset.Left:
                Yaw = -MathHelper.PiOver2;
                Pitch = 0f;
                break;
            case CameraPreset.Top:
                Yaw = 0f;
                Pitch = MathHelper.DegreesToRadians(89.5f);
                break;
            case CameraPreset.Bottom:
                Yaw = 0f;
                Pitch = MathHelper.DegreesToRadians(-89.5f);
                break;
        }
    }

    public void Orbit(float deltaX, float deltaY)
    {
        const float sensitivity = 0.0075f;
        Yaw -= deltaX * sensitivity;
        Pitch = Math.Clamp(Pitch + deltaY * sensitivity, -MathHelper.PiOver2 + 0.01f, MathHelper.PiOver2 - 0.01f);
    }

    public void Pan(float deltaX, float deltaY, int viewportWidth, int viewportHeight)
    {
        if (viewportHeight <= 0) return;
        float visibleHeight = IsOrthographic
            ? Distance * 0.85f
            : 2f * Distance * MathF.Tan(MathHelper.DegreesToRadians(FovDegrees * 0.5f));
        float unitsPerPixel = visibleHeight / viewportHeight;

        GetBasis(out var right, out var up, out _);
        Target -= right * (deltaX * unitsPerPixel);
        Target += up * (deltaY * unitsPerPixel);
    }

    public void Zoom(float wheelSteps)
    {
        float factor = MathF.Pow(0.88f, wheelSteps);
        Distance = Math.Clamp(Distance * factor, _modelRadius * 0.02f, _modelRadius * 100f);
    }

    public Vector3 GetPosition()
    {
        float cosP = MathF.Cos(Pitch);
        float sinP = MathF.Sin(Pitch);
        float sinY = MathF.Sin(Yaw);
        float cosY = MathF.Cos(Yaw);

        Vector3 offset = IsZUp
            ? new Vector3(cosP * sinY, -cosP * cosY, sinP) * Distance
            : new Vector3(cosP * sinY, sinP, cosP * cosY) * Distance;

        return Target + offset;
    }

    public Vector3 GetWorldUp() => IsZUp ? Vector3.UnitZ : Vector3.UnitY;

    public void GetBasis(out Vector3 right, out Vector3 up, out Vector3 forward)
    {
        var pos = GetPosition();
        forward = Vector3.Normalize(Target - pos);
        var worldUp = GetWorldUp();
        right = Vector3.Normalize(Vector3.Cross(forward, worldUp));
        up = Vector3.Cross(right, forward);
    }

    public Matrix4 GetViewMatrix()
    {
        return Matrix4.LookAt(GetPosition(), Target, GetWorldUp());
    }

    public Matrix4 GetProjectionMatrix(float aspect)
    {
        aspect = MathF.Max(aspect, 0.01f);
        float near = MathF.Max(_modelRadius * 0.001f, Distance * 0.001f);
        float far = MathF.Max(Distance * 20f + _modelRadius * 50f, 500f);

        if (IsOrthographic)
        {
            float halfH = Distance * 0.425f;
            float halfW = halfH * aspect;
            return Matrix4.CreateOrthographicOffCenter(-halfW, halfW, -halfH, halfH, -far, far);
        }

        return Matrix4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(FovDegrees), aspect, near, far);
    }

    /// <summary>
    /// Rotation-only view matrix for rendering the corner orientation gizmo.
    /// </summary>
    public Matrix4 GetGizmoViewMatrix()
    {
        var dir = Vector3.Normalize(GetPosition() - Target);
        return Matrix4.LookAt(dir * 2.6f, Vector3.Zero, GetWorldUp());
    }
}
