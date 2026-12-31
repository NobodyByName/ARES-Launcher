using System.Diagnostics;
using Ares.Launcher.Core.Archives;
using Ares.Launcher.Core.Config;
using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;

namespace Ares.Launcher.Core.Game;

/// <summary>
/// Builds a profile's bootstrap config from the player's own installation and starts the original
/// game executable with <c>-textconfig -IniBootstrap=&lt;file&gt;</c>. Nothing in the game install,
/// Steam settings or process memory is changed.
/// </summary>
public sealed class GameStarter(ProfileStore store, ArchiveKeysClient archiveKeys)
{
    private const string ConfigFileName = "server.bin";

    /// <summary>
    /// Writes the profile's server.bin (regenerated every launch, so game updates are picked up) with
    /// this start's launch key as the game's client secret.
    /// </summary>
    private string PrepareConfig(ServerProfile profile, string gameDirectory, ArchiveKeys keys, string launchKey)
    {
        if (!GameInstall.IsValidGameDirectory(gameDirectory))
        {
            throw new InvalidOperationException("ARC Raiders installation not found.");
        }

        PakArchive pak;
        try
        {
            pak = new PakArchive(Path.Combine(gameDirectory, GameInstall.GetConfigPakRelative(gameDirectory)), keys);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException)
        {
            throw new InvalidOperationException(
                "The archive keys do not open your game files: the game may have updated, or the keys are wrong.", e);
        }

        byte[] source = pak.Extract(GameInstall.ConfigCacheEntry);
        byte[] bin = BinaryConfig.BuildBootstrap(source, profile.Origin, profile.Origin, launchKey);
        string dir = store.DirectoryFor(profile);
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, ConfigFileName);
        string temp = target + ".tmp";
        File.WriteAllBytes(temp, bin);
        File.Move(temp, target, overwrite: true);
        return target;
    }

    /// <summary>The keys from Settings when both are set, otherwise the server's.</summary>
    private async Task<ArchiveKeys> KeysForAsync(ServerProfile profile, LauncherSettings settings, CancellationToken cancel)
    {
        if (settings is not { PakKey: { Length: > 0 } pakKey, ContainerKey: { Length: > 0 } containerKey })
        {
            return await archiveKeys.FetchAsync(profile, cancel);
        }

        try
        {
            return ArchiveKeys.Parse(pakKey, containerKey);
        }
        catch (FormatException e)
        {
            throw new InvalidOperationException($"The archive keys in Settings are invalid: {e.Message}", e);
        }
    }

    /// <summary>Builds the launch command for a detected Steam or WinGDK installation.</summary>
    public static ProcessStartInfo BuildStartInfo(string gameDir, GamePlatform platform, string config, ResolvedGameInstall install)
    {
        if (platform == GamePlatform.WinGdk)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("WinGDK / Xbox App installs are only supported on Windows.");
            }

            // Launch the WinGDK game binary directly instead of gamelaunchhelper.exe.
            // gamelaunchhelper.exe delegates to gamelaunchhelper.dll, which relaunches via
            // msgamelaunch:// and filters/drops CLI parameters (##hasBlockedParam## /
            // "Blocked security-sensitive parameter"), causing the game to ignore
            // -textconfig -IniBootstrap=<server.bin> and connect to live servers.
            string gdkExe = Path.Combine(gameDir, GameInstall.WinGdkExecutableRelative);
            if (!File.Exists(gdkExe))
            {
                throw new InvalidOperationException(
                    $"WinGDK game executable not found ({GameInstall.WinGdkExecutableRelative}). Repair the game in the Xbox App.");
            }

            ProcessStartInfo gdkInfo = new(gdkExe)
            {
                WorkingDirectory = Path.GetDirectoryName(gdkExe)!,
                UseShellExecute = false,
            };
            gdkInfo.ArgumentList.Add("-textconfig");
            gdkInfo.ArgumentList.Add($"-IniBootstrap={config}");
            return gdkInfo;
        }

        string exe = Path.Combine(gameDir, GameInstall.ExecutableRelative);
        ProcessStartInfo info;
        if (OperatingSystem.IsWindows())
        {
            info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! };
            info.ArgumentList.Add("-textconfig");
            info.ArgumentList.Add($"-IniBootstrap={config}");
        }
        else
        {
            string steam = install.SteamDirectory
                ?? throw new InvalidOperationException("Steam installation not found.");
            string compat = install.CompatDataDirectory
                ?? throw new InvalidOperationException("The game's Proton prefix was not found. Launch ARC Raiders once from Steam first.");
            string proton = install.ProtonPath
                ?? throw new InvalidOperationException("No Proton installation found. Set it in Settings.");
            info = new ProcessStartInfo(proton) { WorkingDirectory = Path.GetDirectoryName(exe)! };
            info.ArgumentList.Add("run");
            info.ArgumentList.Add(exe);
            info.ArgumentList.Add("-textconfig");
            info.ArgumentList.Add($"-IniBootstrap=Z:{config.Replace('/', '\\')}");
            info.Environment["STEAM_COMPAT_DATA_PATH"] = compat;
            info.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steam;
            // Never inherit injection-style variables into the game process.
            foreach (string v in new[] { "LD_PRELOAD", "LD_AUDIT", "WINEDLLOVERRIDES", "WINEDLLPATH" })
            {
                info.Environment.Remove(v);
            }
        }
        info.Environment["SteamAppId"] = GameInstall.SteamAppId;
        info.Environment["SteamGameId"] = GameInstall.SteamAppId;
        info.UseShellExecute = false;
        return info;
    }

    /// <summary>Starts the game for <paramref name="profile"/>, signed in with <paramref name="launchKey"/> from <see cref="Accounts.SignInClient"/>.</summary>
    public async Task<Process> StartAsync(ServerProfile profile, LauncherSettings settings, string launchKey, CancellationToken cancel = default)
    {
        if (profile.Settings != SettingsMode.Shared)
        {
            throw new NotSupportedException("Separate settings per profile are not implemented yet; use Shared.");
        }

        ResolvedGameInstall install = GameInstall.Resolve(settings);
        string gameDir = install.GameDirectory
            ?? throw new InvalidOperationException("ARC Raiders installation not found. Set the game folder in Settings.");
        GamePlatform platform = GameInstall.DetectPlatform(gameDir)
            ?? throw new InvalidOperationException("ARC Raiders installation not found. Set the game folder in Settings.");
        ArchiveKeys keys = await KeysForAsync(profile, settings, cancel);
        string config = PrepareConfig(profile, gameDir, keys, launchKey);
        ProcessStartInfo info = BuildStartInfo(gameDir, platform, config, install);
        Process process = Process.Start(info) ?? throw new InvalidOperationException("The game failed to start.");
        store.Update(profile with { LastPlayed = DateTimeOffset.UtcNow });
        return process;
    }
}
