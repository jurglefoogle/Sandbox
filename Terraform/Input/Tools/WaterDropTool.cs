using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Input.Tools;

/// <summary>
/// Water drop tool.
/// Spawns a sphere of water voxels above the hit point each frame the button is held.
/// Spawn position is clamped to world bounds (coordinator decision 2026-03-26).
/// </summary>
public sealed class WaterDropTool : IToolBehavior
{
    public void OnPress(ToolContext ctx, Action<SimCommand> enqueue) =>
        SpawnWater(ctx, enqueue);

    public void Apply(ToolContext ctx, Action<SimCommand> enqueue) =>
        SpawnWater(ctx, enqueue);

    private static void SpawnWater(ToolContext ctx, Action<SimCommand> enqueue)
    {
        int spawnY = Math.Clamp(ctx.HitY + 1, 0, SimConfig.WorldVoxelsY - 1);

        enqueue(new SimCommand
        {
            Type   = SimCommandType.FillSphere,
            X      = Math.Clamp(ctx.HitX, 0, SimConfig.WorldVoxelsX - 1),
            Y      = spawnY,
            Z      = Math.Clamp(ctx.HitZ, 0, SimConfig.WorldVoxelsZ - 1),
            Radius = SimConfig.WaterSpawnRadius,
            Voxel  = Voxel.Water,
        });
    }
}
