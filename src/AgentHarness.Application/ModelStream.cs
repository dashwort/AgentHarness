using System.Text;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ModelStream(IModelProtocol protocol, bool textTools)
{
    private readonly StringBuilder _text = new();

    private readonly List<Call> _calls = [];
    private ModelFinish? _finish;

    internal int? Prompt
    {
        get; private set;
    }

    internal int? Generated
    {
        get; private set;
    }

    internal bool Received
    {
        get; private set;
    }

    internal void Append(Delta delta, int maximum)
    {
        Received = true;

        if (_finish is not (ModelFinish.Length or ModelFinish.Refusal or ModelFinish.Interrupted))
        {
            _finish = delta.Finish ?? _finish;
        }

        textTools |= delta.TextTools;

        Prompt = delta.InputTokens ?? Prompt;

        Generated = delta.OutputTokens ?? Generated;

        _text.Append(delta.Text);

        if (delta.Call != null)
        {
            _calls.Add(delta.Call);
        }

        if (_calls.Count > 16)
        {
            throw new InvalidDataException("Too many tool calls.");
        }

        if (_text.Length > maximum * 16L)
        {
            throw new InvalidDataException("Model exceeded response limit.");
        }
    }

    internal int OutputTokens()
    {
        if (Generated is int count)
        {
            return count;
        }

        var estimate = TextBudget.Estimate(_text.ToString()) + _calls.Sum(call => TextBudget.Estimate(protocol.Encode(call)));

        return estimate;
    }

    private Reason? Termination()
    {
        Reason? failure = _finish switch
        {
            ModelFinish.Length => Reason.OutputLimit,
            ModelFinish.Refusal => Reason.ModelRefusal,
            ModelFinish.Interrupted => Reason.ModelInterrupted,
            ModelFinish.ToolCalls when _calls.Count == 0 => Reason.ModelInterrupted,
            _ => null
        };

        return failure;
    }

    internal ModelResponse Complete(string objective)
    {
        if (_finish == ModelFinish.TextFallback)
        {
            var fallback = new ModelResponse("", [], TextFallback: true);

            return fallback;
        }

        var stop = Termination();

        if (stop != null)
        {
            var incomplete = new ModelResponse("", [], stop);

            return incomplete;
        }

        var text = _text.ToString();

        if (textTools && _calls.Count == 0 && protocol.ParseCall(text) is Call parsed)
        {
            var request = new ModelResponse("", [parsed]);

            return request;
        }

        if (_calls.Count == 0 && string.IsNullOrWhiteSpace(ReplyFormatting.CleanAnswer(text, objective)))
        {
            throw new EmptyModelResponseException();
        }

        var response = new ModelResponse(text, _calls.ToArray());

        return response;
    }
}
