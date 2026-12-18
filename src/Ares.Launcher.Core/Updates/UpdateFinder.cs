namespace Ares.Launcher.Core.Updates;

/// <summary>A release this launcher can update to.</summary>
public sealed record AvailableUpdate(ReleaseVersion Version, ReleaseEntry Release, UpdateManifest Manifest, string PackageKey, UpdatePackage Package)
{
    /// <summary>The release's minimum launcher version, or null when it has none.</summary>
    public ReleaseVersion? Minimum => ReleaseVersion.TryParse(Manifest.MinimumVersion, out ReleaseVersion minimum) ? minimum : null;
}

/// <summary>Picks the release to update to.</summary>
public static class UpdateFinder
{
    private const int MaxManifestBytes = 1 << 20;

    /// <summary>
    /// The newest release after <paramref name="current"/> whose <c>update.json</c> this launcher reads and that has a
    /// <paramref name="packageKey"/> package, or null. Releases it cannot read are skipped, so after a format change an
    /// older launcher takes the newest release it still reads, and that one updates it further.
    /// </summary>
    public static async Task<AvailableUpdate?> FindAsync(
        IReleaseFeed feed,
        ReleaseVersion current,
        string packageKey,
        bool includePrereleases,
        IReadOnlySet<ReleaseVersion> skip,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReleaseEntry> releases = await feed.ListAsync(cancellationToken);
        IEnumerable<(ReleaseVersion Version, ReleaseEntry Release)> candidates = releases
            .Where(r => includePrereleases || !r.Prerelease)
            .Select(static r => (Ok: ReleaseVersion.TryParse(r.Tag, out ReleaseVersion v), Version: v, Release: r))
            .Where(c => c.Ok && c.Version > current && !skip.Contains(c.Version))
            .OrderByDescending(static c => c.Version)
            .Select(static c => (c.Version, c.Release));
        foreach ((ReleaseVersion version, ReleaseEntry release) in candidates)
        {
            if (!release.Assets.TryGetValue(UpdateManifest.FileName, out string? location))
            {
                continue;
            }

            UpdateManifest? manifest = UpdateManifest.Parse(await ReadTextAsync(feed, location, cancellationToken));
            if (manifest is { Format: UpdateManifest.SupportedFormat } && manifest.Version == release.Tag
                && manifest.Packages.TryGetValue(packageKey, out UpdatePackage? package) && IsUsable(package, release))
            {
                return new AvailableUpdate(version, release, manifest, packageKey, package);
            }
        }

        return null;
    }

    private static bool IsUsable(UpdatePackage package, ReleaseEntry release) =>
        PackageKinds.IsKnown(package.Kind) && release.Assets.ContainsKey(package.Asset) && package is { Size: > 0, Sha256.Length: 64 }
        && (package.Kind == PackageKinds.AppImage || InstallManifest.IsSafeRelativePath(package.Entry));

    private static async Task<string> ReadTextAsync(IReleaseFeed feed, string location, CancellationToken cancellationToken)
    {
        await using Stream stream = await feed.OpenAsync(location, cancellationToken);
        using MemoryStream buffer = new();
        byte[] chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxManifestBytes)
            {
                return "";
            }

            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
