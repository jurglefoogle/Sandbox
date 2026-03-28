namespace Terraform.Voxels.Behaviors;

/// <summary>
/// Contract for per-material cellular-automaton rules.
/// Implementations read from VoxelWorld.Current and write via VoxelWorld.Set (Next buffer).
/// </summary>
public interface IMaterialBehavior
{
    /// <summary>
    /// Called once per voxel per tick. May read neighbours and write to world.Set().
    /// </summary>
    void Update(int wx, int wy, int wz, Terraform.Simulation.VoxelWorld world, SimulationContext ctx);

    bool CanDisplace(MaterialType other);
    byte GetDensity();
}

/// <summary>Contextual data passed to each material update.</summary>
public sealed class SimulationContext
{
    /// <summary>Current simulation tick (deterministic randomisation seed input).</summary>
    public long Tick;

    /// <summary>Seconds elapsed this tick — always 1/SimHz for fixed-step.</summary>
    public float DeltaSeconds;

    /// <summary>System seed for the session's noise/randomisation.</summary>
    public int WorldSeed;

    /// <summary>
    /// Number of probabilistic grass-spread attempts to fold into a single update.
    /// Normal active simulation uses 1; sparse passive ecology updates use a larger stride.
    /// </summary>
    public int GrassSpreadAttempts = 1;
}
