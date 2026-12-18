namespace Ares.Launcher.Core;

/// <summary>Writes files so that a crash leaves either the old or the new content, never a half-written file.</summary>
public static class AtomicFile
{
    public static void WriteAllText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        string temp = file + ".tmp";
        using (FileStream stream = new(temp, FileMode.Create, FileAccess.Write))
        using (StreamWriter writer = new(stream))
        {
            writer.Write(text);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, file, overwrite: true);
    }
}
