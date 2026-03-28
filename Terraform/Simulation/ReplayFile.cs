using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraform.Voxels;

namespace Terraform.Simulation;

/// <summary>
/// Shared replay import/export helpers for deterministic command playback.
/// The file format stays JSON so it can be inspected and diffed easily.
/// </summary>
public static class ReplayFile
{
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static void Save(string path, int worldSeed, IReadOnlyCollection<ScheduledSimCommand> commands)
    {
        var envelope = new ReplayEnvelopeDto
        {
            simVersion = 2,
            worldSeed = worldSeed,
            entryCount = commands.Count,
            commands = commands.Select(SerializeCommand).ToArray(),
        };

        File.WriteAllText(path, JsonSerializer.Serialize(envelope, s_jsonOptions));
    }

    public static ReplayData Load(string path)
    {
        string json = File.ReadAllText(path);
        var envelope = JsonSerializer.Deserialize<ReplayEnvelopeDto>(json, s_jsonOptions)
            ?? throw new InvalidDataException("Replay file is empty or invalid.");

        var commands = (envelope.commands ?? Array.Empty<ReplayCommandDto>())
            .OrderBy(command => command.tick)
            .Select(DeserializeCommand)
            .ToArray();

        return new ReplayData
        {
            SimVersion = envelope.simVersion,
            WorldSeed = envelope.worldSeed,
            Commands = commands,
        };
    }

    private static ReplayCommandDto SerializeCommand(ScheduledSimCommand scheduled)
    {
        SimCommand command = scheduled.Command;

        return new ReplayCommandDto
        {
            tick = scheduled.Tick,
            type = command.Type.ToString(),
            pos = new ReplayVector3IntDto
            {
                x = command.X,
                y = command.Y,
                z = command.Z,
            },
            radius = command.Radius,
            forceStrength = command.ForceStrength,
            forceDir = new ReplayVector3Dto
            {
                x = command.ForceDir.X,
                y = command.ForceDir.Y,
                z = command.ForceDir.Z,
            },
            voxel = CommandNeedsVoxelPayload(command.Type)
                ? SerializeVoxel(command.Voxel)
                : null,
        };
    }

    private static ScheduledSimCommand DeserializeCommand(ReplayCommandDto dto)
    {
        SimCommandType type = Enum.Parse<SimCommandType>(dto.type, ignoreCase: true);
        ReplayVector3IntDto pos = dto.pos ?? new ReplayVector3IntDto();
        ReplayVector3Dto forceDir = dto.forceDir ?? new ReplayVector3Dto();

        var command = new SimCommand
        {
            Type = type,
            X = pos.x,
            Y = pos.y,
            Z = pos.z,
            Radius = dto.radius,
            ForceStrength = dto.forceStrength,
            ForceDir = new Vector3(forceDir.x, forceDir.y, forceDir.z),
        };

        if (CommandNeedsVoxelPayload(type))
        {
            if (dto.voxel is null)
                throw new InvalidDataException(
                    $"Replay command '{type}' is missing voxel payload data. Re-export the replay with the current build.");

            command.Voxel = DeserializeVoxel(dto.voxel);
        }

        return new ScheduledSimCommand(dto.tick, command);
    }

    private static ReplayVoxelDto SerializeVoxel(in Voxel voxel) => new()
    {
        type = voxel.Type.ToString(),
        density = voxel.Density,
        moisture = voxel.Moisture,
        hasGrass = voxel.HasGrass,
        isSettled = voxel.IsSettled,
        velocityY = voxel.VelocityY,
    };

    private static Voxel DeserializeVoxel(ReplayVoxelDto dto)
    {
        var voxel = new Voxel
        {
            Type = Enum.Parse<MaterialType>(dto.type, ignoreCase: true),
            Density = dto.density,
            Moisture = dto.moisture,
            VelocityY = dto.velocityY,
        };

        voxel.HasGrass = dto.hasGrass;
        voxel.IsSettled = dto.isSettled;
        voxel.Updated = false;
        return voxel;
    }

    private static bool CommandNeedsVoxelPayload(SimCommandType type) =>
        type is SimCommandType.SetVoxel or SimCommandType.FillSphere;

    private sealed class ReplayEnvelopeDto
    {
        public int simVersion { get; init; } = 1;
        public int worldSeed { get; init; }
        public int entryCount { get; init; }
        public ReplayCommandDto[]? commands { get; init; }
    }

    private sealed class ReplayCommandDto
    {
        public long tick { get; init; }
        public string type { get; init; } = string.Empty;
        public ReplayVector3IntDto? pos { get; init; }
        public float radius { get; init; }
        public float forceStrength { get; init; }
        public ReplayVector3Dto? forceDir { get; init; }
        public ReplayVoxelDto? voxel { get; init; }
    }

    private sealed class ReplayVector3IntDto
    {
        public int x { get; init; }
        public int y { get; init; }
        public int z { get; init; }
    }

    private sealed class ReplayVector3Dto
    {
        public float x { get; init; }
        public float y { get; init; }
        public float z { get; init; }
    }

    private sealed class ReplayVoxelDto
    {
        public string type { get; init; } = string.Empty;
        public byte density { get; init; }
        public byte moisture { get; init; }
        public bool hasGrass { get; init; }
        public bool isSettled { get; init; }
        public float velocityY { get; init; }
    }
}

public sealed class ReplayData
{
    public int SimVersion { get; init; }
    public int WorldSeed { get; init; }
    public ScheduledSimCommand[] Commands { get; init; } = Array.Empty<ScheduledSimCommand>();
}

public readonly record struct ScheduledSimCommand(long Tick, SimCommand Command);
