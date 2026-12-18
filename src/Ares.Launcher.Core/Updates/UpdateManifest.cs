using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// <c>update.json</c>, published with every release: what an older launcher needs to install it. Every launcher reads
/// this file, so its fields are only ever added, never renamed or removed. A change older launchers cannot read gets a
/// new <see cref="Format"/>; they then update to the newest release they can read, which updates them further.
/// </summary>
public sealed record UpdateManifest
{
    /// <summary>The file name of the release asset.</summary>
    public const string FileName = "update.json";

    /// <summary>The <see cref="Format"/> this launcher reads.</summary>
    public const int SupportedFormat = 1;

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    [JsonPropertyName("format")]
    public int Format { get; init; }

    [JsonPropertyName("version")]
    public string Version { get; init; } = "";

    /// <summary>Launchers older than this cannot play with current servers or game builds; null when there is no minimum.</summary>
    [JsonPropertyName("minimumVersion")]
    public string? MinimumVersion { get; init; }

    /// <summary>The packages of this release by <see cref="PackageKeys">package key</see>.</summary>
    [JsonPropertyName("packages")]
    public Dictionary<string, UpdatePackage> Packages { get; init; } = [];

    /// <summary>Reads the manifest; null when it is not JSON of this shape.</summary>
    public static UpdateManifest? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<UpdateManifest>(json, s_json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, s_json);
}

/// <summary>One downloadable package of a release.</summary>
public sealed record UpdatePackage
{
    /// <summary>The release asset's file name.</summary>
    [JsonPropertyName("asset")]
    public string Asset { get; init; } = "";

    /// <summary>The asset's SHA-256, lowercase hexadecimal.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; init; } = "";

    [JsonPropertyName("size")]
    public long Size { get; init; }

    /// <summary>How the asset is unpacked: <see cref="PackageKinds"/>.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; init; } = "";

    /// <summary>
    /// The program inside the unpacked archive that installs the update (<c>--apply-update</c>), with <c>/</c> separators;
    /// empty for an AppImage, which is itself the program.
    /// </summary>
    [JsonPropertyName("entry")]
    public string Entry { get; init; } = "";
}

/// <summary>Package keys: which release package an install came from and updates from.</summary>
public static class PackageKeys
{
    public const string LinuxArchive = "linux-x64";
    public const string LinuxAppImage = "linux-x64-appimage";
    public const string Windows = "win-x64";
}

/// <summary>Values of <see cref="UpdatePackage.Kind"/>.</summary>
public static class PackageKinds
{
    public const string TarGz = "tar.gz";
    public const string Zip = "zip";
    public const string AppImage = "appimage";

    public static bool IsKnown(string kind) => kind is TarGz or Zip or AppImage;
}
