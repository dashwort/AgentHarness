using AgentHarness.Domain;

namespace AgentHarness.Protocol;

/// <summary>Renders the exact host command for an approval prompt.</summary>
public static class CommandPreview
{
    /// <summary>Displays the entire request with control characters escaped.</summary>
    public static string Describe(Call review)
    {
        string message = "The command, scripts and child processes run with your host permissions. " +
            "They can access files outside the project and use the network.\n" +
            "Folder: " + Wire.Encode(review.Require("folder")) + "\n" +
            "Shell: " + Wire.Encode(review.Require("shell")) + " " + review.Require("arguments") + "\n" +
            "Timeout: " + review.Require("timeoutSeconds") + " seconds or remaining run time, whichever is shorter.\n" +
            "Command: " + Wire.Encode(review.Require("command"));

        return message;
    }
}
