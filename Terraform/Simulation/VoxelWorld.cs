using Terraform.Voxels;
using Terraform.Config;

namespace Terraform.Simulation;

/// <summary>
/// Canonical 3D world state: a grid of Chunks with address-translation helpers.
/// All voxel mutation flows through this class so dirty/wake events stay consistent.
/// </summary>
public sealed class VoxelWorld
{
    public readonly int ChunksX, ChunksY, ChunksZ;
    public readonly int VoxelsX, VoxelsY, VoxelsZ;

    private readonly Chunk[] _chunks;

    // Neighbour delta offsets (6-face)
    private static readonly Vector3Int[] s_neighbourOffsets =
    {
        new(-1,  0,  0), new( 1,  0,  0),
        new( 0, -1,  0), new( 0,  1,  0),
        new( 0,  0, -1), new( 0,  0,  1),
    };

    public VoxelWorld(int chunksX = SimConfig.WorldChunksX,
                      int chunksY = SimConfig.WorldChunksY,
                      int chunksZ = SimConfig.WorldChunksZ)
    {
        ChunksX = chunksX; ChunksY = chunksY; ChunksZ = chunksZ;
        VoxelsX = chunksX * SimConfig.ChunkSize;
        VoxelsY = chunksY * SimConfig.ChunkSize;
        VoxelsZ = chunksZ * SimConfig.ChunkSize;

        _chunks = new Chunk[chunksX * chunksY * chunksZ];
        for (int cz = 0; cz < chunksZ; cz++)
        for (int cy = 0; cy < chunksY; cy++)
        for (int cx = 0; cx < chunksX; cx++)
        {
            var coord = new Vector3Int(cx, cy, cz);
            _chunks[ChunkIndex(cx, cy, cz)] = new Chunk(coord);
        }
    }

    // ── Chunk access ──────────────────────────────────────────────────────────
    public int ChunkIndex(int cx, int cy, int cz) =>
        cx + cy * ChunksX + cz * ChunksX * ChunksY;

    public bool IsChunkInBounds(int cx, int cy, int cz) =>
        cx >= 0 && cy >= 0 && cz >= 0 && cx < ChunksX && cy < ChunksY && cz < ChunksZ;

    public Chunk? TryGetChunk(int cx, int cy, int cz) =>
        IsChunkInBounds(cx, cy, cz) ? _chunks[ChunkIndex(cx, cy, cz)] : null;

    public Chunk GetChunk(int cx, int cy, int cz) =>
        _chunks[ChunkIndex(cx, cy, cz)];

    public Chunk GetChunk(Vector3Int coord) =>
        GetChunk(coord.X, coord.Y, coord.Z);

    public IEnumerable<Chunk> AllChunks() => _chunks;

    // ── Coordinate helpers ────────────────────────────────────────────────────
    public bool IsInBounds(int wx, int wy, int wz) =>
        wx >= 0 && wy >= 0 && wz >= 0 && wx < VoxelsX && wy < VoxelsY && wz < VoxelsZ;

    public static (int cx, int cy, int cz) WorldToChunkCoord(int wx, int wy, int wz) =>
        (wx / SimConfig.ChunkSize, wy / SimConfig.ChunkSize, wz / SimConfig.ChunkSize);

    public static (int lx, int ly, int lz) WorldToLocal(int wx, int wy, int wz) =>
        (wx % SimConfig.ChunkSize, wy % SimConfig.ChunkSize, wz % SimConfig.ChunkSize);

    public static (int wx, int wy, int wz) LocalToWorld(Vector3Int chunk, int lx, int ly, int lz) =>
        (chunk.X * SimConfig.ChunkSize + lx,
         chunk.Y * SimConfig.ChunkSize + ly,
         chunk.Z * SimConfig.ChunkSize + lz);

    // ── Voxel read (Current buffer) ────────────────────────────────────────────
    public Voxel Get(int wx, int wy, int wz)
    {
        if (!IsInBounds(wx, wy, wz))
            return Voxel.Air;

        var (cx, cy, cz) = WorldToChunkCoord(wx, wy, wz);
        var (lx, ly, lz) = WorldToLocal(wx, wy, wz);
        return GetChunk(cx, cy, cz).GetCurrent(lx, ly, lz);
    }

    /// <summary>
    /// Reads from the border of an adjacent chunk when sampling across the seam.
    /// Required by ChunkMeshBuilder for crack-free meshes.
    /// </summary>
    public Voxel GetBorderSafe(int wx, int wy, int wz) => Get(wx, wy, wz);

