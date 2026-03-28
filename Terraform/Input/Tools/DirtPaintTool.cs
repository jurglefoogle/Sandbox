using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Input.Tools;

/// <summary>
/// Paints settled dirt into the air cell adjacent to the hit surface (PrevX/Y/Z).
/// Mirrors the other working paint tools by emitting while held.
/// </summary>
public sealed class DirtPaintTool : IToolBehavior
{
    public void OnPress(ToolContext ctx, Action<SimCommand> enqueue) =>
        PaintDirt(ctx, enqueue);

    public void Apply(ToolContext ctx, Action<SimCommand> enqueue) =>
        PaintDirt(ctx, enqueue);

    private static void PaintDirt(ToolContext ctx, Action<SimCommand> enqueue)
    {
        var dirt = Voxel.Dirt;
        dirt.IsSettled = true;

        enqueue(new SimCommand
        {
            Type   = SimCommandType.FillSphere,
            X      = Math.Clamp(ctx.PrevX, 0, Terraform.Config.SimConfig.WorldVoxelsX - 1),
            Y      = Math.Clamp(ctx.PrevY, 0, Terraform.Config.SimConfig.WorldVoxelsY - 1),
            Z      = Math.Clamp(ctx.PrevZ, 0, Terraform.Config.SimConfig.WorldVoxelsZ - 1),
            Radius = 1f,
            Voxel  = dirt,
        });
    }
}
