using Microsoft.Xna.Framework;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Input;

/// <summary>Result of a DDA raycast — safe to read only when Hit is true.</summary>
public struct RaycastHit
{
    public bool         Hit;
    public int          VoxelX, VoxelY, VoxelZ;
    public int          PrevX,  PrevY,  PrevZ;   // last air cell before hit (placement target)
    public Vector3      WorldPos;
    public Vector3      SurfaceNormal;
    public MaterialType MaterialAtHit;
}

/// <summary>
/// DDA (Amanatides & Woo) voxel ray traversal.
/// Returns the first solid voxel the ray intersects and the surface normal.
/// </summary>
public static class Raycaster
{

    public static RaycastHit Cast(Ray ray, VoxelWorld world, float maxDistance)
    {
        var result = new RaycastHit { Hit = false };

        // Current voxel from ray origin.
        int x = (int)Math.Floor(ray.Position.X);
        int y = (int)Math.Floor(ray.Position.Y);
        int z = (int)Math.Floor(ray.Position.Z);

        int prevX = x, prevY = y, prevZ = z;

        float dx = ray.Direction.X;
        float dy = ray.Direction.Y;
        float dz = ray.Direction.Z;

        int stepX = dx > 0 ? 1 : (dx < 0 ? -1 : 0);
        int stepY = dy > 0 ? 1 : (dy < 0 ? -1 : 0);
        int stepZ = dz > 0 ? 1 : (dz < 0 ? -1 : 0);

        float tMaxX = dx != 0 ? (dx > 0 ? (MathF.Floor(ray.Position.X) + 1 - ray.Position.X) / dx
                                         : (ray.Position.X - MathF.Floor(ray.Position.X)) / -dx) : float.MaxValue;
        float tMaxY = dy != 0 ? (dy > 0 ? (MathF.Floor(ray.Position.Y) + 1 - ray.Position.Y) / dy
                                         : (ray.Position.Y - MathF.Floor(ray.Position.Y)) / -dy) : float.MaxValue;
        float tMaxZ = dz != 0 ? (dz > 0 ? (MathF.Floor(ray.Position.Z) + 1 - ray.Position.Z) / dz
                                         : (ray.Position.Z - MathF.Floor(ray.Position.Z)) / -dz) : float.MaxValue;

        float tDeltaX = dx != 0 ? Math.Abs(1f / dx) : float.MaxValue;
        float tDeltaY = dy != 0 ? Math.Abs(1f / dy) : float.MaxValue;
        float tDeltaZ = dz != 0 ? Math.Abs(1f / dz) : float.MaxValue;

        var normal = Vector3.Zero;
        float t    = 0;

        while (t < maxDistance)
        {
            if (world.IsInBounds(x, y, z))
            {
                var v = world.Get(x, y, z);
                if (v.Type != MaterialType.Air)
                {
                    result.Hit           = true;
                    result.VoxelX        = x;
                    result.VoxelY        = y;
                    result.VoxelZ        = z;
                    result.PrevX         = prevX;
                    result.PrevY         = prevY;
                    result.PrevZ         = prevZ;
                    result.WorldPos      = ray.Position + ray.Direction * t;
                    result.SurfaceNormal = normal;
                    result.MaterialAtHit = v.Type;
                    return result;
                }
            }

            prevX = x; prevY = y; prevZ = z;

            if (tMaxX < tMaxY && tMaxX < tMaxZ)
            {
                t     = tMaxX;
                x    += stepX;
                tMaxX += tDeltaX;
                normal = new Vector3(-stepX, 0, 0);
            }
            else if (tMaxY < tMaxZ)
            {
                t     = tMaxY;
                y    += stepY;
                tMaxY += tDeltaY;
                normal = new Vector3(0, -stepY, 0);
            }
            else
            {
                t     = tMaxZ;
                z    += stepZ;
                tMaxZ += tDeltaZ;
                normal = new Vector3(0, 0, -stepZ);
            }
        }

        return result;
    }
}
