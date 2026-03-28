using Terraform.Simulation;

namespace Terraform.Interfaces;

/// <summary>
/// Command queue contract between Gamma (tools) and Alpha (simulation).
/// Gamma enqueues; Alpha drains at the start of each tick.
/// </summary>
public interface ICommandQueue
{
    void Enqueue(SimCommand command);
    bool HasCommands { get; }
}
