using System.Text.Json;
using Terraform.Config;
using Terraform.Headless;
using Terraform.Scenarios;

bool HasArg(string name) => args.Contains(name);

string? GetArgValue(string name)
{
    int index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

int? GetIntArg(string name)
{
    string? value = GetArgValue(name);
    return int.TryParse(value, out int parsed) ? parsed : null;
}

object FormatObservation(WorldObservation observation, bool summaryOnly)
{
    if (!summaryOnly)
        return observation;

    return new
    {
        observation.Seed,
        observation.Tick,
        observation.AwakeChunks,
        observation.ActiveVoxels,
        observation.Materials,
        observation.ActiveZone,
    };
}

var jsonOptions = new JsonSerializerOptions { WriteIndented = true };

if (HasArg("--test"))
{
    ScenarioRunReport report = ScenarioRunner.RunAllDetailed();
    Console.WriteLine(JsonSerializer.Serialize(report, jsonOptions));
    return report.Summary.Failed == 0 ? 0 : 1;
}

if (HasArg("--eval-tasks"))
{
    EvalTaskReport report = TaskHarness.RunDefaultTasks(GetIntArg("--seed"));
    Console.WriteLine(JsonSerializer.Serialize(report, jsonOptions));
    return report.Summary.Failed == 0 ? 0 : 1;
}

if (HasArg("--sandcone"))
{
    Console.WriteLine("[SandCone] Running scenario (headless)...");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var result = SandConeScenario.Run();
    sw.Stop();
    Console.WriteLine(result.ToString());
    Console.WriteLine($"[SandCone] Completed in {sw.ElapsedMilliseconds} ms");
    return result.Pass ? 0 : 1;
}

if (HasArg("--sand-water-swap"))
{
    Console.WriteLine("[SandWaterSwap] Running scenario (headless)...");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var result = SandWaterSwapScenario.Run();
    sw.Stop();
    Console.WriteLine(result.ToString());
    Console.WriteLine($"[SandWaterSwap] Completed in {sw.ElapsedMilliseconds} ms");
    return result.Pass ? 0 : 1;
}

if (HasArg("--dig-solid-only"))
{
    Console.WriteLine("[DigSolidOnly] Running scenario (headless)...");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var result = DigSolidOnlyScenario.Run();
    sw.Stop();
    Console.WriteLine(result.ToString());
    Console.WriteLine($"[DigSolidOnly] Completed in {sw.ElapsedMilliseconds} ms");
    return result.Pass ? 0 : 1;
}

if (HasArg("--world-sleep-diag"))
{
    Console.WriteLine("[WorldSleepDiagnostic] Running startup-world sleep diagnostic...");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var result = WorldSleepDiagnosticScenario.Run();
    sw.Stop();
    Console.WriteLine(result.ToString());
    Console.WriteLine($"[WorldSleepDiagnostic] Completed in {sw.ElapsedMilliseconds} ms");
    return 0;
}

if (HasArg("--perf-profile"))
{
    Console.WriteLine("[PerformanceProfile] Running startup-world performance profile...");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var result = PerformanceProfileScenario.Run();
    sw.Stop();
    Console.WriteLine(result.ToString());
    Console.WriteLine($"[PerformanceProfile] Completed in {sw.ElapsedMilliseconds} ms");
    return 0;
}

if (HasArg("--headless"))
{
    int seed = GetIntArg("--seed") ?? SimConfig.WorldSeed;
    int ticks = Math.Max(0, GetIntArg("--ticks") ?? 0);
    bool observeEachTick = HasArg("--observe");
    bool summaryOnly = HasArg("--summary-only");
    string? pngPath = GetArgValue("--topdown-png");
    string? replayPath = GetArgValue("--replay");

    var runner = new HeadlessRunner(seed);
    if (!string.IsNullOrWhiteSpace(replayPath))
    {
        runner.ImportReplay(replayPath);
        seed = SimConfig.WorldSeed;
    }

    object payload;
    if (observeEachTick)
    {
        var snapshots = new List<WorldObservation>();
        if (ticks == 0)
        {
            snapshots.Add(runner.Observe());
        }
        else
        {
            for (int i = 0; i < ticks; i++)
            {
                runner.Step();
                snapshots.Add(runner.Observe());
            }
        }

        payload = new
        {
            mode = "headless",
            seed,
            ticks,
            replay = replayPath,
            topdownPng = pngPath,
            summaryOnly,
            observations = snapshots.Select(observation => FormatObservation(observation, summaryOnly)).ToArray(),
        };
    }
    else
    {
        runner.Step(ticks);
        payload = new
        {
            mode = "headless",
            seed,
            ticks,
            replay = replayPath,
            topdownPng = pngPath,
            summaryOnly,
            observation = FormatObservation(runner.Observe(), summaryOnly),
        };
    }

    if (!string.IsNullOrWhiteSpace(pngPath))
        HeadlessObservationRenderer.SaveTopDownPng(runner.World, pngPath);

    Console.WriteLine(JsonSerializer.Serialize(payload, jsonOptions));
    return 0;
}

Terraform.Game1.LiveValidationOptions? liveValidation = null;
if (HasArg("--live-validate"))
    liveValidation = new Terraform.Game1.LiveValidationOptions(WarmupFrames: 180, SampleFrames: 240);

string? liveReplayPath = GetArgValue("--replay");
using var game = new Terraform.Game1(liveValidation, liveReplayPath);
game.Run();
return 0;
