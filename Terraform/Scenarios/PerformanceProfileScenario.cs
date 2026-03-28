using Terraform.Config;
using Terraform.Simulation;
using Terraform.World;

namespace Terraform.Scenarios;

/// <summary>
/// Headless startup-world performance profile focused on the fixed-step sim hot paths.
/// Aggregates PhysicsEngine tick timings after the world has had time to settle.
/// </summary>
public static class PerformanceProfileScenario
{
    public sealed class Result
    {
        public int Seed { get; init; }
        public int SampleTicks { get; init; }
        public float AvgTotalMs { get; init; }
        public float AvgPrepareMs { get; init; }
        public float AvgScanMs { get; init; }
        public float AvgSleepMs { get; init; }
        public float AvgPassiveGrassMs { get; init; }
        public float AvgActiveChunks { get; init; }
        public float AvgScannedVoxels { get; init; }
        public float AvgCandidateVoxels { get; init; }
        public float AvgUnsettledVoxels { get; init; }

        public override string ToString()
        {
            float preparePerChunk = AvgActiveChunks > 0 ? AvgPrepareMs / AvgActiveChunks : 0f;
            float scanPerChunk = AvgActiveChunks > 0 ? AvgScanMs / AvgActiveChunks : 0f;

            return
                $"[PerformanceProfile] Seed={Seed}\n" +
                $"  Sample ticks          : {SampleTicks}\n" +
                $"  Avg total tick        : {AvgTotalMs:F3} ms\n" +
                $"  Avg prepare           : {AvgPrepareMs:F3} ms  ({preparePerChunk:F3} ms/chunk)\n" +
                $"  Avg scan              : {AvgScanMs:F3} ms  ({scanPerChunk:F3} ms/chunk)\n" +
                $"  Avg passive grass     : {AvgPassiveGrassMs:F3} ms\n" +
                $"  Avg sleep eval        : {AvgSleepMs:F3} ms\n" +
                $"  Avg active chunks     : {AvgActiveChunks:F2}\n" +
                $"  Avg voxels scanned    : {AvgScannedVoxels:F0}\n" +
                $"  Avg candidate voxels  : {AvgCandidateVoxels:F2}\n" +
                $"  Avg unsettled voxels  : {AvgUnsettledVoxels:F2}";
        }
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

        const int totalTicks = 400;
        const int sampleStartTick = 201;
        float dt = 1f / SimConfig.SimHz;

        float totalMs = 0f;
        float prepareMs = 0f;
        float scanMs = 0f;
        float passiveGrassMs = 0f;
        float sleepMs = 0f;
        float activeChunks = 0f;
        float scannedVoxels = 0f;
        float candidateVoxels = 0f;
        float unsettledVoxels = 0f;
        int samples = 0;

        for (int tick = 1; tick <= totalTicks; tick++)
        {
            physics.Tick_(dt);

            if (tick < sampleStartTick)
                continue;

            var profile = physics.LastProfile;
            totalMs += profile.TotalMs;
            prepareMs += profile.PrepareMs;
            scanMs += profile.ScanMs;
            passiveGrassMs += profile.PassiveGrassMs;
            sleepMs += profile.SleepMs;
            activeChunks += profile.ActiveChunkCount;
            scannedVoxels += profile.VoxelsScanned;
            candidateVoxels += profile.CandidateVoxels;
            unsettledVoxels += profile.UnsettledVoxels;
            samples++;
        }

        return new Result
        {
            Seed = actualSeed,
            SampleTicks = samples,
            AvgTotalMs = samples > 0 ? totalMs / samples : 0f,
            AvgPrepareMs = samples > 0 ? prepareMs / samples : 0f,
            AvgScanMs = samples > 0 ? scanMs / samples : 0f,
            AvgPassiveGrassMs = samples > 0 ? passiveGrassMs / samples : 0f,
            AvgSleepMs = samples > 0 ? sleepMs / samples : 0f,
            AvgActiveChunks = samples > 0 ? activeChunks / samples : 0f,
            AvgScannedVoxels = samples > 0 ? scannedVoxels / samples : 0f,
            AvgCandidateVoxels = samples > 0 ? candidateVoxels / samples : 0f,
            AvgUnsettledVoxels = samples > 0 ? unsettledVoxels / samples : 0f,
        };
    }
}