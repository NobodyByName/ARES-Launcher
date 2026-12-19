using System.ComponentModel;
using System.Diagnostics;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// Starts a staged update's installer and checks that it keeps running. An installer first waits for the launcher that
/// started it to exit, so one that exits sooner could not start (a broken release, or one this system cannot run). That
/// version is then marked failed and unstaged, instead of the launcher closing for nothing at every attempt.
/// </summary>
public static class InstallerStart
{
    /// <summary>How long an installer must keep running to count as started.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    /// <summary>Starts the installer; returns null when it is running, otherwise why it failed, for the player.</summary>
    public static async Task<string?> StartAsync(StagedUpdate staged, InstallInfo install, LauncherPaths paths, bool restart, TimeSpan grace)
    {
        string problem;
        try
        {
            using Process installer = UpdateHandOff.StartInstaller(staged, install, paths, restart);
            using CancellationTokenSource waiting = new(grace);
            try
            {
                await installer.WaitForExitAsync(waiting.Token);
            }
            catch (OperationCanceledException)
            {
                // Still running: it is waiting for this launcher to exit.
                return null;
            }

            problem = $"Its installer stopped right away (exit code {installer.ExitCode}).";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            problem = $"Its installer could not start: {e.Message}";
        }

        FailedUpdates.Add(paths, staged.Version);
        StagedUpdate.Clear(paths);
        return problem;
    }
}
