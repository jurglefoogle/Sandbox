using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Diagnostics;
using Terraform.Simulation;
using Terraform.Config;

namespace Terraform.Rendering;

/// <summary>
/// Maintains a per-chunk VertexBuffer/IndexBuffer cache.
/// Rebuilds dirty chunks up to MaxDirtyRebuildPerFrame per call.
/// Renders opaque terrain, then transparent water in separate passes.
/// </summary>
public sealed class MeshRenderer : IDisposable
{
    private sealed class ChunkMesh : IDisposable
    {
        public VertexBuffer? Vb;
        public IndexBuffer?  Ib;
        public int           IndexCount;
        public int           OpaqueIndexCount;
        public int           TransparentIndexStart;
        public int           TransparentIndexCount;
        public uint          Version;   // chunk version when built
        public int           Lod;

        public void Dispose() { Vb?.Dispose(); Ib?.Dispose(); }
    }

    private readonly GraphicsDevice  _gd;
    private readonly VoxelWorld      _world;
    private readonly BasicEffect     _effect;
    private readonly BasicEffect     _waterEffect;

    // One slot per chunk in the world.
    private readonly ChunkMesh?[] _meshes;
    private readonly Queue<int>   _rebuildQueue = new();
    private readonly HashSet<int> _queued       = new();
    private readonly List<(float DistSq, int ChunkIndex)> _transparentDrawOrder = new();
    private readonly RasterizerState _solidRasterizer = new() { CullMode = CullMode.CullClockwiseFace };
    private readonly RasterizerState _transparentRasterizer = new() { CullMode = CullMode.CullClockwiseFace };

    public int   MeshRebuiltThisFrame { get; private set; }
    /// <summary>Wall-clock time spent processing the rebuild queue this frame (ms).</summary>
    public float LastRebuildMs         { get; private set; }
    public MeshRendererStats Stats     { get; private set; }

    public MeshRenderer(GraphicsDevice gd, VoxelWorld world)
    {
        _gd    = gd;
        _world = world;
        _meshes = new ChunkMesh?[world.ChunksX * world.ChunksY * world.ChunksZ];

        _effect = new BasicEffect(gd)
        {
            VertexColorEnabled  = true,
            LightingEnabled     = true,
            PreferPerPixelLighting = false,
            FogEnabled          = true,
            FogStart            = RenderPalette.FogStart,
            FogEnd              = RenderPalette.FogEnd,
            FogColor            = RenderPalette.SkyColor.ToVector3(),
        };
        _effect.DirectionalLight0.Enabled   = true;
        _effect.DirectionalLight0.Direction = RenderPalette.SunDirection;
        _effect.DirectionalLight0.DiffuseColor  = new Vector3(0.92f, 0.90f, 0.84f);
        _effect.AmbientLightColor = new Vector3(0.16f, 0.16f, 0.18f);

        _waterEffect = new BasicEffect(gd)
        {
            VertexColorEnabled = true,
            LightingEnabled    = false,
            Alpha              = 1f,
            FogEnabled         = true,
            FogStart           = RenderPalette.FogStart,
            FogEnd             = RenderPalette.FogEnd,
            FogColor           = RenderPalette.SkyColor.ToVector3(),
        };

        // Queue all chunks for initial build.
        int total = world.ChunksX * world.ChunksY * world.ChunksZ;
        for (int i = 0; i < total; i++) EnqueueRebuild(i);
    }

    public void EnqueueRebuild(int chunkIndex)
    {
        if (_queued.Add(chunkIndex))
            _rebuildQueue.Enqueue(chunkIndex);
    }

    /// <summary>
    /// Must be called each frame before Draw().
    /// Rebuilds up to MaxDirtyRebuildPerFrame dirty chunks.
    /// </summary>
    private readonly Stopwatch _rebuildSw = new();

