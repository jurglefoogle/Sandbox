using Terraform.Config;

namespace Terraform.Simulation;

/// <summary>
/// Circular buffer that records (tick, SimCommand) pairs for deterministic replay export.
/// Capacity is capped at SimConfig.CommandLogMaxEntries (FIFO eviction).
/// Disabled at zero cost when SimConfig.EnableCommandLog is false.
/// Export the current buffer to disk with ExportJson(path).
/// </summary>
public sealed class CommandLog
{
    private readonly Queue<ScheduledSimCommand> _entries = new();

    public int Count => _entries.Count;

    /// <summary>Record a command that is about to be executed on the given tick.</summary>
    public void Record(long tick, SimCommand cmd)
    {
        if (_entries.Count >= SimConfig.CommandLogMaxEntries)
            _entries.Dequeue();

        _entries.Enqueue(new ScheduledSimCommand(tick, cmd));
    }

    public void Clear() => _entries.Clear();

    public ScheduledSimCommand[] Snapshot() => _entries.ToArray();

    /// <summary>
    /// Serialises the current log buffer to a JSON file at <paramref name="path"/>.
    /// The envelope includes the sim version, seed, and total entry count so the
    /// file is self-describing for replay import.
    /// </summary>
    public void ExportJson(string path) => ReplayFile.Save(path, SimConfig.WorldSeed, Snapshot());
}
