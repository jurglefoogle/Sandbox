using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraform.Config;
using Terraform.Input.Tools;
using Terraform.Interfaces;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Input;

public enum ToolType { Dig = 0, Water = 1, Sand = 2, Dirt = 3, Erase = 4 }

/// <summary>
/// Manages the active tool, dispatches through per-tool behavior classes,
/// and drives camera orbit/pan/zoom.
/// Implements IToolState so Beta and HUD can read hit + tool data.
/// </summary>
public sealed class ToolManager : IToolState
{
    private readonly Rendering.Camera _camera;
    private readonly SimulationManager _sim;

    public ToolType ActiveTool { get; private set; } = ToolType.Dig;
    public float CurrentToolRadius { get; private set; } = SimConfig.InfluenceRadius;

    // IToolState - hit state updated each frame.
    public bool HasHit { get; private set; }
    public Vector3 CurrentHitPoint { get; private set; }
    public RaycastHit LastHit { get; private set; }
    public MaterialType MaterialAtHit => LastHit.MaterialAtHit;

    /// <summary>True when the player is holding LMB on a valid hit and the tool is firing.</summary>
    public bool IsToolFiring { get; private set; }

    // Legacy accessors for Game1 / DebugOverlay compatibility.
    public Vector3 HitWorld => CurrentHitPoint;
    public Vector3 HitNormal => LastHit.SurfaceNormal;
    public int HitVoxelX => LastHit.VoxelX;
    public int HitVoxelY => LastHit.VoxelY;
    public int HitVoxelZ => LastHit.VoxelZ;
    public float ToolRadius => CurrentToolRadius;

    private readonly IToolBehavior[] _tools;
    private bool _wasLeftDown;

    public ToolManager(Rendering.Camera camera, SimulationManager sim)
    {
        _camera = camera;
        _sim = sim;

        _tools = new IToolBehavior[(int)ToolType.Erase + 1];
        _tools[(int)ToolType.Dig] = new DigDisplaceTool();
        _tools[(int)ToolType.Water] = new WaterDropTool();
        _tools[(int)ToolType.Sand] = new SandDropTool();
        _tools[(int)ToolType.Dirt] = new DirtPaintTool();
        _tools[(int)ToolType.Erase] = new EraseTool();
    }

    public void Update(InputSnapshot input) => UpdateCore(input, allowToolUse: true, allowToolSwitching: true);

    /// <summary>
    /// Replay-safe update path. Camera movement and hover feedback stay live, but
    /// no player-authored tool commands or tool switches are accepted.
    /// </summary>
    public void UpdateViewOnly(InputSnapshot input) => UpdateCore(input, allowToolUse: false, allowToolSwitching: false);

    private void UpdateCore(InputSnapshot input, bool allowToolUse, bool allowToolSwitching)
    {
        if (allowToolSwitching)
        {
            if (input.KeyPressed(Keys.D1)) SwitchTool(ToolType.Dig);
            if (input.KeyPressed(Keys.D2)) SwitchTool(ToolType.Water);
            if (input.KeyPressed(Keys.D3)) SwitchTool(ToolType.Sand);
            if (input.KeyPressed(Keys.D4)) SwitchTool(ToolType.Dirt);
            if (input.KeyPressed(Keys.D5)) SwitchTool(ToolType.Erase);
            if (input.KeyPressed(Keys.W)) SwitchTool(ToolType.Water);
        }

        if (input.RightDown) _camera.Orbit(input.MouseDelta.X, input.MouseDelta.Y);
        if (input.MiddleDown) _camera.Pan(input.MouseDelta.X, input.MouseDelta.Y);
        if (input.ScrollDelta != 0) _camera.Zoom(input.ScrollDelta / 120f);
        if (input.KeyPressed(Keys.R)) _camera.Reset();

        var ray = _camera.ScreenPointToRay(input.MousePos);
        var hitInfo = Raycaster.Cast(ray, _sim.World, 150f);

        LastHit = hitInfo;
        HasHit = hitInfo.Hit;
        CurrentHitPoint = hitInfo.Hit ? hitInfo.WorldPos : CurrentHitPoint;

        bool leftDown = input.LeftDown;
        bool justPressed = leftDown && !_wasLeftDown;
        bool justReleased = !leftDown && _wasLeftDown;

        IsToolFiring = allowToolUse && HasHit && leftDown;

        if (allowToolUse && HasHit && leftDown)
        {
            var ctx = BuildContext(input);
            var behavior = _tools[(int)ActiveTool];

            if (justPressed)
                behavior.OnPress(ctx, Enqueue);

            behavior.Apply(ctx, Enqueue);

            Enqueue(new SimCommand
            {
                Type = SimCommandType.WakeSphere,
                X = HitVoxelX,
                Y = HitVoxelY,
                Z = HitVoxelZ,
                Radius = CurrentToolRadius + 2,
            });
        }

        if (justReleased || (!allowToolUse && _wasLeftDown))
            _tools[(int)ActiveTool].OnRelease();

        _wasLeftDown = allowToolUse && leftDown;
    }

    private void SwitchTool(ToolType next)
    {
        if (ActiveTool != next && _wasLeftDown)
            _tools[(int)ActiveTool].OnRelease();

        ActiveTool = next;
    }

    private ToolContext BuildContext(InputSnapshot input) => new(
        HitVoxelX, HitVoxelY, HitVoxelZ,
        LastHit.PrevX, LastHit.PrevY, LastHit.PrevZ,
        CurrentHitPoint,
        LastHit.SurfaceNormal,
        input.MouseDelta,
        CurrentToolRadius);

    private void Enqueue(SimCommand cmd) => _sim.EnqueueCommand(cmd);
}
