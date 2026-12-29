using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Inbound;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Core.Application;

internal sealed class RunnerSession(IModelProvider model, IToolRegistry registry, IToolExecutor executor,
    IPermissionPolicy policy, ISessionStore store, IContextManager context, IExecutionObserver? observer, State initial)
{
    private State _state = initial;

    private readonly Limits _limits = initial.Request.Limits ?? new();

    private readonly Capabilities _caps = model.Capabilities;

    private readonly HashSet<string> _blocked = [];

    private int _requestedCursor;

    private CancellationToken _token;

    public async Task<State> RunAsync(CancellationToken caller)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);

        deadline.CancelAfter(TimeSpan.FromSeconds(_limits.Seconds));

        _token = deadline.Token;

        await store.SaveAsync(_state, _token);

        await Emit("started");

        if (_state.Plan is TaskPlan plan)
        {
            await Observe(new(_state.Request.Id, "plan")
            {
                Plan = plan
            });
        }

        try
        {
            while (true)
            {
                _token.ThrowIfCancellationRequested();

                var stop = await RunTurn();

                if (stop != null)
                {
                    var finished = await Finish(stop.Value);

                    return finished;
                }
            }
        }
        catch (OperationCanceledException)
        {
            var reason = caller.IsCancellationRequested ? Reason.Cancelled : Reason.TimeLimit;

            var finished = await Finish(reason);

            return finished;
        }
    }

    private async Task<Context> BuildContext(ImmutableArray<Tool> visible, int budget)
    {
        var frame = context.Build(_state, visible, budget);

        await ObserveContext(frame, budget);

        return frame;
    }

    private async ValueTask ObserveContext(Context frame, int budget)
    {
        await Observe(new(_state.Request.Id, "context")
        {
            Context = new(frame.Tokens, budget, frame.Input.MaxOutput, frame.Compacted)
        });
    }

    private async ValueTask Observe(Event item)
    {
        if (observer != null)
        {
            await observer.ObserveAsync(item, CancellationToken.None);
        }
    }

    private async ValueTask ToolEvent(string kind, Call call, Output? output = null)
    {
        var item = new Event(_state.Request.Id, kind, call.Name)
        {
            Display = ToolNotice.Describe(call, output)
        };

        await Observe(item);
    }

    private async ValueTask Emit(string kind, string detail = "")
    {
        if (observer != null)
        {
            await observer.ObserveAsync(new(_state.Request.Id, kind, detail), CancellationToken.None);
        }
    }

    private async Task<State> Finish(Reason reason)
    {
        _state = _state with
        {
            Stop = reason
        };

        await store.SaveAsync(_state, CancellationToken.None);

        await Emit("finished", reason.ToString());

        return _state;
    }

    private async Task<Reason?> RunTurn()
    {
        var metrics = _state.Metrics;

        if (metrics.Turns >= _limits.Turns)
        {
            return Reason.TurnLimit;
        }

        if (IsCostLimitReached(metrics))
        {
            return Reason.CostLimit;
        }

        var visible = VisibleTools();

        var budget = Math.Min(_caps.Window, _limits.Context);

        var frame = await BuildContext(visible, budget);

        if (frame.Tokens >= budget)
        {
            return Reason.ContextLimit;
        }

        var remaining = _limits.Tokens - metrics.InputTokens - metrics.OutputTokens - frame.Tokens;

        if (remaining <= 0)
        {
            return Reason.TokenLimit;
        }

        var input = frame.Input with
        {
            MaxOutput = Math.Min(remaining, frame.Input.MaxOutput)
        };

        metrics = metrics with
        {
            PeakContext = Math.Max(metrics.PeakContext, frame.Tokens),
            Compactions = metrics.Compactions + (frame.Compacted ? 1 : 0),
            Turns = metrics.Turns + 1
        };

        var response = await ReadModel(input, metrics, frame.Tokens);

        if (response.Metrics.InputTokens + response.Metrics.OutputTokens > _limits.Tokens)
        {
            return Reason.TokenLimit;
        }

        if (response.Metrics.Cost > _limits.Cost)
        {
            return Reason.CostLimit;
        }

        if (response.Failure is Reason failure)
        {
            return failure;
        }

        var reason = await HandleResponse(response, frame, visible, budget);

        return reason;
    }

    private ImmutableArray<Tool> VisibleTools()
    {
        _requestedCursor = _state.Plan?.Cursor ?? 0;

        var visible = registry.Tools.Where(t => t.Initial || _state.Discovered.Contains(t.Name)).ToImmutableArray();

        if (_state.Plan != null)
        {
            visible = PlanTool.Visible(_state.Plan, visible);
        }

        return visible;
    }

    private bool IsCostLimitReached(Metrics metrics)
    {
        if (_limits.Cost == null)
        {
            return false;
        }

        var reached = metrics.Cost >= _limits.Cost || _caps.InputPerMillion == null || _caps.OutputPerMillion == null;

        return reached;
    }

    private async Task<Reason?> HandleResponse(
        (string Text, Call[] Calls, int? Prompt, int? Generated, Metrics Metrics, Reason? Failure) response,
        Context frame, ImmutableArray<Tool> visible, int budget)
    {
        var metrics = response.Metrics;

        var answer = response.Text;

        var calls = response.Calls;

        if (calls.Length == 0 && Wire.ParseCall(answer) is Call parsed)
        {
            calls = [parsed];
        }

        var call = calls.FirstOrDefault();

        int inputCount = response.Prompt ?? frame.Tokens;

        int outputCount = response.Generated ?? EstimateOutput(answer, null) +
            calls.Sum(action => EstimateOutput("", action));

        metrics = CountUsage(metrics, inputCount, outputCount);

        await Observe(new(_state.Request.Id, "usage")
        {
            Metrics = metrics,
            ReportedInput = response.Prompt,
            ReportedOutput = response.Generated
        });

        _state = _state with
        {
            Metrics = metrics
        };

        if (metrics.InputTokens + metrics.OutputTokens > _limits.Tokens)
        {
            return Reason.TokenLimit;
        }

        if (metrics.Cost > _limits.Cost)
        {
            return Reason.CostLimit;
        }

        if (call == null)
        {
            if (_state.Plan is TaskPlan plan)
            {
                var decision = await ReviewAnswer(plan, answer);

                return decision;
            }

            var completed = CompleteAnswer(answer);

            return completed;
        }

        var reason = await RunCalls(calls, visible, budget);

        return reason;
    }

    private async Task<Reason?> ReviewAnswer(TaskPlan plan, string answer)
    {
        if (answer.TrimStart().StartsWith("BLOCKED:", StringComparison.OrdinalIgnoreCase))
        {
            var blocked = await BlockPlan(answer);

            return blocked;
        }

        if (plan.Reviewing)
        {
            var completed = CompleteAnswer(answer);

            return completed;
        }

        string reminder = "Call create_plan before replying.";

        if (plan.Items.Length > 0)
        {
            reminder = "Your answer is on hold. If the current step is done or its explanation is ready to present, " +
                "call complete_step now. Otherwise finish the work or reply BLOCKED: with the reason.";
        }

        if (_state.Unresolved == reminder)
        {
            var unfinished = await BlockPlan("Unfinished checklist. " + answer);

            return unfinished;
        }

        _state = _state with
        {
            Unresolved = reminder
        };

        await store.SaveAsync(_state, CancellationToken.None);

        return null;
    }

    private async Task<Reason> BlockPlan(string reason)
    {
        var blocked = _state.Plan! with
        {
            Blocker = ContextManager.Clip(reason, 400)
        };

        _state = _state with
        {
            Plan = blocked,
            Answer = reason
        };

        await Observe(new(_state.Request.Id, "plan")
        {
            Plan = blocked
        });

        return Reason.PlanBlocked;
    }

    private Metrics CountUsage(Metrics metrics, int inputCount, int outputCount)
    {
        var updated = metrics with
        {
            InputTokens = metrics.InputTokens + inputCount,
            OutputTokens = metrics.OutputTokens + outputCount,
            Cost = (metrics.Cost ?? 0) +
                (inputCount * _caps.InputPerMillion + outputCount * _caps.OutputPerMillion) / 1_000_000
        };

        return updated;
    }

    private async Task<Reason?> RunCalls(Call[] calls, ImmutableArray<Tool> visible, int budget)
    {
        if (calls.Length > 1 && !IndependentReads(calls))
        {
            var reason = await RunFirst(calls[0], visible, budget);

            return reason;
        }

        if (IsWorkspaceRead(calls[0].Name) && RepeatedReads(calls))
        {
            return Reason.RepeatedAction;
        }

        foreach (var action in calls)
        {
            int errors = _state.Metrics.ToolErrors;

            var reason = await RunAction(action, visible, budget);

            if (reason != null)
            {
                return reason;
            }

            if (_state.Metrics.ToolErrors > errors)
            {
                break;
            }
        }

        return null;
    }

    private async Task<Reason?> RunFirst(Call call, ImmutableArray<Tool> visible, int budget)
    {
        var reason = await RunAction(call, visible, budget);

        if (reason != null)
        {
            return reason;
        }

        _state = _state with
        {
            Unresolved = "Only the first action was attempted. Check its result before requesting remaining actions separately."
        };

        return null;
    }

    private static bool IndependentReads(Call[] calls)
    {
        bool reads = calls.All(c => c.Name == BuiltinToolNames.ReadFile && c.Valid() && c.Get("path") != null);

        if (!reads)
        {
            return false;
        }

        bool distinct = calls.Select(c => c.Get("path")).Distinct(StringComparer.Ordinal).Count() == calls.Length;

        return distinct;
    }

    private Reason CompleteAnswer(string answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return Reason.ModelError;
        }

        string cleaned = CleanAnswer(answer, _state.Request.Objective);

        _state = _state with
        {
            Answer = cleaned
        };

        return Reason.Completed;
    }

    private static string CleanAnswer(string answer, string objective)
    {
        if (PreserveMarkup(objective) || HasToolMarkup(answer))
        {
            return answer;
        }

        string[] suffixes =
        [
            "\r\n</parameter>\r\n</function>\r\n</tool_call>",
            "\n</parameter>\n</function>\n</tool_call>",
            "\r\n</function>\r\n</tool_call>",
            "\n</function>\n</tool_call>"
        ];

        string trimmed = answer.TrimEnd();

        foreach (string suffix in suffixes)
        {
            if (trimmed.TrimStart().Equals(suffix.TrimStart(), StringComparison.Ordinal))
            {
                return "";
            }

            if (trimmed.EndsWith(suffix, StringComparison.Ordinal))
            {
                string cleaned = trimmed[..^suffix.Length].TrimEnd();

                string result = cleaned;

                return result;
            }
        }

        return answer;
    }

    private static bool HasToolMarkup(string answer)
    {
        bool containsMarkup = answer.Contains("<tool_call", StringComparison.Ordinal)
            || answer.Contains("<function", StringComparison.Ordinal)
            || answer.Contains("<parameter", StringComparison.Ordinal);

        return containsMarkup;
    }

    private static bool PreserveMarkup(string objective)
    {
        string[] markers = ["</tool_call>", "</function>", "</parameter>", "verbatim", "literal", "markup", "XML", "exact copy", "exact text", "exact content", "echo ", "unchanged", "preserve whitespace"];

        bool requested = markers.Any(marker => objective.Contains(marker, StringComparison.OrdinalIgnoreCase));

        return requested;
    }

    private static int EstimateOutput(string answer, Call? call)
    {
        string encodedCall = "";

        if (call != null)
        {
            encodedCall = Wire.Encode(call);
        }

        var estimate = ContextManager.Estimate(answer + encodedCall);

        return estimate;
    }

    private async Task<(string Text, Call[] Calls, int? Prompt, int? Generated, Metrics Metrics, Reason? Failure)> ReadModel(
        ModelInput input, Metrics metrics, int frameTokens)
    {
        var text = new StringBuilder();

        Call[] calls = [];

        int? prompt = null;

        int? generated = null;

        for (int attempt = 0; ; attempt++)
        {
            await Emit("model");

            metrics = metrics with
            {
                ModelCalls = metrics.ModelCalls + 1
            };

            long start = Stopwatch.GetTimestamp();

            try
            {
                (calls, prompt, generated) = await ReadDeltas(input, text);

                CheckResponse(text.ToString(), calls, prompt, generated, frameTokens, ref metrics);

                break;
            }
            catch (Exception error) when (!_token.IsCancellationRequested && error is not OperationCanceledException)
            {
                var retry = await HandleModelError(metrics, attempt, error, text, frameTokens);

                metrics = retry.Metrics;

                if (retry.Failure != null)
                {
                    var failed = (text.ToString(), calls, prompt, generated, metrics, retry.Failure);

                    return failed;
                }

                int remaining = _limits.Tokens - metrics.InputTokens - metrics.OutputTokens - frameTokens;

                input = input with
                {
                    MaxOutput = Math.Min(input.MaxOutput, remaining)
                };

                calls = [];

                prompt = generated = null;
            }
            finally
            {
                metrics = AddExternalTime(metrics, start);
            }
        }

        var result = (text.ToString(), calls, prompt, generated, metrics, (Reason?)null);

        return result;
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
        Metrics metrics, int attempt, Exception error, StringBuilder text, int frameTokens)
    {
        metrics = metrics with
        {
            ModelErrors = metrics.ModelErrors + 1
        };

        _state = _state with
        {
            Metrics = metrics
        };

        if (CannotRetry(attempt, error))
        {
            await Emit("model_error", ModelFailure.Describe(error));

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

        text.Clear();

        await Emit("retry", error.GetType().Name);

        await Task.Delay(100 << Math.Min(attempt, 5), _token);

        var retry = (metrics, (Reason?)null);

        return retry;
    }

    private Reason? RetryLimit(Metrics metrics, int frameTokens)
    {
        int remaining = _limits.Tokens - metrics.InputTokens - metrics.OutputTokens - frameTokens;

        if (remaining <= 0)
        {
            return Reason.TokenLimit;
        }

        decimal? nextCost = (metrics.Cost ?? 0) + frameTokens * _caps.InputPerMillion / 1_000_000;

        if (nextCost >= _limits.Cost)
        {
            return Reason.CostLimit;
        }

        return null;
    }

    private bool CannotRetry(int attempt, Exception error)
    {
        var exhausted = attempt >= _limits.Retries;

        var transient = error is HttpRequestException or IOException or TimeoutException;

        var cannotRetry = exhausted || !transient;

        return cannotRetry;
    }

    private void CheckResponse(string text, Call[] calls, int? prompt, int? generated, int frameTokens, ref Metrics metrics)
    {
        if (EmptyResponse(text, calls))
        {
            metrics = CountUsage(metrics, prompt ?? frameTokens, generated ?? ContextManager.Estimate(text));

            throw new EmptyModelResponseException();
        }
    }

    private bool EmptyResponse(string text, Call[] calls)
    {
        if (calls.Length != 0 || Wire.ParseCall(text) != null)
        {
            return false;
        }

        string cleaned = CleanAnswer(text, _state.Request.Objective);

        bool isEmpty = string.IsNullOrWhiteSpace(cleaned);

        return isEmpty;
    }

    private async Task<(Call[] Calls, int? Prompt, int? Generated)> ReadDeltas(ModelInput input, StringBuilder text)
    {
        var calls = new List<Call>();

        int? prompt = null;

        int? generated = null;

        await foreach (var delta in model.StreamAsync(input, _token).WithCancellation(_token))
        {
            if (!string.IsNullOrWhiteSpace(delta.ReasoningSummary))
            {
                await Emit("reasoning_summary", delta.ReasoningSummary);
            }

            if (delta.Text.Length > 0)
            {
                await Emit("delta", delta.Text);
            }

            text.Append(delta.Text);

            if (delta.Call != null)
            {
                calls.Add(delta.Call);

                if (calls.Count > 16)
                {
                    throw new InvalidDataException("Too many tool calls.");
                }
            }

            prompt = delta.InputTokens ?? prompt;

            generated = delta.OutputTokens ?? generated;

            if (text.Length > input.MaxOutput * 16L)
            {
                throw new InvalidDataException("Model exceeded response limit.");
            }
        }

        var result = (calls.ToArray(), prompt, generated);

        return result;
    }

    private async Task<Reason?> RunAction(Call call, ImmutableArray<Tool> visible, int budget)
    {
        var metrics = _state.Metrics;

        if (metrics.Actions >= _limits.Actions)
        {
            return Reason.ActionLimit;
        }

        var action = Wire.Encode(call);

        var repeated = 1;

        if (_state.Plan is { Reviewing: true, Recovered: true })
        {
            var blocked = await BlockPlan("Review still requires work after recovery: " + call.Name);

            return blocked;
        }

        if (_state.LastAction == action)
        {
            repeated = _state.Repeated + 1;
        }

        if (_blocked.Contains(action) || IsRepeatedCycle(call, action, repeated))
        {
            return Reason.RepeatedAction;
        }

        _state = _state with
        {
            Pending = call,
            Repeated = repeated,
            LastAction = action
        };

        await store.SaveAsync(_state, _token);

        await ToolEvent("tool", call);

        var output = await ExecuteAndRecord(call, visible, budget, action);

        if (call.Name == BuiltinToolNames.RunCommand && output.Denied && output.Text.StartsWith("Command denied.", StringComparison.Ordinal))
        {
            _state = _state with
            {
                Answer = "Command denied. Verification was skipped. Existing changes were left in place."
            };

            await store.SaveAsync(_state, CancellationToken.None);

            if (_state.Plan != null)
            {
                var blocked = await BlockPlan(_state.Answer);

                return blocked;
            }

            return Reason.Completed;
        }

        return null;
    }

    private async Task<Output> ExecuteAndRecord(Call call, ImmutableArray<Tool> visible, int budget, string action)
    {
        var metrics = _state.Metrics;

        var toolStart = Stopwatch.GetTimestamp();

        var output = await ExecuteTool(call, visible);

        if (output.Denied)
        {
            _blocked.Add(action);
        }

        metrics = metrics with
        {
            ExternalTicks = metrics.ExternalTicks + Stopwatch.GetElapsedTime(toolStart).Ticks,
            Actions = metrics.Actions + 1,
            ToolErrors = metrics.ToolErrors + (output.Failed ? 1 : 0),
            Denials = metrics.Denials + (output.Denied ? 1 : 0)
        };

        _state = RecordToolResult(call, action, output, metrics, budget);

        await store.SaveAsync(_state, CancellationToken.None);

        await ToolEvent(output.Failed ? "tool_error" : "tool_result", call, output);

        return output;
    }

    private bool IsRepeatedCycle(Call call, string action, int count)
    {
        bool read = IsWorkspaceRead(call.Name);

        // A failed read may need a retry. Use the ordinary repeat cap for failures.
        var previous = _state.History;

        bool capped = count > _limits.Repeats;

        bool successfulRead = read && !previous.IsEmpty && previous[^1].Text.StartsWith(call.Name + " ok: ", StringComparison.Ordinal);

        if (capped && !successfulRead)
        {
            return true;
        }

        if (read)
        {
            return false;
        }

        // Retain the existing bound for alternating non-read actions.
        var history = _state.History;

        if (history.Length < 8)
        {
            return false;
        }

        var matches = history[^4].Text == action && history[^2].Text != action;

        var repeated = history.TakeLast(8).Take(4).SequenceEqual(history.TakeLast(4));

        var cycle = matches && repeated;

        return cycle;
    }

    private static bool IsWorkspaceRead(string name)
    {
        bool read = name is BuiltinToolNames.ReadFile or BuiltinToolNames.SearchContent or BuiltinToolNames.ListDirectory;

        return read;
    }

    private bool RepeatedReads(Call[] calls)
    {
        var history = _state.History;

        int attempts = Math.Max(2, _limits.Repeats);

        var actions = calls.Select(Wire.Encode).ToArray();

        int maximum = Math.Min(16, history.Length / 2 / attempts);

        for (int width = calls.Length; width <= maximum; width++)
        {
            int size = width * 2;

            if (history[^size].Text != actions[0])
            {
                continue;
            }

            var cycle = history.AsSpan(history.Length - size, size);

            if (MatchesReads(cycle, actions) && IdenticalCycles(size, attempts))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesReads(ReadOnlySpan<Message> cycle, string[] actions)
    {
        for (int index = 0; index < cycle.Length; index += 2)
        {
            int position = index / 2;

            if (position < actions.Length && cycle[index].Text != actions[position])
            {
                return false;
            }

            var result = cycle[index + 1].Text;

            int separator = result.IndexOf(' ');

            if (separator < 0 || !IsWorkspaceRead(result[..separator]))
            {
                return false;
            }

            if (!result.AsSpan(separator).StartsWith(" ok: ", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private bool IdenticalCycles(int size, int attempts)
    {
        var history = _state.History;

        var last = history.AsSpan(history.Length - size, size);

        for (int attempt = 2; attempt <= attempts; attempt++)
        {
            var earlier = history.AsSpan(history.Length - size * attempt, size);

            if (!last.SequenceEqual(earlier))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<Output> ExecuteTool(Call call, ImmutableArray<Tool> visible)
    {
        try
        {
            if (!call.Valid())
            {
                var invalid = new Output("Expected JSON object arguments.", true);

                return invalid;
            }

            var instructions = PrepareInstructions(call, visible);

            if (instructions != null)
            {
                return instructions;
            }

            var planResult = await HandlePlanCall(call);

            if (planResult != null)
            {
                return planResult;
            }

            bool legacyEdit = call.Name == BuiltinToolNames.ApplyPatch && visible.Any(t => t.Name == BuiltinToolNames.EditFile);

            if (!legacyEdit && !visible.Any(t => t.Name == call.Name))
            {
                string help = "Tool unavailable. Choose an available tool or report the restriction.";

                if (visible.Any(t => t.Name == BuiltinToolNames.SearchTools))
                {
                    help = "Unknown tool. Use search_tools to check availability.";
                }

                var unknown = new Output(help, true, Denied: true);

                return unknown;
            }

            if (await IsDenied(call))
            {
                var denied = new Output("Denied by permission policy.", true, Denied: true);

                return denied;
            }

            var output = await executor.ExecuteAsync(call, _token);

            return output;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var failed = new Output(error.Message, true);

            return failed;
        }
    }

    private async Task<Output?> HandlePlanCall(Call call)
    {
        if (_state.Plan is not TaskPlan plan)
        {
            return null;
        }

        if (PlanTool.IsPlan(call.Name))
        {
            if (call.ProviderCallId != null && _state.History.Any(m => m.ProviderCallId == call.ProviderCallId))
            {
                throw new ArgumentException("Already processed this call.");
            }

            var updated = TaskPlans.Apply(plan, _requestedCursor, call);

            _state = _state with
            {
                Plan = updated,
                LastAction = null,
                Repeated = 0
            };

            await Observe(new(_state.Request.Id, "plan")
            {
                Plan = updated
            });

            string message = "Review requested outcomes.";

            if (!updated.Reviewing)
            {
                message = "Current: " + updated.Items[updated.Cursor];
            }

            var success = new Output(message);

            return success;
        }

        bool premature = plan.Items.Length == 0 && !PlanTool.Inspection(call.Name);

        if (plan.Reviewing || premature)
        {
            var denied = new Output("Create a plan before work. During review use amend_plan for missing work.", true);

            return denied;
        }

        return null;
    }

    private Output? PrepareInstructions(Call call, ImmutableArray<Tool> visible)
    {
        if (context is not IWorkspaceContext workspace || !visible.Any(t => t.Name == call.Name))
        {
            return null;
        }

        string[] files = [BuiltinToolNames.ReadFile, BuiltinToolNames.WriteFile, BuiltinToolNames.EditFile,
            BuiltinToolNames.ListDirectory, BuiltinToolNames.SearchContent, BuiltinToolNames.ApplyPatch];

        if (!files.Contains(call.Name))
        {
            return null;
        }

        string[] applicable = workspace.InstructionFiles(call);

        bool added = applicable.Any(file => file != "AGENTS.md" && !_state.InstructionFiles.Contains(file));

        _state = _state with
        {
            InstructionFiles = applicable
        };

        if (added)
        {
            var review = new Output("Workspace instructions changed. Review the applicable AGENTS.md in the next context, then retry.", true);

            return review;
        }

        return null;
    }

    private async Task<bool> IsDenied(Call call)
    {
        if (executor is IPolicyBound bound && ReferenceEquals(bound.Guard, policy))
        {
            return false;
        }

        var allowed = await policy.AllowAsync(call, _token);

        var denied = !allowed;

        return denied;
    }

    private State RecordToolResult(Call call, string action, Output output, Metrics metrics, int budget)
    {
        var discovered = DiscoverTools(call, output);

        var result = $"{call.Name} {(output.Failed ? "failed" : "ok")}: " +
            ContextManager.Clip(output.Text, Math.Max(100, (int)Math.Min((long)_limits.ToolChars + 200, budget / 2)));

        if (output.Reference != null)
        {
            result += $"\nOutput id: {output.Reference}";

            if (registry.Tools.Any(t => t.Name == BuiltinToolNames.GetOutput))
            {
                result += " Use get_output with offset and limit to read more. Negative offsets read from the end.";
            }
        }

        var decisions = _state.Decisions;

        string unresolved;

        if (output.Failed)
        {
            unresolved = ContextManager.Clip(result, 300);
        }
        else
        {
            decisions = ContextManager.Clip(call.Get("decision") ?? _state.Decisions, 400);

            unresolved = ContextManager.Clip(call.Get("unresolved") ?? "", 300);

            if (RepeatedRead(call, action, result))
            {
                unresolved = "You already received this unchanged result. Use the existing results to answer if complete.";
            }
        }

        var updated = _state with
        {
            Pending = null,
            Metrics = metrics,
            Discovered = [.. discovered.TakeLast(10)],
            History = _state.History.Add(new Message("assistant", action) { ProviderCallId = call.ProviderCallId }).Add(new("user", result)),
            Decisions = decisions,
            Unresolved = unresolved
        };

        return updated;
    }

    private bool RepeatedRead(Call call, string action, string result)
    {
        bool read = IsWorkspaceRead(call.Name);

        if (!read)
        {
            return false;
        }

        for (int i = _state.History.Length - 2; i >= 0; i -= 2)
        {
            if (_state.History[i].Text == action)
            {
                bool unchanged = _state.History[i + 1].Text == result;

                return unchanged;
            }
        }

        return false;
    }

    private ImmutableArray<string> DiscoverTools(Call call, Output output)
    {
        var discovered = _state.Discovered;

        if (!output.Failed && call.Name != BuiltinToolNames.SearchTools && CanOfferDiscovery(discovered))
        {
            discovered = discovered.Add(BuiltinToolNames.SearchTools);
        }

        if (output.Reference != null && registry.Tools.Any(t => t.Name == BuiltinToolNames.GetOutput) &&
            !discovered.Contains(BuiltinToolNames.GetOutput))
        {
            discovered = discovered.Add(BuiltinToolNames.GetOutput);
        }

        if (call.Name != BuiltinToolNames.SearchTools || output.Failed)
        {
            return discovered;
        }

        foreach (var tool in registry.Tools)
        {
            if (discovered.Contains(tool.Name))
            {
                continue;
            }

            var found = output.Text.Split('\n').Any(line => line.StartsWith(tool.Name + " ", StringComparison.Ordinal));

            if (found)
            {
                discovered = discovered.Add(tool.Name);
            }
        }

        return discovered;
    }

    private bool CanOfferDiscovery(ImmutableArray<string> discovered)
    {
        if (discovered.Contains(BuiltinToolNames.SearchTools))
        {
            return false;
        }

        bool enabled = registry.Tools.Any(t => t.Name == BuiltinToolNames.SearchTools && !t.Initial);

        bool optional = registry.Tools.Any(t => !t.Initial && t.Name != BuiltinToolNames.GetOutput &&
            t.Name != BuiltinToolNames.SearchTools);

        bool available = enabled && optional;

        return available;
    }
}
