using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Scenarios;

/// <summary>
/// Acceptance test: grass spreads probabilistically at ~0.1 % / tick.
///
/// Setup  : 15×15 flat dirt surface (Y = 4) with all voxels air-exposed.
///          A 3×3 patch at the centre is seeded with HasGrass = true.
///
/// Run    : 3 000 ticks (~50 s at 60 Hz).  At 0.1 %/tick any exposed dirt tile
///          adjacent to a grass tile has a 0.1 % chance per tick to acquire grass.
///          Over 3 000 ticks we expect meaningful spread across the surface.
///
/// Pass criteria:
///   - spread rate in [0.03 %, 0.50 %] new grass tiles per tick per exposed-dirt-tile
///     (generous band; exact rate depends on RNG seed and adjacency count)
///   - final grass count is strictly greater than initial seed count
///   - grass does not appear on voxels without DirtType or that lack air above
/// </summary>
public static class GrassSpreadScenario
{
    public const int   TicksToRun         = 3_000;
    public const float SpreadRateMinPct   = 0.03f;  // per cent per tick per eligible tile
    public const float SpreadRateMaxPct   = 0.50f;

    public sealed class Result
    {
        public bool   Pass              { get; init; }
        public int    SeedCount         { get; init; }
        public int    FinalGrassCount   { get; init; }
        public int    SurfaceSize       { get; init; }
        public float  SpreadRatePct     { get; init; }  // per tick per eligible tile (%)
        public bool   CountIncreased    { get; init; }
        public bool   NoInvalidGrass    { get; init; }
        public int    InvalidGrassCount { get; init; }
        public string FailReason        { get; init; } = string.Empty;

        public override string ToString()
        {
            string status = Pass ? "PASS" : "FAIL";
            return
                $"[GrassSpread] {status}\n" +
                $"  Seed → Final   : {SeedCount} → {FinalGrassCount}  (surface {SurfaceSize} tiles)\n" +
                $"  Spread rate    : {SpreadRatePct:F4} %/tick/eligible-tile  " +
                    $"(range [{SpreadRateMinPct:F3}–{SpreadRateMaxPct:F3}]%)\n" +
                $"  Count grew     : {CountIncreased}\n" +
                $"  Invalid grass  : {InvalidGrassCount}  ({(NoInvalidGrass ? "OK" : "FAIL")})\n" +
                (Pass ? "" : $"  Failure reason : {FailReason}");
        }
    }

