using System.Security.Cryptography;
using System.Text;
using AgentHarness.Adapters.Security;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Stores temporary extensions for one session outside the workspace.</summary>
public sealed class SessionExtensions : AgentHarness.Ports.Outbound.ISessionResources
{
    private readonly string _manifest;

    private readonly string _versions;

    /// <inheritdoc/>
    public string? Snapshot
    {
        get; private set;
    }

    /// <summary>Describes a session's extensions without accessing their contents.</summary>
    public SessionExtensions(string sessionFolder)
    {
        Root = Path.Combine(sessionFolder, "extensions");

        _manifest = Path.Combine(sessionFolder, "extensions.sha256");

        _versions = Path.Combine(sessionFolder, "snapshots");
    }

    /// <summary>Opens a new or resumed standalone extension directory.</summary>
    public SessionExtensions(string sessionFolder, bool resume) : this(sessionFolder)
    {
        bool present = Directory.Exists(Root) || File.Exists(_manifest);

        if (!resume && present)
        {
            throw new IOException("Session extensions already exist.");
        }

        Open(resume);
    }

    /// <inheritdoc/>
    public void Open(bool resume)
    {
        var sessionFolder = Path.GetDirectoryName(Root)!;

        if (Directory.Exists(sessionFolder) && File.GetAttributes(sessionFolder).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException("Session folder cannot be a link.");
        }

        if (File.Exists(_manifest) && File.GetAttributes(_manifest).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException("Extension manifest cannot be a link.");
        }

        if (resume)
        {
            if (!Directory.Exists(Root) || !File.Exists(_manifest) || File.ReadAllText(_manifest) != Fingerprint(Root))
            {
                throw new InvalidDataException("Session extensions are missing or changed.");
            }

            Snapshot = File.ReadAllText(_manifest);

            return;
        }

        // The runner has checked for a duplicate ID while holding the lease.
        // A crash before the first checkpoint may leave an unowned directory.
        Discard();

        Directory.CreateDirectory(Root);

        Checkpoint();
    }

    /// <summary>Gets the private extension directory.</summary>
    public string Root
    {
        get;
    }

    /// <summary>Records the current extension contents.</summary>
    public void Checkpoint()
    {
        string version = Fingerprint(Root);

        var target = RecordSnapshot(version);

        if (Fingerprint(target) != version)
        {
            throw new InvalidDataException("Failed to stage private files.");
        }

        string temp = _manifest + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(version);
            }

            File.Move(temp, _manifest, true);

            Snapshot = version;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <inheritdoc/>
    public void Restore(string? version, bool repair)
    {
        if (version == null || version.Length != 64 || !version.All(char.IsAsciiHexDigit))
        {
            throw new InvalidDataException("Missing extension snapshot.");
        }

        string source = Paths.Inside(Paths.CanonicalRoot(_versions), version);

        if (!Directory.Exists(source) || Fingerprint(source) != version)
        {
            throw new InvalidDataException("Invalid extension snapshot.");
        }

        if (repair)
        {
            RestoreCopy(source);
        }

        Open(true);

        if (Snapshot != version)
        {
            throw new InvalidDataException("Private files are not the committed snapshot. Review and repair the session.");
        }
    }

    private string RecordSnapshot(string version)
    {
        var snapshots = Directory.CreateDirectory(Paths.CanonicalRoot(_versions));

        string target = Paths.Inside(snapshots.FullName, version);

        if (!Directory.Exists(target))
        {
            var stage = snapshots.CreateSubdirectory(Guid.NewGuid().ToString("N"));

            CopyTree(Root, stage.FullName);

            if (Fingerprint(stage.FullName) != version)
            {
                throw new InvalidDataException("Private files changed during staging.");
            }

            Directory.Move(stage.FullName, target);
        }

        return target;
    }

    private void RestoreCopy(string source)
    {
        string folder = Paths.CanonicalRoot(Path.GetDirectoryName(Root)!);

        string staged = Paths.Inside(folder, "snapshots/restore-" + Guid.NewGuid().ToString("N"));

        CopyTree(source, staged);

        if (Directory.Exists(Root))
        {
            string backup = Paths.Inside(folder, "snapshots/orphan-" + Guid.NewGuid().ToString("N"));

            Directory.Move(Paths.CanonicalRoot(Root), backup);
        }

        Directory.Move(staged, Root);

        Checkpoint();
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (var entry in Paths.Entries(source, source))
        {
            var destination = Paths.Inside(target, Path.GetFileName(entry));

            if (Directory.Exists(entry))
            {
                CopyTree(entry, destination);
            }
            else
            {
                File.Copy(entry, destination);
            }
        }
    }

    /// <summary>Removes this session's extensions after completion.</summary>
    public void Discard()
    {
        if (Directory.Exists(Root))
        {
            bool link = File.GetAttributes(Root).HasFlag(FileAttributes.ReparsePoint);

            Directory.Delete(Root, !link);
        }

        if (Directory.Exists(_versions))
        {
            Directory.Delete(Paths.CanonicalRoot(_versions), true);
        }

        if (File.Exists(_manifest))
        {
            File.Delete(_manifest);
        }
    }

    private static string Fingerprint(string root)
    {
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException("Extension directory cannot be a link.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        AddDirectory(hash, root, root);

        string fingerprint = Convert.ToHexString(hash.GetHashAndReset());

        return fingerprint;
    }

    private static void AddDirectory(IncrementalHash hash, string root, string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
        {
            if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new UnauthorizedAccessException("Extension links are restricted.");
            }

            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root, entry) + "\0"));

            if (Directory.Exists(entry))
            {
                AddDirectory(hash, root, entry);
            }
            else
            {
                using var stream = File.OpenRead(entry);

                hash.AppendData(SHA256.HashData(stream));
            }
        }
    }
}
