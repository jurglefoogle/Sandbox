using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;
using Terraform.World;

namespace Terraform.Scenarios;

/// <summary>
/// Diagnostic scenario for the startup-generated world.
/// Measures how many chunks are awake, water-bearing, and still contain unsettled water
/// after fixed numbers of ticks with no player input.
/// </summary>
public static class WorldSleepDiagnosticScenario
{
    public sealed class Snapshot
    {
        public int Tick { get; init; }
        public int AwakeChunks { get; init; }
        public int WaterBearingChunks { get; init; }
        public int ChunksWithUnsettledWater { get; init; }
        public int TotalUnsettledWaterVoxels { get; init; }
    }

    public sealed class Result
    {
        public int Seed { get; init; }
        public Snapshot Tick200 { get; init; } = null!;
        public Snapshot Tick500 { get; init; } = null!;

        public override string ToString()
        {
            return
                $"[WorldSleepDiagnostic] Seed={Seed}\n" +
                FormatSnapshot(Tick200) + "\n" +
                FormatSnapshot(Tick500);
        }

        private static string FormatSnapshot(Snapshot snapshot) =>
            $"  tick {snapshot.Tick,3}: awake={snapshot.AwakeChunks}  water-bearing={snapshot.WaterBearingChunks}  " +
            $"chunks-with-unsettled-water={snapshot.ChunksWithUnsettledWater}  unsettled-water-voxels={snapshot.TotalUnsettledWaterVoxels}";
    }

    public static Result Run(int? seed = null)
    {
        int actualSeed = seed ?? SimConfig.WorldSeed;

        var world = new VoxelWorld();
        var scheduler = new ChunkScheduler(world);
        var physics = new PhysicsEngine(world, scheduler);

        WorldGenerator.Generate(world, actualSeed);
        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();
        world.WakeAllChunks();

        Snapshot? tick200 = null;
        Snapshot? tick500 = null;
        float dt = 1f / SimConfig.SimHz;

        for (int tick = 1; tick <= 500; tick++)
        {
            physics.Tick_(dt);

            if (tick == 200) tick200 = Capture(world, tick);
            if (tick == 500) tick500 = Capture(world, tick);
        }

        return new Result
        {
            Seed = actualSeed,
            Tick200 = tick200!,
            Tick500 = tick500!,
        };
    }

    private static Snapshot Capture(VoxelWorld world, int tick)
    {
        int awakeChunks = 0;
        int waterBearingChunks = 0;
        int chunksWithUnsettledWater = 0;
        int totalUnsettledWaterVoxels = 0;

        foreach (var chunk in world.AllChunks())
        {
            if (chunk.IsAwake) awakeChunks++;

            bool hasWater = false;
            bool hasUnsettledWater = false;
            int unsettledInChunk = 0;

            foreach (ref readonly var voxel in chunk.Current.AsSpan())
            {
                if (voxel.Type != MaterialType.Water) continue;
                hasWater = true;
                if (!voxel.IsSettled)
                {
                    hasUnsettledWater = true;
                    unsettledInChunk++;
                }
            }

            if (hasWater) waterBearingChunks++;
            if (hasUnsettledWater)
            {
                chunksWithUnsettledWater++;
                totalUnsettledWaterVoxels += unsettledInChunk;
            }
        }

        return new Snapshot
        {
            Tick = tick,
            AwakeChunks = awakeChunks,
            WaterBearingChunks = waterBearingChunks,
            ChunksWithUnsettledWater = chunksWithUnsettledWater,
            TotalUnsettledWaterVoxels = totalUnsettledWaterVoxels,
        };
    }
}