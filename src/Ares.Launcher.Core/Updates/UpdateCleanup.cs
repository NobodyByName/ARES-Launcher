namespace Ares.Launcher.Core.Updates;

/// <summary>
/// Removes what updates and older versions leave behind. Runs at every start of an installed launcher, so the newest
/// version cleans up after all older ones however many were skipped. Rules here are only ever added.
/// </summary>
public static class UpdateCleanup
{
    /// <summary>Removes leftovers; returns what it removed. Does nothing while an update is being installed.</summary>
    public static List<string> Run(LauncherPaths paths, InstallInfo? install)
    {
        List<string> removed = [];
        using FileStream? held = UpdateLock.TryAcquire(paths);
        if (held is null)
        {
            return removed;
        }

        // Staged versions other than the one waiting to install, and finished installers.
        string staging = Path.Combine(paths.UpdatesDirectory, "staging");
        string? keep = StagedUpdate.Load(paths)?.Version;
        if (Directory.Exists(staging))
        {
            foreach (string dir in Directory.EnumerateDirectories(staging).Where(d => Path.GetFileName(d) != keep))
            {
                TryDelete(dir, removed);
            }
        }

        TryDelete(Path.Combine(paths.UpdatesDirectory, "data-migration"), removed);
        if (Directory.Exists(paths.BackupsDirectory))
        {
            foreach (string dir in Directory.EnumerateDirectories(paths.BackupsDirectory, "*.tmp"))
            {
                TryDelete(dir, removed);
            }
        }

        if (install is { IsAppImage: true })
        {
            new AppImageInstaller(install.Location).CleanUp();
        }
        else if (install is not null && !ArchiveInstaller.HasPendingJournal(install.Location))
        {
            TryDelete(Path.Combine(install.Location, ArchiveInstaller.WorkDirectoryName), removed);
        }

        // Earlier versions unpacked their native libraries to <base>/.net/ARES-Launcher/<bundle id>/, a new folder for
        // every version. Current versions ship them next to the program.
        if (install is null)
        {
            return removed;
        }

        foreach (string netBase in OldExtractionBases())
        {
            TryDelete(Path.Combine(netBase, "ARES-Launcher"), removed);
        }

        return removed;
    }

    private static IEnumerable<string> OldExtractionBases()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") is { Length: > 0 } custom && Path.IsPathRooted(custom))
        {
            yield return custom;
        }

        yield return OperatingSystem.IsWindows()
            ? Path.Combine(Path.GetTempPath(), ".net")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".net");
    }

    private static void TryDelete(string directory, List<string> removed)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            Directory.Delete(directory, recursive: true);
            removed.Add(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use or not ours to delete; the next start tries again.
        }
    }
}
