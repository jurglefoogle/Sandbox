using Terraform.Simulation;

namespace Terraform.Voxels.Behaviors;

/// <summary>
/// Grass spreading logic — runs on Dirt voxels with HasGrass=true via DirtBehavior.
/// Grass is a property of Dirt, not a separate MaterialType.
/// </summary>
internal static class GrassBehavior
{
    // ~0.1% chance of spreading per tick to an eligible neighbour.
    private const uint GrassSpreadThreshold = (uint)(uint.MaxValue * 0.001);

    private static readonly (int dx, int dz)[] s_cardinals =
        { (-1,0),(1,0),(0,-1),(0,1) };

    /// <summary>
    /// Attempts to spread grass from the voxel at (wx,wy,wz) to an adjacent
    /// air-exposed dirt cell. Called from DirtBehavior when HasGrass == true.
    /// </summary>
    public static void TrySpread(int wx, int wy, int wz, VoxelWorld world, SimulationContext ctx)
    {
        int attempts = Math.Max(1, ctx.GrassSpreadAttempts);
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            // Fast probabilistic early-out (no spread most attempts).
            uint seed = (uint)(ctx.WorldSeed ^ (int)(ctx.Tick + attempt)
                             ^ (wx * 1664525 + wy * 22695477 + wz * 1013904223));
            seed = seed * 1664525u + 1013904223u;
            if (seed > GrassSpreadThreshold) continue;

            // Pick one random cardinal direction to probe.
            int dirIdx = (int)(seed >> 28) % 4;
            var (dx, dz) = s_cardinals[dirIdx];

            // Check the neighbour at same Y and one below for an eligible dirt voxel.
            for (int dy = 0; dy >= -1; dy--)
            {
                int nx = wx + dx, ny = wy + dy, nz = wz + dz;
                if (!world.IsInBounds(nx, ny, nz)) continue;

                var target = world.Get(nx, ny, nz);
                if (target.Type != MaterialType.Dirt || target.HasGrass) continue;

                // Target dirt must have air directly above it (surface-exposed).
                if (!world.IsInBounds(nx, ny + 1, nz)) continue;
                if (world.Get(nx, ny + 1, nz).Type != MaterialType.Air) continue;

                target.HasGrass = true;
                world.Set(nx, ny, nz, target);
                return;
            }
        }
    }
}
