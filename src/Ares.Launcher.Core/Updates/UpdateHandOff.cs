using System.Diagnostics;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// The launcher's update command line. <see cref="ApplyUpdate"/> with <see cref="WaitPid"/>, <see cref="Data"/> and
/// <see cref="Restart"/> is how every launcher starts a newer version's installer, so those never change meaning;
/// installers ignore options they do not know.
/// </summary>
public static class UpdateOptions
{
    /// <summary><c>--apply-update &lt;install folder or AppImage&gt;</c>: install the running (staged) version there.</summary>
    public const string ApplyUpdate = "--apply-update";

    /// <summary><c>--wait-pid &lt;pid&gt;</c>: wait for that launcher process to exit first.</summary>
    public const string WaitPid = "--wait-pid";

    /// <summary><c>--data &lt;folder&gt;</c>: the launcher data folder to use instead of the default.</summary>
    public const string Data = "--data";

    /// <summary><c>--restart</c>: start the launcher once installed (or the old one, when installing failed).</summary>
    public const string Restart = "--restart";

    /// <summary><c>--install-files &lt;install&gt; --test-data &lt;folder&gt;</c>: the file part of an install, run elevated.</summary>
    public const string InstallFiles = "--install-files";

    public const string TestData = "--test-data";

    /// <summary><c>--self-test</c>: check this install's files and the data folder, without a window.</summary>
    public const string SelfTest = "--self-test";

    /// <summary><c>--health-marker &lt;file&gt;</c>: create that file once the window shows.</summary>
    public const string HealthMarker = "--health-marker";

    /// <summary><c>--update-now [--feed &lt;folder&gt;]</c>: find, download and start installing an update, without a window.</summary>
    public const string UpdateNow = "--update-now";

    public const string Feed = "--feed";

    /// <summary><c>--cleanup</c>: remove update leftovers, without a window.</summary>
    public const string Cleanup = "--cleanup";
}

/// <summary>Starts launcher processes for updates.</summary>
public static class UpdateHandOff
{
    /// <summary>Starts the staged version's installer for <paramref name="install"/>; it waits for this process to exit.</summary>
    public static Process StartInstaller(StagedUpdate staged, InstallInfo install, LauncherPaths paths, bool restart)
    {
        List<string> arguments =
        [
            UpdateOptions.ApplyUpdate, install.Location,
            UpdateOptions.WaitPid, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            UpdateOptions.Data, paths.DataDirectory,
        ];
        if (restart)
        {
            arguments.Add(UpdateOptions.Restart);
        }

        return Start(staged.Program, arguments);
    }

    /// <summary>Starts <paramref name="program"/> without this process's AppImage environment, which belongs to this AppImage.</summary>
    public static Process Start(string program, IEnumerable<string> arguments)
    {
        ProcessStartInfo start = new(program) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string variable in new[] { "APPIMAGE", "APPDIR", "ARGV0", "OWD" })
        {
            start.Environment.Remove(variable);
        }

        return Process.Start(start) ?? throw new InvalidOperationException($"Could not start {program}.");
    }
}

/// <summary>One installer at a time: <c>updates/apply.lock</c>, held while an update installs.</summary>
public static class UpdateLock
{
    private static string FileOf(LauncherPaths paths) => Path.Combine(paths.UpdatesDirectory, "apply.lock");

    /// <summary>The held lock, or null when another installer holds it.</summary>
    public static FileStream? TryAcquire(LauncherPaths paths)
    {
        Directory.CreateDirectory(paths.UpdatesDirectory);
        try
        {
            return new FileStream(FileOf(paths), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Whether an installer is running now.</summary>
    public static bool IsHeld(LauncherPaths paths)
    {
        using FileStream? held = TryAcquire(paths);
        return held is null;
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the lock; null when it stayed held.</summary>
    public static FileStream? Acquire(LauncherPaths paths, TimeSpan timeout)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (true)
        {
            if (TryAcquire(paths) is { } held)
            {
                return held;
            }

            if (waited.Elapsed > timeout)
            {
                return null;
            }

            Thread.Sleep(250);
        }
    }
}
