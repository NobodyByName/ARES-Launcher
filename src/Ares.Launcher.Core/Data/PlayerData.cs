namespace Ares.Launcher.Core.Data;

/// <summary>
/// The player's own data in the data folder: saved servers, settings and saved sign-ins. Generated files
/// (<c>server.bin</c>) and update files are not player data.
/// </summary>
public static class PlayerData
{
    public const string ProfilesFile = "profiles.json";
    public const string SettingsFile = "settings.json";
    public const string SignInFile = "sign-in.json";

    /// <summary>The player data files in <paramref name="directory"/>, relative to it with <c>/</c> separators.</summary>
    public static IEnumerable<string> Files(string directory)
    {
        foreach (string file in new[] { ProfilesFile, SettingsFile }.Where(f => File.Exists(Path.Combine(directory, f))))
        {
            yield return file;
        }

        string profiles = Path.Combine(directory, "profiles");
        if (!Directory.Exists(profiles))
        {
            yield break;
        }

        foreach (string profile in Directory.EnumerateDirectories(profiles).Order(StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(profile, SignInFile)))
            {
                yield return $"profiles/{Path.GetFileName(profile)}/{SignInFile}";
            }
        }
    }

    /// <summary>Copies the player data files from <paramref name="from"/> to <paramref name="to"/>, keeping file permissions.</summary>
    public static void Copy(string from, string to, IEnumerable<string> files)
    {
        foreach (string file in files)
        {
            string target = Path.Combine(to, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(from, file), target, overwrite: true);
        }
    }

    /// <summary>Writes <paramref name="file"/> through a temporary file with the same permissions (sign-ins stay private).</summary>
    public static void Write(string file, string text)
    {
        string temp = file + ".tmp";
        File.Delete(temp);
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = File.Exists(file) ? File.GetUnixFileMode(file) : UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (FileStream stream = new(temp, options))
        using (StreamWriter writer = new(stream))
        {
            writer.Write(text);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, file, overwrite: true);
    }
}