    public void ProcessRebuildQueue(Camera camera)
    {
        _rebuildSw.Restart();
        MeshRebuiltThisFrame = 0;
        float buildCpuMs = 0f;
        float uploadMs = 0f;
        float maxBuildCpuMs = 0f;
        int profiledBuilds = 0;

        // Also check all render-dirty chunks from the world and enqueue them.
        foreach (var chunk in _world.AllChunks())
        {
            if (!chunk.IsDirty) continue;
            int idx = _world.ChunkIndex(chunk.ChunkCoord.X, chunk.ChunkCoord.Y, chunk.ChunkCoord.Z);
            if (_queued.Add(idx))
                _rebuildQueue.Enqueue(idx);
            chunk.IsDirty = false;
        }

        EnqueueLodChanges(camera);

        while (MeshRebuiltThisFrame < SimConfig.MaxDirtyRebuildPerFrame
               && _rebuildQueue.TryDequeue(out int ci))
        {
            _queued.Remove(ci);
            if (RebuildChunk(ci, camera, out float chunkBuildMs, out float chunkUploadMs))
            {
                buildCpuMs += chunkBuildMs;
                uploadMs += chunkUploadMs;
                maxBuildCpuMs = Math.Max(maxBuildCpuMs, chunkBuildMs);
                profiledBuilds++;
                MeshRebuiltThisFrame++;
            }

            if (MeshRebuiltThisFrame > 0 &&
                _rebuildSw.Elapsed.TotalMilliseconds >= SimConfig.MaxRebuildBudgetMs)
                break;
        }

        LastRebuildMs = (float)_rebuildSw.Elapsed.TotalMilliseconds;
        Stats = new MeshRendererStats(
            MeshesRebuilt: MeshRebuiltThisFrame,
            QueueDepth: _rebuildQueue.Count,
            QueueProcessMs: LastRebuildMs,
            BuildCpuMs: buildCpuMs,
            UploadMs: uploadMs,
            AverageBuildCpuMs: profiledBuilds > 0 ? buildCpuMs / profiledBuilds : 0f,
            MaxBuildCpuMs: maxBuildCpuMs,
            OpaqueDrawCalls: 0,
            TransparentDrawCalls: 0,
            OpaqueTriangles: 0,
            TransparentTriangles: 0,
            EstimatedGpuBytes: EstimateGpuBytes());
    }

    private bool RebuildChunk(int ci, Camera camera, out float buildCpuMs, out float uploadMs)
    {
        buildCpuMs = 0f;
        uploadMs = 0f;

        int cx = ci % _world.ChunksX;
        int cy = (ci / _world.ChunksX) % _world.ChunksY;
        int cz = ci / (_world.ChunksX * _world.ChunksY);
        var coord = new Vector3Int(cx, cy, cz);
        var chunk = _world.GetChunk(cx, cy, cz);

        int lod = ComputeLod(coord, camera);
        var existing = _meshes[ci];
        if (existing is not null && existing.Version == chunk.Version && existing.Lod == lod)
            return false;

        long buildStart = Stopwatch.GetTimestamp();
        if (ChunkMeshBuilder.Build(_world, coord, lod, out var data))
        {
            buildCpuMs = ElapsedMs(buildStart);

            var mesh = existing ?? new ChunkMesh();
            _meshes[ci] = mesh;
            long uploadStart = Stopwatch.GetTimestamp();

            // Rebuild vertex buffer.
            if (mesh.Vb is null || mesh.Vb.VertexCount < data.VertexCount)
            {
                mesh.Vb?.Dispose();
                mesh.Vb = new VertexBuffer(_gd, VertexPositionColorNormal.VertexDeclaration,
                                           data.VertexCount, BufferUsage.WriteOnly);
            }
            mesh.Vb.SetData(data.Vertices, 0, data.VertexCount);

            // Rebuild index buffer.
            if (mesh.Ib is null || mesh.Ib.IndexCount < data.IndexCount)
            {
                mesh.Ib?.Dispose();
                mesh.Ib = new IndexBuffer(_gd, IndexElementSize.ThirtyTwoBits,
                                          data.IndexCount, BufferUsage.WriteOnly);
            }
            mesh.Ib.SetData(data.Indices, 0, data.IndexCount);

            mesh.IndexCount = data.IndexCount;
            mesh.OpaqueIndexCount = data.OpaqueIndexCount;
            mesh.TransparentIndexStart = data.TransparentIndexStart;
            mesh.TransparentIndexCount = data.TransparentIndexCount;
            mesh.Version    = chunk.Version;
            mesh.Lod        = lod;
            uploadMs = ElapsedMs(uploadStart);
        }
        else
        {
            buildCpuMs = ElapsedMs(buildStart);

            // Chunk is all air — dispose old mesh.
            _meshes[ci]?.Dispose();
            _meshes[ci] = null;
        }

        return true;
    }

    private int ComputeLod(Vector3Int coord, Camera camera)
    {
        int cs = SimConfig.ChunkSize;
        var chunkCenter = new Vector3(
            (coord.X + 0.5f) * cs,
            (coord.Y + 0.5f) * cs,
            (coord.Z + 0.5f) * cs);
        float distChunks = Vector3.Distance(camera.Position, chunkCenter) / cs;

        if (distChunks > SimConfig.LodDistanceLod2 + SimConfig.LodHysteresis) return 2;
        if (distChunks > SimConfig.LodDistanceLod1 + SimConfig.LodHysteresis) return 1;
        return 0;
    }

