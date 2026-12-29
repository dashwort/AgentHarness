using System.Security.Cryptography;
using System.Text;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Stores temporary extensions for one session outside the workspace.</summary>
public sealed class SessionExtensions : AgentHarness.Core.Ports.Outbound.ISessionResources
{
    private readonly string _manifest;

    /// <summary>Describes a session's extensions without accessing their contents.</summary>
    public SessionExtensions(string sessionFolder)
    {
        Root = Path.Combine(sessionFolder, "extensions");

        _manifest = Path.Combine(sessionFolder, "extensions.sha256");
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
            if (!Directory.Exists(Root) || !File.Exists(_manifest) || File.ReadAllText(_manifest) != Fingerprint())
            {
                throw new InvalidDataException("Session extensions are missing or changed.");
            }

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
        string temp = _manifest + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(Fingerprint());
            }

            File.Move(temp, _manifest, true);
        }
        finally
        {
            File.Delete(temp);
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

        if (File.Exists(_manifest))
        {
            File.Delete(_manifest);
        }
    }

    private string Fingerprint()
    {
        if (File.GetAttributes(Root).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException("Extension directory cannot be a link.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        AddDirectory(hash, Root);

        string fingerprint = Convert.ToHexString(hash.GetHashAndReset());

        return fingerprint;
    }

    private void AddDirectory(IncrementalHash hash, string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
        {
            if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new UnauthorizedAccessException("Extension links are restricted.");
            }

            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(Root, entry) + "\0"));

            if (Directory.Exists(entry))
            {
                AddDirectory(hash, entry);
            }
            else
            {
                using var stream = File.OpenRead(entry);

                hash.AppendData(SHA256.HashData(stream));
            }
        }
    }
}
