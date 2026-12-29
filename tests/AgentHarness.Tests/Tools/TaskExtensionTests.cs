using AgentHarness.Adapters.SessionStorage;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class TaskExtensionTests
{
    [Fact]
    public void ResumeRestoresAndCompletionDiscardsOnlyItsOwnExtensions()
    {
        var root = Directory.CreateTempSubdirectory("agent-test-").FullName;

        try
        {
            var first = new SessionExtensions(Path.Combine(root, "first"), false);

            File.WriteAllText(Path.Combine(first.Root, "parser.py"), "print(1)");

            first.Checkpoint();

            var resumed = new SessionExtensions(Path.Combine(root, "first"), true);

            var second = new SessionExtensions(Path.Combine(root, "second"), false);

            Assert.True(File.Exists(Path.Combine(resumed.Root, "parser.py")));

            Assert.False(File.Exists(Path.Combine(second.Root, "parser.py")));

            resumed.Discard();

            Assert.False(Directory.Exists(resumed.Root));

            Assert.True(Directory.Exists(second.Root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ResumeRejectsChangedExtensions()
    {
        var root = Directory.CreateTempSubdirectory("agent-test-").FullName;

        try
        {
            var extensions = new SessionExtensions(root, false);

            File.WriteAllText(Path.Combine(extensions.Root, "script.py"), "original");

            extensions.Checkpoint();

            File.WriteAllText(Path.Combine(extensions.Root, "script.py"), "changed");

            Assert.Throws<InvalidDataException>(() => new SessionExtensions(root, true));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
