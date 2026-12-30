using AgentHarness.Adapters.Security;
using System.Security.Cryptography;
using System.Text;

namespace AgentHarness.Adapters.SessionStorage;

internal sealed class WorkspaceLease : IDisposable
{
    private readonly List<FileStream> _handles = [];

    internal static WorkspaceLease? TryOpen(string root)
    {
        if (OperatingSystem.IsWindows())
        {
            LocalProjectPath.RequireCanonical(root);
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);

        ArgumentException.ThrowIfNullOrWhiteSpace(home);

        string folder = Paths.CanonicalRoot(Path.Combine(home, "AgentHarness", "project-locks"));

        Directory.CreateDirectory(folder);

        var lease = new WorkspaceLease();

        try
        {
            lease.Open(folder, root);

            return lease;
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 11 or 32 or 35)
        {
            lease.Dispose();

            return null;
        }
        catch
        {
            lease.Dispose();

            throw;
        }
    }

    private void Open(string folder, string root)
    {
        // Shared handles on ancestors let siblings proceed. An exclusive root conflicts in either direction.
        var current = new DirectoryInfo(Path.TrimEndingDirectorySeparator(root));

        bool exclusive = true;

        while (current != null)
        {
            string path = Paths.Inside(folder, Key(current.FullName));

            var access = exclusive ? FileAccess.Write : FileAccess.Read;

            var share = exclusive ? FileShare.None : FileShare.Read;

            _handles.Add(File.Open(path, FileMode.OpenOrCreate, access, share));

            current = current.Parent;

            exclusive = false;
        }
    }

    private static string Key(string path)
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            path = path.Normalize().ToUpperInvariant();
        }

        byte[] bytes = Encoding.UTF8.GetBytes(path);

        string key = Convert.ToHexStringLower(SHA256.HashData(bytes));

        return key;
    }

    public void Dispose()
    {
        foreach (var handle in _handles)
        {
            handle.Dispose();
        }
    }
}
