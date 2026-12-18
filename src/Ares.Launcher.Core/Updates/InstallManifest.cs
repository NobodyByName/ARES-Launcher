using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// <c>install-manifest.json</c>, next to the launcher in every release package: the package it came from and every file
/// it installed. Updates delete only files an install manifest lists, never anything else in the folder.
/// </summary>
public sealed record InstallManifest
{
    public const string FileName = "install-manifest.json";

    public const int SupportedFormat = 1;

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    [JsonPropertyName("format")]
    public int Format { get; init; } = SupportedFormat;

    [JsonPropertyName("version")]
    public string Version { get; init; } = "";

    /// <summary>The <see cref="PackageKeys">package key</see> of the release package this install came from.</summary>
    [JsonPropertyName("package")]
    public string Package { get; init; } = "";

    /// <summary>Every installed file except this manifest, sorted by path.</summary>
    [JsonPropertyName("files")]
    public List<InstalledFile> Files { get; init; } = [];

    /// <summary>Lists every file under <paramref name="directory"/> (except a manifest already there).</summary>
    public static InstallManifest Create(string directory, string version, string package) => new()
    {
        Version = version,
        Package = package,
        Files =
        [
            .. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
                .Where(static path => path != FileName)
                .Order(StringComparer.Ordinal)
                .Select(path => new InstalledFile(path, FileHash.Sha256(Path.Combine(directory, path)), new FileInfo(Path.Combine(directory, path)).Length)),
        ],
    };

    /// <summary>The manifest in <paramref name="directory"/>, or null when there is none or it cannot be read.</summary>
    public static InstallManifest? Load(string directory)
    {
        string file = Path.Combine(directory, FileName);
        try
        {
            return File.Exists(file) && JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(file), s_json) is { Format: SupportedFormat } manifest
                && manifest.Files.All(static f => IsSafeRelativePath(f.Path))
                ? manifest
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, s_json);

    public void Write(string directory) => File.WriteAllText(Path.Combine(directory, FileName), ToJson());

    /// <summary>What differs between <paramref name="directory"/> and this manifest: missing or changed files.</summary>
    public IEnumerable<string> Differences(string directory)
    {
        foreach (InstalledFile file in Files)
        {
            string path = Path.Combine(directory, file.Path);
            if (!File.Exists(path))
            {
                yield return $"missing {file.Path}";
            }
            else if (new FileInfo(path).Length != file.Size || FileHash.Sha256(path) != file.Sha256)
            {
                yield return $"changed {file.Path}";
            }
        }
    }

    /// <summary>A relative path with <c>/</c> separators that stays inside its folder.</summary>
    internal static bool IsSafeRelativePath(string path) =>
        path.Length > 0 && !Path.IsPathRooted(path) && !path.Contains('\\') && !path.Contains(':')
        && path.Split('/').All(static part => part is { Length: > 0 } and not "." and not "..");
}

/// <summary>One installed file: path relative to the install folder (with <c>/</c>), SHA-256 and size.</summary>
public sealed record InstalledFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size")] long Size);

/// <summary>SHA-256 of files, lowercase hexadecimal.</summary>
public static class FileHash
{
    public static string Sha256(string file)
    {
        using FileStream stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
