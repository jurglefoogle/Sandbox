using System.Diagnostics;
using Terraform.Voxels;
using Terraform.Voxels.Behaviors;
using Terraform.Config;

namespace Terraform.Simulation;

/// <summary>
/// Drives the per-tick simulation loop: dispatches material behaviors across active chunks,
/// and commits pending tool commands.
/// </summary>
public sealed class PhysicsEngine
{
    private readonly VoxelWorld     _world;
    private readonly ChunkScheduler _scheduler;

    private readonly IMaterialBehavior[] _behaviors;

    public long Tick { get; private set; }
    public PhysicsTickProfile LastProfile { get; private set; }

    // Pending commands queued by tools; consumed at start of each tick.
    private readonly Queue<SimCommand> _commandQueue = new();

    public PhysicsEngine(VoxelWorld world, ChunkScheduler scheduler)
    {
        _world     = world;
        _scheduler = scheduler;

        _behaviors = new IMaterialBehavior[(int)MaterialType.Water + 1];
        _behaviors[(int)MaterialType.Air]   = null!;
        _behaviors[(int)MaterialType.Dirt]  = new DirtBehavior();
        _behaviors[(int)MaterialType.Sand]  = new SandBehavior();
        _behaviors[(int)MaterialType.Water] = new WaterBehavior();
    }

    /// <summary>Optional command log; set by SimulationManager when enabled.</summary>
    public CommandLog? Log { get; set; }

    public void EnqueueCommand(SimCommand cmd)
    {
        if (SimConfig.EnableCommandLog)
            Log?.Record(Tick, cmd);
        _commandQueue.Enqueue(cmd);
    }

    /// <summary>Execute one fixed simulation tick.</summary>
    public void Tick_(float deltaSeconds)
    {
        long tickStart = Stopwatch.GetTimestamp();

        // 1. Process pending tool commands.
        long sectionStart = Stopwatch.GetTimestamp();
        while (_commandQueue.TryDequeue(out var cmd))
            ExecuteCommand(cmd);
        float commandMs = ElapsedMs(sectionStart);

        var ctx = new SimulationContext
        {
            Tick          = Tick,
            DeltaSeconds  = deltaSeconds,
            WorldSeed     = SimConfig.WorldSeed,
        };

        // 2. Get active chunks (bottom-to-top order via GetAwakeChunks).
        var activeChunks = _scheduler.GetAwakeChunks();

        // 3. Prepare next buffers — mark active first so cross-chunk border writes
        //    know not to duplicate into Current while this tick is in progress.
        sectionStart = Stopwatch.GetTimestamp();
        foreach (var chunk in activeChunks)
        {
            chunk.IsActiveThisTick = true;
            chunk.PrepareNextBuffer();
        }
        float prepareMs = ElapsedMs(sectionStart);

        bool evenTick = (Tick & 1) == 0;
        int voxelsScanned = 0;
        int candidateVoxels = 0;
        int unsettledVoxels = 0;

        sectionStart = Stopwatch.GetTimestamp();
        foreach (var chunk in activeChunks)
        {
            var coord  = chunk.ChunkCoord;
            int baseX  = coord.X * SimConfig.ChunkSize;
            int baseY  = coord.Y * SimConfig.ChunkSize;
            int baseZ  = coord.Z * SimConfig.ChunkSize;
            int size   = SimConfig.ChunkSize;
            var current = chunk.Current;

            // Bottom-up Y, alternating left-right on X/Z per tick.
            for (int ly = 0; ly < size; ly++)
            {
                int wy = baseY + ly;
                int yBase = ly * size;
                for (int lz_off = 0; lz_off < size; lz_off++)
                {
                    int lz = evenTick ? lz_off : (size - 1 - lz_off);
                    int wz = baseZ + lz;
                    int zBase = lz * size * size;
                    for (int lx_off = 0; lx_off < size; lx_off++)
                    {
                        int lx = evenTick ? lx_off : (size - 1 - lx_off);
                        int wx = baseX + lx;
                        voxelsScanned++;
                        var voxel = current[lx + yBase + zBase];
                        if (voxel.Type == MaterialType.Air || voxel.Updated) continue;
                        if (IsInertSettledVoxel(voxel)) continue;
                        candidateVoxels++;
                        if (!voxel.IsSettled)
                            unsettledVoxels++;
                        _behaviors[(int)voxel.Type]?.Update(wx, wy, wz, _world, ctx);
                    }
                }
            }
        }
        float scanMs = ElapsedMs(sectionStart);

        sectionStart = Stopwatch.GetTimestamp();
        ProcessPassiveGrass(deltaSeconds);
        float passiveGrassMs = ElapsedMs(sectionStart);

        // 4. Swap buffers for all active chunks; clear the active flag so that
        //    any subsequent (cross-tick) border writes go to both buffers.
        sectionStart = Stopwatch.GetTimestamp();
        foreach (var chunk in activeChunks)
        {
            chunk.SwapBuffers();
            chunk.IsActiveThisTick = false;
        }
        float swapMs = ElapsedMs(sectionStart);

        // 5. Evaluate sleep.
        sectionStart = Stopwatch.GetTimestamp();
        _scheduler.EvaluateSleep(deltaSeconds);
        float sleepMs = ElapsedMs(sectionStart);

        LastProfile = new PhysicsTickProfile(
            TotalMs: ElapsedMs(tickStart),
            CommandMs: commandMs,
            PrepareMs: prepareMs,
            ScanMs: scanMs,
            PassiveGrassMs: passiveGrassMs,
            SwapMs: swapMs,
            SleepMs: sleepMs,
            ActiveChunkCount: activeChunks.Count,
            VoxelsScanned: voxelsScanned,
            CandidateVoxels: candidateVoxels,
            UnsettledVoxels: unsettledVoxels);

        Tick++;
    }

