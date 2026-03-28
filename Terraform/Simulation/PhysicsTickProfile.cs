namespace Terraform.Simulation;

/// <summary>
/// Lightweight per-tick simulation profile for hotspot analysis.
/// All timings are wall-clock milliseconds for a single fixed tick.
/// </summary>
public readonly record struct PhysicsTickProfile(
    float TotalMs,
    float CommandMs,
    float PrepareMs,
    float ScanMs,
    float PassiveGrassMs,
    float SwapMs,
    float SleepMs,
    int ActiveChunkCount,
    int VoxelsScanned,
    int CandidateVoxels,
    int UnsettledVoxels);