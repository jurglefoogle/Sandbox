using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraform.Simulation;
using Terraform.Voxels;
using Terraform.Config;

namespace Terraform.Rendering;

/// <summary>
/// Phase-1 debug renderer: draws each exposed (non-Air) voxel as a coloured cube.
/// Uses VertexPositionColor with simple baked face-shading.
/// Replaced by ChunkMeshBuilder/MeshRenderer in Phase 2.
/// </summary>
public sealed class DebugVoxelRenderer : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly VoxelWorld     _world;
    private readonly BasicEffect    _effect;

    private VertexBuffer? _vb;
    private IndexBuffer?  _ib;

    // Maximum number of visible voxels we pre-allocate buffers for.
    private const int MaxVisibleVoxels = 32768;
    private const int VertsPerVoxel    = 24;   // 4 verts × 6 faces
    private const int IndicesPerVoxel  = 36;   // 6 indices × 6 faces

    private readonly VertexPositionColor[] _verts   = new VertexPositionColor[MaxVisibleVoxels * VertsPerVoxel];
    private readonly short[]               _indices = new short[MaxVisibleVoxels * IndicesPerVoxel];

    // Face brightness multipliers for simple baked lighting.
    private static readonly float[] FaceBrightness = { 0.6f, 0.6f, 0.4f, 1.0f, 0.7f, 0.7f };

    // Face-local vertex offsets and winding for a unit cube.
    private static readonly (Vector3, Vector3, Vector3, Vector3)[] FaceCorners =
    {
        // -X (West)
        (new(0,0,1), new(0,1,1), new(0,1,0), new(0,0,0)),
        // +X (East)
        (new(1,0,0), new(1,1,0), new(1,1,1), new(1,0,1)),
        // -Y (Down)
        (new(0,0,0), new(1,0,0), new(1,0,1), new(0,0,1)),
        // +Y (Up)
        (new(0,1,1), new(1,1,1), new(1,1,0), new(0,1,0)),
        // -Z (South)
        (new(0,0,0), new(0,1,0), new(1,1,0), new(1,0,0)),
        // +Z (North)
        (new(1,0,1), new(1,1,1), new(0,1,1), new(0,0,1)),
    };

    public DebugVoxelRenderer(GraphicsDevice gd, VoxelWorld world)
    {
        _gd    = gd;
        _world = world;
        _effect = new BasicEffect(gd)
        {
            VertexColorEnabled = true,
            LightingEnabled    = false,
            FogEnabled         = true,
            FogStart           = RenderPalette.FogStart,
            FogEnd             = RenderPalette.FogEnd,
            FogColor           = RenderPalette.SkyColor.ToVector3(),
        };
    }

    public void Draw(Camera camera)
    {
        _effect.View       = camera.View;
        _effect.Projection = camera.Projection;
        _effect.World      = Matrix.Identity;

        int voxelCount = 0;
        int wx = _world.VoxelsX, wy = _world.VoxelsY, wz = _world.VoxelsZ;

        // Collect exposed voxels into CPU arrays.
        for (int y = 0; y < wy && voxelCount < MaxVisibleVoxels; y++)
        for (int z = 0; z < wz && voxelCount < MaxVisibleVoxels; z++)
        for (int x = 0; x < wx && voxelCount < MaxVisibleVoxels; x++)
        {
            var v = _world.Get(x, y, z);
            if (v.Type == MaterialType.Air) continue;
            if (IsFullyBuried(x, y, z)) continue;

            Color baseColor = MaterialColor(v);
            int   vi        = voxelCount * VertsPerVoxel;
            int   ii        = voxelCount * IndicesPerVoxel;
            var   origin    = new Vector3(x, y, z);

            for (int f = 0; f < 6; f++)
            {
                float brightness = FaceBrightness[f];
                Color fc = new Color(
                    (byte)(baseColor.R * brightness),
                    (byte)(baseColor.G * brightness),
                    (byte)(baseColor.B * brightness));

                var (c0, c1, c2, c3) = FaceCorners[f];
                int fvi = vi + f * 4;
                _verts[fvi + 0] = new VertexPositionColor(origin + c0, fc);
                _verts[fvi + 1] = new VertexPositionColor(origin + c1, fc);
                _verts[fvi + 2] = new VertexPositionColor(origin + c2, fc);
                _verts[fvi + 3] = new VertexPositionColor(origin + c3, fc);

                int fii = ii + f * 6;
                short b = (short)(vi + f * 4);
                _indices[fii + 0] = b;
                _indices[fii + 1] = (short)(b + 1);
                _indices[fii + 2] = (short)(b + 2);
                _indices[fii + 3] = b;
                _indices[fii + 4] = (short)(b + 2);
                _indices[fii + 5] = (short)(b + 3);
            }
            voxelCount++;
        }

        if (voxelCount == 0) return;

        // Lazy-create or recreate GPU buffers if the vertex count has grown.
        int neededVerts   = voxelCount * VertsPerVoxel;
        int neededIndices = voxelCount * IndicesPerVoxel;

        if (_vb is null || _vb.VertexCount < neededVerts)
        {
            _vb?.Dispose();
            _vb = new DynamicVertexBuffer(_gd, typeof(VertexPositionColor), neededVerts, BufferUsage.WriteOnly);
        }
        if (_ib is null || _ib.IndexCount < neededIndices)
        {
            _ib?.Dispose();
            _ib = new DynamicIndexBuffer(_gd, IndexElementSize.SixteenBits, neededIndices, BufferUsage.WriteOnly);
        }

        _vb.SetData(_verts, 0, neededVerts);
        _ib.SetData(_indices, 0, neededIndices);

        _gd.SetVertexBuffer(_vb);
        _gd.Indices              = _ib;
        _gd.DepthStencilState    = DepthStencilState.Default;
        _gd.RasterizerState      = RasterizerState.CullCounterClockwise;
        _gd.BlendState           = BlendState.Opaque;

        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, neededIndices / 3);
        }
    }

    private bool IsFullyBuried(int x, int y, int z)
    {
        return _world.Get(x - 1, y, z).Type != MaterialType.Air &&
               _world.Get(x + 1, y, z).Type != MaterialType.Air &&
               _world.Get(x, y - 1, z).Type != MaterialType.Air &&
               _world.Get(x, y + 1, z).Type != MaterialType.Air &&
               _world.Get(x, y, z - 1).Type != MaterialType.Air &&
               _world.Get(x, y, z + 1).Type != MaterialType.Air;
    }

    private static Color MaterialColor(Voxel v) => v.Type switch
    {
        MaterialType.Dirt  => v.HasGrass ? RenderPalette.GrassColor : RenderPalette.DirtColor,
        MaterialType.Sand  => RenderPalette.SandColor,
        MaterialType.Water => RenderPalette.WaterColor,
        _                  => Color.Magenta,
    };

    public void Dispose()
    {
        _vb?.Dispose();
        _ib?.Dispose();
        _effect.Dispose();
    }
}
