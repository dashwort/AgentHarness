using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Inbound;

/// <summary>Loads workspace instructions before accessing a new directory.</summary>
public interface IWorkspaceContext : IContextManager
{
    /// <summary>Returns the instruction files applicable to a tool call.</summary>
    string[] InstructionFiles(Call call);
}
