using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Ares.Launcher.Core.Updates;

/// <summary>Downloads, checks and unpacks an update into <c>updates/staging/&lt;version&gt;/</c> for installation later.</summary>
public static class UpdateStager
{
    /// <summary>
    /// Stages <paramref name="update"/> and records it as the staged update. Nothing is recorded unless the download has
    /// the published size and SHA-256 and unpacks with its installer in place; other staged versions are removed.
    /// </summary>
    public static async Task<StagedUpdate> StageAsync(IReleaseFeed feed, AvailableUpdate update, LauncherPaths paths, CancellationToken cancellationToken)
    {
        string staging = Path.Combine(paths.UpdatesDirectory, "staging");
        string directory = Path.Combine(staging, update.Version.ToString());
        StagedUpdate.Clear(paths);
        DeleteDirectory(directory);
        string download = Path.Combine(directory, "download", update.Package.Asset);
        string files = Path.Combine(directory, "files");
        Directory.CreateDirectory(Path.GetDirectoryName(download)!);
        Directory.CreateDirectory(files);

        await DownloadAsync(feed, update, download, cancellationToken);
        string program;
        switch (update.Package.Kind)
        {
            case PackageKinds.TarGz:
                await using (FileStream archive = File.OpenRead(download))
                await using (GZipStream gzip = new(archive, CompressionMode.Decompress))
                {
                    await TarFile.ExtractToDirectoryAsync(gzip, files, overwriteFiles: false, cancellationToken);
                }

                program = Path.Combine(files, update.Package.Entry);
                break;
            case PackageKinds.Zip:
                await ZipFile.ExtractToDirectoryAsync(download, files, overwriteFiles: false, cancellationToken);
                program = Path.Combine(files, update.Package.Entry);
                break;
            default:
                program = Path.Combine(files, update.Package.Asset);
                File.Move(download, program);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(program, File.GetUnixFileMode(program) | UnixFileMode.UserExecute | UnixFileMode.UserRead);
                }

                break;
        }

        DeleteDirectory(Path.Combine(directory, "download"));
        if (!File.Exists(program))
        {
            DeleteDirectory(directory);
            throw new InvalidDataException($"The {update.Version} package has no {update.Package.Entry}.");
        }

        foreach (string other in Directory.EnumerateDirectories(staging).Where(d => Path.GetFileName(d) != update.Version.ToString()))
        {
            DeleteDirectory(other);
        }

        StagedUpdate staged = new(update.Version.ToString(), update.Manifest.MinimumVersion, update.PackageKey, Path.GetFullPath(program));
        staged.Save(paths);
        return staged;
    }

    private static async Task DownloadAsync(IReleaseFeed feed, AvailableUpdate update, string file, CancellationToken cancellationToken)
    {
        string location = update.Release.Assets[update.Package.Asset];
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        await using (Stream source = await feed.OpenAsync(location, cancellationToken))
        await using (FileStream target = new(file, FileMode.CreateNew, FileAccess.Write))
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                size += read;
                if (size > update.Package.Size)
                {
                    throw new InvalidDataException($"{update.Package.Asset} is larger than published.");
                }

                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }

        if (size != update.Package.Size || !string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), update.Package.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file);
            throw new InvalidDataException($"{update.Package.Asset} does not match its published size and SHA-256.");
        }
    }

    internal static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
