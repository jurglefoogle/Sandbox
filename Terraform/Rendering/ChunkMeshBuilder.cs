using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraform.Simulation;
using Terraform.Voxels;
using Terraform.Config;

namespace Terraform.Rendering;

/// <summary>
/// Generates a smooth triangle mesh for a single chunk using the Marching Cubes algorithm.
/// Reads a 1-voxel border from adjacent chunks to ensure seamless meshes at chunk boundaries.
/// Normals are sampled from the density field so lighting stays continuous across chunk seams.
/// </summary>
public static class ChunkMeshBuilder
{
    // Density field is sampled at (ChunkSize + 2)³ to include the 1-voxel border.
    private const int FieldSize = SimConfig.ChunkSize + 2;

    // Scratch buffers – single-threaded, reused across calls.
    private static readonly float[] s_field = new float[FieldSize * FieldSize * FieldSize];
    private static readonly Color[] s_material = new Color[FieldSize * FieldSize * FieldSize];

    public struct MeshData
    {
        public VertexPositionColorNormal[] Vertices;
        public int[]                       Indices;
        public int                         VertexCount;
        public int                         IndexCount;
        public int                         OpaqueIndexCount;
        public int                         TransparentIndexStart;
        public int                         TransparentIndexCount;
    }

    /// <summary>
    /// Builds mesh data for the chunk at the given chunk coordinate.
    /// Returns false if the chunk is entirely air (nothing to render).
    /// </summary>
    public static bool Build(VoxelWorld world, Vector3Int chunkCoord,
                             int lod, out MeshData result)
    {
        result = default;
        int cs  = SimConfig.ChunkSize;
        int bx  = chunkCoord.X * cs - 1;  // world origin of the field (including -1 border)
        int by  = chunkCoord.Y * cs - 1;
        int bz  = chunkCoord.Z * cs - 1;

        int step = lod switch { 2 => 4, 1 => 2, _ => 1 };

        // ── Sample density field ──────────────────────────────────────────────
        bool anyNonAir = false;
        for (int fz = 0; fz < FieldSize; fz++)
        for (int fy = 0; fy < FieldSize; fy++)
        for (int fx = 0; fx < FieldSize; fx++)
        {
            int idx = fx + fy * FieldSize + fz * FieldSize * FieldSize;
            var v   = world.GetBorderSafe(bx + fx, by + fy, bz + fz);
            s_field[idx]    = v.Type == MaterialType.Air ? 0f : v.Density;
            s_material[idx] = VertexColorForVoxel(v);
            if (v.Type != MaterialType.Air) anyNonAir = true;
        }
        if (!anyNonAir) return false;

        // ── Marching Cubes ────────────────────────────────────────────────────
        // Preallocate worst-case (5 tris × cs³/step³ cells).
        int cellsPerAxis = (cs / step);
        int maxTris = cellsPerAxis * cellsPerAxis * cellsPerAxis * 5;
        var verts   = new List<VertexPositionColorNormal>(maxTris * 3);
        var opaqueIndices = new List<int>(maxTris * 3);
        var transparentIndices = new List<int>(maxTris * 3 / 2);

        float iso = SimConfig.IsoValue;

        // Edge interpolated vertex cache keyed by the edge's integer endpoints.
        // This lets adjacent cells reuse the same vertex on shared edges.
        var edgeCache = new Dictionary<long, int>(maxTris * 2);

        // Hoisted stackalloc buffers — reused each cell to satisfy CA2014.
        Span<int>     fi        = stackalloc int[8];
        Span<float>   d         = stackalloc float[8];
        Span<Vector3> edgeVerts = stackalloc Vector3[12];
        Span<Color>   edgeCols  = stackalloc Color[12];

        for (int cz = 0; cz < cs; cz += step)
        for (int cy = 0; cy < cs; cy += step)
        for (int cx = 0; cx < cs; cx += step)
        {
            // Field indices for the 8 corners of this MC cell.
            // Corner layout: bottom ring (y=0): 0,1,2,3  top ring (y=step): 4,5,6,7

            for (int c = 0; c < 8; c++)
            {
                var (ox, oy, oz) = MarchingCubesTable.CornerOffsets[c];
                int fx = cx + ox * step + 1;  // +1 for the border offset
                int fy = cy + oy * step + 1;
                int fz = cz + oz * step + 1;
                fi[c] = fx + fy * FieldSize + fz * FieldSize * FieldSize;
                d[c]  = s_field[fi[c]];
            }

            int cubeIndex = 0;
            for (int c = 0; c < 8; c++)
                if (d[c] >= iso) cubeIndex |= 1 << c;

            int edgeMask = MarchingCubesTable.EdgeTable[cubeIndex];
            if (edgeMask == 0) continue;

            // Compute interpolated vertex positions for each active edge (reuse hoisted buffers).
            for (int e = 0; e < 12; e++)
            {
                if ((edgeMask & (1 << e)) == 0) continue;
                var (ia, ib) = MarchingCubesTable.EdgeVertices[e];
                float da = d[ia], db = d[ib];
                float t  = (db - da) < 1e-6f ? 0.5f : (iso - da) / (db - da);
                t = Math.Clamp(t, 0f, 1f);

                var (oax, oay, oaz) = MarchingCubesTable.CornerOffsets[ia];
                var (obx, oby, obz) = MarchingCubesTable.CornerOffsets[ib];
                // World position (chunk-relative) of the interpolated vertex.
                edgeVerts[e] = new Vector3(
                    cx + (oax + t * (obx - oax)) * step,
                    cy + (oay + t * (oby - oay)) * step,
                    cz + (oaz + t * (obz - oaz)) * step);
                edgeCols[e]  = Color.Lerp(s_material[fi[ia]], s_material[fi[ib]], t);
            }

            // Walk triangle table.
            var triRow = MarchingCubesTable.TriTable[cubeIndex];

            for (int t = 0; triRow[t] != -1; t += 3)
            {
                int e0 = triRow[t], e1 = triRow[t + 1], e2 = triRow[t + 2];
                var (a0x, a0y, a0z) = MarchingCubesTable.CornerOffsets[MarchingCubesTable.EdgeVertices[e0].Item1];
                var (a1x, a1y, a1z) = MarchingCubesTable.CornerOffsets[MarchingCubesTable.EdgeVertices[e0].Item2];
                int i0 = GetOrAddVertex(verts, edgeCache, edgeVerts[e0], edgeCols[e0],
                                        cx + a0x * step, cy + a0y * step, cz + a0z * step,
                                        cx + a1x * step, cy + a1y * step, cz + a1z * step);
                var (b0x, b0y, b0z) = MarchingCubesTable.CornerOffsets[MarchingCubesTable.EdgeVertices[e1].Item1];
                var (b1x, b1y, b1z) = MarchingCubesTable.CornerOffsets[MarchingCubesTable.EdgeVertices[e1].Item2];
                int i1 = GetOrAddVertex(verts, edgeCache, edgeVerts[e1], edgeCols[e1],
                                        cx + b0x * step, cy + b0y * step, cz + b0z * step,
                                        cx + b1x * step, cy + b1y * step, cz + b1z * step);
                var (c0x, c0y, c0z) = MarchingCubesTable.CornerOffsets[MarchingCubesTable.EdgeVertices[e2].Item1];
                var (c1x, c1y, c1z) = MarchingCubesTable.CornerOffsets[MarchingCubesTable.EdgeVertices[e2].Item2];
                int i2 = GetOrAddVertex(verts, edgeCache, edgeVerts[e2], edgeCols[e2],
                                        cx + c0x * step, cy + c0y * step, cz + c0z * step,
                                        cx + c1x * step, cy + c1y * step, cz + c1z * step);

                OrientTriangleOutward(verts, ref i0, ref i1, ref i2);

                var target = IsTransparentTriangle(edgeCols[e0], edgeCols[e1], edgeCols[e2])
                    ? transparentIndices
                    : opaqueIndices;

                target.Add(i0);
                target.Add(i1);
                target.Add(i2);
            }
        }

        if (verts.Count == 0) return false;

        // Offset all vertices to world space.
        int baseWX = chunkCoord.X * cs;
        int baseWY = chunkCoord.Y * cs;
        int baseWZ = chunkCoord.Z * cs;
        for (int i = 0; i < verts.Count; i++)
        {
            var v = verts[i];
            v.Position += new Vector3(baseWX, baseWY, baseWZ);
            verts[i] = v;
        }

        var indices = new int[opaqueIndices.Count + transparentIndices.Count];
        opaqueIndices.CopyTo(indices, 0);
        transparentIndices.CopyTo(indices, opaqueIndices.Count);

        result = new MeshData
        {
            Vertices     = verts.ToArray(),
            Indices      = indices,
            VertexCount  = verts.Count,
            IndexCount   = indices.Length,
            OpaqueIndexCount = opaqueIndices.Count,
            TransparentIndexStart = opaqueIndices.Count,
            TransparentIndexCount = transparentIndices.Count,
        };
        return true;
    }

