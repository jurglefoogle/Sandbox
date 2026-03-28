using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraform.Config;
using Terraform.Simulation;
using Terraform.Rendering;
using Terraform.Input;
using Terraform.World;
using Terraform.UI;
using Terraform.Scenarios;

namespace Terraform;

public class Game1 : Game
{
    public sealed record LiveValidationOptions(int WarmupFrames, int SampleFrames);

    // ── Services ──────────────────────────────────────────────────────────────
    private readonly GraphicsDeviceManager _graphics;
    private readonly LiveValidationOptions? _liveValidation;
    private readonly string? _replayPath;
    private SpriteBatch _spriteBatch = null!;

    private SimulationManager  _sim    = null!;
    private Camera             _camera = null!;
    private DebugVoxelRenderer _renderer = null!;
    private MeshRenderer       _meshRenderer = null!;
    private bool               _useSmoothRenderer = true;
    private bool               _hitEverSeen;
    private InputManager       _input  = null!;
    private ToolManager        _tools  = null!;
    private DebugOverlay       _debug        = null!;
    private ToolPalette?       _palette;
    private WireframeSphere    _hitIndicator = null!;

    // Timing.
    private readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();

    private volatile bool _scenarioRunning;

    // Regen flash overlay.
    private Texture2D _whitePixel = null!;
    private float     _regenFlashAlpha;
    private int       _validationFrameCount;
    private int       _validationSamples;
    private int       _validationMinAwakeChunks = int.MaxValue;
    private int       _validationMaxAwakeChunks;
    private float     _validationFrameMsTotal;
    private float     _validationSimMsTotal;
    private float     _validationAwakeChunksTotal;
    private float     _validationDirtyChunksTotal;
    private float     _validationMeshRebuildMsTotal;
    private bool      _validationReported;
    private bool      _replayMode;
    private long      _replayFinalTick;

    public Game1(LiveValidationOptions? liveValidation = null, string? replayPath = null)
    {
        _liveValidation = liveValidation;
        _replayPath = replayPath;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth  = 1920,
            PreferredBackBufferHeight = 1080,
            SynchronizeWithVerticalRetrace = true,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible        = true;
        IsFixedTimeStep       = false;
    }

    protected override void Initialize()
    {
        Window.Title = "TERRAFORM";
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);