    // ── Voxel write (Next buffer) ─────────────────────────────────────────────
    /// <summary>
    /// Writes a voxel to the Next buffer, marks chunk dirty, and propagates wake events.
    /// </summary>
    public void Set(int wx, int wy, int wz, in Voxel v)
    {
        if (!IsInBounds(wx, wy, wz)) return;

        var before = Get(wx, wy, wz);

        var (cx, cy, cz) = WorldToChunkCoord(wx, wy, wz);
        var (lx, ly, lz) = WorldToLocal(wx, wy, wz);
        var chunk = GetChunk(cx, cy, cz);
        chunk.Write(lx, ly, lz, v);

        if (AffectsStructuralSupport(before, v))
            InvalidateSettledNeighbours(wx, wy, wz);

        // Wake face-adjacent chunks if this is a border voxel.
        PropagateWakeIfBorder(cx, cy, cz, lx, ly, lz);
    }

    /// <summary>
    /// Writes directly to both Current and Next for world setup outside the fixed sim loop.
    /// Use this for generation/reset paths that must read back the just-written state immediately.
    /// </summary>
    public void SetImmediate(int wx, int wy, int wz, in Voxel v)
    {
        if (!IsInBounds(wx, wy, wz)) return;

        var (cx, cy, cz) = WorldToChunkCoord(wx, wy, wz);
        var (lx, ly, lz) = WorldToLocal(wx, wy, wz);
        GetChunk(cx, cy, cz).WriteImmediate(lx, ly, lz, v);
    }

    // ── Wake propagation ──────────────────────────────────────────────────────
    public void Wake(int wx, int wy, int wz)
    {
        if (!IsInBounds(wx, wy, wz)) return;
        var (cx, cy, cz) = WorldToChunkCoord(wx, wy, wz);
        GetChunk(cx, cy, cz).Wake();
    }

    public void WakeChunk(int cx, int cy, int cz)
    {
        var chunk = TryGetChunk(cx, cy, cz);
        if (chunk is null) return;
        chunk.Wake();
    }

    public void WakeAllChunks()
    {
        foreach (var c in _chunks) c.Wake();
    }

    private void PropagateWakeIfBorder(int cx, int cy, int cz, int lx, int ly, int lz)
    {
        int last = SimConfig.ChunkSize - 1;
        if (lx == 0)    WakeNeighbour(cx - 1, cy, cz);
        if (lx == last) WakeNeighbour(cx + 1, cy, cz);
        if (ly == 0)    WakeNeighbour(cx, cy - 1, cz);
        if (ly == last) WakeNeighbour(cx, cy + 1, cz);
        if (lz == 0)    WakeNeighbour(cx, cy, cz - 1);
        if (lz == last) WakeNeighbour(cx, cy, cz + 1);
    }

    private void WakeNeighbour(int cx, int cy, int cz)
    {
        var chunk = TryGetChunk(cx, cy, cz);
        if (chunk is null) return;
        chunk.WasWokenByNeighbour = true;
        chunk.Wake();
    }

    private void InvalidateSettledNeighbours(int wx, int wy, int wz)
    {
        foreach (var delta in s_neighbourOffsets)
        {
            int nx = wx + delta.X;
            int ny = wy + delta.Y;
            int nz = wz + delta.Z;
            if (!IsInBounds(nx, ny, nz)) continue;

            var (cx, cy, cz) = WorldToChunkCoord(nx, ny, nz);
            var (lx, ly, lz) = WorldToLocal(nx, ny, nz);
            var chunk = GetChunk(cx, cy, cz);
            chunk.InvalidateSettled(lx, ly, lz);
        }
    }

    private static bool AffectsStructuralSupport(in Voxel before, in Voxel after) =>
        before.Type != after.Type;

    // ── World reset ───────────────────────────────────────────────────────────
    /// <summary>Sets every voxel in both buffers to Air and puts all chunks to sleep.</summary>
    public void Clear()
    {
        foreach (var chunk in _chunks)
        {
            Array.Clear(chunk.Current, 0, Chunk.VoxelCount);
            Array.Clear(chunk.Next,    0, Chunk.VoxelCount);
            chunk.IsAwake  = false;
            chunk.IsDirty  = true;
            chunk.IdleTimer = 0f;
            chunk.WasWokenByNeighbour = false;
        }
    }

    // ── Diagnostic helpers ────────────────────────────────────────────────────
    public int AwakeChunkCount()
    {
        int count = 0;
        foreach (var c in _chunks)
            if (c.IsAwake) count++;
        return count;
    }

    public int DirtyChunkCount()
    {
        int count = 0;
        foreach (var c in _chunks)
            if (c.IsDirty) count++;
        return count;
    }
}
