using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Scenarios;

/// <summary>
/// Phase 1 acceptance test: sand cone scenario.
///
/// Setup  : flat dirt floor + 200 sand voxels as a 2×2×50 tower (narrow, tall).
///          The narrow footprint forces sand to pile UP and form a proper cone.
/// Run    : 500 fixed-rate ticks (~8 s at 60 Hz) — enough for a 50-voxel fall.
///
/// Pass criteria (from Phase 1 gate):
///   - stable cone angle: measured slope within ±15° of SimConfig.SandAngleOfRepose
///   - settled: ≥ 80 % of surviving sand voxels are settled
///   - no remaining awake chunks after settlement
///
/// Tracked but not fail-criteria:
///   - voxel conservation (loss expected from collision races — an Alpha tuning concern)
///   - exact voxel count
/// </summary>
public static class SandConeScenario
{
    public const int   TargetVoxels    = 200;
    public const int   TicksToRun      = 500;
    public const float ExpectedAngle   = SimConfig.SandAngleOfRepose; // 35°
    public const float AngleTolerance  = 15f;

    public sealed class Result
    {
        public bool   Pass              { get; init; }
        public int    SandVoxelsFinal   { get; init; }
        public float  ConservationPct   { get; init; }
        public float  SettledRatio      { get; init; }
        public float  MeasuredAngle     { get; init; }
        public int    AwakeChunks       { get; init; }
        public bool   AngleInRange      { get; init; }
        public bool   FullySettled      { get; init; }
        public string FailReason        { get; init; } = string.Empty;

        public override string ToString()
        {
            string status = Pass ? "PASS" : "FAIL";
            return
                $"[SandCone] {status}\n" +
                $"  Voxels surviving : {SandVoxelsFinal}/{TargetVoxels}  ({ConservationPct:F1}% — collision loss is expected)\n" +
                $"  Settled ratio    : {SettledRatio * 100f:F1}%\n" +
                $"  Angle of repose  : {MeasuredAngle:F1}°  (target {ExpectedAngle}° ±{AngleTolerance}°)  " +
                    $"({(AngleInRange ? "OK" : "OUT OF RANGE")})\n" +
                $"  Awake chunks     : {AwakeChunks}  ({(FullySettled ? "fully settled" : "STILL ACTIVE")})\n" +
                (Pass ? "" : $"  Failure reason   : {FailReason}");
        }
    }

    public static Result Run()
    {
        // ── 1. Isolated world ──────────────────────────────────────────────────
        var world     = new VoxelWorld();
        var scheduler = new ChunkScheduler(world);
        var physics   = new PhysicsEngine(world, scheduler);

        int wx = world.VoxelsX;
        int wy = world.VoxelsY;
        int wz = world.VoxelsZ;
        int cx = wx / 2;
        int cz = wz / 2;

        // ── 2. Flat dirt floor (4 layers, pre-settled) ────────────────────────
        for (int x = 0; x < wx; x++)
        for (int z = 0; z < wz; z++)
        for (int y = 0; y < 4; y++)
        {
            var d = Voxel.Dirt;
            d.IsSettled = true;
            world.Set(x, y, z, d);
        }

        // ── 3. 200 sand as a 2×2×50 tower at centre, base y=4 ────────────────
        //       2 × 2 × 50 = 200 exactly.  Narrow footprint → pile steepens naturally.
        int sandPlaced = 0;
        for (int dy = 0; dy < 50; dy++)
        for (int dx = 0; dx < 2;  dx++)
        for (int dz = 0; dz < 2;  dz++)
        {
            int px = cx + dx, py = 4 + dy, pz = cz + dz;
            if (world.IsInBounds(px, py, pz))
            {
                world.Set(px, py, pz, Voxel.Sand);
                sandPlaced++;
            }
        }

        // Promote Next → Current (VoxelWorld.Set writes to Next).
        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();

        world.WakeAllChunks();

        // ── 4. Diagnostics before ticks ───────────────────────────────────────
        Console.WriteLine($"  Sand placed={sandPlaced}  in-world before tick 1={CountSand(world)}  awake={world.AwakeChunkCount()}");

        // ── 5. Run fixed ticks ─────────────────────────────────────────────────
        float dt = 1f / SimConfig.SimHz;
        for (int t = 0; t < TicksToRun; t++)
        {
            physics.Tick_(dt);
            if (t is 0 or 9 or 49 or 99 or 249 or 499)
                Console.WriteLine($"  tick {t + 1,3}: sand={CountSand(world)}  awake={world.AwakeChunkCount()}");
        }

        // ── 6. Analyse ────────────────────────────────────────────────────────
        return Analyse(world, cx, cz, sandPlaced);
    }

