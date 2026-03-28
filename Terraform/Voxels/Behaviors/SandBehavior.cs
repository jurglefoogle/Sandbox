using Terraform.Simulation;
using Terraform.Config;

namespace Terraform.Voxels.Behaviors;

/// <summary>
/// Granular sand: falls under gravity, settles at ~35° angle of repose.
/// Uses deterministic per-voxel-per-tick randomised diagonal order.
/// </summary>
public sealed class SandBehavior : IMaterialBehavior
{
    public byte GetDensity() => 200;
    public bool CanDisplace(MaterialType other) =>
        other is MaterialType.Air or MaterialType.Water;

    private static readonly (int dx, int dz)[] s_diagonals =
        { (-1, -1), (-1,  1), (1, -1), (1,  1) };

    public void Update(int wx, int wy, int wz, VoxelWorld world, SimulationContext ctx)
    {
        var voxel = world.Get(wx, wy, wz);
        if (voxel.Type != MaterialType.Sand || voxel.Updated) return;

        // Accumulate gravity into velocity.
        float vy = voxel.VelocityY - SimConfig.Gravity;
        if (vy < -SimConfig.TerminalVelocity) vy = -SimConfig.TerminalVelocity;

        bool hasImmediateWaterTarget = HasImmediateWaterTarget(world, wx, wy, wz);

        // Attempt to move as many steps as velocity demands.
        int steps = (int)Math.Abs(vy);
        if (steps == 0 && vy >= -1.0f && !hasImmediateWaterTarget)
        {
            // Sub-voxel accumulation — not enough to move yet.
            voxel.VelocityY = vy;
            var updated = voxel;
            updated.Updated = true;
            world.Set(wx, wy, wz, updated);
            return;
        }
        if (steps == 0) steps = 1;

        int curX = wx, curY = wy, curZ = wz;
        bool moved = false;

        // Pre-allocate outside the loop to satisfy CA2014 (stackalloc must not be in loops).
        Span<(int, int)> diags = stackalloc (int, int)[4];

        for (int s = 0; s < steps && !moved; s++)
        {
            int targetY = curY - 1;

            // 1. Try directly below.
            if (TryMove(world, ctx, ref curX, ref curY, ref curZ, curX, targetY, curZ))
            {
                moved = true;
                break;
            }

            // 2. Try 4 diagonal-down positions in seeded-random order.
            ShuffleDiagonals(wx, wy, wz, ctx, diags);
            foreach (var (dx, dz) in diags)
            {
                if (TryMove(world, ctx, ref curX, ref curY, ref curZ, curX + dx, targetY, curZ + dz))
                {
                    moved = true;
                    break;
                }
            }
        }

        if (moved)
        {
            voxel.VelocityY = vy;
            voxel.IsSettled = false;
            voxel.Updated   = true;
            var displaced = world.Get(curX, curY, curZ);
            world.Set(curX, curY, curZ, voxel);

            if (displaced.Type == MaterialType.Water)
            {
                displaced.VelocityY = 0;
                displaced.IsSettled = false;
                displaced.Updated   = true;
                world.Set(wx, wy, wz, displaced);
            }
            else
            {
                world.Set(wx, wy, wz, Voxel.Air);
            }
        }
        else
        {
            // Could not move — check repose stability.
            voxel.VelocityY = 0;
            voxel.IsSettled = IsAtRepose(world, wx, wy, wz);
            voxel.Updated   = true;
            world.Set(wx, wy, wz, voxel);
        }
    }

    private static bool TryMove(VoxelWorld world, SimulationContext ctx,
                                 ref int curX, ref int curY, ref int curZ,
                                 int tx, int ty, int tz)
    {
        if (!world.IsInBounds(tx, ty, tz)) return false;
        var target = world.Get(tx, ty, tz);
        if (target.Type is MaterialType.Air or MaterialType.Water)
        {
            curX = tx; curY = ty; curZ = tz;
            return true;
        }
        return false;
    }

    private static bool HasImmediateWaterTarget(VoxelWorld world, int wx, int wy, int wz)
    {
        if (world.IsInBounds(wx, wy - 1, wz) && world.Get(wx, wy - 1, wz).Type == MaterialType.Water)
            return true;

        foreach (var (dx, dz) in s_diagonals)
        {
            int tx = wx + dx;
            int ty = wy - 1;
            int tz = wz + dz;
            if (world.IsInBounds(tx, ty, tz) && world.Get(tx, ty, tz).Type == MaterialType.Water)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns a deterministic-random permutation of the 4 diagonal offsets.
    /// Seed = world seed XOR tick XOR voxel position hash.
    /// </summary>
    private static void ShuffleDiagonals(int wx, int wy, int wz, SimulationContext ctx, Span<(int dx, int dz)> diags)
    {
        // Fisher-Yates on a local 4-element copy using a fast integer hash.
        for (int i = 0; i < 4; i++) diags[i] = s_diagonals[i];

        uint seed = (uint)(ctx.WorldSeed ^ (int)ctx.Tick ^ (wx * 1664525 + wy * 22695477 + wz * 1013904223));
        for (int i = 3; i > 0; i--)
        {
            seed = seed * 1664525u + 1013904223u;
            int j = (int)(seed >> 28) % (i + 1);
            if (j < 0) j += i + 1;
            (diags[i], diags[j]) = (diags[j], diags[i]);
        }
    }

    private static bool IsAtRepose(VoxelWorld world, int wx, int wy, int wz)
    {
        // Sand is settled when fully surrounded below / has two+ solid lateral supports.
        int solidLateral = 0;
        var laterals = new[] { (-1, 0), (1, 0), (0, -1), (0, 1) };
        foreach (var (dx, dz) in laterals)
        {
            var n = world.Get(wx + dx, wy, wz + dz);
            if (n.IsSolid) solidLateral++;
        }
        var below = world.Get(wx, wy - 1, wz);
        return below.IsSolid && solidLateral >= 2;
    }
}
