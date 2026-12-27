using OpenTK.Mathematics;

namespace FCAD3DViewer.Rendering;

public enum LightingPreset
{
    Studio = 0,
    Dramatic = 1,
    WarmSunset = 2,
    CoolCad = 3,
    NeonRim = 4,
    Headlamp = 5
}

public sealed class LightingSettings
{
    public LightingPreset Preset { get; private set; } = LightingPreset.Studio;

    /// <summary>Key light horizontal angle in degrees (0-360).</summary>
    public float AzimuthDegrees { get; set; } = 40f;

    /// <summary>Key light vertical elevation angle in degrees (-60 to 90).</summary>
    public float ElevationDegrees { get; set; } = 38f;

    /// <summary>Overall light intensity multiplier (0.2 - 2.2).</summary>
    public float Brightness { get; set; } = 1.0f;

    /// <summary>Ambient / fill strength multiplier (0.0 - 1.5).</summary>
    public float AmbientStrength { get; set; } = 1.0f;

    /// <summary>Specular highlight intensity (0.0 - 1.5).</summary>
    public float Specular { get; set; } = 0.28f;

    /// <summary>Specular shininess exponent.</summary>
    public float Shininess { get; set; } = 42f;

    /// <summary>When true, lights orbit with the camera; when false, lights stay fixed in world space.</summary>
    public bool LockToCamera { get; set; } = true;

    public Vector3 KeyColor { get; set; } = new(0.78f, 0.77f, 0.75f);
    public Vector3 FillColor { get; set; } = new(0.22f, 0.28f, 0.36f);
    public Vector3 RimColor { get; set; } = new(0.20f, 0.22f, 0.28f);
    public Vector3 AmbientSky { get; set; } = new(0.28f, 0.30f, 0.35f);
    public Vector3 AmbientGround { get; set; } = new(0.14f, 0.15f, 0.18f);

    public static string GetPresetDisplayName(LightingPreset preset) => preset switch
    {
        LightingPreset.Studio => "Studio",
        LightingPreset.Dramatic => "Dramatic",
        LightingPreset.WarmSunset => "Warm Sunset",
        LightingPreset.CoolCad => "Cool CAD",
        LightingPreset.NeonRim => "Neon Rim",
        LightingPreset.Headlamp => "Headlamp",
        _ => "Studio"
    };

    public void ApplyPreset(LightingPreset preset)
    {
        Preset = preset;
        switch (preset)
        {
            case LightingPreset.Studio:
                AzimuthDegrees = 40f;
                ElevationDegrees = 38f;
                Brightness = 1.0f;
                AmbientStrength = 1.0f;
                Specular = 0.28f;
                Shininess = 42f;
                LockToCamera = true;
                KeyColor = new(0.78f, 0.77f, 0.75f);
                FillColor = new(0.22f, 0.28f, 0.36f);
                RimColor = new(0.20f, 0.22f, 0.28f);
                AmbientSky = new(0.28f, 0.30f, 0.35f);
                AmbientGround = new(0.14f, 0.15f, 0.18f);
                break;

            case LightingPreset.Dramatic:
                AzimuthDegrees = 58f;
                ElevationDegrees = 48f;
                Brightness = 1.15f;
                AmbientStrength = 0.35f;
                Specular = 0.62f;
                Shininess = 72f;
                LockToCamera = true;
                KeyColor = new(1.05f, 0.98f, 0.90f);
                FillColor = new(0.08f, 0.12f, 0.20f);
                RimColor = new(0.42f, 0.54f, 0.72f);
                AmbientSky = new(0.14f, 0.16f, 0.22f);
                AmbientGround = new(0.04f, 0.04f, 0.06f);
                break;

            case LightingPreset.WarmSunset:
                AzimuthDegrees = 52f;
                ElevationDegrees = 22f;
                Brightness = 1.05f;
                AmbientStrength = 0.90f;
                Specular = 0.36f;
                Shininess = 48f;
                LockToCamera = true;
                KeyColor = new(1.02f, 0.72f, 0.48f);
                FillColor = new(0.24f, 0.30f, 0.52f);
                RimColor = new(0.48f, 0.32f, 0.58f);
                AmbientSky = new(0.30f, 0.24f, 0.36f);
                AmbientGround = new(0.16f, 0.11f, 0.10f);
                break;

            case LightingPreset.CoolCad:
                AzimuthDegrees = 35f;
                ElevationDegrees = 45f;
                Brightness = 1.0f;
                AmbientStrength = 1.25f;
                Specular = 0.08f;
                Shininess = 18f;
                LockToCamera = true;
                KeyColor = new(0.70f, 0.75f, 0.82f);
                FillColor = new(0.32f, 0.36f, 0.42f);
                RimColor = new(0.18f, 0.22f, 0.26f);
                AmbientSky = new(0.32f, 0.35f, 0.40f);
                AmbientGround = new(0.20f, 0.22f, 0.26f);
                break;

            case LightingPreset.NeonRim:
                AzimuthDegrees = 72f;
                ElevationDegrees = 28f;
                Brightness = 1.15f;
                AmbientStrength = 0.45f;
                Specular = 0.72f;
                Shininess = 64f;
                LockToCamera = true;
                KeyColor = new(0.24f, 0.88f, 1.00f);
                FillColor = new(0.86f, 0.20f, 0.76f);
                RimColor = new(0.30f, 0.62f, 1.00f);
                AmbientSky = new(0.10f, 0.14f, 0.22f);
                AmbientGround = new(0.08f, 0.06f, 0.14f);
                break;

            case LightingPreset.Headlamp:
                AzimuthDegrees = 0f;
                ElevationDegrees = 6f;
                Brightness = 1.05f;
                AmbientStrength = 0.70f;
                Specular = 0.22f;
                Shininess = 32f;
                LockToCamera = true;
                KeyColor = new(0.95f, 0.96f, 0.98f);
                FillColor = new(0.14f, 0.16f, 0.20f);
                RimColor = new(0.12f, 0.14f, 0.18f);
                AmbientSky = new(0.22f, 0.24f, 0.28f);
                AmbientGround = new(0.12f, 0.13f, 0.16f);
                break;
        }
    }

