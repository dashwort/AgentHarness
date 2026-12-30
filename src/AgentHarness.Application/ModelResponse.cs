using AgentHarness.Domain;

namespace AgentHarness.Application;

internal sealed record ModelResponse(string Text, Call[] Calls, Reason? Failure = null, bool TextFallback = false, Exception? Error = null);
