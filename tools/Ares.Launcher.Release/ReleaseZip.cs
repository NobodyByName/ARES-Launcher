using System.IO.Compression;

namespace Ares.Launcher.Release;

/// <summary>
/// <c>zip &lt;folder&gt; &lt;name&gt; &lt;output&gt; &lt;unix time&gt;</c>: zips <c>&lt;folder&gt;/&lt;name&gt;</c> with entries under
/// <c>&lt;name&gt;/</c>. Entries are in ordinal path order and every timestamp is the given time, independent of the
/// machine's time zone, so the same files give the same zip on every build of a commit.
/// </summary>
internal static class ReleaseZip
{
    public static int Run(string folder, string name, string output, string unixTime)
    {
        if (!long.TryParse(unixTime, out long seconds))
        {
            throw new ArgumentException($"Not a unix time: {unixTime}.");
        }

        // Zip times are local times without a zone; the UTC fields of the stamp keep them independent of the machine.
        DateTimeOffset stamp = new(DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime, TimeSpan.Zero);
        string root = Path.Combine(Path.GetFullPath(folder), name);
        List<string> entries =
        [
            name + "/",
            .. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(path => $"{name}/{Path.GetRelativePath(root, path).Replace('\\', '/')}{(Directory.Exists(path) ? "/" : "")}"),
        ];
        entries.Sort(StringComparer.Ordinal);

        File.Delete(output);
        using (ZipArchive zip = ZipFile.Open(output, ZipArchiveMode.Create))
        {
            foreach (string entryName in entries)
            {
                ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.SmallestSize);
                entry.LastWriteTime = stamp;
                if (entryName.EndsWith('/'))
                {
                    continue;
                }

                using Stream to = entry.Open();
                using FileStream from = File.OpenRead(Path.Combine(folder, entryName));
                from.CopyTo(to);
            }
        }

        Console.WriteLine($"{Path.GetFileName(output)}: {entries.Count} entries.");
        return 0;
    }
}
