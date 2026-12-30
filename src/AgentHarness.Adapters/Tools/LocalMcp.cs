using AgentHarness.Ports.Outbound;
using AgentHarness.Protocol;
using System.Text.Json;
using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Tools;

// One stdio connection per invocation. Launching a local server requires full host trust.
/// <summary>Provides local mcp for the agent runtime.</summary>
public sealed class LocalMcp(string root, Policy policy, string program, string[] arguments)
{
    /// <summary>Performs discover asynchronously.</summary>
    public async Task<IReadOnlyList<HostTool>> DiscoverAsync(CancellationToken token)
    {
        if (!policy.Trusted)
        {
            throw new UnauthorizedAccessException("Local MCP requires trusted execution.");
        }

        var data = await Request("tools/list", new
        {
        }, token);

        var mcpResult = data.GetProperty("tools").EnumerateArray().Select(item =>
        {
            var name = item.GetProperty("name").GetString()!;

            var description = name;

            if (item.TryGetProperty("description", out var info))
            {
                description = info.GetString();
            }

            var tool = new Tool("mcp_" + name, description ?? name, item.GetProperty("inputSchema").GetRawText());

            var hostTool = new HostTool(tool, async (call, ct) =>
            {
                var result = await Request("tools/call", new
                {
                    name,
                    arguments = JsonSerializer.Deserialize<JsonElement>(call.Arguments)
                }, ct);

                bool failed = result.TryGetProperty("isError", out var error) && error.GetBoolean();

                var output = new Output(result.GetProperty("content").GetRawText(), failed ? OutputKind.Failure : OutputKind.Success);

                return output;
            }, AllowInFullAccess: true);

            return hostTool;
        }).ToArray();

        return mcpResult;
    }

    async Task<JsonElement> Request(string method, object parameters, CancellationToken caller)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(caller);

        timer.CancelAfter(TimeSpan.FromSeconds(30));

        var token = timer.Token;

        using var process = Processes.Start(root, program, arguments);

        using var registration = token.Register(() => Processes.Kill(process));

        process.ErrorDataReceived += (_, _) =>
        {
        };

        process.BeginErrorReadLine();

        var writer = process.StandardInput;

        writer.AutoFlush = true;

        writer.NewLine = "\n";

        try
        {
            await Rpc(writer, process, 1, "initialize", new
            {
                protocolVersion = "2025-06-18",
                capabilities = new
                {
                },
                clientInfo = new
                {
                    name = "AgentHarness",
                    version = "1"
                }
            }, token);

            await writer.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""".AsMemory(), token);

            var mcpResult = await Rpc(writer, process, 2, method, parameters, token);

            return mcpResult;
        }
        finally
        {
            Processes.Kill(process);

            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static async Task<JsonElement> Rpc(StreamWriter writer, System.Diagnostics.Process process, int id, string name, object data, CancellationToken token)
    {
        await writer.WriteLineAsync(Wire.Encode(new
        {
            jsonrpc = "2.0",
            id,
            method = name,
            @params = data
        }).AsMemory(), token);

        while (await process.StandardOutput.ReadLineAsync(token) is { } line)
        {
            using var doc = JsonDocument.Parse(line);

            var value = doc.RootElement;

            if (!value.TryGetProperty("id", out var responseId) || responseId.ToString() != id.ToString())
            {
                continue;
            }

            if (value.TryGetProperty("error", out _))
            {
                throw new IOException("MCP request failed.");
            }

            var rpcResult = value.GetProperty("result").Clone();

            return rpcResult;
        }

        throw new EndOfStreamException();
    }

}
