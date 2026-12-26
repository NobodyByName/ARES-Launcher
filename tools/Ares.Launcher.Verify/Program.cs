// Verifies the launcher core against a stock install of the supported game build.
// Usage: Ares.Launcher.Verify --keys <archive keys file> [<game directory>]
// The keys file has the format ARES-Host operators use; the game directory defaults to the
// auto-detected Steam install.
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Ares.Launcher.Core;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Archives;
using Ares.Launcher.Core.Config;
using Ares.Launcher.Core.Game;
using Ares.Launcher.Core.Profiles;

const string SupportedBuild = "27291732";
const string ConfigSha256 = "76677b91ec65ffa3588febd9ec58895c35814c8aff89e1ce76bc90dfc7d6bd7e";
const string LoopbackBootstrapSha256 = "f747b579c4f40fd055a05df58777c2fe8fac4ad76c4825aeddb4c6028f686180";

if (args.Length is < 2 or > 3 || args[0] != "--keys")
{
    Fail("Usage: Ares.Launcher.Verify --keys <archive keys file> [<game directory>]");
}

ArchiveKeys keys = ReadKeys(args[1]);

string? game = args.Length > 2 ? args[2] : GameInstall.Resolve(new LauncherSettings()).GameDirectory;
if (game is null)
{
    Fail($"Game not found. Supply the directory of a stock ARC Raiders install, Steam build {SupportedBuild}.");
}

GamePlatform? platform = GameInstall.DetectPlatform(game);
if (platform is null)
{
    Fail($"Not an ARC Raiders install: {game}");
}

string? build = GameInstall.ReadInstalledBuild(game);
if (platform == GamePlatform.Steam && build != SupportedBuild)
{
    Fail($"Installed Steam build is {build ?? "unknown"}; the verifier needs supported build {SupportedBuild}.");
}

TheiaCrypto.SelfTest();
Check($"launcher version {LauncherVersion.Current} is dev or YYYYMMDDNN",
    LauncherVersion.Current is "dev" || (LauncherVersion.Current is { Length: 10 } version && version.All(char.IsAsciiDigit)));
CheckKeyFormats();
PakArchive pak = OpenPak(Path.Combine(game, GameInstall.GetConfigPakRelative(game)), keys);
byte[] config = pak.Extract(GameInstall.ConfigCacheEntry);
string loopback = $"http://127.0.0.1:{ServerProfile.DefaultPort}";
byte[] bin = BinaryConfig.BuildBootstrap(config, loopback, loopback);
if (platform == GamePlatform.Steam)
{
    Check("extracted BinaryConfig.ini matches the stock build", Sha256(config) == ConfigSha256);
    Check("loopback server.bin matches the known result", Sha256(bin) == LoopbackBootstrapSha256);
}
else
{
    Check($"WinGDK install detected (version {build ?? "unknown"})", !string.IsNullOrWhiteSpace(build));
    Check("WinGDK BinaryConfig.ini extracted and loopback bootstrap built", config.Length > 0 && bin.Length > 0);
}
string launchKey = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray());
BinaryConfig.ParseResult keyed = BinaryConfig.Parse(BinaryConfig.BuildBootstrap(config, loopback, loopback, launchKey));
Check("launch key replaces the client secret in all three layers",
    keyed.Values.Where(v => v is { Branch: BinaryConfig.ConnectionBranch, Section: BinaryConfig.ConnectionSection, Key: BinaryConfig.ClientSecretKey }).Select(v => v.Text).ToList() is [_, _, _] secrets
    && secrets.All(text => text == launchKey));
CheckSrpKnownAnswer();
foreach ((string? text, string? host, int port) in new[] { ("", "127.0.0.1", ServerProfile.DefaultPort), ("192.0.2.24", "192.0.2.24", ServerProfile.DefaultPort),
             ("play.example.com:7000", "play.example.com", 7000), ("http://198.51.100.5:18081/", "198.51.100.5", 18081), ("[::1]:9000", "::1", 9000) })
{
    Check($"address '{text}' -> {host}:{port}", ServerProfile.ParseAddress(text) == (host, port));
}

foreach (string bad in new[] { "https://example.invalid", "example.invalid/path", "user@host" })
{
    bool rejected = false;
    try
    { ServerProfile.ParseAddress(bad); }
    catch (FormatException) { rejected = true; }
    Check($"address '{bad}' rejected", rejected);
}

CheckProfileStore();
CheckWinGdk();
Console.WriteLine("all checks passed");
return;

static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

