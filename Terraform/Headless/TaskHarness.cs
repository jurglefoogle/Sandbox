using Microsoft.Xna.Framework;
using Terraform.Config;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Headless;

/// <summary>
/// Scripted deterministic evaluation tasks for Phase 7 automation work.
/// These tasks exercise the same simulation primitives an external agent will use.
/// </summary>
public static class TaskHarness
{
    private const int DefaultEvalSeed = 123456789;

    public static EvalTaskReport RunDefaultTasks(int? seed = null)
    {
        int effectiveSeed = seed ?? DefaultEvalSeed;
        var tasks = CreateDefaultTasks();
        var results = tasks.Select(task => RunTask(task, effectiveSeed)).ToArray();

        return new EvalTaskReport
        {
            Mode = "eval-tasks",
            Seed = effectiveSeed,
            Tasks = results,
            Summary = new EvalTaskSummary
            {
                Passed = results.Count(result => result.Pass),
                Failed = results.Count(result => !result.Pass),
            },
        };
    }

    public static IReadOnlyList<EvalTask> CreateDefaultTasks() => new[]
    {
        CreateDigsAHoleTask(),
        CreateFillsAPoolTask(),
        CreateSandSettlesTask(),
    };

    private static EvalTaskResult RunTask(EvalTask task, int seed)
    {
        var runner = new HeadlessRunner(seed);
        task.Setup(runner);

        bool pass = task.Goal(runner);
        int ticksRun = 0;
        while (ticksRun < task.MaxTicks && !pass)
        {
            task.Drive?.Invoke(runner, ticksRun);
            runner.Step();
            ticksRun++;
            pass = task.Goal(runner);
        }

        WorldObservation observation = runner.Observe();
        return new EvalTaskResult
        {
            Name = task.Name,
            Result = pass ? "PASS" : "FAIL",
            Pass = pass,
            TicksRun = ticksRun,
            MaxTicks = task.MaxTicks,
            FinalAwakeChunks = observation.AwakeChunks,
            FinalActiveVoxels = observation.ActiveVoxels,
            Note = pass
                ? $"{task.Name} reached its goal in {ticksRun} ticks."
                : $"{task.Name} did not reach its goal within {task.MaxTicks} ticks.",
        };
    }

    private static EvalTask CreateDigsAHoleTask()
    {
        const int surfaceY = 20;
        const int radius = 3;
        int centerX = SimConfig.WorldVoxelsX / 2;
        int centerZ = SimConfig.WorldVoxelsZ / 2;

        return new EvalTask
        {
            Name = "DigsAHole",
            MaxTicks = 50,
            Setup = runner =>
            {
                PrepareEmptyWorld(runner);

                var dirt = Voxel.Dirt;
                dirt.IsSettled = true;

                for (int x = centerX - 8; x <= centerX + 8; x++)
                for (int z = centerZ - 8; z <= centerZ + 8; z++)
                for (int y = 0; y <= surfaceY; y++)
                    runner.World.SetImmediate(x, y, z, dirt);

                runner.World.WakeAllChunks();
            },
            Drive = (runner, tick) =>
            {
                if (tick >= 12)
                    return;

                runner.Enqueue(new SimCommand
                {
                    Type = SimCommandType.DisplaceSphere,
                    X = centerX,
                    Y = surfaceY,
                    Z = centerZ,
                    Radius = radius,
                    ForceDir = Vector3.Normalize(new Vector3(1f, 1.2f, 0.6f)),
                    ForceStrength = 4f,
                });
            },
            Goal = runner =>
            {
                int displacedCells = 0;
                for (int x = centerX - radius; x <= centerX + radius; x++)
                for (int z = centerZ - radius; z <= centerZ + radius; z++)
                {
                    if (runner.World.Get(x, surfaceY, z).Type == MaterialType.Air)
                        displacedCells++;
                }

                return displacedCells >= 10;
            },
        };
    }

