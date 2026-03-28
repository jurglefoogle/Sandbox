using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Scenarios;

/// <summary>
/// Acceptance test: water fills a pit via gravity (no lateral air-dispersion).
///
/// Setup  : Solid dirt floor at Y=0..6 everywhere.  A 5×5 column (Y=4..6) is
///          excavated in the centre to form a 3-layer-deep pit (pit floor = Y=3).
///          Water is pre-placed exactly at the pit opening (Y=6, inside the 5×5
///          footprint) so each voxel falls straight down to Y=4 with no
///          free-air lateral spread before entering the pit.
///
/// Run    : 200 ticks — enough for all water to reach pit floor and settle.
///
/// Pass criteria:
///   - Conservation : ≥ 70 % of placed water is inside the pit volume at end
///   - Containment  : no water outside the 5×5 horizontal footprint
///   - No overflow  : no water above the pit opening (Y > pitTopY)
/// </summary>
public static class WaterFillScenario
{
    public const int   TicksToRun      = 200;
    public const float ConservationMin = 0.70f;

    public sealed class Result
    {
        public bool   Pass              { get; init; }
        public int    WaterPlaced       { get; init; }
        public int    WaterInPit        { get; init; }
        public int    WaterOutsidePit   { get; init; }
        public int    WaterAboveRim     { get; init; }
        public float  ConservationRatio { get; init; }
        public int    AwakeChunks       { get; init; }
        public string FailReason        { get; init; } = string.Empty;

        public override string ToString()
        {
            string status = Pass ? "PASS" : "FAIL";
            return
                $"[WaterFill] {status}\n" +
                $"  Conservation   : {WaterInPit}/{WaterPlaced} in-pit ({ConservationRatio * 100f:F1}%"
                    + $" \u2265 {ConservationMin * 100f:F0}% required)\n" +
                $"  Outside pit    : {WaterOutsidePit}  (should be 0)\n" +
                $"  Above rim      : {WaterAboveRim}  (should be 0)\n" +
                $"  Awake chunks   : {AwakeChunks}\n" +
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
        int cx = wx / 2;
        int cz = wz / 2;

        const int floorY  = 6;   // solid floor top surface
        const int pitHalf = 2;   // pit footprint (2*pitHalf+1)² = 5×5
        const int pitTop  = floorY;          // Y=6 — pit opening (air inside pit)
        const int pitBot  = floorY - 2;      // Y=4 — pit bottom air layer
        // pit floor = pitBot - 1 = Y=3 (solid, never excavated)

        // ── 1. Solid floor (Y 0..floorY, all settled) ─────────────────────────
        for (int x = 0; x < wx; x++)
        for (int z = 0; z < wz; z++)
        for (int y = 0; y <= floorY; y++)
        {
            var d = Voxel.Dirt;
            d.IsSettled = true;
            world.Set(x, y, z, d);
        }

        // ── 2. Excavate the 5×5×3 pit (Y = pitBot..pitTop) ───────────────────
        for (int dx = -pitHalf; dx <= pitHalf; dx++)
        for (int dz = -pitHalf; dz <= pitHalf; dz++)
        for (int y = pitBot; y <= pitTop; y++)
        {
            int px = cx + dx, pz = cz + dz;
            if (world.IsInBounds(px, y, pz))
                world.Set(px, y, pz, Voxel.Air);
        }

        // ── 3. Place water at the pit opening (Y = pitTop) ────────────────────
        // Every source cell has AIR directly below (inside the excavated pit), so
        // each voxel falls straight down.  No free-air lateral spread occurs.
        int placed = 0;
        for (int dx = -pitHalf; dx <= pitHalf; dx++)
        for (int dz = -pitHalf; dz <= pitHalf; dz++)
        {
            int px = cx + dx, pz = cz + dz;
            if (world.IsInBounds(px, pitTop, pz))
            {
                world.Set(px, pitTop, pz, Voxel.Water);
                placed++;
            }
        }

        // Promote writes: Next → Current.
        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();

        world.WakeAllChunks();

        Console.WriteLine($"  Pit 5×5 × 3 deep (Y={pitBot}..{pitTop}).  " +
                          $"Water placed={placed} at Y={pitTop}.");

        // ── 4. Run ticks ──────────────────────────────────────────────────────
        float dt = 1f / SimConfig.SimHz;
        for (int t = 0; t < TicksToRun; t++)
        {
            physics.Tick_(dt);
            if (t is 0 or 4 or 19 or 99 or 199)
                Console.WriteLine($"  tick {t + 1,3}: water={CountType(world, MaterialType.Water)}" +
                                  $"  awake={world.AwakeChunkCount()}");
        }

        // ── 5. Analyse ────────────────────────────────────────────────────────
        int waterInPit   = 0;
        int waterOutside = 0;
        int waterAboveRim = 0;

        for (int x = 0; x < world.VoxelsX; x++)
        for (int z = 0; z < world.VoxelsZ; z++)
        for (int y = 0; y < world.VoxelsY; y++)
        {
            if (world.Get(x, y, z).Type != MaterialType.Water) continue;

            bool inFootprint =
                Math.Abs(x - cx) <= pitHalf &&
                Math.Abs(z - cz) <= pitHalf;

            if (inFootprint && y >= pitBot && y <= pitTop)
                waterInPit++;
            else
                waterOutside++;

            if (y > pitTop)
                waterAboveRim++;
        }

        float conserveRatio = placed > 0 ? (float)waterInPit / placed : 0f;
        bool  conserveOk    = conserveRatio >= ConservationMin;
        bool  containOk     = waterOutside  == 0;
        bool  noAboveRim    = waterAboveRim == 0;
        bool  pass          = conserveOk && containOk && noAboveRim;

        var failParts = new List<string>();
        if (!conserveOk) failParts.Add($"conservation {conserveRatio * 100f:F1}% below {ConservationMin * 100f:F0}%");
        if (!containOk)  failParts.Add($"{waterOutside} water voxels outside pit footprint");
        if (!noAboveRim) failParts.Add($"{waterAboveRim} water voxels above pit opening");

        return new Result
        {
            Pass              = pass,
            WaterPlaced       = placed,
            WaterInPit        = waterInPit,
            WaterOutsidePit   = waterOutside,
            WaterAboveRim     = waterAboveRim,
            ConservationRatio = conserveRatio,
            AwakeChunks       = world.AwakeChunkCount(),
            FailReason        = string.Join("; ", failParts),
        };
    }

    private static int CountType(VoxelWorld world, MaterialType type)
    {
        int n = 0;
        for (int x = 0; x < world.VoxelsX; x++)
        for (int z = 0; z < world.VoxelsZ; z++)
        for (int y = 0; y < world.VoxelsY; y++)
            if (world.Get(x, y, z).Type == type) n++;
        return n;
    }
}
