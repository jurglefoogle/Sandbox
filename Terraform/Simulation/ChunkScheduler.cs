using Terraform.Config;

namespace Terraform.Simulation;

/// <summary>
/// Manages the active-chunk queue: which chunks run simulation each tick,
/// sleep/wake transitions, and the active-zone gate.
/// </summary>
public sealed class ChunkScheduler
{
    private readonly VoxelWorld _world;
    private readonly List<Chunk> _activeList = new(SimConfig.MaxActiveChunks);

    // Last known interaction-zone centre in chunk coordinates.
    public Vector3Int ActiveZoneCentre { get; set; }

    public ChunkScheduler(VoxelWorld world)
    {
        _world = world;
        // Start with all chunks awake so initial simulation settles naturally.
        foreach (var c in world.AllChunks())
            c.Wake();
    }

    /// <summary>
    /// Returns the set of chunks to simulate this tick, bottom-to-top order.
    /// </summary>
    public List<Chunk> GetAwakeChunks()
    {
        _activeList.Clear();

        for (int cy = 0; cy < _world.ChunksY; cy++)
        for (int cz = 0; cz < _world.ChunksZ; cz++)
        for (int cx = 0; cx < _world.ChunksX; cx++)
        {
            var chunk = _world.GetChunk(cx, cy, cz);
            if (!chunk.IsAwake) continue;

            // Active-zone gate: only simulate within configured radius of last interaction.
            int dx = Math.Abs(cx - ActiveZoneCentre.X);
            int dy = Math.Abs(cy - ActiveZoneCentre.Y);
            int dz = Math.Abs(cz - ActiveZoneCentre.Z);
            int maxDelta = Math.Max(dx, Math.Max(dy, dz));
            if (maxDelta > SimConfig.ActiveZoneRadiusChunks)
            {
                // Allow neighbour-woken chunks through regardless of zone.
                if (!chunk.WasWokenByNeighbour)
                    continue;
            }

            _activeList.Add(chunk);
            // Border wake is a one-tick override so chunks can respond once and then
            // return to normal zone/sleep behavior.
            chunk.WasWokenByNeighbour = false;
            if (_activeList.Count >= SimConfig.MaxActiveChunks)
                break;
        }

        return _activeList;
    }

    /// <summary>
    /// Called after each tick. Accumulates idle time and puts settled chunks to sleep.
    /// </summary>
    public void EvaluateSleep(float deltaSeconds)
    {
        foreach (var c in _world.AllChunks())
        {
            if (!c.IsAwake) continue;

            c.IdleTimer += deltaSeconds;
            if (c.IdleTimer >= SimConfig.ChunkIdleSecondsToSleep)
                c.TrySleep();
        }
    }

    /// <summary>Force-wakes all chunks overlapping a world-space sphere.</summary>
    public void WakeSphere(Microsoft.Xna.Framework.Vector3 centre, float radius)
    {
        int cs = SimConfig.ChunkSize;
        int minCX = Math.Max(0, (int)((centre.X - radius) / cs));
        int minCY = Math.Max(0, (int)((centre.Y - radius) / cs));
        int minCZ = Math.Max(0, (int)((centre.Z - radius) / cs));
        int maxCX = Math.Min(_world.ChunksX - 1, (int)((centre.X + radius) / cs));
        int maxCY = Math.Min(_world.ChunksY - 1, (int)((centre.Y + radius) / cs));
        int maxCZ = Math.Min(_world.ChunksZ - 1, (int)((centre.Z + radius) / cs));

        for (int cz = minCZ; cz <= maxCZ; cz++)
        for (int cy = minCY; cy <= maxCY; cy++)
        for (int cx = minCX; cx <= maxCX; cx++)
            _world.WakeChunk(cx, cy, cz);

        // Update active zone centre.
        var (ccx, ccy, ccz) = VoxelWorld.WorldToChunkCoord((int)centre.X, (int)centre.Y, (int)centre.Z);
        ActiveZoneCentre = new Vector3Int(ccx, ccy, ccz);
    }
}
