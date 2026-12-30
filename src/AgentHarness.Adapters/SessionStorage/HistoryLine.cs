using AgentHarness.Domain;
using AgentHarness.Protocol;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentHarness.Adapters.SessionStorage;

internal sealed record HistoryLine(
    [property: JsonRequired] long Revision,
    [property: JsonRequired] ImmutableArray<Message> History,
    [property: JsonRequired] ImmutableArray<Evidence> Evidence,
    [property: JsonRequired] ImmutableArray<RecoveryDecision> Recoveries)
{
    private static readonly JsonSerializerOptions Options = new(Wire.Checkpoints)
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static byte[] Encode(State prior, State next)
    {
        var line = new HistoryLine(next.Revision, Added(prior.History, next.History),
            Added(prior.Evidence, next.Evidence, EvidenceComparer), Added(prior.Recoveries, next.Recoveries));

        if (line.Empty)
        {
            byte[] emptyLine = [];

            return emptyLine;
        }

        line.Validate();

        var bytes = JsonSerializer.SerializeToUtf8Bytes(line, Options);

        return bytes;
    }

    private bool Empty => History.IsEmpty && Evidence.IsEmpty && Recoveries.IsEmpty;

    private void Validate()
    {
        bool malformed = History.Length % 2 != 0 || History.Contains(null!);

        if (malformed || Evidence.Contains(null!) || Recoveries.Contains(null!))
        {
            throw new InvalidDataException("Incomplete session history record.");
        }
    }

    private static readonly EqualityComparer<Evidence> EvidenceComparer = EqualityComparer<Evidence>.Create(SameEvidence);

    private static bool SameEvidence(Evidence? left, Evidence? right)
    {
        if (left == right)
        {
            return true;
        }

        if (left == null || right == null)
        {
            return false;
        }

        var aligned = left with
        {
            Matches = right.Matches,
            Discoveries = right.Discoveries
        };

        bool same = aligned == right && left.Matches.AsSpan().SequenceEqual(right.Matches.AsSpan()) &&
            left.Discoveries.AsSpan().SequenceEqual(right.Discoveries.AsSpan());

        return same;
    }

    private static ImmutableArray<T> Added<T>(ImmutableArray<T> previous, ImmutableArray<T> current,
        IEqualityComparer<T>? comparer = null)
    {
        if (previous == current)
        {
            var empty = ImmutableArray<T>.Empty;

            return empty;
        }

        if (current.Length < previous.Length || !previous.AsSpan().SequenceEqual(current.AsSpan(0, previous.Length), comparer))
        {
            throw new InvalidDataException("Committed session history cannot be changed.");
        }

        var additions = current.Slice(previous.Length, current.Length - previous.Length);

        return additions;
    }

    internal static HistoryLine Decode(ReadOnlySpan<byte> data, long last, long revision)
    {
        var line = JsonSerializer.Deserialize<HistoryLine>(data, Options);

        if (line == null || line.Empty)
        {
            throw new InvalidDataException("Invalid history record.");
        }

        if (line.Revision <= last || line.Revision > revision)
        {
            throw new InvalidDataException("History revision is outside the checkpoint.");
        }

        line.Validate();

        return line;
    }
}
