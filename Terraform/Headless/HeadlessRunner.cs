using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;
using Terraform.World;

namespace Terraform.Headless;

/// <summary>
/// Deterministic headless wrapper around the live simulation stack.
/// It regenerates worlds, steps fixed ticks without rendering, and exposes
/// structured observations for automation.
/// </summary>
public sealed class HeadlessRunner
{
    public SimulationManager Simulation { get; private set; } = null!;
    public VoxelWorld World => Simulation.World;

    public HeadlessRunner(int? seed = null)
    {
        Reset(seed ?? SimConfig.WorldSeed);
    }

    public void Reset(int seed)
    {
        SimConfig.WorldSeed = seed;
        Simulation = new SimulationManager();
        WorldGenerator.Generate(Simulation.World, seed);
    }

    public void Step(int ticks = 1)
    {
        Simulation.StepFixedTicks(ticks);
    }

    public WorldObservation Observe()
    {
        var materialCounts = new int[Enum.GetValues<MaterialType>().Length];
        int grassCount = 0;
        var topSurface = new SurfaceCell[World.VoxelsX * World.VoxelsZ];

        for (int z = 0; z < World.VoxelsZ; z++)
        {
            for (int x = 0; x < World.VoxelsX; x++)
            {
                int topIndex = x + z * World.VoxelsX;
                topSurface[topIndex] = BuildSurfaceCell(x, z);

                for (int y = 0; y < World.VoxelsY; y++)
                {
                    var voxel = World.Get(x, y, z);
                    materialCounts[(int)voxel.Type]++;
                    if (voxel.Type == MaterialType.Dirt && voxel.HasGrass)
                        grassCount++;
                }
            }
        }

        var materials = new List<MaterialSummary>(materialCounts.Length + 1);
        foreach (MaterialType materialType in Enum.GetValues<MaterialType>())
        {
            materials.Add(new MaterialSummary
            {
                Material = materialType.ToString(),
                Count = materialCounts[(int)materialType],
            });
        }

        materials.Add(new MaterialSummary
        {
            Material = "GrassFlaggedDirt",
            Count = grassCount,
        });

        var zoneCenter = Simulation.Scheduler.ActiveZoneCentre;
        int radius = SimConfig.ActiveZoneRadiusChunks;

        return new WorldObservation
        {
            Seed = SimConfig.WorldSeed,
            Tick = Simulation.Physics.Tick,
            AwakeChunks = Simulation.AwakeChunks,
            ActiveVoxels = Simulation.ActiveVoxelCount,
            Materials = materials.ToArray(),
            TopSurface = topSurface,
            ActiveZone = new ActiveZoneBounds
            {
                CenterChunkX = zoneCenter.X,
                CenterChunkY = zoneCenter.Y,
                CenterChunkZ = zoneCenter.Z,
                MinChunkX = Math.Max(0, zoneCenter.X - radius),
                MinChunkY = Math.Max(0, zoneCenter.Y - radius),
                MinChunkZ = Math.Max(0, zoneCenter.Z - radius),
                MaxChunkX = Math.Min(World.ChunksX - 1, zoneCenter.X + radius),
                MaxChunkY = Math.Min(World.ChunksY - 1, zoneCenter.Y + radius),
                MaxChunkZ = Math.Min(World.ChunksZ - 1, zoneCenter.Z + radius),
            },
        };
    }

    public void Enqueue(SimCommand cmd) => Simulation.EnqueueCommand(cmd);

    public void ExportReplay(string path) => Simulation.ExportReplay(path);

    public void ImportReplay(string path)
    {
        ReplayData replay = ReplayFile.Load(path);
        Reset(replay.WorldSeed);
        Simulation.LoadScheduledCommands(replay.Commands);
    }

    private SurfaceCell BuildSurfaceCell(int x, int z)
    {
        for (int y = World.VoxelsY - 1; y >= 0; y--)
        {
            var voxel = World.Get(x, y, z);
            if (voxel.Type == MaterialType.Air)
                continue;

            return new SurfaceCell
            {
                X = x,
                Z = z,
                TopY = y,
                Material = voxel.Type.ToString(),
                HasGrass = voxel.HasGrass,
                Moisture = voxel.Moisture,
            };
        }

        return new SurfaceCell
        {
            X = x,
            Z = z,
            TopY = -1,
            Material = MaterialType.Air.ToString(),
        };
    }

}
