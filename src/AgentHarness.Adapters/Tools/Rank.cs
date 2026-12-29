using System.Text.RegularExpressions;

namespace AgentHarness.Adapters.Tools;

/// <summary>Ranks items by matching words in their names and descriptions.</summary>
public static class Rank
{
    /// <summary>Returns up to five matching items in descending score order.</summary>
    public static IEnumerable<T> Search<T>(IEnumerable<T> items, string query, Func<T, string> name, Func<T, string> info)
    {
        var words = Regex.Split(query.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 1).Distinct().ToArray();

        int Score(T item)
        {
            int score = 0;

            if (name(item).Equals(query, StringComparison.OrdinalIgnoreCase))
            {
                score = 50;
            }

            foreach (var word in words)
            {
                if (name(item).Contains(word, StringComparison.OrdinalIgnoreCase))
                {
                    score += 3;
                }

                if (info(item).Contains(word, StringComparison.OrdinalIgnoreCase))
                {
                    score++;
                }
            }

            return score;
        }

        var matches = items.Select(t => (Item: t, Score: Score(t))).Where(x => x.Score > 0 || words.Length == 0)
            .OrderByDescending(x => x.Score).ThenBy(x => name(x.Item)).Take(5).Select(x => x.Item);

        return matches;
    }
}
