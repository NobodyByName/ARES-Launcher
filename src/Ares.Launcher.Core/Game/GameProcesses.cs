using System.Diagnostics;

namespace Ares.Launcher.Core.Game;

/// <summary>Finds running copies of the game from the process list (command lines only, never process memory).</summary>
public static class GameProcesses
{
    private static readonly string s_executable = Path.GetFileName(GameInstall.ExecutableRelative);

    /// <summary>Ids of running processes started from the game executable, however they were launched (directly, through Proton or by another launcher).</summary>
    public static IReadOnlyList<int> FindRunning()
    {
        if (OperatingSystem.IsWindows())
        {
            return [.. Process.GetProcessesByName(Path.GetFileNameWithoutExtension(s_executable)).Select(p => p.Id)];
        }

        List<int> found = [];
        foreach (string dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out int pid) || pid == Environment.ProcessId)
            {
                continue;
            }

            string commandLine;
            try
            {
                commandLine = File.ReadAllText(Path.Combine(dir, "cmdline"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // Under Wine the program path is a Windows path; the Proton wrapper gets it as a Unix path argument.
            if (commandLine.Split('\0').Any(IsGameExecutable))
            {
                found.Add(pid);
            }
        }

        return found;
    }

    private static bool IsGameExecutable(string argument) =>
        argument.EndsWith(s_executable, StringComparison.OrdinalIgnoreCase)
        && (argument.Length == s_executable.Length || argument[^(s_executable.Length + 1)] is '/' or '\\');

    /// <summary>Ends the given processes; ones that already exited are skipped.</summary>
    public static void Kill(IEnumerable<int> ids)
    {
        foreach (int id in ids)
        {
            try
            {
                using Process process = Process.GetProcessById(id);
                process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already gone.
            }
        }
    }
}
