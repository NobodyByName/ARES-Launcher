using System.ComponentModel;
using System.Diagnostics;

namespace Ares.Launcher.Core.Updates;

/// <summary>Runs a program with administrator rights, for installs in folders the player cannot write to.</summary>
public static class Elevation
{
    private const int WindowsCancelled = 1223;

    /// <summary>Whether the current user can create files in <paramref name="directory"/>.</summary>
    public static bool CanWrite(string directory)
    {
        string probe = Path.Combine(directory, $".ares-write-test-{Environment.ProcessId}");
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs <paramref name="program"/> elevated (the Windows administrator prompt, <c>pkexec</c> on Linux) and returns its
    /// exit code. Throws <see cref="OperationCanceledException"/> when the player declines.
    /// </summary>
    public static int Run(string program, IReadOnlyList<string> arguments, bool appImage)
    {
        ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
        {
            start = new ProcessStartInfo(program) { UseShellExecute = true, Verb = "runas" };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
        }
        else
        {
            start = new ProcessStartInfo("pkexec") { UseShellExecute = false };
            if (appImage)
            {
                // pkexec clears the environment; an AppImage run as root unpacks itself instead of mounting.
                start.ArgumentList.Add("/usr/bin/env");
                start.ArgumentList.Add("APPIMAGE_EXTRACT_AND_RUN=1");
            }

            start.ArgumentList.Add(program);
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
        }

        try
        {
            using Process process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {program}.");
            process.WaitForExit();
            // pkexec: 126 when the prompt was dismissed or refused, 127 when authentication failed.
            if (!OperatingSystem.IsWindows() && process.ExitCode is 126 or 127)
            {
                throw new OperationCanceledException("Administrator rights were not granted.");
            }

            return process.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == WindowsCancelled)
        {
            throw new OperationCanceledException("Administrator rights were not granted.", e);
        }
    }
}
