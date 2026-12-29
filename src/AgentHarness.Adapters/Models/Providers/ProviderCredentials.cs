using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Stores generic Windows credentials scoped to a specific API address.</summary>
public static class ProviderCredentials
{
    /// <summary>Writes a key and returns the opaque settings reference.</summary>
    public static string Store(Uri endpoint, string key)
    {
        var id = Guid.NewGuid().ToString("N");

        var bytes = Encoding.Unicode.GetBytes(key);

        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);

        try
        {
            var item = new WindowsCredential
            {
                Type = 1,
                Target = Target(id, endpoint),
                Blob = handle.AddrOfPinnedObject(),
                Size = bytes.Length,
                Persistence = 2,
                User = "AgentHarness"
            };

            if (!CredWriteW(ref item, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);

            handle.Free();
        }

        return id;
    }

    internal static string Read(string id, Uri endpoint)
    {
        if (!CredReadW(Target(id, endpoint), 1, 0, out var address))
        {
            throw new InvalidOperationException("API key unavailable. Enter the key again in Settings.");
        }

        try
        {
            var item = Marshal.PtrToStructure<WindowsCredential>(address);

            var key = Marshal.PtrToStringUni(item.Blob, item.Size / 2)!;

            return key;
        }
        finally
        {
            CredFree(address);
        }
    }

    /// <summary>Deletes a replaced or uncommitted key.</summary>
    public static void Remove(string id, Uri endpoint)
    {
        CredDeleteW(Target(id, endpoint), 1, 0);
    }

    private static string Target(string id, Uri endpoint)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Use an environment variable for API keys on this platform.");
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.AbsoluteUri));

        var target = "AgentHarness/Studio/" + Guid.ParseExact(id, "N").ToString("N") + "/" + Convert.ToHexString(hash);

        return target;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CredReadW(string target, int type, int flags, out IntPtr address);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CredWriteW(ref WindowsCredential credential, int flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CredDeleteW(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr address);
}
