using System.Diagnostics;
using Ares.Launcher.Core.Data;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// Installs the running version (unpacked in the update staging folder) over an older install: migrates a copy of the
/// player data, backs the data up, replaces the files, runs the new version's self-test, then puts the migrated data in
/// place. Any failure puts the old install and data back. Failures that would repeat (bad package, self-test, data
/// migration) mark the version as failed so it is not offered again; others (a locked file, a declined administrator
/// prompt) leave it staged for the next try.
/// </summary>
public sealed class UpdateApplier(LauncherPaths paths, TextWriter log)
{
    /// <summary><c>--install-files</c> exit code for a failure that would repeat (1 is one worth retrying).</summary>
    private const int FinalFailure = 2;

    private static readonly TimeSpan s_waitForLauncher = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_selfTestTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_healthTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Runs <c>--apply-update</c>; returns the process exit code.</summary>
    public int Apply(string install, int? waitPid, bool restart)
    {
        if (InstallInfo.Detect() is not { } self)
        {
            log.WriteLine("This program is not from a release package and cannot install itself.");
            return 1;
        }

        string version = self.Manifest.Version;
        log.WriteLine($"Installing {version} ({self.Package}) into {install}.");
        DataMigration? migration = null;
        try
        {
            WaitForExit(waitPid);
            using FileStream held = UpdateLock.Acquire(paths, s_waitForLauncher) ?? throw new IOException("Another update is being installed.");
            InstallManifest? old = CheckTarget(self, install);
            migration = DataMigration.Prepare(paths);
            log.WriteLine(migration.HasChanges ? "Player data migrated on a copy." : "Player data is current.");
            string backup = DataBackups.Create(paths, $"before-{version}");
            log.WriteLine($"Player data backed up to {backup}.");

            string folder = self.IsAppImage ? Path.GetDirectoryName(install)! : install;
            if (Elevation.CanWrite(folder))
            {
                IInstallTransaction files = InstallFiles(self, install, old, migration.Copy);
                migration.Apply();
                if (restart && !StartedHealthy(Installed(self, install)))
                {
                    files.RollBack();
                    DataBackups.Restore(paths, backup);
                    throw new InvalidDataException($"{version} did not start; the previous version was put back.");
                }

                files.Commit();
            }
            else
            {
                log.WriteLine($"{folder} needs administrator rights.");
                int code = Elevation.Run(self.Program, [UpdateOptions.InstallFiles, install, UpdateOptions.TestData, migration.Copy, UpdateOptions.Data, paths.DataDirectory], self.IsAppImage);
                if (code != 0)
                {
                    string message = $"Installing with administrator rights failed (exit code {code}).";
                    throw code == FinalFailure ? new InvalidDataException(message) : new IOException(message);
                }

                migration.Apply();
                if (restart)
                {
                    UpdateHandOff.Start(Installed(self, install), [UpdateOptions.Data, paths.DataDirectory]).Dispose();
                }
            }

            StagedUpdate.Clear(paths);
            new UpdateResult(version, Ok: true, $"Installed {version}.").Save(paths);
            log.WriteLine($"Installed {version}.");
            return 0;
        }
        catch (Exception e)
        {
            migration?.Discard();
            bool final = e is InvalidDataException;
            log.WriteLine($"Installing {version} failed: {e}");
            new UpdateResult(version, Ok: false, e.Message).Save(paths);
            if (final)
            {
                FailedUpdates.Add(paths, version);
                StagedUpdate.Clear(paths);
            }

            if (restart)
            {
                StartPrevious(self, install);
            }

            return 1;
        }
    }

    /// <summary>Runs <c>--install-files</c> (the file part, run elevated): install, self-test, commit.</summary>
    public int InstallFilesOnly(string install, string testData)
    {
        try
        {
            InstallInfo self = InstallInfo.Detect() ?? throw new InvalidDataException("This program is not from a release package.");
            InstallManifest? old = CheckTarget(self, install);
            InstallFiles(self, install, old, testData).Commit();
            return 0;
        }
        catch (Exception e)
        {
            log.WriteLine($"Installing files failed: {e}");
            return e is InvalidDataException ? FinalFailure : 1;
        }
    }

    private IInstallTransaction InstallFiles(InstallInfo self, string install, InstallManifest? old, string testData)
    {
        IInstallTransaction files;
        if (self.IsAppImage)
        {
            AppImageInstaller installer = new(install);
            installer.Install(self.Location);
            files = installer;
        }
        else
        {
            ArchiveInstaller installer = new(install);
            installer.Install(self.Location, self.Manifest, old!);
            files = installer;
        }

        log.WriteLine("Files replaced; running the self-test.");
        if (PassesSelfTest(Installed(self, install), testData))
        {
            return files;
        }

        files.RollBack();
        throw new InvalidDataException("The new version failed its self-test; the previous version was put back.");
    }

    /// <summary>Checks the install to replace and returns its install manifest (null for an AppImage).</summary>
    private static InstallManifest? CheckTarget(InstallInfo self, string install)
    {
        if (self.IsAppImage)
        {
            return File.Exists(install) ? null : throw new InvalidDataException($"{install} does not exist.");
        }

        InstallManifest old = InstallManifest.Load(install) ?? throw new InvalidDataException($"{install} is not an ARES-Launcher install.");
        return old.Package == self.Manifest.Package
            ? old
            : throw new InvalidDataException($"{install} is a {old.Package} install, not {self.Manifest.Package}.");
    }

    private static string Installed(InstallInfo self, string install) => self.IsAppImage ? install : InstallInfo.ProgramIn(install);

    private static void WaitForExit(int? pid)
    {
        if (pid is not { } id)
        {
            return;
        }

        try
        {
            using Process process = Process.GetProcessById(id);
            if (!process.WaitForExit(s_waitForLauncher))
            {
                throw new IOException("The launcher did not exit.");
            }
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    private bool PassesSelfTest(string program, string data)
    {
        using Process process = UpdateHandOff.Start(program, [UpdateOptions.SelfTest, UpdateOptions.Data, data]);
        if (!process.WaitForExit(s_selfTestTimeout))
        {
            process.Kill();
            log.WriteLine("The self-test did not finish.");
            return false;
        }

        log.WriteLine($"Self-test exit code {process.ExitCode}.");
        return process.ExitCode == 0;
    }

    /// <summary>Starts the new version and waits for its window; false when it exits before showing one.</summary>
    private bool StartedHealthy(string program)
    {
        string marker = Path.Combine(paths.UpdatesDirectory, "healthy");
        File.Delete(marker);
        using Process process = UpdateHandOff.Start(program, [UpdateOptions.Data, paths.DataDirectory, UpdateOptions.HealthMarker, marker]);
        Stopwatch waited = Stopwatch.StartNew();
        while (!File.Exists(marker))
        {
            if (process.HasExited)
            {
                log.WriteLine($"The new version exited with code {process.ExitCode} before showing its window.");
                return false;
            }

            if (waited.Elapsed > s_healthTimeout)
            {
                log.WriteLine("The new version is still starting; leaving it running.");
                return true;
            }

            Thread.Sleep(250);
        }

        File.Delete(marker);
        return true;
    }

    private void StartPrevious(InstallInfo self, string install)
    {
        try
        {
            UpdateHandOff.Start(Installed(self, install), [UpdateOptions.Data, paths.DataDirectory]).Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.WriteLine($"Could not start the launcher again: {e.Message}");
        }
    }
}

/// <summary>Installed files that can still be rolled back until committed.</summary>
public interface IInstallTransaction
{
    void Commit();

    void RollBack();
}
