using System.Diagnostics;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ModelInteraction(SessionCheckpoint session, IModelProvider model, SessionEvents events, IModelProtocol protocol)
{
    internal Capabilities Capabilities => model.Capabilities;

    private Metrics CountUsage(Metrics metrics, int inputCount, int outputCount)
    {
        var updated = metrics with
        {
            InputTokens = metrics.InputTokens + inputCount,
            OutputTokens = metrics.OutputTokens + outputCount,
            Cost = (metrics.Cost ?? 0) +
                (inputCount * model.Capabilities.InputPerMillion + outputCount * model.Capabilities.OutputPerMillion) / 1_000_000
        };

        return updated;
    }

    internal async Task<ModelResponse> ReadModel(ModelInput input, Metrics metrics, int frameTokens)
    {
        for (int attempt = 0; ; attempt++)
        {
            await events.Emit("model");

            try
            {
                var response = await ReadAttempt(input, metrics, frameTokens);

                return response;
            }
            catch (Exception error) when (!session.Token.IsCancellationRequested && error is not OperationCanceledException)
            {
                var retry = await HandleModelError(session.Current.Metrics, attempt, error, frameTokens);

                metrics = retry.Metrics;

                if (retry.Failure != null)
                {
                    var failed = new ModelResponse("", [], retry.Failure);

                    return failed;
                }

                int remaining = session.Limits.Tokens - metrics.InputTokens - metrics.OutputTokens - frameTokens;

                input = input with
                {
                    MaxOutput = Math.Min(input.MaxOutput, remaining)
                };
            }
        }
    }

    private async Task<ModelResponse> ReadAttempt(ModelInput input, Metrics metrics, int frameTokens)
    {
        var stream = new ModelStream(protocol, !model.Capabilities.Structured);

        long start = Stopwatch.GetTimestamp();

        metrics = metrics with
        {
            ModelCalls = metrics.ModelCalls + 1
        };

        try
        {
            await ReadDeltas(input, stream);

            var response = stream.Complete(session.Current.Request.Objective);

            return response;
        }
        finally
        {
            if (stream.Received)
            {
                metrics = CountUsage(metrics, stream.Prompt ?? frameTokens, stream.OutputTokens());
            }

            session.Current = session.Current with
            {
                Metrics = AddExternalTime(metrics, start)
            };

            await events.Observe(new(session.Current.Request.Id, "usage")
            {
                Metrics = session.Current.Metrics,
                ReportedInput = stream.Prompt,
                ReportedOutput = stream.Generated
            });
        }
    }

    private static Metrics AddExternalTime(Metrics metrics, long start)
    {
        long elapsedTicks = Stopwatch.GetElapsedTime(start).Ticks;

        var updated = metrics with
        {
            ExternalTicks = metrics.ExternalTicks + elapsedTicks
        };

        return updated;
    }

    private async Task<(Metrics Metrics, Reason? Failure)> HandleModelError(
        Metrics metrics, int attempt, Exception error, int frameTokens)
    {
        metrics = metrics with
        {
            ModelErrors = metrics.ModelErrors + 1
        };

        session.Current = session.Current with
        {
            Metrics = metrics
        };

        if (CannotRetry(attempt, error))
        {
            await events.Emit("model_error", ModelFailure.Describe(error));

            var failed = (metrics, (Reason?)Reason.ModelError);

            return failed;
        }

        Reason? limit = RetryLimit(metrics, frameTokens);

        if (limit != null)
        {
            var limited = (metrics, limit);

            return limited;
        }

        metrics = metrics with
        {
            Retries = metrics.Retries + 1
        };

        await events.Emit("retry", error.GetType().Name);

        await Task.Delay(100 << Math.Min(attempt, 5), session.Token);

        var retry = (metrics, (Reason?)null);

        return retry;
    }

    private Reason? RetryLimit(Metrics metrics, int frameTokens)
    {
        int remaining = session.Limits.Tokens - metrics.InputTokens - metrics.OutputTokens - frameTokens;

        if (remaining <= 0)
        {
            return Reason.TokenLimit;
        }

        decimal? nextCost = (metrics.Cost ?? 0) + frameTokens * model.Capabilities.InputPerMillion / 1_000_000;

        if (nextCost >= session.Limits.Cost)
        {
            return Reason.CostLimit;
        }

        return null;
    }

    private bool CannotRetry(int attempt, Exception error)
    {
        var exhausted = attempt >= session.Limits.Retries;

        var transient = error is HttpRequestException or IOException or TimeoutException;

        var cannotRetry = exhausted || !transient;

        return cannotRetry;
    }

    private async Task ReadDeltas(ModelInput input, ModelStream stream)
    {
        await foreach (var delta in model.StreamAsync(input, session.Token).WithCancellation(session.Token))
        {
            stream.Append(delta, input.MaxOutput);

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
