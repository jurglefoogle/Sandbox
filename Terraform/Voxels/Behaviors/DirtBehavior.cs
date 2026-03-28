using System;
using Terraform.Config;
using Terraform.Simulation;

namespace Terraform.Voxels.Behaviors;

/// <summary>
/// Dirt: cohesion-based stability, moisture accumulation, mud flow when saturated.
/// Supports grass spreading via GrassBehavior.
/// </summary>
public sealed class DirtBehavior : IMaterialBehavior
{
    public byte GetDensity() => 220;
    public bool CanDisplace(MaterialType other) => other is MaterialType.Air;

    // Offsets for 6-face neighbours (cardinal directions).
    private static readonly (int dx, int dy, int dz)[] s_sixFaces =
        { (-1,0,0),(1,0,0),(0,-1,0),(0,1,0),(0,0,-1),(0,0,1) };

    // Diagonal-horizontal: used for slope-slide collapse.
    private static readonly (int dx, int dz)[] s_diagonals =
        { (-1,-1),(-1,1),(1,-1),(1,1) };

    // Cardinal-horizontal: used for mud lateral flow.
    private static readonly (int dx, int dz)[] s_cardinals =
        { (-1,0),(1,0),(0,-1),(0,1) };

    public void Update(int wx, int wy, int wz, VoxelWorld world, SimulationContext ctx)
    {
        var voxel = world.Get(wx, wy, wz);
        if (voxel.Type != MaterialType.Dirt || voxel.Updated) return;

        // Snapshot original state so we can skip the write when nothing changed.
        byte origMoisture = voxel.Moisture;
        bool origGrass    = voxel.HasGrass;
        bool origSettled  = voxel.IsSettled;

        // ── Moisture ─────────────────────────────────────────────────────────
        bool adjacentWater = false;
        foreach (var (dx, dy, dz) in s_sixFaces)
        {
            int nx = wx + dx, ny = wy + dy, nz = wz + dz;
            if (world.IsInBounds(nx, ny, nz) &&
                world.Get(nx, ny, nz).Type == MaterialType.Water)
            { adjacentWater = true; break; }
        }

        if (adjacentWater)
        {
            voxel.Moisture = (byte)Math.Min(255,
                voxel.Moisture + SimConfig.MoistureGainPerTickWaterContact);
        }
        else if (voxel.Moisture > 0 && (ctx.Tick % 10) == 0)
        {
            // MoistureDecayPerTick = 0.1 → 1 point per 10 ticks.
            voxel.Moisture--;
        }

        // ── Grass flood-kill ──────────────────────────────────────────────────
        if (voxel.HasGrass && voxel.Moisture >= (byte)SimConfig.DirtMoistureWetThreshold)
            voxel.HasGrass = false;

        // ── Grass spread ──────────────────────────────────────────────────────
        if (voxel.HasGrass)
            GrassBehavior.TrySpread(wx, wy, wz, world, ctx);

        // ── Cohesion check ────────────────────────────────────────────────────
        int solidN = CountSolidNeighbors(wx, wy, wz, world);
        if (voxel.HasGrass) solidN += 2; // grass root network adds binding

        if (solidN >= SimConfig.DirtCohesionNeighborThreshold)
        {
            voxel.IsSettled = true;
            // Skip the write entirely when nothing changed. This is the common case
            // for all stable, dry terrain and eliminates constant Version++ / dirty-mark
            // churn that was causing rebuild queue thrash and ~2 FPS.
            if (voxel.IsSettled == origSettled &&
                voxel.Moisture  == origMoisture &&
                voxel.HasGrass  == origGrass)
                return;
            voxel.Updated = true;
            world.Set(wx, wy, wz, voxel);
            return;
        }

        // ── Collapse / fall ───────────────────────────────────────────────────
        voxel.IsSettled = false;

        // Hoisted stackalloc buffers (CA2014 compliance).
        Span<(int, int)> buf = stackalloc (int, int)[4];

        // Straight down.
        if (TryFall(world, wx, wy - 1, wz, ref voxel, wx, wy, wz)) return;

        // Diagonal-down (slope collapse).
        Shuffle4(wx, wy, wz, ctx, s_diagonals, buf);
        foreach (var (dx, dz) in buf)
        {
            if (TryFall(world, wx + dx, wy - 1, wz + dz, ref voxel, wx, wy, wz)) return;
        }

        // ── Mud flow (lateral) ────────────────────────────────────────────────
        if (voxel.Moisture >= (byte)SimConfig.DirtMoistureWetThreshold)
        {
            Shuffle4(wx, wy, wz, ctx, s_cardinals, buf, salt: 0x5A5A5A5A);
            foreach (var (dx, dz) in buf)
            {
                if (TrySlide(world, wx + dx, wy, wz + dz, ref voxel, wx, wy, wz)) return;
            }
        }

        // Could not move — write back updated moisture/grass.
        voxel.Updated = true;
        world.Set(wx, wy, wz, voxel);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool TryFall(VoxelWorld world, int tx, int ty, int tz,
                                 ref Voxel voxel, int sx, int sy, int sz)
    {
        if (!world.IsInBounds(tx, ty, tz)) return false;
        if (world.Get(tx, ty, tz).Type != MaterialType.Air) return false;
        voxel.Updated = true;
        world.Set(tx, ty, tz, voxel);
        world.Set(sx, sy, sz, Voxel.Air);
        return true;
    }

    private static bool TrySlide(VoxelWorld world, int tx, int ty, int tz,
                                  ref Voxel voxel, int sx, int sy, int sz)
    {
        if (!world.IsInBounds(tx, ty, tz)) return false;
        if (world.Get(tx, ty, tz).Type != MaterialType.Air) return false;
        voxel.Updated = true;
        world.Set(tx, ty, tz, voxel);
        world.Set(sx, sy, sz, Voxel.Air);
        return true;
    }

    private static int CountSolidNeighbors(int wx, int wy, int wz, VoxelWorld world)
    {
        int count = 0;
        foreach (var (dx, dy, dz) in s_sixFaces)
        {
            int nx = wx + dx, ny = wy + dy, nz = wz + dz;
            if (world.IsInBounds(nx, ny, nz) && world.Get(nx, ny, nz).IsSolid)
                count++;
        }
        return count;
    }

    /// <summary>
    /// Fills <paramref name="buf"/> with a seeded-random permutation of
    /// <paramref name="src"/> (must both be length 4). Optional <paramref name="salt"/>
    /// differentiates multiple calls at the same position in the same tick.
    /// </summary>
    private static void Shuffle4(int wx, int wy, int wz, SimulationContext ctx,
                                  (int, int)[] src, Span<(int, int)> buf,
                                  int salt = 0)
    {
        for (int i = 0; i < 4; i++) buf[i] = src[i];
        uint seed = (uint)(ctx.WorldSeed ^ (int)ctx.Tick ^ salt
                         ^ (wx * 1664525 + wy * 22695477 + wz * 1013904223));
        for (int i = 3; i > 0; i--)
        {
            seed = seed * 1664525u + 1013904223u;
            int j = (int)(seed >> 28) % (i + 1);
            if (j < 0) j += i + 1;
            (buf[i], buf[j]) = (buf[j], buf[i]);
        }
    }
}

