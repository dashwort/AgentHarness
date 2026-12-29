using AgentHarness.Protocol;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Tools;

internal static class FilePage
{
    // Offsets count decoded UTF-16 characters, just like string.Substring.
    const int DefaultPageSize = 1800;

    /// <summary>Performs read asynchronously.</summary>

    public static async ValueTask<Output> ReadAsync(string path, Call call, CancellationToken token, int pageSize = DefaultPageSize)
    {
        int offset = int.Parse(call.Get("offset") ?? "0");

        int limit = int.Parse(call.Get("limit") ?? "64000");

        if (limit < 0)
        {
            limit = 64000;
        }

        if (limit == 0)
        {
            Output emptyPage = new("");

            return emptyPage;
        }

        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);

        var buffer = new char[Math.Max(8192, checked(pageSize + 1))];

        long start = offset;

        if (offset < 0)
        {
            start = await FindStart(file, buffer, offset, token);
        }

        using var reader = new StreamReader(file);

        for (long remaining = start; remaining > 0;)
        {
            int n = await reader.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), token);

            if (n == 0)
            {
                Output emptyPage = new("");

                return emptyPage;
            }

            remaining -= n;
        }

        int count = await reader.ReadBlockAsync(buffer.AsMemory(0, Math.Min(limit, pageSize + 1)), token);

        if (count <= pageSize)
        {
            Output page = new(new string(buffer, 0, count));

            return page;
        }

        int end = pageSize;

        if (char.IsHighSurrogate(buffer[pageSize - 1]))
        {
            end--;

            if (end == 0)
            {
                end = 2;
            }
        }

        Output continuedPage = new(new string(buffer, 0, end) + $"\n[More text. Continue at offset {start + end}, or use offset -500 for the end.]");

        return continuedPage;
    }

    private static async Task<long> FindStart(FileStream file, char[] buffer, int offset, CancellationToken token)
    {
        // Count decoded characters on the same handle before resetting it.
        using var counter = new StreamReader(file, leaveOpen: true);

        long start = offset;

        int read;

        while ((read = await counter.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            start += read;
        }

        file.Position = 0;

        start = Math.Max(start, 0);

        return start;
    }
}
