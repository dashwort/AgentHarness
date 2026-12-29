using System.Runtime.InteropServices;

namespace AgentHarness.Adapters.Models.Providers;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct WindowsCredential
{
    internal int Flags;

    internal int Type;

    internal string Target;

    internal IntPtr Comment;

    internal long LastWritten;

    internal int Size;

    internal IntPtr Blob;

    internal int Persistence;

    internal int AttributeCount;

    internal IntPtr Attributes;

    internal IntPtr Alias;

    internal string User;
}
