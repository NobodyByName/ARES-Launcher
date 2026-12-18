using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Ares.Launcher.Core;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Release;

/// <summary>
/// <c>upgrade-test --old &lt;package&gt; --feed &lt;release folder&gt; --expect &lt;version&gt; --work &lt;folder&gt;</c>: installs an
/// older release package with player data in the oldest format, lets it update itself from the release folder exactly
/// as a player's launcher would (without a window), and checks the result: the install holds exactly the new version's
/// files, the player data is migrated with nothing lost, a backup exists and no update leftovers remain.
/// </summary>
internal static class UpgradeTest
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(5);

    public static int Run(string[] args)
    {
        string old = Path.GetFullPath(Option(args, "--old"));
        string feed = Path.GetFullPath(Option(args, "--feed"));
        string expect = Option(args, "--expect");
        string work = Path.GetFullPath(Option(args, "--work"));
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        string install = Path.Combine(work, "install");
        string data = Path.Combine(work, "data");
        Directory.CreateDirectory(install);
        (string program, string location, bool appImage) = Unpack(old, install);
        SeedOldData(data);
        Console.WriteLine($"Installed {Path.GetFileName(old)}; updating to {expect}.");

        List<string> failures = [];
        Check(failures, RunProgram(program, appImage, "--update-now", "--feed", feed, "--data", data) == 0, "--update-now exit code 0");
        UpdateResult? result = WaitForResult(data);
        Check(failures, result is { Ok: true } && result.Version == expect, $"installer result: {result?.Message ?? "none"}");
        Check(failures, RunProgram(program, appImage, "--cleanup", "--data", data) == 0, "--cleanup exit code 0");
        Check(failures, RunProgram(program, appImage, "--self-test", "--data", data) == 0, "--self-test exit code 0");

        if (appImage)
        {
            UpdatePackage package = UpdateManifest.Parse(File.ReadAllText(Path.Combine(feed, expect, UpdateManifest.FileName)))!.Packages[PackageKeys.LinuxAppImage];
            Check(failures, FileHash.Sha256(location) == package.Sha256, "the AppImage is the new release's");
            Check(failures, Directory.EnumerateFileSystemEntries(install).Count() == 1, "nothing but the AppImage next to it");
        }
        else
        {
            InstallManifest? manifest = InstallManifest.Load(location);
            Check(failures, manifest?.Version == expect, $"install manifest version {manifest?.Version}");
            List<string> differences = manifest?.Differences(location).ToList() ?? ["no manifest"];
            Check(failures, differences.Count == 0, $"install matches its manifest {string.Join(", ", differences)}");
            HashSet<string> listed = [.. manifest?.Files.Select(static f => f.Path) ?? [], InstallManifest.FileName];
            List<string> extra =
            [
                .. Directory.EnumerateFileSystemEntries(location, "*", SearchOption.AllDirectories)
                    .Select(p => Path.GetRelativePath(location, p).Replace('\\', '/'))
                    .Where(p => !listed.Contains(p) && !listed.Any(f => f.StartsWith(p + "/", StringComparison.Ordinal))),
            ];
            Check(failures, extra.Count == 0, $"no other files in the install {string.Join(", ", extra)}");
        }

        CheckData(failures, data, expect);
        Console.WriteLine(failures.Count == 0 ? "Upgrade test passed." : $"Upgrade test failed: {failures.Count} check(s).");
        return failures.Count == 0 ? 0 : 1;
    }

    private static (string Program, string Location, bool AppImage) Unpack(string package, string install)
    {
        if (package.EndsWith(".AppImage", StringComparison.Ordinal))
        {
            string image = Path.Combine(install, ReleaseAssets.AppImage);
            File.Copy(package, image);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(image, File.GetUnixFileMode(image) | UnixFileMode.UserExecute);
            }

            return (image, image, true);
        }

        if (package.EndsWith(".zip", StringComparison.Ordinal))
        {
            ZipFile.ExtractToDirectory(package, install);
        }
        else
        {
            using FileStream file = File.OpenRead(package);
            using GZipStream gzip = new(file, CompressionMode.Decompress);
            TarFile.ExtractToDirectory(gzip, install, overwriteFiles: false);
        }

        string location = Path.Combine(install, "ARES-Launcher");
        return (InstallInfo.ProgramIn(location), location, false);
    }

    /// <summary>Player data as releases before data format versions wrote it (format 0).</summary>
    private static void SeedOldData(string data)
    {
        Directory.CreateDirectory(Path.Combine(data, "profiles", "test"));
        File.WriteAllText(Path.Combine(data, "profiles.json"),
            """[{"Id":"test","Name":"Upgrade test","Host":"example.invalid","Port":18080,"Settings":"Shared","PlayTime":"01:00:00"}]""");
        File.WriteAllText(Path.Combine(data, "settings.json"), """{"GameDirectory":"/games/arc-raiders"}""");
        string signIn = Path.Combine(data, "profiles", "test", "sign-in.json");
        File.WriteAllText(signIn, new JsonObject
        {
            ["name"] = "tester",
            ["salt"] = "c2FsdA==",
            ["iterations"] = 1000,
            ["key"] = Convert.ToBase64String(new byte[SrpClient.StretchedBytes]),
        }.ToJsonString());
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(signIn, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static void CheckData(List<string> failures, string data, string expect)
    {
        JsonNode? profiles = JsonNode.Parse(File.ReadAllText(Path.Combine(data, "profiles.json")));
        Check(failures, profiles?["formatVersion"]?.GetValue<int>() == 1, "profiles.json is format 1");
        Check(failures, profiles?["servers"]?[0]?["Id"]?.GetValue<string>() == "test" && profiles["servers"]![0]!["Name"]?.GetValue<string>() == "Upgrade test",
            "the saved server and its name survived");
        JsonNode? settings = JsonNode.Parse(File.ReadAllText(Path.Combine(data, "settings.json")));
        Check(failures, settings?["formatVersion"]?.GetValue<int>() == 1 && settings["GameDirectory"]?.GetValue<string>() == "/games/arc-raiders",
            "settings.json is format 1 with its values");
        string signIn = Path.Combine(data, "profiles", "test", "sign-in.json");
        Check(failures, JsonNode.Parse(File.ReadAllText(signIn))?["formatVersion"]?.GetValue<int>() == 1, "sign-in.json is format 1");
        if (!OperatingSystem.IsWindows())
        {
            Check(failures, File.GetUnixFileMode(signIn) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "sign-in.json is still private");
        }

        string backups = Path.Combine(data, "backups");
        string? backup = Directory.Exists(backups) ? Directory.EnumerateDirectories(backups, $"*-before-{expect}").FirstOrDefault() : null;
        Check(failures, backup is not null && JsonNode.Parse(File.ReadAllText(Path.Combine(backup, "profiles.json"))) is JsonArray,
            "a backup holds the old-format server list");
        string updates = Path.Combine(data, "updates");
        string staging = Path.Combine(updates, "staging");
        Check(failures, !Directory.Exists(staging) || !Directory.EnumerateFileSystemEntries(staging).Any(), "no staged update left");
        Check(failures, !Directory.Exists(Path.Combine(updates, "data-migration")) && !File.Exists(Path.Combine(updates, "staged.json")),
            "no migration copy or staged update record left");
    }

    private static int RunProgram(string program, bool appImage, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (appImage)
        {
            start.Environment["APPIMAGE_EXTRACT_AND_RUN"] = "1";
        }

        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Console.WriteLine($"  {Path.GetFileName(program)} {arguments[0]}: exit {process.ExitCode}");
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Console.WriteLine($"    {line.TrimEnd()}");
        }

        return process.ExitCode;
    }

    /// <summary>Waits for the installer (a separate process) to record its result and release the update lock.</summary>
    private static UpdateResult? WaitForResult(string data)
    {
        LauncherPaths paths = new(data);
        Stopwatch waited = Stopwatch.StartNew();
        while (waited.Elapsed < s_timeout)
        {
            if (UpdateResult.Load(paths) is { } result && !UpdateLock.IsHeld(paths))
            {
                ShowLog(Path.Combine(paths.UpdatesDirectory, "apply.log"));
                return result;
            }

            Thread.Sleep(500);
        }

        return null;
    }

    private static void ShowLog(string log)
    {
        if (!File.Exists(log))
        {
            return;
        }

        Console.WriteLine("  installer log:");
        foreach (string line in File.ReadAllLines(log))
        {
            Console.WriteLine($"    {line}");
        }
    }

    private static void Check(List<string> failures, bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok)
        {
            failures.Add(what);
        }
    }

    private static string Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException($"{name} is required.");
    }
}
