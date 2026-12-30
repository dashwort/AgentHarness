using AgentHarness.Domain;
using AgentHarness.Protocol;

namespace AgentHarness.Adapters.Models;

internal static class ToolReplay
{
    internal static Call? RecordedCall(this ModelInput input, int index)
    {
        var messages = input.Messages;

        if (index + 1 >= messages.Length || messages[index] is not { Role: "assistant", Invocation: Call call })
        {
            return null;
        }

        if (messages[index + 1] is not { Role: "user", Receipt: ToolReceipt receipt })
        {
            return null;
        }

        if (receipt.Name != call.Name || string.IsNullOrWhiteSpace(call.Name) || !call.Valid())
        {
            return null;
        }

        return call;
    }
}
