using System.Reflection;
using Microsoft.Xna.Framework;
using Terraform.Simulation;
using Terraform.Voxels;

namespace Terraform.Scenarios;

/// <summary>
/// Regression test for the locked coordinator rule that dig is solid-only.
///
/// Setup:
/// - One water voxel sits in a pocket with an empty cell in the commanded force direction.
/// - We invoke the same DisplaceSphere sim command the dig tool emits.
///
/// Expected:
/// - Water stays in place.
/// - The target air cell remains air.
/// </summary>
public static class DigSolidOnlyScenario
{
    public sealed class Result
    {
        public bool Pass { get; init; }
        public bool WaterStayedPut { get; init; }
        public bool TargetStayedAir { get; init; }
        public string FailReason { get; init; } = string.Empty;

        public override string ToString()
        {
            string status = Pass ? "PASS" : "FAIL";
            return
                $"[DigSolidOnly] {status}\n" +
                $"  Water stayed   : {WaterStayedPut}\n" +
                $"  Target stayed air: {TargetStayedAir}\n" +
                (Pass ? "" : $"  Failure reason : {FailReason}");
        }
    }

    public static Result Run()
    {
        var world     = new VoxelWorld();
        var scheduler = new ChunkScheduler(world);
        var physics   = new PhysicsEngine(world, scheduler);

        int cx = world.VoxelsX / 2;
        int cy = 4;
        int cz = world.VoxelsZ / 2;

        var dirt = Voxel.Dirt;
        dirt.IsSettled = true;

        // Build a small pocket with solid floor and walls.
        world.Set(cx,     cy - 1, cz, dirt);
        world.Set(cx + 1, cy - 1, cz, dirt);
        world.Set(cx - 1, cy,     cz, dirt);
        world.Set(cx,     cy,     cz - 1, dirt);
        world.Set(cx,     cy,     cz + 1, dirt);
        world.Set(cx + 1, cy,     cz - 1, dirt);
        world.Set(cx + 1, cy,     cz + 1, dirt);
        world.Set(cx + 2, cy,     cz, dirt);

        world.Set(cx, cy, cz, Voxel.Water);

        foreach (var chunk in world.AllChunks())
            chunk.SwapBuffers();

        var executeCommand = typeof(PhysicsEngine).GetMethod(
            "ExecuteCommand",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        executeCommand.Invoke(physics, new object[]
        {
            new SimCommand
            {
                Type = SimCommandType.DisplaceSphere,
                X = cx,
                Y = cy,
                Z = cz,
                Radius = 1f,
                ForceDir = Vector3.UnitX,
                ForceStrength = 2f,
            }
        });

        bool waterStayedPut = world.Get(cx, cy, cz).Type == MaterialType.Water;
        bool targetStayedAir = world.Get(cx + 1, cy, cz).Type == MaterialType.Air;
        bool pass = waterStayedPut && targetStayedAir;

        var failParts = new List<string>();
        if (!waterStayedPut) failParts.Add("water moved even though dig should ignore water");
        if (!targetStayedAir) failParts.Add("air target was filled by dig interaction");

        return new Result
        {
            Pass = pass,
            WaterStayedPut = waterStayedPut,
            TargetStayedAir = targetStayedAir,
            FailReason = string.Join("; ", failParts),
        };
    }
}
