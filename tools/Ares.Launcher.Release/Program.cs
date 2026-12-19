using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Release;

/// <summary>
/// Release helpers for the packaging script and the release workflow:
/// <c>install-manifest &lt;folder&gt; &lt;version&gt; &lt;package key&gt;</c> writes a package's install manifest,
/// <c>update-json &lt;folder&gt; &lt;version&gt; [&lt;minimum version&gt;]</c> writes <c>update.json</c> for the packages in a folder,
/// <c>zip</c> (see <see cref="ReleaseZip"/>) makes a reproducible zip, and <c>upgrade-test</c> (see <see cref="UpgradeTest"/>)
/// updates an installed package from a release folder.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["install-manifest", { } folder, { } version, { } package] => WriteInstallManifest(folder, version, package),
                ["update-json", { } folder, { } version] => WriteUpdateJson(folder, version, null),
                ["update-json", { } folder, { } version, { } minimum] => WriteUpdateJson(folder, version, minimum),
                ["zip", { } folder, { } name, { } output, { } unixTime] => ReleaseZip.Run(folder, name, output, unixTime),
                ["upgrade-test", .. { } rest] => UpgradeTest.Run(rest),
                _ => Usage(),
            };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    private static int WriteInstallManifest(string folder, string version, string package)
    {
        if (package is not (PackageKeys.LinuxArchive or PackageKeys.LinuxAppImage or PackageKeys.Windows))
        {
            throw new ArgumentException($"Unknown package key {package}.");
        }

        InstallManifest manifest = InstallManifest.Create(folder, version, package);
        manifest.Write(folder);
        Console.WriteLine($"{InstallManifest.FileName}: {manifest.Files.Count} files.");
        return 0;
    }

    private static int WriteUpdateJson(string folder, string version, string? minimum)
    {
        if (!ReleaseVersion.TryParse(version, out _) || (minimum is not null && !ReleaseVersion.TryParse(minimum, out _)))
        {
            throw new ArgumentException("Versions are YYYYMMDDNN.");
        }

        Dictionary<string, UpdatePackage> packages = [];
        foreach ((string key, string asset, string kind, string entry) in ReleaseAssets.For(version))
        {
            string file = Path.Combine(folder, asset);
            if (File.Exists(file))
            {
                packages[key] = new UpdatePackage
                {
                    Asset = asset,
                    Sha256 = FileHash.Sha256(file),
                    Size = new FileInfo(file).Length,
                    Kind = kind,
                    Entry = entry,
                };
            }
        }

        if (packages.Count == 0)
        {
            throw new InvalidDataException($"No release packages for {version} in {folder}.");
        }

        UpdateManifest manifest = new()
        {
            Format = UpdateManifest.SupportedFormat,
            Version = version,
            MinimumVersion = minimum,
            Packages = packages,
        };
        File.WriteAllText(Path.Combine(folder, UpdateManifest.FileName), manifest.ToJson() + "\n");
        Console.WriteLine($"{UpdateManifest.FileName}: {string.Join(", ", packages.Keys)}{(minimum is null ? "" : $", minimum {minimum}")}.");
        return 0;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            usage: install-manifest <folder> <version> <package key>
                   update-json <folder> <version> [<minimum version>]
                   zip <folder> <name> <output> <unix time>
                   upgrade-test --old <package> --feed <release folder> --expect <version> --work <folder>
            """);
        return 2;
    }
}

/// <summary>The release package file names <c>tools/package.sh</c> produces, by package key.</summary>
internal static class ReleaseAssets
{
    public const string AppImage = "ARES-Launcher-x86_64.AppImage";

    public static IEnumerable<(string Key, string Asset, string Kind, string Entry)> For(string version) =>
    [
        (PackageKeys.LinuxArchive, $"ARES-Launcher-{version}-linux-x64.tar.gz", PackageKinds.TarGz, "ARES-Launcher/ARES-Launcher"),
        (PackageKeys.LinuxAppImage, AppImage, PackageKinds.AppImage, ""),
        (PackageKeys.Windows, $"ARES-Launcher-{version}-win-x64.zip", PackageKinds.Zip, "ARES-Launcher/ARES-Launcher.exe"),
    ];
}
