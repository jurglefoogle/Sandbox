using Microsoft.Xna.Framework;
using Terraform.Config;
using Terraform.Simulation;

namespace Terraform.Input.Tools;

/// <summary>
/// Dig / displace tool.
/// On press the finger position is anchored to the hit point so that dragging
/// applies a consistent force even as the cursor moves across the crater.
///
/// Coordinator decision (2026-03-26): dig is SOLID-ONLY — water voxels must be
/// skipped inside DisplaceSphere. Flagged for Alpha to add a SkipWater check in
/// PhysicsEngine.DisplaceSphere when they next touch that method.
/// </summary>
public sealed class DigDisplaceTool : IToolBehavior
{
    private Point3 _anchorVoxel;
    private bool    _fingerAnchored;

    public void OnPress(ToolContext ctx, Action<SimCommand> enqueue)
    {
        _anchorVoxel    = ClampToWorld(ctx.HitX, ctx.HitY, ctx.HitZ);
        _fingerAnchored = true;
    }

    public void OnRelease() => _fingerAnchored = false;

    public void Apply(ToolContext ctx, Action<SimCommand> enqueue)
    {
        var center = _fingerAnchored ? _anchorVoxel : ClampToWorld(ctx.HitX, ctx.HitY, ctx.HitZ);
        var force  = ComputeForce(ctx);

        enqueue(new SimCommand
        {
            Type          = SimCommandType.DisplaceSphere,
            X             = center.X,
            Y             = center.Y,
            Z             = center.Z,
            Radius        = ctx.ToolRadius,
            ForceDir      = force,
            ForceStrength = SimConfig.ForceStrength * SimConfig.TransferCoefficient,
        });
    }

    private static Vector3 ComputeForce(ToolContext ctx)
    {
        var force = ctx.SurfaceNormal != Vector3.Zero
            ? ctx.SurfaceNormal
            : new Vector3(0, 1, 0);

        force += new Vector3(0, 0.3f, 0);

        if (ctx.MouseDelta.X != 0 || ctx.MouseDelta.Y != 0)
        {
            var drag = Vector3.Normalize(new Vector3(ctx.MouseDelta.X, 0, ctx.MouseDelta.Y)) * 0.4f;
            force += drag;
        }

        return Vector3.Normalize(force);
    }

    private static Point3 ClampToWorld(int x, int y, int z) => new(
        Math.Clamp(x, 0, SimConfig.WorldVoxelsX - 1),
        Math.Clamp(y, 0, SimConfig.WorldVoxelsY - 1),
        Math.Clamp(z, 0, SimConfig.WorldVoxelsZ - 1));

    private readonly record struct Point3(int X, int Y, int Z);
}
