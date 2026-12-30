using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace AgentHarness.Adapters.SessionStorage;

internal static class LocalProjectPath
{
    internal static void RequireCanonical(string path)
    {
        const uint backupSemantics = 0x02000000;

        const FileShare share = FileShare.ReadWrite | FileShare.Delete;

        var expected = Path.TrimEndingDirectorySeparator(path);

        if (expected.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Use a local drive path for the project.");
        }

        using var handle = CreateFileW(expected, 0, share, IntPtr.Zero, FileMode.Open, backupSemantics, IntPtr.Zero);

        var canonical = new StringBuilder(32768);

        uint count = GetFinalPathNameByHandleW(handle, canonical, (uint)canonical.Capacity, 0);

        if (count == 0 || count >= canonical.Capacity)
        {
            throw new IOException("Could not resolve the local project directory.");
        }

        if (!string.Equals(canonical.ToString(), @"\\?\" + expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Use the canonical project path instead of an alias.");
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);
}