    private static EvalTask CreateFillsAPoolTask()
    {
        const int poolWaterY = 7;
        const int poolHalf = 1;
        int centerX = SimConfig.WorldVoxelsX / 2;
        int centerZ = SimConfig.WorldVoxelsZ / 2;
        const int poolCapacity = 9;
        const int requiredWaterCells = 8;

        return new EvalTask
        {
            Name = "FillsAPool",
            MaxTicks = 200,
            Setup = runner =>
            {
                PrepareEmptyWorld(runner);

                var dirt = Voxel.Dirt;
                dirt.IsSettled = true;

                for (int x = centerX - 8; x <= centerX + 8; x++)
                for (int z = centerZ - 8; z <= centerZ + 8; z++)
                for (int y = 0; y <= poolWaterY; y++)
                    runner.World.SetImmediate(x, y, z, dirt);

                for (int x = centerX - poolHalf; x <= centerX + poolHalf; x++)
                for (int z = centerZ - poolHalf; z <= centerZ + poolHalf; z++)
                    runner.World.SetImmediate(x, poolWaterY, z, Voxel.Air);

                runner.World.WakeAllChunks();
            },
            Drive = (runner, tick) =>
            {
                if (tick >= 24)
                    return;

                runner.Enqueue(new SimCommand
                {
                    Type = SimCommandType.FillSphere,
                    X = centerX,
                    Y = poolWaterY,
                    Z = centerZ,
                    Radius = 1.5f,
                    Voxel = Voxel.Water,
                });
            },
            Goal = runner =>
            {
                int waterInPool = 0;
                for (int x = centerX - poolHalf; x <= centerX + poolHalf; x++)
                for (int z = centerZ - poolHalf; z <= centerZ + poolHalf; z++)
                {
                    if (runner.World.Get(x, poolWaterY, z).Type == MaterialType.Water)
                        waterInPool++;
                }

                return waterInPool >= requiredWaterCells && waterInPool <= poolCapacity;
            },
        };
    }

    private static EvalTask CreateSandSettlesTask()
    {
        int centerX = SimConfig.WorldVoxelsX / 2;
        int centerZ = SimConfig.WorldVoxelsZ / 2;

        return new EvalTask
        {
            Name = "SandSettles",
            MaxTicks = 300,
            Setup = runner =>
            {
                PrepareEmptyWorld(runner);

                var dirt = Voxel.Dirt;
                dirt.IsSettled = true;

                for (int x = centerX - 10; x <= centerX + 10; x++)
                for (int z = centerZ - 10; z <= centerZ + 10; z++)
                for (int y = 0; y < 4; y++)
                    runner.World.SetImmediate(x, y, z, dirt);

                int placed = 0;
                for (int y = 12; y <= 13 && placed < 50; y++)
                for (int dx = -2; dx <= 2 && placed < 50; dx++)
                for (int dz = -2; dz <= 2 && placed < 50; dz++)
                {
                    runner.World.SetImmediate(centerX + dx, y, centerZ + dz, Voxel.Sand);
                    placed++;
                }

                runner.World.WakeAllChunks();
            },
            Goal = runner =>
            {
                int sand = 0;
                int settled = 0;

                for (int x = 0; x < runner.World.VoxelsX; x++)
                for (int y = 0; y < runner.World.VoxelsY; y++)
                for (int z = 0; z < runner.World.VoxelsZ; z++)
                {
                    var voxel = runner.World.Get(x, y, z);
                    if (voxel.Type != MaterialType.Sand)
                        continue;

                    sand++;
                    if (voxel.IsSettled)
                        settled++;
                }

                return sand >= 45 && sand > 0 && settled >= (int)Math.Ceiling(sand * 0.85f);
            },
        };
    }

    private static void PrepareEmptyWorld(HeadlessRunner runner)
    {
        runner.Simulation.CommandLog.Clear();
        runner.Simulation.ClearScheduledCommands();
        runner.World.Clear();
    }
}

public sealed class EvalTask
{
    public string Name { get; init; } = string.Empty;
    public Action<HeadlessRunner> Setup { get; init; } = _ => { };
    public Func<HeadlessRunner, bool> Goal { get; init; } = _ => false;
    public Action<HeadlessRunner, int>? Drive { get; init; }
    public int MaxTicks { get; init; }
}

public sealed class EvalTaskReport
{
    public string Mode { get; init; } = "eval-tasks";
    public int Seed { get; init; }
    public EvalTaskResult[] Tasks { get; init; } = Array.Empty<EvalTaskResult>();
    public EvalTaskSummary Summary { get; init; } = new();
}

public sealed class EvalTaskResult
{
    public string Name { get; init; } = string.Empty;
    public string Result { get; init; } = string.Empty;
    public bool Pass { get; init; }
    public int TicksRun { get; init; }
    public int MaxTicks { get; init; }
    public int FinalAwakeChunks { get; init; }
    public int FinalActiveVoxels { get; init; }
    public string Note { get; init; } = string.Empty;
}

public sealed class EvalTaskSummary
{
    public int Passed { get; init; }
    public int Failed { get; init; }
}