static PakArchive OpenPak(string path, ArchiveKeys keys)
{
    try
    {
        return new PakArchive(path, keys);
    }
    catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException)
    {
        Fail($"The archive keys do not open the game files ({e.Message}).");
        throw;
    }
}

static ArchiveKeys ReadKeys(string path)
{
    try
    {
        return ArchiveKeys.ParseFile(File.ReadAllText(path));
    }
    catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
    {
        Fail($"Cannot read the archive keys: {e.Message}");
        throw;
    }
}

// Known answer from the ARES-Host implementation: name "Alice", password "correct horse", salt
// bytes 0..31, 1000 iterations, client secret 0x1234567, server secret 0x7654321.
static void CheckSrpKnownAnswer()
{
    byte[] salt = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
    byte[] serverPublic = Convert.FromBase64String(
        "dNkH5GPWHyCSmgMcK0f2RNEUYsVCrUBRgX7HBtDj69oAH9aZRoVDd4sWindjwHCvRRj8JmRaC9fKaQHvi1R2JGuIwRK5A+afSeZ5pgmP/WJzI17ot7aaP7YpeN0PO5Ld" +
        "0csNndiY6+fPuH7GHIdGpLhdhUCXwRpu0Rf1W4m9UUoubJRljt1GQqAGofRaDVkZ28dWw5L3DBUVlGid8fpr1opxEquZfggm5C5gterA6XSd+3Ygc5GAp2M8B4KI4jSm" +
        "vPK3SK/WelwITCMi1/G8TBTH3mekeNpQTX5zfNKiT1Cwvzv0DuuWeooqAbmMvh6v+F2OXgpwAylZfYQeyzqhfw==");
    Check("SRP verifier matches ARES-Host", Sha256(SrpClient.Verifier("correct horse", salt, 1000))
        == "df79ae64ccc2bd988440948a5aaf011b27adc686990e276dbd204db534a2227b");
    (byte[] proof, byte[] serverProof) = new SrpClient(0x1234567).Prove("Alice", "correct horse", salt, 1000, serverPublic);
    Check("SRP client proof matches ARES-Host", Convert.ToHexStringLower(proof) == "90eb863b8091ef1feb92d3f15c942f463fcf61c8d6982bbfabb8dbfe158484d5");
    Check("SRP server proof matches ARES-Host", Convert.ToHexStringLower(serverProof) == "81429913cec81ec0bb009eb63d6ed60406baaa227694449559a0d2c63dfab10c");
    (byte[] savedProof, _) = new SrpClient(0x1234567).Prove("Alice", SrpClient.Stretch("correct horse", salt, 1000), salt, serverPublic);
    Check("SRP proof from a saved key matches", savedProof.SequenceEqual(proof));
}

