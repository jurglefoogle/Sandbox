using System.Diagnostics;
using Terraform.Config;

namespace Terraform.Scenarios;

/// <summary>
/// Headless acceptance test runner.
/// Exposes structured results so CLI automation can consume scenario outcomes
/// without scraping console text.
/// </summary>
public static class ScenarioRunner
{
    private const int AcceptanceSeed = 123456789;

    public static ScenarioRunReport RunAllDetailed()
    {
        int originalSeed = SimConfig.WorldSeed;
        SimConfig.WorldSeed = AcceptanceSeed;

        try
        {
            var results = new List<ScenarioExecutionResult>
            {
                RunScenario("SandCone", RunSandCone),
                RunScenario("WaterFill", RunWaterFill),
                RunScenario("DirtCohesion", RunDirtCohesion),
                RunScenario("GrassSpread", RunGrassSpread),
                RunScenario("SandWaterSwap", RunSandWaterSwap),
                RunScenario("DigSolidOnly", RunDigSolidOnly),
            };

            int passed = results.Count(result => result.Pass);
            int failed = results.Count - passed;

            return new ScenarioRunReport
            {
                Mode = "test",
                Seed = AcceptanceSeed,
                Scenarios = results.ToArray(),
                Summary = new ScenarioRunSummary
                {
                    Passed = passed,
                    Failed = failed,
                },
            };
        }
        finally
        {
            SimConfig.WorldSeed = originalSeed;
        }
    }

    public static int RunAll()
    {
        ScenarioRunReport report = RunAllDetailed();

        Console.WriteLine("==========================================================");
        Console.WriteLine("  TERRAFORM - Acceptance Scenarios");
        Console.WriteLine("==========================================================");
        Console.WriteLine();

        foreach (var result in report.Scenarios)
        {
            Console.WriteLine($"-- {result.Name} " + new string('-', Math.Max(0, 50 - result.Name.Length)));
            if (!string.IsNullOrWhiteSpace(result.Log))
                Console.WriteLine(result.Log.TrimEnd());
            Console.WriteLine(result.Summary);
            Console.WriteLine($"  [{result.Result}] {result.ElapsedMs} ms");
            Console.WriteLine();
        }

        Console.WriteLine("==========================================================");
        Console.WriteLine("  RESULTS SUMMARY");
        Console.WriteLine("==========================================================");
        foreach (var result in report.Scenarios)
            Console.WriteLine($"  {(result.Pass ? "+" : "x")}  {result.Name,-20} {result.Result}  ({result.ElapsedMs} ms)");
        Console.WriteLine("----------------------------------------------------------");
        Console.WriteLine($"  {report.Summary.Passed}/{report.Scenarios.Length} passed   {report.Summary.Failed} failed");
        Console.WriteLine("==========================================================");

        return report.Summary.Failed == 0 ? 0 : 1;
    }

    private static ScenarioExecutionResult RunScenario(string name, Func<(bool pass, string summary)> run)
    {
        var stopwatch = Stopwatch.StartNew();
        var originalOut = Console.Out;
        using var capture = new StringWriter();

        (bool pass, string summary) result;
        try
        {
            Console.SetOut(capture);
            result = run();
        }
        finally
        {
            Console.SetOut(originalOut);
            stopwatch.Stop();
        }

        return new ScenarioExecutionResult
        {
            Name = name,
            Pass = result.pass,
            Result = result.pass ? "PASS" : "FAIL",
            Summary = result.summary,
            Log = capture.ToString().TrimEnd(),
            ElapsedMs = stopwatch.ElapsedMilliseconds,
        };
    }

    private static (bool, string) RunSandCone()
    {
        var result = SandConeScenario.Run();
        return (result.Pass, result.ToString());
    }

    private static (bool, string) RunWaterFill()
    {
        var result = WaterFillScenario.Run();
        return (result.Pass, result.ToString());
    }

    private static (bool, string) RunDirtCohesion()
    {
        var result = DirtCohesionScenario.Run();
        return (result.Pass, result.ToString());
    }

    private static (bool, string) RunGrassSpread()
    {
        var result = GrassSpreadScenario.Run();
        return (result.Pass, result.ToString());
    }

    private static (bool, string) RunSandWaterSwap()
    {
        var result = SandWaterSwapScenario.Run();
        return (result.Pass, result.ToString());
    }

    private static (bool, string) RunDigSolidOnly()
    {
        var result = DigSolidOnlyScenario.Run();
        return (result.Pass, result.ToString());
    }
}

public sealed class ScenarioRunReport
{
    public string Mode { get; init; } = "test";
    public int Seed { get; init; }
    public ScenarioExecutionResult[] Scenarios { get; init; } = Array.Empty<ScenarioExecutionResult>();
    public ScenarioRunSummary Summary { get; init; } = new();
}

public sealed class ScenarioExecutionResult
{
    public string Name { get; init; } = string.Empty;
    public string Result { get; init; } = string.Empty;
    public bool Pass { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string Log { get; init; } = string.Empty;
    public long ElapsedMs { get; init; }
}

public sealed class ScenarioRunSummary
{
    public int Passed { get; init; }
    public int Failed { get; init; }
}
