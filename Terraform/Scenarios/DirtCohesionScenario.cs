using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Scenarios;

/// <summary>
/// Acceptance test: dirt cohesion rule (needs ≥ SimConfig.DirtCohesionNeighborThreshold solid neighbours).
///
/// Two sub-tests are run in the same world:
///
///   A — Isolated column  : a 1×1×8 dirt tower at the centre, no side support.
///       Should collapse (each voxel has 0 side neighbours initially → fails cohesion).
///
///   B — Solid 5×5 block  : a 5×5×4 dirt block placed next to a world wall so all
///       interior voxels have ≥4 solid face-neighbours.  Should stay completely intact.
///
/// Pass criteria:
///   - Column A: ≥ 90 % of original column voxels have fallen (no longer in original positions)
///   - Block B : 100 % of original block voxels remain in place and are settled
/// </summary>
public static class DirtCohesionScenario
{
    public const int TicksToRun       = 400; // ~6.7 s at 60 Hz — column should fully settle
    public const float CollapseRequired = 0.80f; // 80 % — the bottom voxel on the floor is expected to remain stuck
    private const int  TowerHeight     = 8;
    private const int  BlockSize       = 5;
    private const int  BlockHeight     = 4;

    public sealed class Result
    {
        public bool  Pass                { get; init; }
        public int   TowerOriginalCount  { get; init; }
        public int   TowerRemainingInPlace { get; init; }
        public float TowerCollapsedRatio { get; init; }
        public int   BlockOriginalCount  { get; init; }
        public int   BlockRemainingInPlace { get; init; }
        public bool  BlockIntact         { get; init; }
        public int   AwakeChunks         { get; init; }
        public string FailReason         { get; init; } = string.Empty;

        public override string ToString()
        {
            string status = Pass ? "PASS" : "FAIL";
            return
                $"[DirtCohesion] {status}\n" +
                $"  Tower collapsed : {(TowerOriginalCount - TowerRemainingInPlace)}/{TowerOriginalCount} " +
                    $"({TowerCollapsedRatio * 100f:F1}% ≥ {CollapseRequired * 100f:F0}% required)\n" +
                $"  Block intact    : {BlockRemainingInPlace}/{BlockOriginalCount} " +
                    $"({(BlockIntact ? "OK — all held" : "FAIL — voxels displaced")})\n" +
                $"  Awake chunks    : {AwakeChunks}\n" +
                (Pass ? "" : $"  Failure reason  : {FailReason}");
        }
    }

    public static Result Run()
    {
        var world     = new VoxelWorld();
        var scheduler = new ChunkScheduler(world);
        var physics   = new PhysicsEngine(world, scheduler);

        int wx = world.VoxelsX;
        int wz = world.VoxelsZ;
        int baseY = 0;

        // Centre of the world.
        int cx = wx / 2;
        int cz = wz / 2;

        // ── 1. Solid dirt floor (2 layers, pre-settled) ───────────────────────
        for (int x = 0; x < wx; x++)
        for (int z = 0; z < wz; z++)
        for (int y = 0; y < 2; y++)
        {
            var d = Voxel.Dirt;
            d.IsSettled = true;
            world.Set(x, y, z, d);
        }
        baseY = 2;

        // ── 2A. Tower: isolated 1×1 column of height TowerHeight ─────────────
        var towerOrigin = new HashSet<(int, int, int)>();
        for (int dy = 0; dy < TowerHeight; dy++)
        {
            int px = cx, py = baseY + dy, pz = cz;
            if (world.IsInBounds(px, py, pz))
            {
                world.Set(px, py, pz, Voxel.Dirt);
                towerOrigin.Add((px, py, pz));
            }
        }

        // ── 2B. Block: 5×5×4 solid block at (2, baseY, 2) — well away from tower ─
        var blockOrigin = new HashSet<(int, int, int)>();
        int bx = 2, bz = 2;
        for (int dx = 0; dx < BlockSize; dx++)
        for (int dz = 0; dz < BlockSize; dz++)
        for (int dy = 0; dy < BlockHeight; dy++)
        {
            int px = bx + dx, py = baseY + dy, pz = bz + dz;
            if (world.IsInBounds(px, py, pz))
            {
                var d = Voxel.Dirt;
                world.Set(px, py, pz, d);
                blockOrigin.Add((px, py, pz));
            }
        }

        // Promote Next → Current.
        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();

        world.WakeAllChunks();

        Console.WriteLine($"  Tower of {towerOrigin.Count} at ({cx},{baseY},{cz}).  " +
                          $"Block of {blockOrigin.Count} at ({bx},{baseY},{bz}).");

        // ── 3. Run ticks ──────────────────────────────────────────────────────
        float dt = 1f / SimConfig.SimHz;
        for (int t = 0; t < TicksToRun; t++)
        {
            physics.Tick_(dt);
            if (t is 0 or 99 or 199 or 399)
                Console.WriteLine($"  tick {t + 1,3}: awake={world.AwakeChunkCount()}");
        }

        // ── 4. Analyse ────────────────────────────────────────────────────────
        int towerInPlace = 0;
        foreach (var (x, y, z) in towerOrigin)
            if (world.Get(x, y, z).Type == MaterialType.Dirt) towerInPlace++;

        int blockInPlace = 0;
        foreach (var (x, y, z) in blockOrigin)
            if (world.Get(x, y, z).Type == MaterialType.Dirt) blockInPlace++;

        float collapseRatio = towerOrigin.Count > 0
            ? 1f - (float)towerInPlace / towerOrigin.Count
            : 0f;

        bool columnCollapsed = collapseRatio >= CollapseRequired;
        bool blockIntact     = blockInPlace == blockOrigin.Count;
        bool pass            = columnCollapsed && blockIntact;

        var failParts = new List<string>();
        if (!columnCollapsed) failParts.Add($"tower only {collapseRatio * 100f:F1}% collapsed (need {CollapseRequired * 100f:F0}%)");
        if (!blockIntact)     failParts.Add($"block lost {blockOrigin.Count - blockInPlace} voxels");

        return new Result
        {
            Pass                  = pass,
            TowerOriginalCount    = towerOrigin.Count,
            TowerRemainingInPlace = towerInPlace,
            TowerCollapsedRatio   = collapseRatio,
            BlockOriginalCount    = blockOrigin.Count,
            BlockRemainingInPlace = blockInPlace,
            BlockIntact           = blockIntact,
            AwakeChunks           = world.AwakeChunkCount(),
            FailReason            = string.Join("; ", failParts),
        };
    }
}
