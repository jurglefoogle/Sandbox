namespace Terraform.Config;

/// <summary>
/// All tunable simulation, rendering, and world-generation constants live here.
/// Zero magic numbers anywhere else in the codebase.
/// </summary>
public static class SimConfig
{
    // ── World dimensions ──────────────────────────────────────────────────────
    public const int WorldChunksX = 4;
    public const int WorldChunksY = 4;
    public const int WorldChunksZ = 4;
    public const int ChunkSize    = 16;

    public static int WorldVoxelsX => WorldChunksX * ChunkSize;
    public static int WorldVoxelsY => WorldChunksY * ChunkSize;
    public static int WorldVoxelsZ => WorldChunksZ * ChunkSize;

    // ── Simulation ────────────────────────────────────────────────────────────
    public const float Gravity          = 0.4f;   // voxels/tick²
    public const float TerminalVelocity = 8.0f;   // voxels/tick
    public const int   SimHz            = 60;      // fixed steps per second
    public const int   MaxActiveChunks  = 128;     // hard cap on awake chunks

    // Sleep / wake
    public const float ChunkIdleSecondsToSleep = 2.0f;
    public const int   ActiveZoneRadiusChunks  = 3;

    // ── Physics ───────────────────────────────────────────────────────────────
    // Dirt cohesion
    public const int   DirtCohesionNeighborThreshold = 3;  // solid neighbours needed to hold
    public const float DirtAngleOfReposeBase         = 45f; // degrees
    public const float DirtAngleOfReposeWet          = 60f;
    public const float DirtMoistureWetThreshold      = 200f; // out of 255

    // Moisture
    public const byte  MoistureGainPerTickWaterContact = 2;
    public const float MoistureDecayPerTick            = 0.1f;

    // Sand
    public const float SandAngleOfRepose        = 35f;
    public const float SandWaterErosionChance   = 0.02f;

    // Water
    public const float WaterPressureScaleFactor = 0.15f;
    public const int   WaterFloodKillGrassTicks = 180; // ~3 s at 60 Hz

    // ── Interaction ───────────────────────────────────────────────────────────
    public const float InfluenceRadius       = 4.0f;
    public const float ForceStrength         = 6.0f;
    public const float TransferCoefficient   = 0.4f;
    public const int   WaterSpawnRadius      = 2;
    public const int   WaterSpawnRateVoxels  = 15;  // per frame while held

    // ── Rendering ─────────────────────────────────────────────────────────────
    public const float IsoValue             = 128f;
    public const int   MaxDirtyRebuildPerFrame = 8;
    public const float MaxRebuildBudgetMs   = 4.0f;

    // LOD distance thresholds (in chunks)
    public const float LodDistanceLod1 = 6.0f;
    public const float LodDistanceLod2 = 10.0f;
    public const float LodHysteresis   = 0.5f;

    // Camera
    public const float CameraMinDistance  = 10f;
    public const float CameraMaxDistance  = 200f;
    public const float CameraDefaultDist  = 90f;
    public const float CameraDefaultAzim  = 45f;  // degrees
    public const float CameraDefaultElev  = 55f;
    public const float CameraOrbitSpeed   = 0.25f;
    public const float CameraPanSpeed     = 0.1f;
    public const float CameraZoomSpeed    = 5.0f;

    // ── World generation ──────────────────────────────────────────────────────
    public static int WorldSeed { get; set; } = Environment.TickCount;

    public const float NoiseFrequency  = 0.025f;
    public const int   NoiseOctaves    = 3;
    public const float NoiseLacunarity = 2.0f;
    public const float NoiseGain       = 0.5f;
    public const float TerrainAmplitude = 20f;

    public const int   GrassSurfaceLayers = 1;
    public const int   GrassPassiveUpdateInterval = 30;
    public const int   DirtSubLayers      = 4;

    public const float SandPatchChance    = 0.30f;
    public const int   SandPatchMinRadius = 8;
    public const int   SandPatchMaxRadius = 20;
    public const int   SandPatchMinDepth  = 4;
    public const int   SandPatchMaxDepth  = 10;

    public const int   WaterTableY       = 20;

    public const bool  ApplyDensitySmoothing = true;

    // ── Replay / Command Log ──────────────────────────────────────────────────
    public const bool EnableCommandLog     = true;
    public const int  CommandLogMaxEntries = 10_000; // circular buffer cap
}
