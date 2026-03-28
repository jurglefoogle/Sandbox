using Microsoft.Xna.Framework;
using Terraform.Input;
using Terraform.Voxels;

namespace Terraform.Interfaces;

/// <summary>
/// Read-only view of the current tool selection and raycast result.
/// Posted by Gamma; consumed by Beta (influence sphere) and HUD.
/// </summary>
public interface IToolState
{
    /// <summary>True when the cursor ray is hitting terrain this frame.</summary>
    bool HasHit { get; }

    /// <summary>World-space surface intersection point. Valid only when HasHit is true.</summary>
    Vector3 CurrentHitPoint { get; }

    /// <summary>Radius of the active tool's influence sphere.</summary>
    float CurrentToolRadius { get; }

    /// <summary>The currently selected tool type.</summary>
    ToolType ActiveTool { get; }

    /// <summary>Full raycast result for this frame. Check HasHit before reading voxel fields.</summary>
    RaycastHit LastHit { get; }

    /// <summary>Material type under the cursor. Valid only when HasHit is true.</summary>
    MaterialType MaterialAtHit { get; }
}
