using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Ares.Launcher.Core.Game;

/// <summary>Distribution platform of a detected ARC Raiders installation.</summary>
public enum GamePlatform
{
    Steam,
    WinGdk,
}

/// <summary>Finds the player's existing ARC Raiders installation and Steam/Proton (read-only).</summary>
public static partial class GameInstall
{
    public const string SteamAppId = "1808500";
    private const string FolderName = "Arc Raiders";
    public const string ExecutableRelative = "PioneerGame/Binaries/Win64/PioneerGame.exe";
    public const string ConfigPakRelative = "PioneerGame/Content/Paks/pakchunk0-WindowsClient.pak";

    public const string WinGdkPackageName = "Embark.arc-raiders";
    public const string WinGdkFolderName = "ARC Raiders";
    public const string WinGdkExecutableRelative = "PioneerGame/Binaries/WinGDK/PioneerGame.exe";
    public const string WinGdkConfigPakRelative = "PioneerGame/Content/Paks/pakchunk0-WinGDKClient.pak";
    public const string WinGdkLaunchHelperRelative = "gamelaunchhelper.exe";
    public const string WinGdkGameConfigRelative = "MicrosoftGame.config";
    public const string WinGdkAppxManifestRelative = "appxmanifest.xml";

    /// <summary>Entry of the compiled config cache inside the config pak.</summary>
    public const string ConfigCacheEntry = "../../../PioneerGame/Config/BinaryConfig.ini";

    public static GamePlatform? DetectPlatform(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }

        if (File.Exists(Path.Combine(dir, ExecutableRelative))
            && File.Exists(Path.Combine(dir, ConfigPakRelative)))
        {
            return GamePlatform.Steam;
        }

        if (File.Exists(Path.Combine(dir, WinGdkExecutableRelative))
            && File.Exists(Path.Combine(dir, WinGdkConfigPakRelative)))
        {
            return GamePlatform.WinGdk;
        }

