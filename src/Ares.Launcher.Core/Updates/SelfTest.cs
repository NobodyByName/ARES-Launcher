using Ares.Launcher.Core.Data;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// What a new version checks about itself before an update is kept: its files match its install manifest, and it reads
/// the (migrated) player data. Problems are returned, an empty list means it passed.
/// </summary>
public static class SelfTest
{
    public static List<string> Run(LauncherPaths paths)
    {
        List<string> problems = [];
        if (InstallManifest.Load(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) is { } manifest)
        {
            problems.AddRange(manifest.Differences(AppContext.BaseDirectory));
        }

        try
        {
            if (DataMigrator.NeedsMigration(paths.DataDirectory))
            {
                problems.Add("player data is not in the current format");
            }

            ProfileStore store = new(paths);
            foreach (ServerProfile profile in store.Load())
            {
                store.LoadSignIn(profile);
            }

            LauncherSettings.Load(paths);
        }
        catch (Exception e)
        {
            problems.Add($"player data: {e.Message}");
        }

        return problems;
    }
}
