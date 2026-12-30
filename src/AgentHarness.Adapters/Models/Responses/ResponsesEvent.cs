using System.Text.Json;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Models.Responses;

internal static class ResponsesEvent
{
    internal static string Type(JsonElement root)
    {
        var type = root.GetProperty("type").GetString() ?? "";

        return type;
    }

    internal static Delta? Read(JsonElement root, string type)
    {
        Delta? delta = type switch
        {
            "response.output_text.delta" => new(Text: String(root, "delta")),
            "response.refusal.delta" => new(Text: String(root, "delta")) { Finish = ModelFinish.Refusal },
            "response.reasoning_summary_text.delta" => new(ReasoningSummary: String(root, "delta")),
            "response.output_item.done" => CallDelta(root),
            "response.completed" => Usage(root) with { Finish = ModelFinish.Stop },
            "response.incomplete" => Usage(root) with { Finish = Incomplete(root) },
            _ => null
        };

        return delta;
    }

    private static Delta? CallDelta(JsonElement root)
    {
        var item = root.GetProperty("item");

        if (String(item, "type") != "function_call")
        {
            return null;
        }

        var call = new Call(String(item, "name"), String(item, "arguments"))
        {
            ProviderCallId = CallId(item)
        };

        var delta = new Delta(Call: call);

        return delta;
    }

    private static ModelFinish Incomplete(JsonElement root)
    {
        var response = root.GetProperty("response");

        if (!response.TryGetProperty("incomplete_details", out var details) || details.ValueKind != JsonValueKind.Object)
        {
            return ModelFinish.Interrupted;
        }

        var finish = String(details, "reason") switch
        {
            "max_output_tokens" => ModelFinish.Length,
            "content_filter" => ModelFinish.Refusal,
            _ => ModelFinish.Interrupted
        };

        return finish;
    }

    private static Delta Usage(JsonElement root)
    {
        var response = root.GetProperty("response");

        if (!response.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            var empty = new Delta();

            return empty;
        }

        var delta = new Delta(InputTokens: Count(usage, "input_tokens"), OutputTokens: Count(usage, "output_tokens"));

        return delta;
    }

    private static int? Count(JsonElement element, string property)
    {
        if (element.TryGetProperty(property, out var value) && value.TryGetInt32(out int count))
        {
            return count;
        }

        return null;
    }

    private static string? CallId(JsonElement item)
    {
        if (!item.TryGetProperty("call_id", out var id))
        {
            return null;
        }

        string? value = id.GetString();

        return value;
    }

    private static string String(JsonElement element, string property)
    {
        string value = element.GetProperty(property).GetString() ?? "";

        return value;
    }
}
