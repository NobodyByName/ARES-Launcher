using System.Formats.Tar;
using System.IO.Compression;
using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Core.Tests;

public sealed class UpdateFinderTests : IDisposable
{
    private static readonly ReleaseVersion s_current = Version("2026120101");
    private readonly TemporaryFolder _feed = new();
    private readonly TemporaryFolder _data = new();

    public void Dispose()
    {
        _feed.Dispose();
        _data.Dispose();
    }

    [Fact]
    public async Task Picks_the_newest_readable_release_with_this_package()
    {
        AddRelease("2026120201");
        AddRelease("2026120301");
        AddRelease("2026120401", packageKey: PackageKeys.Windows);
        AddRelease("2026120501", format: UpdateManifest.SupportedFormat + 1);
        AddRelease("2026113001");

        AvailableUpdate? update = await FindAsync();

        Assert.Equal("2026120301", update?.Version.ToString());
    }

    [Fact]
    public async Task Skips_pre_releases_when_asked_and_failed_versions()
    {
        AddRelease("2026120201");
        AddRelease("2026120301", prerelease: true);
        AddRelease("2026120401");

        Assert.Equal("2026120301", (await FindAsync(skip: [Version("2026120401")]))?.Version.ToString());
        Assert.Equal("2026120201", (await FindAsync(prereleases: false, skip: [Version("2026120401")]))?.Version.ToString());
    }

    [Fact]
    public async Task Finds_nothing_when_up_to_date()
    {
        AddRelease("2026120101");
        Assert.Null(await FindAsync());
    }

    [Fact]
    public async Task Reads_the_minimum_version()
    {
        AddRelease("2026120201", minimum: "2026120201");
        AvailableUpdate update = (await FindAsync())!;
        Assert.True(update.Minimum > s_current);
    }

    [Fact]
    public async Task Stages_a_checked_package_and_records_it()
    {
        AddRelease("2026120201", minimum: "2026120201");
        LauncherPaths paths = new(_data.Path);

        StagedUpdate staged = await UpdateStager.StageAsync(new FolderReleaseFeed(_feed.Path), (await FindAsync())!, paths, CancellationToken.None);

        Assert.Equal("2026120201", staged.Version);
        Assert.Equal("2026120201", staged.MinimumVersion);
        Assert.Equal("new program", await File.ReadAllTextAsync(staged.Program, TestContext.Current.CancellationToken));
        Assert.Equal(staged, StagedUpdate.Load(paths));
    }

    [Fact]
    public async Task Refuses_a_package_that_does_not_match_its_hash()
    {
        string release = AddRelease("2026120201");
        await File.AppendAllTextAsync(Path.Combine(release, "ARES-Launcher-2026120201-linux-x64.tar.gz"), "x", TestContext.Current.CancellationToken);
        LauncherPaths paths = new(_data.Path);
        AvailableUpdate update = (await FindAsync())!;

        await Assert.ThrowsAsync<InvalidDataException>(() => UpdateStager.StageAsync(new FolderReleaseFeed(_feed.Path), update, paths, CancellationToken.None));
        Assert.Null(StagedUpdate.Load(paths));
    }

    private Task<AvailableUpdate?> FindAsync(bool prereleases = true, HashSet<ReleaseVersion>? skip = null) =>
        UpdateFinder.FindAsync(new FolderReleaseFeed(_feed.Path), s_current, PackageKeys.LinuxArchive, prereleases, skip ?? [], CancellationToken.None);

    private static ReleaseVersion Version(string text) => ReleaseVersion.TryParse(text, out ReleaseVersion v) ? v : throw new ArgumentException(text);

    /// <summary>A release folder with a tar.gz package holding <c>ARES-Launcher/ARES-Launcher</c>.</summary>
    private string AddRelease(string version, string packageKey = PackageKeys.LinuxArchive, int format = UpdateManifest.SupportedFormat,
        string? minimum = null, bool prerelease = false)
    {
        string release = Path.Combine(_feed.Path, version);
        string content = Path.Combine(_feed.Path, "content-" + version);
        Directory.CreateDirectory(Path.Combine(content, "ARES-Launcher"));
        File.WriteAllText(Path.Combine(content, "ARES-Launcher", "ARES-Launcher"), "new program");
        Directory.CreateDirectory(release);
        string asset = $"ARES-Launcher-{version}-linux-x64.tar.gz";
        string package = Path.Combine(release, asset);
        using (FileStream file = File.Create(package))
        using (GZipStream gzip = new(file, CompressionLevel.Fastest))
        {
            TarFile.CreateFromDirectory(content, gzip, includeBaseDirectory: false);
        }

        Directory.Delete(content, recursive: true);
        UpdateManifest manifest = new()
        {
            Format = format,
            Version = version,
            MinimumVersion = minimum,
            Packages = new Dictionary<string, UpdatePackage>
            {
                [packageKey] = new()
                {
                    Asset = asset,
                    Sha256 = FileHash.Sha256(package),
                    Size = new FileInfo(package).Length,
                    Kind = PackageKinds.TarGz,
                    Entry = "ARES-Launcher/ARES-Launcher",
                },
            },
        };
        File.WriteAllText(Path.Combine(release, UpdateManifest.FileName), manifest.ToJson());
        if (prerelease)
        {
            File.WriteAllText(Path.Combine(release, "prerelease"), "");
        }

        return release;
    }
}
