namespace Terraform.Interfaces;

/// <summary>
/// Read-only simulation metrics consumed by UI and overlay systems.
/// Decouples DebugOverlay from SimulationManager.
/// </summary>
public interface ISimMetrics
{
    /// <summary>Total fixed-step ticks elapsed since world load.</summary>
    long Tick { get; }

    /// <summary>Total number of chunks in the world.</summary>
    int TotalChunks { get; }

    /// <summary>Number of chunks currently awake (scheduled for physics).</summary>
    int AwakeChunks { get; }

    /// <summary>Number of chunks with dirty mesh data pending rebuild.</summary>
    int DirtyChunks { get; }

    /// <summary>
    /// Count of non-air, non-settled voxels across all awake chunks.
    /// Throttle calls — this iterates chunk data.
    /// </summary>
    int ActiveVoxelCount { get; }
}