        ReplayData? replayData = null;
        if (!string.IsNullOrWhiteSpace(_replayPath))
        {
            try
            {
                replayData = ReplayFile.Load(_replayPath);
                SimConfig.WorldSeed = replayData.WorldSeed;
                _replayFinalTick = replayData.Commands.Length > 0 ? replayData.Commands[^1].Tick : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Replay] Failed to load '{_replayPath}': {ex.Message}");
            }
        }

        // Simulation.
        _sim    = new SimulationManager();
        _camera = new Camera(_graphics);
        _input  = new InputManager();
        _tools  = new ToolManager(_camera, _sim);

        // Generate world.
        WorldGenerator.Generate(_sim.World, SimConfig.WorldSeed);
        // WorldGenerator writes to the Next buffer via VoxelWorld.Set().
        // Swap once so Current has the terrain before the first tick/render.
        foreach (var chunk in _sim.World.AllChunks())
            chunk.SwapBuffers();
        _sim.World.WakeAllChunks();

        // Renderers.
        _renderer     = new DebugVoxelRenderer(GraphicsDevice, _sim.World);
        _meshRenderer = new MeshRenderer(GraphicsDevice, _sim.World);

        // Try loading a font for debug overlay (optional).
        SpriteFont? font = null;
        try   { font = Content.Load<SpriteFont>("Fonts/DebugFont"); }
        catch { /* No content pipeline font yet — overlay text disabled */ }

        _debug   = new DebugOverlay(_spriteBatch, font, _sim);
        _palette = font is not null ? new ToolPalette(GraphicsDevice, _spriteBatch, font) : null;

        if (replayData is not null)
        {
            _sim.LoadScheduledCommands(replayData.Commands);
            _replayMode = true;
            _debug.ShowStatus($"Replay loaded: {Path.GetFileName(_replayPath)}", Color.CornflowerBlue);
            Console.WriteLine($"[Replay] Loaded {replayData.Commands.Length} commands from {_replayPath}");
        }

        _hitIndicator = new WireframeSphere(GraphicsDevice, SimConfig.InfluenceRadius);

        _whitePixel = new Texture2D(GraphicsDevice, 1, 1);
        _whitePixel.SetData(new[] { Color.White });
    }

    protected override void Update(GameTime gameTime)
    {
        _input.Poll();
        var snap = _input.Current!;

        if (snap.KeyDown(Keys.Escape))  Exit();
        if (snap.KeyPressed(Keys.F1))   DebugSettings.ShowControlsLegend = !DebugSettings.ShowControlsLegend;
        if (snap.KeyPressed(Keys.F2))   _useSmoothRenderer = !_useSmoothRenderer;
        if (snap.KeyPressed(Keys.F3))   DebugSettings.ShowDebugOverlay = !DebugSettings.ShowDebugOverlay;
        if (snap.KeyPressed(Keys.F4) && !_replayMode)   ExportReplay();
        if (snap.KeyPressed(Keys.F5) && !_replayMode)   RegenerateWorld();
        if (snap.KeyPressed(Keys.F8))   RunSandConeScenario();

        if (_regenFlashAlpha > 0f)
            _regenFlashAlpha = Math.Max(0f, _regenFlashAlpha - (float)gameTime.ElapsedGameTime.TotalSeconds / 0.3f);

        _camera.UpdateMatrices();
        if (_replayMode)
            _tools.UpdateViewOnly(snap);
        else
            _tools.Update(snap);

        double beforeSim = _sw.Elapsed.TotalMilliseconds;
        _sim.Update((float)gameTime.ElapsedGameTime.TotalSeconds);
        _debug.SimTimeMs   = (float)(_sw.Elapsed.TotalMilliseconds - beforeSim);
        _debug.FrameTimeMs = (float)gameTime.ElapsedGameTime.TotalMilliseconds;
        _debug.ActiveTool = _replayMode ? "Replay" : _tools.ActiveTool.ToString();
        _debug.IsReplayMode = _replayMode;
        _debug.ReplayPendingCommands = _sim.ScheduledCommandCount;
        _debug.HasHit     = _tools.HasHit;
        if (_tools.HasHit)
        {
            var hv = _sim.World.Get(_tools.HitVoxelX, _tools.HitVoxelY, _tools.HitVoxelZ);
            _debug.HitCoords     = $"({_tools.HitVoxelX},{_tools.HitVoxelY},{_tools.HitVoxelZ})";
            _debug.MaterialAtHit = hv.Type.ToString();
            _debug.MoistureAtHit = hv.Moisture;
        }

        if (_useSmoothRenderer)
        {
            _meshRenderer.ProcessRebuildQueue(_camera);
            _debug.MeshRebuildCount = _meshRenderer.MeshRebuiltThisFrame;
            _debug.MeshRebuildMs    = _meshRenderer.LastRebuildMs;
            _debug.MeshStats        = _meshRenderer.Stats;
        }
        else
        {
            _debug.MeshStats = default;
        }

        if (_replayMode && !_sim.HasScheduledCommands && _sim.Tick > _replayFinalTick)
        {
            _replayMode = false;
            _debug.ShowStatus("Replay complete", Color.CornflowerBlue);
            Console.WriteLine("[Replay] Playback complete. Returning to interactive mode.");
        }

        UpdateLiveValidation();

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(RenderPalette.SkyColor);

        if (_useSmoothRenderer)
        {
            _meshRenderer.DrawOpaque(_camera);
            _meshRenderer.DrawTransparent(_camera);
        }
        else
        {
            _renderer.Draw(_camera);
        }

        if (_tools.HasHit) _hitEverSeen = true;
        if (_hitEverSeen)
        {
            Vector3 spherePos = _tools.HasHit
                ? new Vector3(_tools.HitVoxelX + 0.5f, _tools.HitVoxelY + 0.5f, _tools.HitVoxelZ + 0.5f)
                : _tools.CurrentHitPoint;
            Color sphereColor = !_tools.HasHit    ? new Color(80, 80, 80, 100)        // dim grey — cursor misses
                : _tools.IsToolFiring             ? Color.White                        // bright — actively firing
                                                  : GetHitIndicatorColor(_tools.ActiveTool); // tool color — hovering
            _hitIndicator.Draw(_camera, spherePos, sphereColor);
        }

        _debug.Draw(_camera);
        _palette?.Draw(_tools.ActiveTool, GraphicsDevice.Viewport);

        if (_regenFlashAlpha > 0f)
        {
            var vp = GraphicsDevice.Viewport;
            _spriteBatch.Begin();
            _spriteBatch.Draw(_whitePixel, new Rectangle(0, 0, vp.Width, vp.Height), Color.White * _regenFlashAlpha);
            _spriteBatch.End();
        }

        base.Draw(gameTime);
    }

    private static Color GetHitIndicatorColor(ToolType tool)
    {
        return tool switch
        {
            ToolType.Water => new Color(58, 123, 213),
            ToolType.Sand => new Color(212, 180, 131),
            ToolType.Dirt => new Color(123, 85, 52),
            ToolType.Erase => new Color(220, 90, 90),
            _ => Color.White,
        };
    }

    private void UpdateLiveValidation()
    {
        if (_liveValidation is null || _validationReported)
            return;

        _validationFrameCount++;
        if (_validationFrameCount <= _liveValidation.WarmupFrames)
            return;

        _validationSamples++;
        _validationFrameMsTotal += _debug.FrameTimeMs;
        _validationSimMsTotal += _debug.SimTimeMs;
        _validationAwakeChunksTotal += _sim.AwakeChunks;
        _validationDirtyChunksTotal += _sim.DirtyChunks;
        _validationMeshRebuildMsTotal += _debug.MeshRebuildMs;
        _validationMinAwakeChunks = Math.Min(_validationMinAwakeChunks, _sim.AwakeChunks);
        _validationMaxAwakeChunks = Math.Max(_validationMaxAwakeChunks, _sim.AwakeChunks);

        if (_validationSamples < _liveValidation.SampleFrames)
            return;

        _validationReported = true;
        float avgFrameMs = _validationFrameMsTotal / _validationSamples;
        float avgSimMs = _validationSimMsTotal / _validationSamples;
        float avgAwakeChunks = _validationAwakeChunksTotal / _validationSamples;
        float avgDirtyChunks = _validationDirtyChunksTotal / _validationSamples;
        float avgMeshRebuildMs = _validationMeshRebuildMsTotal / _validationSamples;
        float avgFps = avgFrameMs > 0f ? 1000f / avgFrameMs : 0f;

        Console.WriteLine("[LiveValidation]");
        Console.WriteLine($"  Seed              : {SimConfig.WorldSeed}");
        Console.WriteLine($"  Warmup frames     : {_liveValidation.WarmupFrames}");
        Console.WriteLine($"  Sample frames     : {_validationSamples}");
        Console.WriteLine($"  Avg FPS           : {avgFps:F1}");
        Console.WriteLine($"  Avg frame ms      : {avgFrameMs:F2}");
        Console.WriteLine($"  Avg sim ms        : {avgSimMs:F2}");
        Console.WriteLine($"  Avg awake chunks  : {avgAwakeChunks:F2}");
        Console.WriteLine($"  Awake chunk range : {_validationMinAwakeChunks}..{_validationMaxAwakeChunks}");
        Console.WriteLine($"  Avg dirty chunks  : {avgDirtyChunks:F2}");
        Console.WriteLine($"  Avg mesh rebuild ms : {avgMeshRebuildMs:F2}");

        Exit();
    }

    private void RunSandConeScenario()
    {
        if (_scenarioRunning) { System.Console.WriteLine("[SandCone] Already running — ignored."); return; }
        _scenarioRunning = true;
        System.Console.WriteLine("[SandCone] Starting on background thread...");
        Task.Run(() =>
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var result = SandConeScenario.Run();
                sw.Stop();
                System.Console.WriteLine(result.ToString());
                System.Console.WriteLine($"[SandCone] Completed in {sw.ElapsedMilliseconds} ms");
            }
            finally { _scenarioRunning = false; }
        });
    }

    private void RegenerateWorld()
    {
        SimConfig.WorldSeed = Environment.TickCount;
        _sim.CommandLog.Clear();
        _sim.ClearScheduledCommands();
        _replayMode = false;
        _replayFinalTick = 0;
        _sim.World.Clear();
        WorldGenerator.Generate(_sim.World, SimConfig.WorldSeed);
        foreach (var chunk in _sim.World.AllChunks())
            chunk.SwapBuffers();
        _sim.World.WakeAllChunks();
        _camera.Reset();
        _regenFlashAlpha = 1f;
    }

    private void ExportReplay()
    {
        string filename = $"replay_{DateTime.Now:yyyyMMdd_HHmmss}.json";
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, filename);
        try
        {
            _sim.ExportReplay(path);
            Console.WriteLine($"[Terraform] Replay exported: {path}  ({_sim.CommandLog.Count} commands)");
            _debug.ShowStatus($"Replay saved: {filename}", Microsoft.Xna.Framework.Color.LimeGreen);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Terraform] Replay export failed: {ex.Message}");
            _debug.ShowStatus("Replay export failed", Microsoft.Xna.Framework.Color.OrangeRed);
        }
    }

    protected override void UnloadContent()
    {
        _palette?.Dispose();
        _hitIndicator.Dispose();
        _whitePixel.Dispose();
        _meshRenderer.Dispose();
        _renderer.Dispose();
        base.UnloadContent();
    }
}
