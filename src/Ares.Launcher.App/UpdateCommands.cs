using System.Diagnostics;
using System.Globalization;
using Ares.Launcher.Core;
using Ares.Launcher.Core.Data;
using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.App;

/// <summary>The launcher's commands that run without a window, and the update steps before the window opens.</summary>
internal static class UpdateCommands
{
    /// <summary>Runs a windowless command and returns its exit code, or null when the command line asks for the window.</summary>
    public static int? Run(CommandLine command, LauncherPaths paths)
    {
        if (command.Value(UpdateOptions.ApplyUpdate) is { } install)
        {
            using LogWriter log = new(Path.Combine(paths.UpdatesDirectory, "apply.log"), append: false);
            int? pid = int.TryParse(command.Value(UpdateOptions.WaitPid), CultureInfo.InvariantCulture, out int id) ? id : null;
            return new UpdateApplier(paths, log).Apply(install, pid, command.Has(UpdateOptions.Restart));
        }

        if (command.Value(UpdateOptions.InstallFiles) is { } target && command.Value(UpdateOptions.TestData) is { } testData)
        {
            using LogWriter log = new(Path.Combine(paths.UpdatesDirectory, "apply.log"), append: true);
            return new UpdateApplier(paths, log).InstallFilesOnly(target, testData);
        }

        if (command.Has(UpdateOptions.SelfTest))
        {
            List<string> problems = SelfTest.Run(paths);
            if (!WebRuntimeCheck.IsAvailable())
            {
                problems.Add("the web runtime (WebKitGTK 4.1 or WebView2) is missing");
            }

            problems.ForEach(Console.WriteLine);
            Console.WriteLine(problems.Count == 0 ? "Self-test passed." : "Self-test failed.");
            return problems.Count == 0 ? 0 : 1;
        }

        if (!command.Has(UpdateOptions.Cleanup))
        {
            return command.Has(UpdateOptions.UpdateNow) ? UpdateNowAsync(command, paths).GetAwaiter().GetResult() : null;
        }

        UpdateCleanup.Run(paths, InstallInfo.Detect()).ForEach(dir => Console.WriteLine($"Removed {dir}"));
        return 0;
    }

    /// <summary>
    /// Before the window: when an update is installing, waits for it and starts the installed launcher; when one was
    /// interrupted, starts its installer again. Returns true when this process should exit.
    /// </summary>
    public static bool HandOffBeforeStart(LauncherPaths paths, string[] arguments)
    {
        // The installer starts the new version while it holds the lock, and waits for its window (--health-marker).
        if (InstallInfo.Detect() is not { } install || arguments.Contains(UpdateOptions.HealthMarker))
        {
            return false;
        }

        if (UpdateLock.IsHeld(paths))
        {
            UpdateLock.Acquire(paths, TimeSpan.FromMinutes(2))?.Dispose();
            UpdateHandOff.Start(install.Program, arguments).Dispose();
            return true;
        }

        if (install.IsAppImage || !ArchiveInstaller.HasPendingJournal(install.Location))
        {
            return false;
        }

        if (StagedUpdate.Load(paths) is { } staged)
        {
            UpdateHandOff.StartInstaller(staged, install, paths, restart: true).Dispose();
            return true;
        }

        new ArchiveInstaller(install.Location).RollBack();
        return false;
    }

    /// <summary>Migrates player data from an older format; returns a message for the player when that failed.</summary>
    public static string? MigrateData(LauncherPaths paths)
    {
        try
        {
            DataMigration.MigrateInPlace(paths);
            return null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return $"Your saved servers and settings could not be converted to this version's format ({e.Message}). They were left as they were.";
        }
    }

    private static async Task<int> UpdateNowAsync(CommandLine command, LauncherPaths paths)
    {
        if (InstallInfo.Detect() is not { } install || LauncherVersion.Release is not { } current)
        {
            Console.WriteLine("This launcher is not a release install and does not update itself.");
            return 3;
        }

        using HttpClient http = UpdateService.CreateHttpClient();
        IReleaseFeed feed = command.Value(UpdateOptions.Feed) is { } folder ? new FolderReleaseFeed(folder) : UpdateService.DefaultFeed(http);
        AvailableUpdate? update = await UpdateFinder.FindAsync(feed, current, install.Package, includePrereleases: true, FailedUpdates.Load(paths), CancellationToken.None);
        if (update is null)
        {
            Console.WriteLine($"{LauncherVersion.Label} is up to date.");
            return 2;
        }

        StagedUpdate staged = await UpdateStager.StageAsync(feed, update, paths, CancellationToken.None);
        using Process installer = UpdateHandOff.StartInstaller(staged, install, paths, restart: false);
        Console.WriteLine($"Installing {staged.Version}: installer process {installer.Id}.");
        return 0;
    }

    /// <summary>Writes the update log to a file and the console.</summary>
    private sealed class LogWriter : TextWriter
    {
        private readonly StreamWriter? _file;

        public LogWriter(string file, bool append)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                _file = new StreamWriter(new FileStream(file, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    AutoFlush = true,
                };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _file = null;
            }
        }

        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void Write(char value)
        {
            _file?.Write(value);
            Console.Write(value);
        }

        public override void WriteLine(string? value)
        {
            string line = $"{DateTime.UtcNow:HH:mm:ss} {value}";
            _file?.WriteLine(line);
            Console.WriteLine(line);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _file?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
