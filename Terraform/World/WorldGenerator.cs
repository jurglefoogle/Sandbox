using Terraform.Config;
using Terraform.Voxels;
using Terraform.Simulation;

namespace Terraform.World;

/// <summary>
/// Generates initial world state from a seed using fractional Brownian motion noise.
/// Pure function: takes a seed, fills the given VoxelWorld, returns timings.
/// </summary>
public static class WorldGenerator
{
    /// <summary>
    /// Synchronously fills the world with procedural terrain.
    /// </summary>
    public static void Generate(VoxelWorld world, int seed)
    {
        SimConfig.WorldSeed = seed;

        int sx = world.VoxelsX;
        int sy = world.VoxelsY;
        int sz = world.VoxelsZ;

        var noise = new NoiseHelper(seed);
        var rng   = new Random(seed);

        // ── Stage 1: heightmap ────────────────────────────────────────────────
        var heightmap = new int[sx, sz];
        for (int x = 0; x < sx; x++)
        for (int z = 0; z < sz; z++)
        {
            float n  = noise.FBm(x * SimConfig.NoiseFrequency, z * SimConfig.NoiseFrequency,
                                 SimConfig.NoiseOctaves, SimConfig.NoiseLacunarity, SimConfig.NoiseGain);
            float h  = (n + 1f) * 0.5f * SimConfig.TerrainAmplitude;
            int   baseY = sy / 2;
            heightmap[x, z] = Math.Clamp((int)(baseY + h), 1, sy - 2);
        }

        // ── Stage 2: terrain fill ─────────────────────────────────────────────
        for (int x = 0; x < sx; x++)
        for (int z = 0; z < sz; z++)
        {
            int top = heightmap[x, z];
            for (int y = 0; y <= top; y++)
            {
                Voxel v;
                if      (y == top)              { v = Voxel.Dirt; v.HasGrass = true; }
                else if (y >= top - SimConfig.DirtSubLayers) v = Voxel.Dirt;
                else                            v = Voxel.Dirt; // dense bedrock also dirt for now
                world.SetImmediate(x, y, z, v);
            }
        }

        // ── Stage 3: sand patches ─────────────────────────────────────────────
        int patchCount = (int)(sx * sz * SimConfig.SandPatchChance / (float)(SimConfig.SandPatchMaxRadius * SimConfig.SandPatchMaxRadius));
        patchCount = Math.Max(patchCount, 2);
        for (int p = 0; p < patchCount; p++)
        {
            int px   = rng.Next(sx);
            int pz   = rng.Next(sz);
            int pr   = rng.Next(SimConfig.SandPatchMinRadius, SimConfig.SandPatchMaxRadius + 1);
            int pdep = rng.Next(SimConfig.SandPatchMinDepth,  SimConfig.SandPatchMaxDepth  + 1);

            for (int x = px - pr; x <= px + pr; x++)
            for (int z = pz - pr; z <= pz + pr; z++)
            {
                if (!world.IsInBounds(x, 0, z)) continue;
                int dist2 = (x - px) * (x - px) + (z - pz) * (z - pz);
                if (dist2 > pr * pr) continue;

                int top = heightmap[x, z];
                for (int y = top; y >= Math.Max(0, top - pdep); y--)
                {
                    if (world.Get(x, y, z).Type != MaterialType.Air)
                        world.SetImmediate(x, y, z, Voxel.Sand);
                }
            }
        }

        // ── Stage 4: water table ──────────────────────────────────────────────
        int wt = SimConfig.WaterTableY;
        for (int x = 0; x < sx; x++)
        for (int z = 0; z < sz; z++)
        for (int y = 0; y <= wt; y++)
        {
            if (world.Get(x, y, z).Type == MaterialType.Air)
                world.SetImmediate(x, y, z, Voxel.Water);
        }

        // ── Stage 5: density smoothing ────────────────────────────────────────
        if (SimConfig.ApplyDensitySmoothing)
            SmoothDensity(world);

        // ── Stage 6: wake all chunks for initial settlement ───────────────────
        world.WakeAllChunks();
    }

    private static void SmoothDensity(VoxelWorld world)
    {
        // Simple 3-tap box blur on density field.
        int sx = world.VoxelsX, sy = world.VoxelsY, sz = world.VoxelsZ;
        var smoothed = new byte[sx * sy * sz];

        for (int x = 1; x < sx - 1; x++)
        for (int y = 1; y < sy - 1; y++)
        for (int z = 1; z < sz - 1; z++)
        {
            var v = world.Get(x, y, z);
            if (v.Type == MaterialType.Air) continue;

            int sum = 0, count = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                var n = world.Get(x + dx, y + dy, z + dz);
                sum += n.Density;
                count++;
            }
            smoothed[x + y * sx + z * sx * sy] = (byte)(sum / count);
        }

        for (int x = 1; x < sx - 1; x++)
        for (int y = 1; y < sy - 1; y++)
        for (int z = 1; z < sz - 1; z++)
        {
            int index = x + y * sx + z * sx * sy;
            byte density = smoothed[index];
            if (density == 0) continue;

            var v = world.Get(x, y, z);
            if (v.Type == MaterialType.Air) continue;

            v.Density = density;
            world.SetImmediate(x, y, z, v);
        }
    }
}
