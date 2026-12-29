namespace AgentHarness.Application;

internal static class ReplyFormatting
{
    internal static string CleanAnswer(string answer, string objective)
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
}
