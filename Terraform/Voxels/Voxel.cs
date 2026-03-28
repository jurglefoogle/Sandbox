using System.Runtime.InteropServices;

namespace Terraform.Voxels;

/// <summary>
/// Core voxel data. Kept blittable for cache efficiency.
/// Total size: 8 bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct Voxel
{
    // ── Bit flags packed into Flags byte ─────────────────────────────────────
    private const byte FlagIsSettled  = 1 << 0;
    private const byte FlagHasGrass   = 1 << 1;
    private const byte FlagUpdated    = 1 << 2;  // set this tick, prevents double-move

    public MaterialType Type;    // 1 byte
    public byte         Density; // 0-255, isovalue input for Marching Cubes
    public byte         Moisture;// 0-255, affects dirt cohesion
    public byte         Flags;   // bit-packed: IsSettled | HasGrass | Updated
    public float        VelocityY; // vertical accumulated velocity (4 bytes)

    // ── Convenience constructors ──────────────────────────────────────────────
    public static Voxel Air  => new Voxel { Type = MaterialType.Air,  Density = 0   };
    public static Voxel Dirt => new Voxel { Type = MaterialType.Dirt, Density = 220 };
    public static Voxel Sand => new Voxel { Type = MaterialType.Sand, Density = 200 };
    public static Voxel Water=> new Voxel { Type = MaterialType.Water,Density = 160 };

    // ── Flag accessors ────────────────────────────────────────────────────────
    public bool IsSettled
    {
        readonly get => (Flags & FlagIsSettled) != 0;
        set { if (value) Flags |= FlagIsSettled; else Flags &= unchecked((byte)~FlagIsSettled); }
    }

    public bool HasGrass
    {
        readonly get => (Flags & FlagHasGrass) != 0;
        set { if (value) Flags |= FlagHasGrass; else Flags &= unchecked((byte)~FlagHasGrass); }
    }

    public bool Updated
    {
        readonly get => (Flags & FlagUpdated) != 0;
        set { if (value) Flags |= FlagUpdated; else Flags &= unchecked((byte)~FlagUpdated); }
    }

    /// <summary>True when this voxel is a solid that blocks flow and displacement.</summary>
    public readonly bool IsSolid => Type is MaterialType.Dirt or MaterialType.Sand;

    /// <summary>True when the voxel can be displaced by denser material (lower density than threshold).</summary>
    public readonly bool IsDisplaceable(Voxel by) => Density < by.Density;

    public readonly override string ToString() =>
        $"{Type}(D={Density},M={Moisture},G={HasGrass},S={IsSettled},Vy={VelocityY:F1})";
}
