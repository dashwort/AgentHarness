
namespace AgentHarness.Adapters.Security;

/// <summary>Provides paths for the agent runtime.</summary>
public static class Paths
{
    /// <summary>Requires separate physical directories for workspace and private state.</summary>
    public static void RequireSeparate(string workspace, string state)
    {
        string first = CanonicalRoot(workspace);

        string second = CanonicalRoot(state);

        if (Contains(first, second) || Contains(second, first))
        {
            throw new ArgumentException("Workspace and private state must be separate directories.");
        }
    }

    internal static string CanonicalRoot(string path)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(path));

        for (var item = directory; item != null; item = item.Parent)
        {
            if (IsLink(item.FullName))
            {
                throw new UnauthorizedAccessException("Workspace, state and protected directories cannot use links.");
            }
        }

        return directory.FullName;
    }

    internal static IEnumerable<string> InstallationRoots()
    {
        yield return AppContext.BaseDirectory;

        // Running from bin/ also exposes the sources and bundled skills in the checkout above it.
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string[] solutions = ["AgentHarness.slnx", "AgentHarness.Desktop.slnx", "AgentHarness.Evaluation.slnx"];

            string? solution = solutions.FirstOrDefault(name => File.Exists(Path.Combine(folder.FullName, name)));

            if (solution == null)
            {
                continue;
            }

            foreach (string name in ProtectedFiles(solution))
            {
                yield return Path.Combine(folder.FullName, name);
            }

            yield break;
        }
    }

    static string[] ProtectedFiles(string solution)
    {
        string[] files = ["src", "skills", "evaluation", "tests", "buildtools", "benchmarks", "scripts",
            solution, "Directory.Build.props", "Directory.Build.targets", "global.json", "NuGet.Config", "version.json"];

        return files;
    }

    /// <summary>Checks whether a full path is at or below a directory.</summary>
    internal static bool Contains(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);

        bool outside = relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        bool contains = !outside && !Path.IsPathRooted(relative);

        return contains;
    }

    /// <summary>Performs inside.</summary>
    public static string Inside(string root, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':'))
        {
            throw new UnauthorizedAccessException();
        }

        root = Path.GetFullPath(root);

        var target = Path.GetFullPath(relative, root);

        var parts = Path.GetRelativePath(root, target).Split(Path.DirectorySeparatorChar);

        var path = root;

        foreach (var part in parts)
        {
            if (part is "." or "")
            {
                continue;
            }

            var trimmed = part.TrimEnd(' ', '.');

            bool reserved = trimmed.Equals(".git", StringComparison.OrdinalIgnoreCase);

            if (part == ".." || reserved || part.Length != trimmed.Length)
            {
                throw new UnauthorizedAccessException();
            }

            path = Path.Combine(path, part);

            if (IsLink(path))
            {
                throw new UnauthorizedAccessException("Links are restricted.");
            }
        }

        return path;
    }

    /// <summary>Performs entries.</summary>

    public static IEnumerable<string> Entries(string root, string path)
    {
        foreach (var item in Directory.EnumerateFileSystemEntries(path))
        {
            try
            {
                Inside(root, Path.GetRelativePath(root, item));
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            yield return item;
        }
    }

    private static bool IsLink(string path)
    {
        if (new FileInfo(path).LinkTarget != null || new DirectoryInfo(path).LinkTarget != null)
        {
            return true;
        }

        bool exists = Directory.Exists(path) || File.Exists(path);

        var result = exists && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

        return result;
    }
}
