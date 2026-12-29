using System.Text;

namespace AgentHarness.Domain;

/// <summary>Bounds text for a model context.</summary>
public static class TextBudget
{
    /// <summary>Estimates the token count of text.</summary>
    public static int Estimate(string text)
    {
        var estimate = (Encoding.UTF8.GetByteCount(text) + 2) / 3;

        return estimate;
    }

    /// <summary>Clips text to the given length.</summary>
    public static string Clip(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var clipped = text[..max] + "…";

        return clipped;
    }
}