    private void ProcessPassiveGrass(float deltaSeconds)
    {
        if ((Tick % SimConfig.GrassPassiveUpdateInterval) != 0)
            return;

        var ctx = new SimulationContext
        {
            Tick = Tick,
            DeltaSeconds = deltaSeconds,
            WorldSeed = SimConfig.WorldSeed,
            GrassSpreadAttempts = SimConfig.GrassPassiveUpdateInterval,
        };

        foreach (var chunk in _world.AllChunks())
        {
            if (chunk.IsAwake)
                continue;

            var coord = chunk.ChunkCoord;
            int baseX = coord.X * SimConfig.ChunkSize;
            int baseY = coord.Y * SimConfig.ChunkSize;
            int baseZ = coord.Z * SimConfig.ChunkSize;

            for (int index = 0; index < Chunk.VoxelCount; index++)
            {
                ref var voxel = ref chunk.Current[index];
                if (voxel.Type != MaterialType.Dirt || !voxel.HasGrass)
                    continue;

                var (lx, ly, lz) = Chunk.FromIndex(index);
                GrassBehavior.TrySpread(baseX + lx, baseY + ly, baseZ + lz, _world, ctx);
            }
        }
    }

    private void ExecuteCommand(SimCommand cmd)
    {
        switch (cmd.Type)
        {
            case SimCommandType.SetVoxel:
                _world.Set(cmd.X, cmd.Y, cmd.Z, cmd.Voxel);
                _world.Wake(cmd.X, cmd.Y, cmd.Z);
                break;

            case SimCommandType.WakeSphere:
                _scheduler.WakeSphere(
                    new Microsoft.Xna.Framework.Vector3(cmd.X, cmd.Y, cmd.Z),
                    cmd.Radius);
                break;

            case SimCommandType.FillSphere:
                FillSphere(cmd.X, cmd.Y, cmd.Z, cmd.Radius, cmd.Voxel);
                break;

            case SimCommandType.DisplaceSphere:
                DisplaceSphere(cmd.X, cmd.Y, cmd.Z, cmd.Radius, cmd.ForceDir, cmd.ForceStrength);
                break;
        }
    }