    // ── Vertex deduplication ──────────────────────────────────────────────────
    private static int GetOrAddVertex(List<VertexPositionColorNormal> verts,
                                      Dictionary<long, int> cache,
                                      Vector3 pos, Color color,
                                      int ax, int ay, int az,
                                      int bx, int by, int bz)
    {
        long key = PackCanonicalEdge(ax, ay, az, bx, by, bz);
        if (cache.TryGetValue(key, out int idx)) return idx;
        idx = verts.Count;
        cache[key] = idx;
        Color aoColor = ApplyAO(pos, color);
        verts.Add(new VertexPositionColorNormal(pos, aoColor, ComputeGradientNormal(pos)));
        return idx;
    }

    private static Color ApplyAO(Vector3 localPos, Color baseColor)
    {
        int cx = (int)MathF.Round(localPos.X);
        int cy = (int)MathF.Round(localPos.Y);
        int cz = (int)MathF.Round(localPos.Z);
        
        int solidCount = 0;
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0 && dz == 0) continue;
            int fx = ClampFieldIndex(cx + dx + 1);
            int fy = ClampFieldIndex(cy + dy + 1);
            int fz = ClampFieldIndex(cz + dz + 1);
            if (s_field[FieldIndex(fx, fy, fz)] >= SimConfig.IsoValue)
                solidCount++;
        }
        
        // solidCount is between 0 and 26.
        float rawOcclusion = 1f - (Math.Max(0, solidCount - 7) / 19f);
        float occlusion = Math.Clamp(0.5f + rawOcclusion * 0.5f, 0.4f, 1.0f);
        
        return new Color((byte)(baseColor.R * occlusion),
                         (byte)(baseColor.G * occlusion),
                         (byte)(baseColor.B * occlusion),
                         baseColor.A);
    }

    private static long PackCanonicalEdge(int ax, int ay, int az, int bx, int by, int bz)
    {
        if (CompareEndpoints(ax, ay, az, bx, by, bz) > 0)
            (ax, ay, az, bx, by, bz) = (bx, by, bz, ax, ay, az);

        return PackEndpoint(ax, ay, az) | (PackEndpoint(bx, by, bz) << 18);
    }

    private static int CompareEndpoints(int ax, int ay, int az, int bx, int by, int bz)
    {
        if (ax != bx) return ax.CompareTo(bx);
        if (ay != by) return ay.CompareTo(by);
        return az.CompareTo(bz);
    }

    private static long PackEndpoint(int x, int y, int z) =>
        ((long)x & 0x3F) | (((long)y & 0x3F) << 6) | (((long)z & 0x3F) << 12);

    // ── Normal smoothing ──────────────────────────────────────────────────────
    private static Vector3 ComputeGradientNormal(Vector3 pos)
    {
        float sx = pos.X + 1f;
        float sy = pos.Y + 1f;
        float sz = pos.Z + 1f;

        float dx = SampleField(sx + 1f, sy, sz) - SampleField(sx - 1f, sy, sz);
        float dy = SampleField(sx, sy + 1f, sz) - SampleField(sx, sy - 1f, sz);
        float dz = SampleField(sx, sy, sz + 1f) - SampleField(sx, sy, sz - 1f);

        var normal = new Vector3(-dx, -dy, -dz);
        return normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.Up;
    }

    private static float SampleField(float fx, float fy, float fz)
    {
        int x0 = ClampFieldIndex((int)MathF.Floor(fx));
        int y0 = ClampFieldIndex((int)MathF.Floor(fy));
        int z0 = ClampFieldIndex((int)MathF.Floor(fz));
        int x1 = ClampFieldIndex(x0 + 1);
        int y1 = ClampFieldIndex(y0 + 1);
        int z1 = ClampFieldIndex(z0 + 1);

        float tx = fx - x0;
        float ty = fy - y0;
        float tz = fz - z0;

        float c000 = s_field[FieldIndex(x0, y0, z0)];
        float c100 = s_field[FieldIndex(x1, y0, z0)];
        float c010 = s_field[FieldIndex(x0, y1, z0)];
        float c110 = s_field[FieldIndex(x1, y1, z0)];
        float c001 = s_field[FieldIndex(x0, y0, z1)];
        float c101 = s_field[FieldIndex(x1, y0, z1)];
        float c011 = s_field[FieldIndex(x0, y1, z1)];
        float c111 = s_field[FieldIndex(x1, y1, z1)];

        float c00 = MathHelper.Lerp(c000, c100, tx);
        float c10 = MathHelper.Lerp(c010, c110, tx);
        float c01 = MathHelper.Lerp(c001, c101, tx);
        float c11 = MathHelper.Lerp(c011, c111, tx);
        float c0 = MathHelper.Lerp(c00, c10, ty);
        float c1 = MathHelper.Lerp(c01, c11, ty);
        return MathHelper.Lerp(c0, c1, tz);
    }

    private static int ClampFieldIndex(int value) => Math.Clamp(value, 0, FieldSize - 1);

    private static int FieldIndex(int x, int y, int z) =>
        x + y * FieldSize + z * FieldSize * FieldSize;

    private static void OrientTriangleOutward(List<VertexPositionColorNormal> verts,
                                              ref int i0, ref int i1, ref int i2)
    {
        var v0 = verts[i0];
        var v1 = verts[i1];
        var v2 = verts[i2];

        Vector3 faceNormal = Vector3.Cross(v1.Position - v0.Position, v2.Position - v0.Position);
        if (faceNormal.LengthSquared() <= 1e-8f)
            return;

        Vector3 averageNormal = v0.Normal + v1.Normal + v2.Normal;
        if (averageNormal.LengthSquared() <= 1e-8f)
            return;

        if (Vector3.Dot(faceNormal, averageNormal) < 0f)
            (i1, i2) = (i2, i1);
    }

    private static bool IsTransparentTriangle(Color c0, Color c1, Color c2) =>
        c0.A < byte.MaxValue || c1.A < byte.MaxValue || c2.A < byte.MaxValue;

    // ── Material colors ───────────────────────────────────────────────────────
    private static Color VertexColorForVoxel(Voxel v) => v.Type switch
    {
        MaterialType.Dirt  => v.HasGrass ? RenderPalette.GrassColor : RenderPalette.DirtColor,
        MaterialType.Sand  => RenderPalette.SandColor,
        MaterialType.Water => RenderPalette.WaterColor,
        _                  => Color.Transparent,
    };
}
