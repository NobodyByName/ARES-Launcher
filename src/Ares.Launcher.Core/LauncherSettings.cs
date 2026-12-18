using System.Text.Json;
using System.Text.Json.Serialization;
using Ares.Launcher.Core.Data;

namespace Ares.Launcher.Core;

/// <summary>User-adjustable launcher settings (auto-detected values when left empty).</summary>
public sealed record LauncherSettings
{
    private static readonly JsonSerializerOptions s_indented = new() { WriteIndented = true };

    [JsonPropertyName(DataMigrator.FormatProperty)]
    public int FormatVersion { get; init; } = DataMigrator.SettingsFormat;

    public string? GameDirectory { get; init; }
    public string? ProtonPath { get; init; }
    public string? SteamDirectory { get; init; }

    /// <summary>Archive pak key; with <see cref="ContainerKey"/>, used instead of the server's keys.</summary>
    public string? PakKey { get; init; }

    /// <summary>Archive container key; with <see cref="PakKey"/>, used instead of the server's keys.</summary>
    public string? ContainerKey { get; init; }

    public static LauncherSettings Load(LauncherPaths paths) =>
        File.Exists(paths.SettingsFile)
            ? JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(paths.SettingsFile)) ?? new LauncherSettings()
            : new LauncherSettings();

    public void Save(LauncherPaths paths)
    {
        Directory.CreateDirectory(paths.DataDirectory);
        PlayerData.Write(paths.SettingsFile, JsonSerializer.Serialize(this with { FormatVersion = DataMigrator.SettingsFormat }, s_indented));
    }
}