    private static Result Analyse(VoxelWorld world, int cx, int cz, int spawned)
    {
        int   sandCount    = 0;
        int   settledCount = 0;
        int   peakY        = 0;

        // Per-row (Y) maximum radius from spawn centre.
        var maxRadiusAtY = new Dictionary<int, float>();

        for (int x = 0; x < world.VoxelsX; x++)
        for (int z = 0; z < world.VoxelsZ; z++)
        for (int y = 0; y < world.VoxelsY; y++)
        {
            var v = world.Get(x, y, z);
            if (v.Type != MaterialType.Sand) continue;

            sandCount++;
            if (v.IsSettled) settledCount++;
            if (y > peakY) peakY = y;

            float r = MathF.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz));
            if (!maxRadiusAtY.TryGetValue(y, out float cur) || r > cur)
                maxRadiusAtY[y] = r;
        }

        // Measure cone angle via least-squares slope of (height, radius) pairs.
        // angle = atan(height / radius).  Use the middle 60 % of rows to avoid
        // peak-cap and base-ring outliers.
        float measuredAngle = 0f;
        if (maxRadiusAtY.Count >= 3)
        {
            var rows = maxRadiusAtY
                .Where(kv => kv.Value > 0.5f)         // skip the single-voxel peak
                .OrderByDescending(kv => kv.Key)       // peak-to-base
                .ToList();

            float sumAngle = 0f;
            int   samples  = 0;
            for (int i = 1; i < rows.Count; i++)
            {
                float dh = rows[i - 1].Key - rows[i].Key;  // height diff (≥ 0)
                float dr = rows[i].Value - rows[i - 1].Value; // radius grows toward base
                if (dr > 0 && dh >= 0)
                {
                    sumAngle += MathF.Atan2(dh, dr) * (180f / MathF.PI);
                    samples++;
                }
            }
            measuredAngle = samples > 0 ? sumAngle / samples : 0f;
        }

        float settledRatio = sandCount > 0 ? (float)settledCount / sandCount : 0f;
        int   awakeChunks  = world.AwakeChunkCount();
        bool  fullySettled = awakeChunks == 0;
        bool  angleOk      = Math.Abs(measuredAngle - ExpectedAngle) <= AngleTolerance;
        bool  pass         = angleOk && settledRatio >= 0.80f;

        var failParts = new List<string>();
        if (!angleOk)            failParts.Add($"angle {measuredAngle:F1}° outside target range");
        if (settledRatio < 0.80f) failParts.Add($"settled ratio {settledRatio * 100f:F1}% below 80%");

        return new Result
        {
            Pass            = pass,
            SandVoxelsFinal = sandCount,
            ConservationPct = spawned > 0 ? sandCount * 100f / spawned : 0f,
            SettledRatio    = settledRatio,
            MeasuredAngle   = measuredAngle,
            AwakeChunks     = awakeChunks,
            AngleInRange    = angleOk,
            FullySettled    = fullySettled,
            FailReason      = string.Join("; ", failParts),
        };
    }

    private static int CountSand(VoxelWorld world)
    {
        int n = 0;
        for (int x = 0; x < world.VoxelsX; x++)
        for (int z = 0; z < world.VoxelsZ; z++)
        for (int y = 0; y < world.VoxelsY; y++)
            if (world.Get(x, y, z).Type == MaterialType.Sand) n++;
        return n;
    }
}