        return null;
    }

    public static bool IsValidGameDirectory(string? dir) => DetectPlatform(dir) is not null;

    public static string GetConfigPakRelative(string gameDirectory) =>
        DetectPlatform(gameDirectory) == GamePlatform.WinGdk ? WinGdkConfigPakRelative : ConfigPakRelative;

    public static string GetExecutableRelative(string gameDirectory) =>
        DetectPlatform(gameDirectory) == GamePlatform.WinGdk ? WinGdkExecutableRelative : ExecutableRelative;

    private static IEnumerable<string> SteamRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (string p in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     })
            {
                yield return Path.Combine(p, "Steam");
            }

            yield break;
        }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, ".local/share/Steam");
        yield return Path.Combine(home, ".steam/steam");
        yield return Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam");
    }

    /// <summary>Steam library folders listed in libraryfolders.vdf (plus the Steam root itself).</summary>
    private static IEnumerable<string> SteamLibraries(string? steamRoot = null)
    {
        HashSet<string> seen = [];
        foreach (string root in steamRoot is null ? SteamRoots() : [steamRoot])
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            if (seen.Add(Path.GetFullPath(root)))
            {
                yield return root;
            }

            string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf))
            {
                continue;
            }

            foreach (Match m in LibraryPathPattern().Matches(File.ReadAllText(vdf)))
            {
                string lib = m.Groups[1].Value.Replace(@"\\", @"\");
                if (Directory.Exists(lib) && seen.Add(Path.GetFullPath(lib)))
                {
                    yield return lib;
                }
            }
        }
    }

    /// <summary>
    /// Resolves the installation the launcher uses from <paramref name="settings"/>: each folder set in Settings is
    /// used as given, except a game folder that does not contain the game, which counts as not found. Empty settings
    /// are auto-detected, the game in the configured client folder's libraries (or every known one) and Proton from
    /// the configured client folder (or the first one found). Proton fields stay null on Windows, where the game runs
    /// directly.
    /// </summary>
    public static ResolvedGameInstall Resolve(LauncherSettings settings)
    {
        string? steamSetting = settings.SteamDirectory is { Length: > 0 } s ? s : null;
        string? gameDirectory = settings.GameDirectory is { Length: > 0 } g
            ? IsValidGameDirectory(g) ? g : null
            : FindGameDirectory(steamSetting);
        if (OperatingSystem.IsWindows())
        {
            return new ResolvedGameInstall(gameDirectory, null, null, null);
        }

        string? steamDirectory = steamSetting ?? FindSteamRoot();
        string? compatData = gameDirectory is null ? null : FindCompatData(gameDirectory);
        string? proton = settings.ProtonPath is { Length: > 0 } p ? p : FindProton(steamDirectory, compatData);
        return new ResolvedGameInstall(gameDirectory, steamDirectory, compatData, proton);
    }

    private static string? FindGameDirectory(string? steamRoot)
    {
        string? steamGame = SteamLibraries(steamRoot)
            .Select(lib => Path.Combine(lib, "steamapps", "common", FolderName))
            .FirstOrDefault(IsValidGameDirectory);
        if (steamGame is not null)
        {
            return steamGame;
        }

        return OperatingSystem.IsWindows() ? FindWinGdkGameDirectory() : null;
    }

    private static string? FindWinGdkGameDirectory()
    {
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive is not { IsReady: true, DriveType: DriveType.Fixed })
            {
                continue;
            }

            string candidate = Path.Combine(drive.RootDirectory.FullName, "XboxGames", WinGdkFolderName, "Content");
            if (DetectPlatform(candidate) == GamePlatform.WinGdk)
            {
                return candidate;
            }
        }

        return FindWinGdkAppxInstallLocation();
    }

    private static string? FindWinGdkAppxInstallLocation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using Microsoft.Win32.RegistryKey? packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (packages is null)
            {
                return null;
            }

            foreach (string subKeyName in packages.GetSubKeyNames())
            {
                if (!subKeyName.StartsWith(WinGdkPackageName + "_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using Microsoft.Win32.RegistryKey? pkg = packages.OpenSubKey(subKeyName);
                if (pkg?.GetValue("PackageRootFolder") is string root && DetectPlatform(root) == GamePlatform.WinGdk)
                {
                    return root;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }

        return null;
    }

    /// <summary>Installed Steam build id (appmanifest_1808500.acf "buildid") or WinGDK package version, or null if unknown.</summary>
    public static string? ReadInstalledBuild(string gameDirectory)
    {
        if (DetectPlatform(gameDirectory) == GamePlatform.WinGdk)
        {
            return ReadWinGdkVersion(gameDirectory);
        }

        string? steamapps = Directory.GetParent(gameDirectory)?.Parent?.FullName;
        if (steamapps is null)
        {
            return null;
        }

        string manifest = Path.Combine(steamapps, $"appmanifest_{SteamAppId}.acf");
        if (!File.Exists(manifest))
        {
            return null;
        }

        Match match = BuildIdPattern().Match(File.ReadAllText(manifest));
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? ReadWinGdkVersion(string gameDirectory)
    {
        foreach (string relative in new[] { WinGdkGameConfigRelative, WinGdkAppxManifestRelative })
        {
            string path = Path.Combine(gameDirectory, relative);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                XDocument doc = XDocument.Load(path);
                string? version = doc.Root?.Elements()
                    .FirstOrDefault(e => e.Name.LocalName == "Identity")
                    ?.Attribute("Version")?.Value;
                if (!string.IsNullOrWhiteSpace(version))
                {
                    return version;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                // Try the next manifest file.
            }
        }

        return null;
    }

    private static string? FindSteamRoot() => SteamRoots().FirstOrDefault(r => Directory.Exists(Path.Combine(r, "steamapps")));

    /// <summary>The game's Steam Proton prefix (compatdata), in the library holding the game.</summary>
    private static string? FindCompatData(string gameDirectory)
    {
        string? library = Directory.GetParent(gameDirectory)?.Parent?.Parent?.FullName;
        if (library is null)
        {
            return null;
        }

        string path = Path.Combine(library, "steamapps", "compatdata", SteamAppId);
        return Directory.Exists(path) ? path : null;
    }

    /// <summary>Picks an installed Proton build, preferring the one that created the game's prefix.</summary>
    private static string? FindProton(string? steamRoot, string? compatData)
    {
        List<string> candidates = [.. SteamLibraries(steamRoot)
            .SelectMany(lib => Directory.Exists(Path.Combine(lib, "steamapps", "common"))
                ? Directory.EnumerateDirectories(Path.Combine(lib, "steamapps", "common"), "Proton*")
                : [])
            .Where(d => File.Exists(Path.Combine(d, "proton")))];
        string? versionFile = compatData is null ? null : Path.Combine(compatData, "version");
        if (versionFile is not null && File.Exists(versionFile))
        {
            string version = File.ReadAllText(versionFile).Trim();
            string? match = candidates.FirstOrDefault(d =>
                File.Exists(Path.Combine(d, "version")) && File.ReadAllText(Path.Combine(d, "version")).Trim() == version);
            if (match is not null)
            {
                return Path.Combine(match, "proton");
            }
        }
        string? preferred = candidates.FirstOrDefault(d => Path.GetFileName(d) == "Proton - Experimental")
                        ?? candidates.OrderByDescending(d => d).FirstOrDefault();
        return preferred is null ? null : Path.Combine(preferred, "proton");
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex LibraryPathPattern();

    [GeneratedRegex("\"buildid\"\\s+\"(\\d+)\"")]
    private static partial Regex BuildIdPattern();
}
