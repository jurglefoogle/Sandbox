using System;
using Terraform.Config;
using Terraform.Simulation;

namespace Terraform.Voxels.Behaviors;

/// <summary>
/// Water: falls under gravity, spreads laterally on solid surfaces.
/// Wets adjacent dirt voxels each tick.
/// </summary>
public sealed class WaterBehavior : IMaterialBehavior
{
    public byte GetDensity() => 160;
    public bool CanDisplace(MaterialType other) => other is MaterialType.Air;

    private static readonly (int dx, int dz)[] s_cardinals =
        { (-1,0),(1,0),(0,-1),(0,1) };

    public void Update(int wx, int wy, int wz, VoxelWorld world, SimulationContext ctx)
    {
        var voxel = world.Get(wx, wy, wz);
        if (voxel.Type != MaterialType.Water || voxel.Updated) return;

        bool originalSettled = voxel.IsSettled;

        // ── Wet adjacent dirt ──────────────────────────────────────────────────
        WetAdjacentDirt(wx, wy, wz, world);

        // ── Fall straight down ────────────────────────────────────────────────
        if (world.IsInBounds(wx, wy - 1, wz) &&
            world.Get(wx, wy - 1, wz).Type == MaterialType.Air)
        {
            voxel.IsSettled = false;
            voxel.Updated = true;
            world.Set(wx, wy - 1, wz, voxel);
            world.Set(wx, wy, wz, Voxel.Air);
            return;
        }

        // ── Lateral spread ────────────────────────────────────────────────────
        // Hoisted stackalloc — Fischer-Yates on 4 cardinals (CA2014 compliant).
        Span<(int, int)> dirs = stackalloc (int, int)[4];
        Shuffle4(wx, wy, wz, ctx, dirs);

        // Prefer cells that have a solid floor (prevents water floating in air).
        foreach (var (dx, dz) in dirs)
        {
            int nx = wx + dx, nz = wz + dz;
            if (!world.IsInBounds(nx, wy, nz)) continue;
            if (world.Get(nx, wy, nz).Type != MaterialType.Air) continue;
            // Only spread laterally when there is ground beneath the target cell.
            bool hasFloor = world.IsInBounds(nx, wy - 1, nz) &&
                            world.Get(nx, wy - 1, nz).Type != MaterialType.Air;
            if (!hasFloor) continue;

            voxel.IsSettled = false;
            voxel.Updated = true;
            world.Set(nx, wy, nz, voxel);
            world.Set(wx, wy, wz, Voxel.Air);
            return;
        }

        // Secondary pass: spread even without floor (allows falling into pits).
        foreach (var (dx, dz) in dirs)
        {
            int nx = wx + dx, nz = wz + dz;
            if (!world.IsInBounds(nx, wy, nz)) continue;
            if (world.Get(nx, wy, nz).Type != MaterialType.Air) continue;

            voxel.IsSettled = false;
            voxel.Updated = true;
            world.Set(nx, wy, nz, voxel);
            world.Set(wx, wy, wz, Voxel.Air);
            return;
        }

        // Could not move.
        voxel.IsSettled = true;
        if (voxel.IsSettled != originalSettled)
            world.Set(wx, wy, wz, voxel);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static void WetAdjacentDirt(int wx, int wy, int wz, VoxelWorld world)
    {
        Span<(int dx, int dy, int dz)> faces = stackalloc (int, int, int)[6]
        {
            (-1,0,0),(1,0,0),(0,-1,0),(0,1,0),(0,0,-1),(0,0,1)
        };
        foreach (var (dx, dy, dz) in faces)
        {
            int nx = wx + dx, ny = wy + dy, nz = wz + dz;
            if (!world.IsInBounds(nx, ny, nz)) continue;
            var n = world.Get(nx, ny, nz);
            if (n.Type != MaterialType.Dirt) continue;
            byte newMoisture = (byte)Math.Min(255, n.Moisture + SimConfig.MoistureGainPerTickWaterContact);
            if (newMoisture == n.Moisture) continue; // already saturated — skip no-op write
            n.Moisture = newMoisture;
            world.Set(nx, ny, nz, n);
        }
    }

    private static void Shuffle4(int wx, int wy, int wz, SimulationContext ctx,
                                  Span<(int, int)> buf)
    {
        for (int i = 0; i < 4; i++) buf[i] = s_cardinals[i];
        uint seed = (uint)(ctx.WorldSeed ^ (int)ctx.Tick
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

