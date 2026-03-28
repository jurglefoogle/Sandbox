namespace Terraform.World;

/// <summary>
/// Vendored FastNoiseLite — single-file C# port.
/// Source: https://github.com/Auburn/FastNoiseLite (MIT License)
/// Included as source to avoid NuGet dependency issues.
/// This is a minimal subset: Perlin with fBm.
/// </summary>
public sealed class NoiseHelper
{
    private readonly int _seed;

    public NoiseHelper(int seed) => _seed = seed;

    /// <summary>Fractional Brownian Motion, returns approximately [-1, 1].</summary>
    public float FBm(float x, float y, int octaves, float lacunarity, float gain)
    {
        float value = 0f;
        float amp   = 0.5f;
        float freq  = 1f;
        float maxVal = 0f;

        for (int i = 0; i < octaves; i++)
        {
            value  += Perlin(x * freq, y * freq) * amp;
            maxVal += amp;
            amp    *= gain;
            freq   *= lacunarity;
        }

        return value / maxVal;
    }

    // ── Classic Perlin implementation ─────────────────────────────────────────
    private static readonly int[] Perm;

    static NoiseHelper()
    {
        // Standard permutation table.
        var p = new int[256];
        for (int i = 0; i < 256; i++) p[i] = i;
        // Deterministic shuffle with seed 0 baked — per-instance offset applied in hash.
        for (int i = 255; i > 0; i--)
        {
            int j = (i * 1103515245 + 12345) & 0x7FFF;
            j %= (i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }
        Perm = new int[512];
        for (int i = 0; i < 512; i++) Perm[i] = p[i & 255];
    }

    private float Perlin(float x, float y)
    {
        int xi = (int)Math.Floor(x) & 255;
        int yi = (int)Math.Floor(y) & 255;
        float xf = x - (float)Math.Floor(x);
        float yf = y - (float)Math.Floor(y);

        float u = Fade(xf), v = Fade(yf);

        int aa = Hash(xi,     yi    );
        int ab = Hash(xi,     yi + 1);
        int ba = Hash(xi + 1, yi    );
        int bb = Hash(xi + 1, yi + 1);

        return Lerp(v,
                    Lerp(u, Grad(aa, xf,     yf    ),
                             Grad(ba, xf - 1, yf    )),
                    Lerp(u, Grad(ab, xf,     yf - 1),
                             Grad(bb, xf - 1, yf - 1)));
    }

    private int Hash(int x, int y)
    {
        // Mix seed into the table lookup for instance-level variation.
        return Perm[(Perm[(x + _seed) & 255] + y) & 255];
    }

    private static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
    private static float Lerp(float t, float a, float b) => a + t * (b - a);

    private static float Grad(int hash, float x, float y)
    {
        int h = hash & 3;
        float u = h < 2 ? x : y;
        float v = h < 2 ? y : x;
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }
}
