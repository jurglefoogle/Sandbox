using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Input.Tools;

/// <summary>Fills a sphere centred on the hit voxel with Air, removing all material.</summary>
public sealed class EraseTool : IToolBehavior
{
    public void Apply(ToolContext ctx, Action<SimCommand> enqueue)
    {
        enqueue(new SimCommand
        {
            Type   = SimCommandType.FillSphere,
            X      = ctx.HitX,
            Y      = ctx.HitY,
            Z      = ctx.HitZ,
            Radius = ctx.ToolRadius,
            Voxel  = Voxel.Air,
        });
    }
}
