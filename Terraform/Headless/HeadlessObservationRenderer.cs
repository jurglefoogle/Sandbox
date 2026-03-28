using System.IO.Compression;
using Microsoft.Xna.Framework;
using Terraform.Rendering;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Headless;

/// <summary>
/// Produces a simple bird's-eye PNG of the voxel world without requiring a graphics device.
/// Each XZ column maps to a single source pixel, then scales up for readability.
/// </summary>
public static class HeadlessObservationRenderer
{
    public static void SaveTopDownPng(VoxelWorld world, string path, int scale = 4)
    {
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be positive.");

        int sourceWidth = world.VoxelsX;
        int sourceHeight = world.VoxelsZ;
        int width = sourceWidth * scale;
        int height = sourceHeight * scale;

        var pixels = new byte[width * height * 4];

        for (int z = 0; z < sourceHeight; z++)
        {
            for (int x = 0; x < sourceWidth; x++)
            {
                SampleColumn(world, x, z, out int topY, out var voxel);
                Color color = ColorForTopVoxel(voxel, topY, world.VoxelsY);

                for (int sy = 0; sy < scale; sy++)
                {
                    int row = ((z * scale) + sy) * width;
                    for (int sx = 0; sx < scale; sx++)
                    {
                        int pixelIndex = (row + (x * scale) + sx) * 4;
                        pixels[pixelIndex + 0] = color.R;
                        pixels[pixelIndex + 1] = color.G;
                        pixels[pixelIndex + 2] = color.B;
                        pixels[pixelIndex + 3] = color.A;
                    }
                }
            }
        }

        WritePng(path, width, height, pixels);
    }

    private static void SampleColumn(VoxelWorld world, int x, int z, out int topY, out Voxel topVoxel)
    {
        for (int y = world.VoxelsY - 1; y >= 0; y--)
        {
            var voxel = world.Get(x, y, z);
            if (voxel.Type == MaterialType.Air)
                continue;

            topY = y;
            topVoxel = voxel;
            return;
        }

        topY = -1;
        topVoxel = Voxel.Air;
    }

    private static Color ColorForTopVoxel(in Voxel voxel, int topY, int worldHeight)
    {
        if (voxel.Type == MaterialType.Air || topY < 0)
            return RenderPalette.SkyColor;

        Color baseColor = voxel.Type switch
        {
            MaterialType.Dirt => voxel.HasGrass ? RenderPalette.GrassColor : RenderPalette.DirtColor,
            MaterialType.Sand => RenderPalette.SandColor,
            MaterialType.Water => RenderPalette.WaterColor,
            _ => RenderPalette.SkyColor,
        };

        float heightT = worldHeight > 1 ? topY / (float)(worldHeight - 1) : 0f;
        float shade = 0.75f + heightT * 0.25f;
        return new Color(
            ClampToByte(baseColor.R * shade),
            ClampToByte(baseColor.G * shade),
            ClampToByte(baseColor.B * shade),
            byte.MaxValue);
    }

    private static byte ClampToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);

    private static void WritePng(string path, int width, int height, byte[] rgbaPixels)
    {
        using var file = File.Create(path);
        file.Write(PngSignature);

        Span<byte> ihdr = stackalloc byte[13];
        WriteBigEndian(ihdr[0..4], width);
        WriteBigEndian(ihdr[4..8], height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(file, "IHDR", ihdr);

        byte[] compressed = CompressScanlines(width, height, rgbaPixels);
        WriteChunk(file, "IDAT", compressed);
        WriteChunk(file, "IEND", ReadOnlySpan<byte>.Empty);
    }

    private static byte[] CompressScanlines(int width, int height, byte[] rgbaPixels)
    {
        int stride = width * 4;
        using var raw = new MemoryStream((stride + 1) * height);
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0); // no filter
            raw.Write(rgbaPixels, y * stride, stride);
        }

        raw.Position = 0;
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            raw.CopyTo(zlib);

        return compressed.ToArray();
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lengthBytes = stackalloc byte[4];
        WriteBigEndian(lengthBytes, data.Length);
        output.Write(lengthBytes);

        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        if (!data.IsEmpty)
            output.Write(data);

        uint crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        WriteBigEndian(crcBytes, unchecked((int)crc));
        output.Write(crcBytes);
    }

    private static uint Crc32(byte[] type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF_FFFFu;
        foreach (byte b in type)
            crc = UpdateCrc(crc, b);
        foreach (byte b in data)
            crc = UpdateCrc(crc, b);
        return ~crc;
    }

    private static uint UpdateCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++)
            crc = (crc & 1) != 0 ? (0xEDB8_8320u ^ (crc >> 1)) : (crc >> 1);
        return crc;
    }

    private static void WriteBigEndian(Span<byte> buffer, int value)
    {
        buffer[0] = (byte)((value >> 24) & 0xFF);
        buffer[1] = (byte)((value >> 16) & 0xFF);
        buffer[2] = (byte)((value >> 8) & 0xFF);
        buffer[3] = (byte)(value & 0xFF);
    }

    private static ReadOnlySpan<byte> PngSignature => new byte[]
    {
        137, 80, 78, 71, 13, 10, 26, 10
    };
}