// Key parsing with dummy keys: pak key bytes 00..1F, container key words 1..8.
static void CheckProfileStore()
{
    string dir = Path.Combine(Path.GetTempPath(), $"ares-launcher-verify-{Guid.NewGuid():N}");
    try
    {
        ProfileStore store = new(new LauncherPaths(dir));
        ServerProfile plain = store.Add("", "192.0.2.24", SettingsMode.Shared);
        ServerProfile named = store.Add(" Friday squad ", "play.example.com:7000", SettingsMode.Shared);
        Check("server without a local name keeps none", plain is { LocalName: null, Id: "192-0-2-24-18080" } && store.Load()[0].LocalName is null);
        Check("local name is trimmed", named.LocalName == "Friday squad");

        store.Reorder([named.Id, plain.Id]);
        Check("reorder is saved", store.Load().Select(p => p.Id).SequenceEqual([named.Id, plain.Id]));

        store.AddPlayTime(plain.Id, TimeSpan.FromMinutes(5));
        store.AddPlayTime(plain.Id, TimeSpan.FromMinutes(7));
        Check("play time adds up", store.Load().Single(p => p.Id == plain.Id).PlayTime == TimeSpan.FromMinutes(12));

        store.SaveSignIn(named, new SavedSignIn("alice", "c2FsdA==", 1000, Convert.ToBase64String(new byte[SrpClient.StretchedBytes])));
        store.Edit(named.Id, "Friday squad", "play.example.com:7000", SettingsMode.Shared);
        Check("edit keeping the address keeps the sign-in", store.LoadSignIn(named) is not null);
        ServerProfile moved = store.Edit(named.Id, "", "198.51.100.5", SettingsMode.Shared);
        Check("edit to a new address forgets the sign-in", store.LoadSignIn(moved) is null && moved is { LocalName: null, Host: "198.51.100.5" });

        store.Update(store.Load().Single(p => p.Id == plain.Id) with { LocalName = plain.Address });
        Check("address stored as name by older launchers reads as no local name", store.Load().Single(p => p.Id == plain.Id).LocalName is null);
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static void CheckWinGdk()
{
    string dir = Path.Combine(Path.GetTempPath(), $"ares-launcher-wingdk-{Guid.NewGuid():N}");
    try
    {
        Directory.CreateDirectory(Path.Combine(dir, "PioneerGame", "Binaries", "WinGDK"));
        Directory.CreateDirectory(Path.Combine(dir, "PioneerGame", "Content", "Paks"));
        File.WriteAllBytes(Path.Combine(dir, GameInstall.WinGdkExecutableRelative), []);
        File.WriteAllBytes(Path.Combine(dir, GameInstall.WinGdkConfigPakRelative), []);
        File.WriteAllBytes(Path.Combine(dir, GameInstall.WinGdkLaunchHelperRelative), []);
        File.WriteAllText(Path.Combine(dir, GameInstall.WinGdkGameConfigRelative),
            """<?xml version="1.0" encoding="utf-8"?><Game configVersion="1"><Identity Name="Embark.arc-raiders" Version="1.2.3.4" /></Game>""");

        Check("WinGDK directory is detected as WinGdk", GameInstall.DetectPlatform(dir) == GamePlatform.WinGdk);
        Check("WinGDK directory is valid", GameInstall.IsValidGameDirectory(dir));
        Check("WinGDK config pak relative path matches", GameInstall.GetConfigPakRelative(dir) == GameInstall.WinGdkConfigPakRelative);
        Check("WinGDK version reads from MicrosoftGame.config", GameInstall.ReadInstalledBuild(dir) == "1.2.3.4");

        File.Delete(Path.Combine(dir, GameInstall.WinGdkGameConfigRelative));
        File.WriteAllText(Path.Combine(dir, GameInstall.WinGdkAppxManifestRelative),
            """<?xml version="1.0" encoding="utf-8"?><Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Identity Name="Embark.arc-raiders" Version="5.6.7.8" /></Package>""");
        Check("WinGDK version falls back to appxmanifest.xml", GameInstall.ReadInstalledBuild(dir) == "5.6.7.8");

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string cfg = Path.Combine(dir, "server.bin");
        string expectedExe = Path.Combine(dir, GameInstall.WinGdkExecutableRelative);
        System.Diagnostics.ProcessStartInfo psi = GameStarter.BuildStartInfo(
            dir, GamePlatform.WinGdk, cfg, new ResolvedGameInstall(dir, null, null, null));
        Check("WinGDK launch runs PioneerGame.exe directly with bootstrap args",
            psi.FileName == expectedExe
            && psi.WorkingDirectory == Path.GetDirectoryName(expectedExe)
            && psi.ArgumentList.SequenceEqual(["-textconfig", $"-IniBootstrap={cfg}"])
            && !psi.UseShellExecute
            && !psi.Environment.ContainsKey("SteamAppId")
            && !psi.Environment.ContainsKey("SteamGameId"));
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static void CheckKeyFormats()
{
    const string PakKey = "0x000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F";
    ArchiveKeys parsed = ArchiveKeys.ParseFile($"# comment\npak-key = {PakKey}\r\ncontainer-key = 0x1, 0x00000002, 3, 4, 5, 6, 7, 8\n");
    Check("keys file parses", parsed.PakKey.SequenceEqual(Enumerable.Range(0, 32).Select(i => (byte)i))
        && parsed.ContainerKey.SequenceEqual([1u, 2u, 3u, 4u, 5u, 6u, 7u, 8u]));
    Check("settings keys parse", ArchiveKeys.Parse(PakKey[2..].ToLowerInvariant(), "[1 2 3 4 5 6 7 8]").ContainerKey[7] == 8);
    foreach ((string pak, string container) in new[] { ("00", "1,2,3,4,5,6,7,8"), (PakKey, "1,2,3"), (PakKey, "1,2,3,4,5,6,7,100000000"), (PakKey[..^1] + "G", "1,2,3,4,5,6,7,8") })
    {
        bool rejected = false;
        try
        { ArchiveKeys.Parse(pak, container); }
        catch (FormatException) { rejected = true; }
        Check($"keys '{pak[..Math.Min(6, pak.Length)]}…' / '{container}' rejected", rejected);
    }
}

[DoesNotReturn]
static void Fail(string message)
{
    Console.Error.WriteLine(message);
    Environment.Exit(1);
}

static void Check(string what, bool ok)
{
    Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
    if (!ok)
    {
        Environment.Exit(1);
    }
}