    public void ComputeLightDirections(
        OrbitCamera camera,
        out Vector3 keyDir,
        out Vector3 fillDir,
        out Vector3 rimDir,
        out Vector3 upDir)
    {
        float az = MathHelper.DegreesToRadians(AzimuthDegrees);
        float el = MathHelper.DegreesToRadians(ElevationDegrees);

        float cosEl = MathF.Cos(el);
        float sinEl = MathF.Sin(el);
        float sinAz = MathF.Sin(az);
        float cosAz = MathF.Cos(az);

        if (LockToCamera)
        {
            camera.GetBasis(out var right, out var up, out var forward);
            Vector3 toCam = -forward; // points from target toward camera
            upDir = up;

            // Key light positioned at (Azimuth, Elevation) relative to camera view
            keyDir = Vector3.Normalize(toCam * (cosEl * cosAz) + right * (cosEl * sinAz) + up * sinEl);

            // Fill light opposite side, lower elevation
            float fillAz = az - MathHelper.DegreesToRadians(115f);
            float fillEl = MathHelper.DegreesToRadians(14f);
            fillDir = Vector3.Normalize(
                toCam * (MathF.Cos(fillEl) * MathF.Cos(fillAz)) +
                right * (MathF.Cos(fillEl) * MathF.Sin(fillAz)) +
                up * MathF.Sin(fillEl));

            // Rim light from behind & above
            rimDir = Vector3.Normalize(-toCam * 0.62f + up * 0.78f);
        }
        else
        {
            upDir = camera.GetWorldUp();
            if (camera.IsZUp)
            {
                keyDir = Vector3.Normalize(new Vector3(cosEl * sinAz, -cosEl * cosAz, sinEl));
                float fillAz = az - MathHelper.DegreesToRadians(115f);
                fillDir = Vector3.Normalize(new Vector3(MathF.Sin(fillAz), -MathF.Cos(fillAz), 0.25f));
                rimDir = Vector3.Normalize(new Vector3(-cosEl * sinAz, cosEl * cosAz, 0.75f));
            }
            else
            {
                keyDir = Vector3.Normalize(new Vector3(cosEl * sinAz, sinEl, cosEl * cosAz));
                float fillAz = az - MathHelper.DegreesToRadians(115f);
                fillDir = Vector3.Normalize(new Vector3(MathF.Sin(fillAz), 0.25f, MathF.Cos(fillAz)));
                rimDir = Vector3.Normalize(new Vector3(-cosEl * sinAz, 0.75f, -cosEl * cosAz));
            }
        }
    }
}
