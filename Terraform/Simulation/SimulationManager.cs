using Terraform.Config;
using Terraform.Interfaces;
using Terraform.Voxels;

namespace Terraform.Simulation;

/// <summary>
/// Top-level owner of the simulation: VoxelWorld, ChunkScheduler, PhysicsEngine.
/// Drives fixed-step updates and exposes the command queue to other systems.
/// </summary>
public sealed class SimulationManager : ISimMetrics
{
    private const int MaxCatchUpStepsPerFrame = 4;

    public VoxelWorld     World     { get; }
    public ChunkScheduler Scheduler { get; }
    public PhysicsEngine  Physics   { get; }

    private float _accumulator;
    private readonly float _tickDt = 1f / SimConfig.SimHz;
    private readonly Queue<ScheduledSimCommand> _scheduledCommands = new();
    private long _lastScheduledCommandTick = -1;

    // ── ISimMetrics ───────────────────────────────────────────────────────────
    public long Tick        => Physics.Tick;
    public int  TotalChunks => SimConfig.WorldChunksX * SimConfig.WorldChunksY * SimConfig.WorldChunksZ;
    public int  AwakeChunks => World.AwakeChunkCount();
    public int  DirtyChunks => World.DirtyChunkCount();

    public int ActiveVoxelCount
    {
        get
        {
            int count = 0;
            foreach (var chunk in World.AllChunks())
            {
                if (!chunk.IsAwake) continue;
                foreach (ref var v in chunk.Current.AsSpan())
                    if (v.Type != MaterialType.Air && !v.IsSettled)
                        count++;
            }
            return count;
        }
    }

    public CommandLog CommandLog { get; }
    public int ScheduledCommandCount => _scheduledCommands.Count;
    public bool HasScheduledCommands => _scheduledCommands.Count > 0;
    public long LastScheduledCommandTick => _lastScheduledCommandTick;

    public SimulationManager()
    {
        World     = new VoxelWorld();
        Scheduler = new ChunkScheduler(World);
        Physics   = new PhysicsEngine(World, Scheduler);

        CommandLog   = new CommandLog();
        Physics.Log  = CommandLog;
    }

    /// <summary>Export the current command log to JSON for replay or analysis.</summary>
    public void ExportReplay(string path) => CommandLog.ExportJson(path);

    public void LoadScheduledCommands(IEnumerable<ScheduledSimCommand> commands)
    {
        _scheduledCommands.Clear();
        _lastScheduledCommandTick = -1;

        foreach (var scheduled in commands.OrderBy(command => command.Tick))
        {
            _scheduledCommands.Enqueue(scheduled);
            _lastScheduledCommandTick = scheduled.Tick;
        }
    }

    public void ClearScheduledCommands()
    {
        _scheduledCommands.Clear();
        _lastScheduledCommandTick = -1;
    }

    public void StepFixedTicks(int ticks)
    {
        if (ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(ticks), "Tick count must be non-negative.");

        for (int i = 0; i < ticks; i++)
        {
            PumpScheduledCommandsForCurrentTick();
            Physics.Tick_(_tickDt);
        }
    }

    /// <summary>
    /// Called each render frame with elapsed real time.
    /// Runs as many fixed ticks as have accumulated.
    /// </summary>
    public void Update(float elapsedSeconds)
    {
        _accumulator += elapsedSeconds;
        float maxAccumulatedTime = _tickDt * MaxCatchUpStepsPerFrame;
        if (_accumulator > maxAccumulatedTime)
            _accumulator = maxAccumulatedTime;

        while (_accumulator >= _tickDt)
        {
            PumpScheduledCommandsForCurrentTick();
            Physics.Tick_(_tickDt);
            _accumulator -= _tickDt;
        }
    }

    public void EnqueueCommand(SimCommand cmd) => Physics.EnqueueCommand(cmd);

    private void PumpScheduledCommandsForCurrentTick()
    {
        while (_scheduledCommands.Count > 0 && _scheduledCommands.Peek().Tick <= Physics.Tick)
            EnqueueCommand(_scheduledCommands.Dequeue().Command);
    }
}
