using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Input.Tools;

/// <summary>Drops a single sand voxel above the hit surface each frame.</summary>
public sealed class SandDropTool : IToolBehavior
{
    public void Apply(ToolContext ctx, Action<SimCommand> enqueue)
    {
        enqueue(new SimCommand
        {
            Type   = SimCommandType.FillSphere,
            X      = ctx.HitX,
            Y      = ctx.HitY + 1,
            Z      = ctx.HitZ,
            Radius = 1,
            Voxel  = Voxel.Sand,
        });
    }
}
