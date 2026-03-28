using Terraform.Simulation;

namespace Terraform.Input.Tools;

/// <summary>
/// Contract for all tool implementations.
/// Receives a pre-validated hit each frame and emits SimCommands to the queue.
/// </summary>
public interface IToolBehavior
{
    /// <summary>
    /// Called each frame while the left button is held and a hit is active.
    /// Implementations emit commands via <paramref name="enqueue"/>.
    /// </summary>
    void Apply(ToolContext ctx, System.Action<SimCommand> enqueue);

    /// <summary>Called on the frame the left button is first pressed (before Apply).</summary>
    void OnPress(ToolContext ctx, System.Action<SimCommand> enqueue) { }

    /// <summary>Called on the frame the left button is released.</summary>
    void OnRelease() { }
}

/// <summary>
/// Snapshot of the current tool-use context passed to each behavior per frame.
/// </summary>
public readonly struct ToolContext
{
    public readonly int     HitX, HitY, HitZ;
    public readonly int     PrevX, PrevY, PrevZ;
    public readonly Microsoft.Xna.Framework.Vector3 HitWorld;
    public readonly Microsoft.Xna.Framework.Vector3 SurfaceNormal;
    public readonly Microsoft.Xna.Framework.Point   MouseDelta;
    public readonly float   ToolRadius;

    public ToolContext(
        int hitX, int hitY, int hitZ,
        int prevX, int prevY, int prevZ,
        Microsoft.Xna.Framework.Vector3 hitWorld,
        Microsoft.Xna.Framework.Vector3 surfaceNormal,
        Microsoft.Xna.Framework.Point mouseDelta,
        float toolRadius)
    {
        HitX = hitX; HitY = hitY; HitZ = hitZ;
        PrevX = prevX; PrevY = prevY; PrevZ = prevZ;
        HitWorld = hitWorld;
        SurfaceNormal = surfaceNormal;
        MouseDelta = mouseDelta;
        ToolRadius = toolRadius;
    }
}