    /// <summary>
    /// For every non-Air voxel within <paramref name="radius"/>, attempts to move it one step
    /// in <paramref name="forceDir"/>.  The displacement axis is quantised to one of the 26
    /// grid neighbours so the move stays voxel-aligned.  Strength is attenuated with distance
    /// and a per-voxel rand gate so far voxels displace less reliably.
    /// </summary>
    private void DisplaceSphere(
        int cx, int cy, int cz,
        float radius, Microsoft.Xna.Framework.Vector3 forceDir, float forceStrength)
    {
        if (forceDir == Microsoft.Xna.Framework.Vector3.Zero) return;
        forceDir = Microsoft.Xna.Framework.Vector3.Normalize(forceDir);

        int r  = (int)Math.Ceiling(radius);
        float r2 = radius * radius;

        for (int dz = -r; dz <= r; dz++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            float dist2 = dx * dx + dy * dy + dz * dz;
            if (dist2 > r2) continue;

            int wx = cx + dx, wy = cy + dy, wz = cz + dz;
            var v = _world.Get(wx, wy, wz);
            if (v.Type == MaterialType.Air || v.Type == MaterialType.Water || v.Updated) continue;

            // Strength falls off linearly with normalised distance; gate with rand.
            float norm  = 1f - MathF.Sqrt(dist2) / radius;
            float prob  = Math.Clamp(norm * forceStrength, 0f, 1f);
            uint  seed  = (uint)(SimConfig.WorldSeed ^ Tick ^ (wx * 1664525 + wy * 22695477 + wz * 1013904223));
            seed = seed * 1664525u + 1013904223u;
            float rnd   = (seed >> 8) / (float)(1 << 24);
            if (rnd > prob) continue;

            // Quantise force direction to the nearest axis-aligned step.
            int mx = Math.Sign(MathF.Round(forceDir.X));
            int my = Math.Sign(MathF.Round(forceDir.Y));
            int mz = Math.Sign(MathF.Round(forceDir.Z));
            if (mx == 0 && my == 0 && mz == 0) my = 1; // fallback up

            int tx = wx + mx, ty = wy + my, tz = wz + mz;
            if (!_world.IsInBounds(tx, ty, tz)) continue;
            var target = _world.Get(tx, ty, tz);
            if (target.Type != MaterialType.Air) continue;

            v.Updated  = true;
            _world.Set(tx, ty, tz, v);
            _world.Set(wx, wy, wz, Voxel.Air);
            _world.Wake(tx, ty, tz);
        }
    }

    private void FillSphere(int cx, int cy, int cz, float radius, Voxel fill)
    {
        int r = (int)Math.Ceiling(radius);
        float r2 = radius * radius;
        for (int dz = -r; dz <= r; dz++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (dx * dx + dy * dy + dz * dz <= r2)
            {
                _world.Set(cx + dx, cy + dy, cz + dz, fill);
                _world.Wake(cx + dx, cy + dy, cz + dz);
            }
        }
    }

    private static float ElapsedMs(long startTimestamp) =>
        (float)((Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency);

    private static bool IsInertSettledVoxel(in Voxel voxel)
    {
        if (!voxel.IsSettled)
            return false;

        return voxel.Type switch
        {
            MaterialType.Sand => true,
            MaterialType.Water => true,
            MaterialType.Dirt => voxel.Moisture == 0 && !voxel.HasGrass,
            _ => false,
        };
    }
}

// ── Command types ─────────────────────────────────────────────────────────────

public enum SimCommandType
{
    SetVoxel,
    WakeSphere,
    FillSphere,
    /// <summary>
    /// Moves each non-air voxel in the sphere one step in ForceDir (if target is Air/Water).
    /// Strength scales falloff by distance from centre.
    /// </summary>
    DisplaceSphere,
}

public struct SimCommand
{
    public SimCommandType              Type;
    public int                         X, Y, Z;
    public float                       Radius;
    public Voxel                       Voxel;
    public Microsoft.Xna.Framework.Vector3 ForceDir; // used by DisplaceSphere
    public float                       ForceStrength;  // used by DisplaceSphere
}