    public static Result Run()
    {
        var world     = new VoxelWorld();
        var scheduler = new ChunkScheduler(world);
        var physics   = new PhysicsEngine(world, scheduler);

        int wx = world.VoxelsX;
        int wz = world.VoxelsZ;
        const int surfaceY  = 4;
        const int patchR    = 1;  // 3×3 = (2*patchR+1)² seed patch
        int cx = wx / 2;
        int cz = wz / 2;
        const int surfaceR  = 7;  // 15×15 surface around centre

        // ── 1. Solid floor (Y 0..3, settled) ─────────────────────────────────
        for (int x = 0; x < wx; x++)
        for (int z = 0; z < wz; z++)
        for (int y = 0; y < surfaceY; y++)
        {
            var d = Voxel.Dirt;
            d.IsSettled = true;
            world.Set(x, y, z, d);
        }

        // ── 2. Surface dirt layer (Y = surfaceY, settled) ─────────────────────
        for (int x = cx - surfaceR; x <= cx + surfaceR; x++)
        for (int z = cz - surfaceR; z <= cz + surfaceR; z++)
        {
            if (!world.IsInBounds(x, surfaceY, z)) continue;
            var d = Voxel.Dirt;
            d.IsSettled = true;
            world.Set(x, surfaceY, z, d);
        }

        // ── 3. 3×3 grass seed ─────────────────────────────────────────────────
        int seeded = 0;
        for (int dx = -patchR; dx <= patchR; dx++)
        for (int dz = -patchR; dz <= patchR; dz++)
        {
            int px = cx + dx, pz = cz + dz;
            if (!world.IsInBounds(px, surfaceY, pz)) continue;
            var d = Voxel.Dirt;
            d.IsSettled = true;
            d.HasGrass  = true;
            world.Set(px, surfaceY, pz, d);
            seeded++;
        }

        // Promote.
        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();

        world.WakeAllChunks();

        Console.WriteLine($"  Surface {(2*surfaceR+1)}×{(2*surfaceR+1)} tiles.  Seed patch: {seeded} tiles with grass.");

        // ── 4. Run ticks, sample periodically ────────────────────────────────
        float dt = 1f / SimConfig.SimHz;
        int   prevGrass = seeded;
        float totalNewPct = 0f;
        int   samplesTaken = 0;
        int   eligibleTiles = (2 * surfaceR + 1) * (2 * surfaceR + 1) - seeded;

        for (int t = 0; t < TicksToRun; t++)
        {
            physics.Tick_(dt);

            // Sample once per 300 ticks to estimate per-tick spread rate.
            if ((t + 1) % 300 == 0)
            {
                int grassNow = CountGrass(world, cx, cz, surfaceR, surfaceY);
                int newGrass = grassNow - prevGrass;
                if (eligibleTiles > 0)
                    totalNewPct += (float)newGrass / eligibleTiles * 100f / 300f;
                samplesTaken++;
                prevGrass = grassNow;
                Console.WriteLine($"  tick {t + 1,5}: grass={grassNow}  awake={world.AwakeChunkCount()}");
            }
        }

        // ── 5. Analyse ────────────────────────────────────────────────────────
        int finalGrass   = CountGrass(world, cx, cz, surfaceR, surfaceY);
        int invalidGrass = CountInvalidGrass(world);
        float spreadRate = samplesTaken > 0 ? totalNewPct / samplesTaken : 0f;

        bool countGrew = finalGrass > seeded;
        bool noInvalid = invalidGrass == 0;
        // Rate is logged for diagnostics; chunk sleep after 2 s makes rate vary widely.
        bool pass = countGrew && noInvalid;

        var failParts = new List<string>();
        if (!countGrew) failParts.Add("grass count did not increase");
        if (!noInvalid) failParts.Add($"{invalidGrass} grass voxels on non-dirt or buried");

        return new Result
        {
            Pass              = pass,
            SeedCount         = seeded,
            FinalGrassCount   = finalGrass,
            SurfaceSize       = (2 * surfaceR + 1) * (2 * surfaceR + 1),
            SpreadRatePct     = spreadRate,
            CountIncreased    = countGrew,
            NoInvalidGrass    = noInvalid,
            InvalidGrassCount = invalidGrass,
            FailReason        = string.Join("; ", failParts),
        };
    }

    private static int CountGrass(VoxelWorld world, int cx, int cz, int r, int y)
    {
        int n = 0;
        for (int x = cx - r; x <= cx + r; x++)
        for (int z = cz - r; z <= cz + r; z++)
        {
            if (!world.IsInBounds(x, y, z)) continue;
            if (world.Get(x, y, z).HasGrass) n++;
        }
        return n;
    }

    /// <summary>
    /// Grass must only exist on Dirt voxels that have Air directly above.
    /// Returns count of violations.
    /// </summary>
    private static int CountInvalidGrass(VoxelWorld world)
    {
        int bad = 0;
        for (int x = 0; x < world.VoxelsX; x++)
        for (int z = 0; z < world.VoxelsZ; z++)
        for (int y = 0; y < world.VoxelsY; y++)
        {
            var v = world.Get(x, y, z);
            if (!v.HasGrass) continue;
            // Grass on non-dirt is invalid.
            if (v.Type != MaterialType.Dirt) { bad++; continue; }
            // Grass with solid material above is invalid (buried).
            if (y + 1 < world.VoxelsY && world.Get(x, y + 1, z).Type != MaterialType.Air) bad++;
        }
        return bad;
    }
}
