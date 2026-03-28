namespace Terraform.Rendering;

/// <summary>
/// Lightweight per-frame renderer profiling snapshot for mesh rebuild and draw work.
/// Gamma or future tooling can surface this without needing to inspect renderer internals.
/// </summary>
public readonly record struct MeshRendererStats(
    int MeshesRebuilt,
    int QueueDepth,
    float QueueProcessMs,
    float BuildCpuMs,
    float UploadMs,
    float AverageBuildCpuMs,
    float MaxBuildCpuMs,
    int OpaqueDrawCalls,
    int TransparentDrawCalls,
    int OpaqueTriangles,
    int TransparentTriangles,
    long EstimatedGpuBytes);
