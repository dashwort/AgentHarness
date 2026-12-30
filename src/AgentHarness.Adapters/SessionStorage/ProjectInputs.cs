using AgentHarness.Domain;
using System.Security.Cryptography;
using System.Text;

namespace AgentHarness.Adapters.SessionStorage;

internal static class ProjectInputs
{
    internal static async ValueTask<WorkspaceSnapshot?> ReadAsync(string root, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var files = Files(root, token).ToArray();

        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(root, file.Path).Replace(Path.DirectorySeparatorChar, '/');

            hash.AppendData(Encoding.UTF8.GetBytes(relative + "\0"));

            await using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);

            hash.AppendData(await SHA256.HashDataAsync(stream, token));
        }

        if (!files.SequenceEqual(Files(root, token)))
        {
            return null;
        }

        var digest = Convert.ToHexStringLower(hash.GetHashAndReset());

        var snapshot = new WorkspaceSnapshot(WorkspaceSnapshot.CurrentScope, digest, DateTimeOffset.UtcNow);

        return snapshot;
    }

    private static IEnumerable<(string Path, long Size, DateTime Written)> Files(string root, CancellationToken token)
    {
        foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos().OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();

            if (Excluded(item))
            {
                continue;
            }

            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException("Cannot verify linked project inputs.");
            }

            if (item is FileInfo file)
            {
                yield return (file.FullName, file.Length, file.LastWriteTimeUtc);

                continue;
            }

            foreach (var entry in Files(item.FullName, token))
            {
                yield return entry;
            }
        }
    }

    private static bool Excluded(FileSystemInfo item)
    {
        if (item.Name == ".git")
        {
            return true;
        }

        if (item is not DirectoryInfo)
        {
            return false;
        }

        bool metadata = item.Name is ".hg" or ".svn" or ".vs";

        bool generated = item.Name is "bin" or "obj" or "node_modules";

        bool excluded = metadata || generated;

        return excluded;
    }
}
