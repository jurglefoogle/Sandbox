using Terraform.Voxels;
using Terraform.Config;

namespace Terraform.Simulation;

/// <summary>
/// A single 16x16x16 voxel chunk with double-buffered voxel storage.
/// </summary>
public sealed class Chunk
{
    public const int Size = SimConfig.ChunkSize;
    public const int VoxelCount = Size * Size * Size; // 4096

    // Double buffers — physics reads Current, writes Next.
    public Voxel[] Current { get; private set; }
    public Voxel[] Next    { get; private set; }

    public bool IsDirty    { get; set; }  // mesh needs rebuild
    public bool IsAwake    { get; set; }  // needs simulation this tick
    public bool WasWokenByNeighbour { get; set; }

    // Neighbour-wake counting; chunk sleeps when this reaches 0 and no internal motion.
    public int  ActiveNeighbourCount { get; set; }

    // Idle-time accumulator (seconds). Chunk sleeps when >= ChunkIdleSecondsToSleep.
    public float IdleTimer { get; set; }

    /// <summary>
    /// Set by PhysicsEngine between PrepareNextBuffer and SwapBuffers.
    /// When false, border writes from active neighbours must also update Current so
    /// the data survives the next PrepareNextBuffer call on this chunk.
    /// </summary>
    public bool IsActiveThisTick { get; set; }

    // Version counter — incremented only when a voxel mutation affects rendered output.
    public uint Version { get; private set; }

    public Vector3Int ChunkCoord { get; }

    public Chunk(Vector3Int coord)
    {
        ChunkCoord = coord;
        Current = new Voxel[VoxelCount];
        Next    = new Voxel[VoxelCount];
    }

    // ── Indexing ──────────────────────────────────────────────────────────────
    public static int ToIndex(int lx, int ly, int lz) =>
        lx + ly * Size + lz * Size * Size;

    public static (int x, int y, int z) FromIndex(int idx) =>
    (
        idx % Size,
        (idx / Size) % Size,
        idx / (Size * Size)
    );

    // ── Buffer read/write ─────────────────────────────────────────────────────
    public ref Voxel GetCurrent(int lx, int ly, int lz) =>
        ref Current[ToIndex(lx, ly, lz)];

    public ref Voxel GetNext(int lx, int ly, int lz) =>
        ref Next[ToIndex(lx, ly, lz)];

    /// <summary>Commits a voxel write to the Next buffer and marks dirty.</summary>
    public void Write(int lx, int ly, int lz, in Voxel v)
    {
        int index = ToIndex(lx, ly, lz);
        bool renderChanged = AffectsRendering(Current[index], v);
        Next[index] = v;
        // If PrepareNextBuffer hasn't been called for this tick (chunk is inactive),
        // also write Current so the data survives the copy on the next active tick.
        if (!IsActiveThisTick)
            Current[index] = v;
        if (renderChanged)
        {
            MarkDirty();
            Version++;
        }
    }

    /// <summary>
    /// Writes a voxel into both buffers for setup-time generation outside the live sim tick.
    /// This keeps Current/Next coherent before the first PrepareNextBuffer() call.
    /// </summary>
    public void WriteImmediate(int lx, int ly, int lz, in Voxel v)
    {
        int index = ToIndex(lx, ly, lz);
        bool renderChanged = AffectsRendering(Current[index], v);
        Current[index] = v;
        Next[index] = v;
        if (renderChanged)
        {
            MarkDirty();
            Version++;
        }
    }

    /// <summary>
    /// Marks this chunk's render data stale because voxel contents changed.
    /// Wake events alone should not call this.
    /// </summary>
    public void MarkDirty() => IsDirty = true;

    /// <summary>Clears the render-dirty flag after a mesh rebuild completes.</summary>
    public void ClearDirty() => IsDirty = false;

    /// <summary>Swaps Current and Next buffers after a completed tick.</summary>
    public void SwapBuffers()
    {
        (Current, Next) = (Next, Current);
    }

    /// <summary>Copies Current into Next at the start of a tick for active chunks.</summary>
    public void PrepareNextBuffer()
    {
        // Clear Updated in Current FIRST — behaviors read from Current, so the
        // stale Updated=true set by last tick's swap must not cause voxels to be skipped.
        for (int i = 0; i < VoxelCount; i++)
            Current[i].Updated = false;
        // Copy the now-clean Current into Next ready for this tick's writes.
        Array.Copy(Current, Next, VoxelCount);
    }

    /// <summary>
    /// Clears the settled flag in both buffers for a local voxel so nearby state changes
    /// force it to be reconsidered by the simulation.
    /// </summary>
    public void InvalidateSettled(int lx, int ly, int lz)
    {
        int index = ToIndex(lx, ly, lz);

        if (Current[index].Type != MaterialType.Air)
            Current[index].IsSettled = false;

        if (Next[index].Type != MaterialType.Air)
            Next[index].IsSettled = false;
    }

    /// <summary>Marks this chunk as needing simulation.</summary>
    public void Wake()
    {
        IsAwake = true;
        IdleTimer = 0f;
    }

    /// <summary>Attempts to put the chunk to sleep. Returns true if successful.</summary>
    public bool TrySleep()
    {
        if (ActiveNeighbourCount > 0)
            return false;

        // Check if any non-settled, non-air voxel remains.
        foreach (ref Voxel v in Current.AsSpan())
        {
            if (v.Type != MaterialType.Air && !v.IsSettled)
                return false;
        }

        IsAwake = false;
        WasWokenByNeighbour = false;
        return true;
    }

    private static bool AffectsRendering(in Voxel before, in Voxel after) =>
        before.Type != after.Type ||
        before.Density != after.Density ||
        before.HasGrass != after.HasGrass;
}

/// <summary>Lightweight 3D integer vector used for chunk and voxel coordinates.</summary>
public readonly struct Vector3Int : IEquatable<Vector3Int>
{
    public readonly int X, Y, Z;
    public Vector3Int(int x, int y, int z) { X = x; Y = y; Z = z; }

    public static Vector3Int operator +(Vector3Int a, Vector3Int b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3Int operator -(Vector3Int a, Vector3Int b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static bool operator ==(Vector3Int a, Vector3Int b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
    public static bool operator !=(Vector3Int a, Vector3Int b) => !(a == b);

    public bool Equals(Vector3Int other) => this == other;
    public override bool Equals(object? obj) => obj is Vector3Int v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => $"({X},{Y},{Z})";
}
