namespace Terraform.Headless;

/// <summary>
/// Lightweight structured snapshot of the world for automation and offline inspection.
/// The top surface is flattened in X-major / then Z order.
/// </summary>
public sealed class WorldObservation
{
    public int Seed { get; init; }
    public long Tick { get; init; }
    public int AwakeChunks { get; init; }
    public int ActiveVoxels { get; init; }
    public MaterialSummary[] Materials { get; init; } = Array.Empty<MaterialSummary>();
    public SurfaceCell[] TopSurface { get; init; } = Array.Empty<SurfaceCell>();
    public ActiveZoneBounds ActiveZone { get; init; } = new();
}

public sealed class MaterialSummary
{
    public string Material { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class SurfaceCell
{
    public int X { get; init; }
    public int Z { get; init; }
    public int TopY { get; init; }
    public string Material { get; init; } = string.Empty;
    public bool HasGrass { get; init; }
    public byte Moisture { get; init; }
}

public sealed class ActiveZoneBounds
{
    public int CenterChunkX { get; init; }
    public int CenterChunkY { get; init; }
    public int CenterChunkZ { get; init; }
    public int MinChunkX { get; init; }
    public int MinChunkY { get; init; }
    public int MinChunkZ { get; init; }
    public int MaxChunkX { get; init; }
    public int MaxChunkY { get; init; }
    public int MaxChunkZ { get; init; }
}