    private void EnqueueLodChanges(Camera camera)
    {
        for (int ci = 0; ci < _meshes.Length; ci++)
        {
            var mesh = _meshes[ci];
            if (mesh is null)
                continue;

            int cx = ci % _world.ChunksX;
            int cy = (ci / _world.ChunksX) % _world.ChunksY;
            int cz = ci / (_world.ChunksX * _world.ChunksY);
            int desiredLod = ComputeLod(new Vector3Int(cx, cy, cz), camera);
            if (desiredLod != mesh.Lod)
                EnqueueRebuild(ci);
        }
    }

    /// <summary>Renders opaque terrain chunks.</summary>
    public void DrawOpaque(Camera camera)
    {
        int drawCalls = 0;
        int triangles = 0;

        _effect.View       = camera.View;
        _effect.Projection = camera.Projection;
        _effect.World      = Matrix.Identity;

        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.BlendState        = BlendState.Opaque;
        _gd.RasterizerState   = _solidRasterizer;

        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            for (int i = 0; i < _meshes.Length; i++)
            {
                var mesh = _meshes[i];
                if (mesh?.Vb is null || mesh.OpaqueIndexCount == 0) continue;
                _gd.SetVertexBuffer(mesh.Vb);
                _gd.Indices = mesh.Ib;
                _gd.DrawIndexedPrimitives(
                    PrimitiveType.TriangleList,
                    0,
                    0,
                    mesh.OpaqueIndexCount / 3);
                drawCalls++;
                triangles += mesh.OpaqueIndexCount / 3;
            }
        }

        Stats = Stats with
        {
            OpaqueDrawCalls = drawCalls,
            OpaqueTriangles = triangles,
        };
    }

    /// <summary>Renders transparent water chunks after opaque pass.</summary>
    public void DrawTransparent(Camera camera)
    {
        int drawCalls = 0;
        int triangles = 0;

        _waterEffect.View       = camera.View;
        _waterEffect.Projection = camera.Projection;
        _waterEffect.World      = Matrix.Identity;

        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.BlendState        = BlendState.AlphaBlend;
        _gd.RasterizerState   = _transparentRasterizer;

        _transparentDrawOrder.Clear();
        for (int i = 0; i < _meshes.Length; i++)
        {
            var mesh = _meshes[i];
            if (mesh?.Vb is null || mesh.TransparentIndexCount == 0)
                continue;

            int cx = i % _world.ChunksX;
            int cy = (i / _world.ChunksX) % _world.ChunksY;
            int cz = i / (_world.ChunksX * _world.ChunksY);
            var center = ChunkCenter(cx, cy, cz);
            _transparentDrawOrder.Add((Vector3.DistanceSquared(camera.Position, center), i));
        }

        _transparentDrawOrder.Sort(static (a, b) => b.DistSq.CompareTo(a.DistSq));

        foreach (var pass in _waterEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            foreach (var (_, chunkIndex) in _transparentDrawOrder)
            {
                var mesh = _meshes[chunkIndex]!;
                _gd.SetVertexBuffer(mesh.Vb);
                _gd.Indices = mesh.Ib;
                _gd.DrawIndexedPrimitives(
                    PrimitiveType.TriangleList,
                    0,
                    mesh.TransparentIndexStart,
                    mesh.TransparentIndexCount / 3);
                drawCalls++;
                triangles += mesh.TransparentIndexCount / 3;
            }
        }

        // Restore state.
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.BlendState        = BlendState.Opaque;
        _gd.RasterizerState   = RasterizerState.CullCounterClockwise;

        Stats = Stats with
        {
            TransparentDrawCalls = drawCalls,
            TransparentTriangles = triangles,
        };
    }

    private static Vector3 ChunkCenter(int cx, int cy, int cz)
    {
        int cs = SimConfig.ChunkSize;
        return new Vector3(
            (cx + 0.5f) * cs,
            (cy + 0.5f) * cs,
            (cz + 0.5f) * cs);
    }

    private long EstimateGpuBytes()
    {
        long totalBytes = 0;
        foreach (var mesh in _meshes)
        {
            if (mesh?.Vb is not null)
                totalBytes += (long)mesh.Vb.VertexCount * VertexPositionColorNormal.VertexDeclaration.VertexStride;
            if (mesh?.Ib is not null)
                totalBytes += (long)mesh.Ib.IndexCount * sizeof(int);
        }

        return totalBytes;
    }

    private static float ElapsedMs(long startTimestamp) =>
        (float)((Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency);

    public void Dispose()
    {
        foreach (var m in _meshes) m?.Dispose();
        _solidRasterizer.Dispose();
        _transparentRasterizer.Dispose();
        _effect.Dispose();
        _waterEffect.Dispose();
    }
}
