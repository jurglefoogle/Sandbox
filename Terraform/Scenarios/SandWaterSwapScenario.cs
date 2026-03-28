using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Scenarios;

/// <summary>
/// Regression test for sand-water conservation.
///
/// Setup:
/// - A trapped water voxel sits in a 1-cell pocket with solid floor + lateral walls.
/// - A sand voxel is placed directly above it.
///
/// Expected:
/// - After one simulation tick, sand occupies the water cell.
/// - Water is preserved and moved into the sand's previous cell.
/// - Total sand/water counts remain 1 each.
/// </summary>
public static class SandWaterSwapScenario
{
    public sealed class Result
    {
        public bool Pass { get; init; }
        public int SandCount { get; init; }
        public int WaterCount { get; init; }
        public bool SandMovedIntoWaterCell { get; init; }
        public bool WaterPreservedAtSource { get; init; }
        public string FailReason { get; init; } = string.Empty;

        public override string ToString()
        {
            string status = Pass ? "PASS" : "FAIL";
            return
                $"[SandWaterSwap] {status}\n" +
                $"  Counts         : sand={SandCount} water={WaterCount}\n" +
                $"  Sand at target : {SandMovedIntoWaterCell}\n" +
                $"  Water kept     : {WaterPreservedAtSource}\n" +
                (Pass ? "" : $"  Failure reason : {FailReason}");
        }
    }

    public static Result Run()
    {
        var world     = new VoxelWorld();
        var scheduler = new ChunkScheduler(world);
        var physics   = new PhysicsEngine(world, scheduler);

        int cx = world.VoxelsX / 2;
        int cy = 4;
        int cz = world.VoxelsZ / 2;

        // Support floor.
        for (int x = cx - 1; x <= cx + 1; x++)
        for (int z = cz - 1; z <= cz + 1; z++)
        {
            var dirt = Voxel.Dirt;
            dirt.IsSettled = true;
            world.Set(x, cy - 1, z, dirt);
        }

        // Lateral walls around the water cell so water cannot move before sand reaches it.
        var wall = Voxel.Dirt;
        wall.IsSettled = true;
        world.Set(cx - 1, cy, cz, wall);
        world.Set(cx + 1, cy, cz, wall);
        world.Set(cx, cy, cz - 1, wall);
        world.Set(cx, cy, cz + 1, wall);

        world.Set(cx, cy, cz, Voxel.Water);
        world.Set(cx, cy + 1, cz, Voxel.Sand);

        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();

        world.WakeAllChunks();

        physics.Tick_(1f / 60f);

        int sandCount = CountType(world, MaterialType.Sand);
        int waterCount = CountType(world, MaterialType.Water);
        bool sandAtTarget = world.Get(cx, cy, cz).Type == MaterialType.Sand;
        bool waterAtSource = world.Get(cx, cy + 1, cz).Type == MaterialType.Water;
        bool pass = sandCount == 1 && waterCount == 1 && sandAtTarget && waterAtSource;

        var failParts = new List<string>();
        if (sandCount != 1) failParts.Add($"expected 1 sand voxel, found {sandCount}");
        if (waterCount != 1) failParts.Add($"expected 1 water voxel, found {waterCount}");
        if (!sandAtTarget) failParts.Add("sand did not move into the water cell");
        if (!waterAtSource) failParts.Add("water was not preserved at sand source cell");

        return new Result
        {
            Pass = pass,
            SandCount = sandCount,
            WaterCount = waterCount,
            SandMovedIntoWaterCell = sandAtTarget,
            WaterPreservedAtSource = waterAtSource,
            FailReason = string.Join("; ", failParts),
        };
    }

    private static int CountType(VoxelWorld world, MaterialType type)
    {
        int count = 0;
        for (int x = 0; x < world.VoxelsX; x++)
        for (int y = 0; y < world.VoxelsY; y++)
        for (int z = 0; z < world.VoxelsZ; z++)
            if (world.Get(x, y, z).Type == type)
                count++;
        return count;
    }
}
