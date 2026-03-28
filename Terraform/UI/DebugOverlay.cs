using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraform.Interfaces;
using Terraform.Config;
using Terraform.Rendering;

namespace Terraform.UI;

/// <summary>
/// F3-toggle debug overlay displaying simulation and rendering counters.
/// F1-toggle controls legend.
/// Depends on ISimMetrics — no direct SimulationManager reference.
/// </summary>
public sealed class DebugOverlay
{
    private readonly SpriteBatch _sb;
    private readonly SpriteFont? _font;
    private readonly ISimMetrics _metrics;

    // Counters written each frame by other systems.
    public float  FrameTimeMs      { get; set; }
    public float  SimTimeMs        { get; set; }
    public float  MeshRebuildMs    { get; set; }
    public int    MeshRebuildCount { get; set; }
    public MeshRendererStats MeshStats { get; set; }
    public string ActiveTool       { get; set; } = string.Empty;
    public bool   IsReplayMode     { get; set; }
    public int    ReplayPendingCommands { get; set; }

    // Material probe — set by Game1 from IToolState + world read.
    public bool   HasHit           { get; set; }
    public string HitCoords        { get; set; } = string.Empty;
    public string MaterialAtHit    { get; set; } = string.Empty;
    public int    MoistureAtHit    { get; set; }

    // Throttled active-voxel count (updated every N frames).
    private int _activeVoxelCount;
    private int _framesSinceVoxelCount;
    private const int VoxelCountInterval = 15;

    // Transient status toast (replay export, errors).
    private string   _statusMessage = string.Empty;
    private Color    _statusColor;
    private DateTime _statusExpiry;
    private const float StatusDurationSeconds = 3f;
    private const float StatusFadeSeconds     = 0.5f;

    /// <summary>
    /// Show a timed status message on screen (independent of F3 overlay toggle).
    /// Replaces any currently displayed message.
    /// </summary>
    public void ShowStatus(string message, Color color)
    {
        _statusMessage = message;
        _statusColor   = color;
        _statusExpiry  = DateTime.Now.AddSeconds(StatusDurationSeconds);
    }

    // Legacy setter — keeps old callers compiling during transition.
    public string HitInfo { set => HasHit = value != "none"; }

    public DebugOverlay(SpriteBatch sb, SpriteFont? font, ISimMetrics metrics)
    {
        _sb      = sb;
        _font    = font;
        _metrics = metrics;
    }

    public void Draw(Rendering.Camera camera)
    {
        if (_font is null) return;

        if (DebugSettings.ShowDebugOverlay)
            DrawDebugOverlay(camera);

        if (DebugSettings.ShowControlsLegend)
            DrawControlsLegend(_font);

        if (_statusMessage.Length > 0)
            DrawStatusToast(_font);
    }

    private void DrawDebugOverlay(Rendering.Camera camera)
    {
        var font = _font;
        if (font is null) return;

        if (++_framesSinceVoxelCount >= VoxelCountInterval)
        {
            _activeVoxelCount      = _metrics.ActiveVoxelCount;
            _framesSinceVoxelCount = 0;
        }

        var lines = new[]
        {
            "TERRAFORM  |  F1 controls  F2 renderer  F3 overlay  F4 replay  F5 regen",
            $"FPS: {(FrameTimeMs > 0 ? 1000f / FrameTimeMs : 0f):F0}    Frame: {FrameTimeMs:F2} ms",
            $"Sim: {SimTimeMs:F2} ms    Tick: {_metrics.Tick}",
            $"Seed: {SimConfig.WorldSeed}",
            $"Awake chunks: {_metrics.AwakeChunks} / {_metrics.TotalChunks}    Dirty: {_metrics.DirtyChunks}",
            $"Active voxels: {_activeVoxelCount}",
            $"Mesh rebuilt: {MeshRebuildCount}  ({MeshRebuildMs:F2} ms)",
            $"Mesh queue: {MeshStats.QueueDepth}  Tris: {MeshStats.OpaqueTriangles + MeshStats.TransparentTriangles:N0}  GPU: {MeshStats.EstimatedGpuBytes / (1024f * 1024f):F2} MB",
            $"Draws: {MeshStats.OpaqueDrawCalls + MeshStats.TransparentDrawCalls}  Build CPU: {MeshStats.BuildCpuMs:F2} ms  Upload: {MeshStats.UploadMs:F2} ms",
            $"Cam  Az:{camera.Azimuth:F1}°  El:{camera.Elevation:F1}°  Dist:{camera.Distance:F1}",
            $"Tool: {ActiveTool}",
            HasHit
                ? $"Hit:  {HitCoords}    {MaterialAtHit}  moisture:{MoistureAtHit}"
                : "Hit:  none",
        };

        _sb.Begin();
        var pos = new Vector2(8, 8);
        foreach (var line in lines)
        {
            _sb.DrawString(font, line, pos + Vector2.One, Color.Black);
            _sb.DrawString(font, line, pos, Color.LimeGreen);
            pos.Y += font.LineSpacing + 2;
        }

        if (IsReplayMode)
            DrawReplayBadge(font);

        _sb.End();
    }

    private void DrawControlsLegend(SpriteFont font)
    {
        var lines = new[]
        {
            "[1] Dig  [2] Water  [3] Sand  [4] Dirt  [5] Erase",
            "[LMB] Use tool   [RMB] Orbit   [MMB] Pan   [Scroll] Zoom",
            "[R] Reset cam   [F1] Controls   [F2] Renderer   [F3] Overlay",
            "[F4] Replay   [F5] Regen   [ESC] Quit",
        };

        var   vp     = _sb.GraphicsDevice.Viewport;
        float lineH  = font.LineSpacing + 2;
        float totalH = lines.Length * lineH;
        var   pos    = new Vector2(8, vp.Height - totalH - 8);

        var dim = Color.White * 0.55f;
        _sb.Begin();
        foreach (var line in lines)
        {
            _sb.DrawString(font, line, pos + Vector2.One, Color.Black * 0.5f);
            _sb.DrawString(font, line, pos, dim);
            pos.Y += lineH;
        }
        _sb.End();
    }

    private void DrawStatusToast(SpriteFont font)
    {
        double remaining = (_statusExpiry - DateTime.Now).TotalSeconds;
        if (remaining <= 0) { _statusMessage = string.Empty; return; }

        float alpha = remaining < StatusFadeSeconds
            ? (float)(remaining / StatusFadeSeconds)
            : 1f;

        var  vp   = _sb.GraphicsDevice.Viewport;
        var  size = font.MeasureString(_statusMessage);
        var  pos  = new Vector2((vp.Width - size.X) * 0.5f, vp.Height * 0.75f);

        _sb.Begin();
        _sb.DrawString(font, _statusMessage, pos + Vector2.One, Color.Black   * alpha);
        _sb.DrawString(font, _statusMessage, pos,               _statusColor  * alpha);
        _sb.End();
    }

    private void DrawReplayBadge(SpriteFont font)
    {
        string text = ReplayPendingCommands > 0
            ? $"REPLAY  {ReplayPendingCommands} queued"
            : "REPLAY";

        var size = font.MeasureString(text);
        var vp = _sb.GraphicsDevice.Viewport;
        var pos = new Vector2(vp.Width - size.X - 16f, 12f);
        var color = new Color(255, 215, 90);

        _sb.DrawString(font, text, pos + Vector2.One, Color.Black);
        _sb.DrawString(font, text, pos, color);
    }
}
