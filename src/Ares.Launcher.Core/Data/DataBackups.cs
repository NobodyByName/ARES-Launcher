using System.Globalization;

namespace Ares.Launcher.Core.Data;

/// <summary>
/// Copies of the player data in <c>backups/&lt;UTC time&gt;-&lt;reason&gt;/</c>, taken before an update or a data format
/// change. The newest <see cref="Keep"/> stay.
/// </summary>
public static class DataBackups
{
    public const int Keep = 5;

    /// <summary>Backs up every player data file and returns the backup folder.</summary>
    public static string Create(LauncherPaths paths, string reason)
    {
        string name = $"{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{reason}";
        string backup = Path.Combine(paths.BackupsDirectory, name);
        for (int i = 2; Directory.Exists(backup); i++)
        {
            backup = Path.Combine(paths.BackupsDirectory, $"{name}-{i}");
        }

        string temp = backup + ".tmp";
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }

        Directory.CreateDirectory(temp);
        PlayerData.Copy(paths.DataDirectory, temp, [.. PlayerData.Files(paths.DataDirectory)]);
        Directory.Move(temp, backup);
        Prune(paths);
        return backup;
    }

    /// <summary>Puts the player data files of <paramref name="backup"/> back in place.</summary>
    public static void Restore(LauncherPaths paths, string backup) =>
        PlayerData.Copy(backup, paths.DataDirectory, [.. PlayerData.Files(backup)]);

    private static void Prune(LauncherPaths paths)
    {
        foreach (string old in Directory.EnumerateDirectories(paths.BackupsDirectory)
                     .Where(static d => !d.EndsWith(".tmp", StringComparison.Ordinal))
                     .OrderDescending(StringComparer.Ordinal)
                     .Skip(Keep))
        {
            Directory.Delete(old, recursive: true);
        }
    }
}
