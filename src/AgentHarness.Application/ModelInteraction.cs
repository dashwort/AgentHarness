using System.Diagnostics;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ModelInteraction(SessionCheckpoint session, IModelProvider model, SessionEvents events, IModelProtocol protocol)
{
    internal Capabilities Capabilities => model.Capabilities;

    internal async Task<ModelResponse> ReadModel(ModelInput input, Metrics metrics, int frameTokens)
    {
        int retries = 0;

        bool retry = false;

        while (true)
        {
            var budget = new AttemptBudget(session.Limits, model.Capabilities, frameTokens);

            var admission = budget.Admit(metrics, input.MaxOutput);

            if (admission.Stop != null)
            {
                var denied = new ModelResponse("", [], admission.Stop);

                return denied;
            }

            var request = input with
            {
                MaxOutput = admission.Output
            };

            var response = await ReadAttempt(request, metrics, budget, retry);

            retry = response.Error != null && CanRetry(retries, response.Error);

            if (!retry && !response.TextFallback)
            {
                return response;
            }

            if (retry)
            {
                await DelayRetry(retries++, response.Error!);
            }
            else
            {
                input = Fallback(request, metrics);
            }

            metrics = session.Current.Metrics;
        }
    }

    private ModelInput Fallback(ModelInput input, Metrics previous)
    {
        if (input.TextTools)
        {
            throw new InvalidOperationException("Only one text fallback is allowed.");
        }

        int used = session.Current.Metrics.OutputTokens - previous.OutputTokens;

        var next = input with
        {
            TextTools = true,
            MaxOutput = input.MaxOutput - used
        };

        return next;
    }

    private async Task<ModelResponse> ReadAttempt(ModelInput request, Metrics usage, AttemptBudget budget, bool retry)
    {
        session.Token.ThrowIfCancellationRequested();

        if (retry)
        {
            usage = usage with
            {
                Retries = usage.Retries + 1
            };
        }

        var reserved = budget.Reserve(usage, request.MaxOutput);

        session.Apply(new UsageReserved(reserved));

        await session.SaveAsync(session.Token);

        await events.Emit("model");

        var stream = new ModelStream(protocol, request.TextTools || !model.Capabilities.Structured, request.MaxOutput);

        long start = Stopwatch.GetTimestamp();

        ModelResponse? response = null;

        try
        {
            response = await Generate(request, stream);
        }
        finally
        {
            bool interrupted = response == null || response.Error != null || response.Failure == Reason.ModelInterrupted;

            var metrics = Settle(budget, usage, request.MaxOutput, stream, interrupted);

            await ReportUsage(metrics, start, stream, response?.Error);
        }

        int settledOutput = session.Current.Metrics.OutputTokens - usage.OutputTokens;

        if (budget.Overrun(session.Current.Metrics, settledOutput, request.MaxOutput) is Reason reason)
        {
            var overrun = new ModelResponse("", [], reason);

            return overrun;
        }

        return response;
    }

    private async Task<ModelResponse> Generate(ModelInput request, ModelStream stream)
    {
        try
        {
            await ReadDeltas(request, stream);

            var response = stream.Complete(session.Current.Request.Objective);

            if (request.TextTools && response.TextFallback)
            {
                throw new InvalidDataException("Repeated fallback request.");
            }

            return response;
        }
        catch (Exception error) when (!session.Token.IsCancellationRequested && error is not OperationCanceledException)
        {
            var failed = new ModelResponse("", [], Reason.ModelError, Error: error);

            return failed;
        }
    }

    private static Metrics Settle(AttemptBudget budget, Metrics usage, int maximum, ModelStream stream, bool interrupted)
    {
        int estimate = stream.OutputTokens();

        if (interrupted || stream.Finish == ModelFinish.Length)
        {
            estimate = Math.Max(maximum, estimate);
        }

        var metrics = budget.Settle(usage, stream.Prompt, stream.Generated, estimate, interrupted);

        return metrics;
    }

    private async Task ReportUsage(Metrics metrics, long start, ModelStream stream, Exception? error)
    {
        var updated = metrics with
        {
            ModelErrors = metrics.ModelErrors + (error == null ? 0 : 1),
            ExternalTicks = metrics.ExternalTicks + Stopwatch.GetElapsedTime(start).Ticks
        };

        session.Apply(new UsageReported(updated));

        await session.SaveAsync(CancellationToken.None);

        await events.Observe(new(session.Current.Request.Id, "usage")
        {
            Metrics = session.Current.Metrics,
            ReportedInput = stream.Prompt,
            ReportedOutput = stream.Generated,
            AdmittedOutput = stream.Maximum,
            ModelFinish = stream.Finish
        });
    }

    private async Task DelayRetry(int attempt, Exception error)
    {
        await events.Emit("retry", error.GetType().Name);

        await Task.Delay(100 << Math.Min(attempt, 5), session.Token);
    }

    private bool CanRetry(int attempt, Exception error)
    {
        var transient = error is HttpRequestException or IOException or TimeoutException;

        var retry = attempt < session.Limits.Retries && transient;

        return retry;
    }

    private async Task ReadDeltas(ModelInput input, ModelStream stream)
    {
        await foreach (var delta in model.StreamAsync(input, session.Token).WithCancellation(session.Token))
        {
            stream.Append(delta);

            if (!string.IsNullOrWhiteSpace(delta.ReasoningSummary))
            {
                await events.Emit("reasoning_summary", delta.ReasoningSummary);
            }

            if (delta.Text.Length > 0)
            {
                await events.Emit("delta", delta.Text);
            }
        }
    }
}
