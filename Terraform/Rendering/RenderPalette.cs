using Microsoft.Xna.Framework;

namespace Terraform.Rendering;

/// <summary>
/// Shared render-side palette and lighting settings for the current art direction.
/// Keeps mesh and debug rendering visually aligned.
/// </summary>
public static class RenderPalette
{
    public static readonly Color SkyColor   = new(100, 149, 237);
    public static readonly Color DirtColor  = new(101, 67, 33);
    public static readonly Color GrassColor = new(86, 130, 3);
    public static readonly Color SandColor  = new(194, 178, 128);
    public static readonly Color WaterColor = new(30, 100, 200, 160);

    // Match the coordinator's lighting brief: sun from the upper-right.
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(1f, 2f, 1f));

    // Keep the foreground terrain readable while still fading the far world edge.
    public const float FogStart = 100f;
    public const float FogEnd   = 220f;
}
