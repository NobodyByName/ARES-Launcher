using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// A downloaded, checked and unpacked update waiting to be installed (<c>updates/staged.json</c>). Written and read by
/// the same launcher version; <see cref="Program"/> is the new version's own installer.
/// </summary>
public sealed record StagedUpdate(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("minimumVersion")] string? MinimumVersion,
    [property: JsonPropertyName("package")] string Package,
    [property: JsonPropertyName("program")] string Program)
{
    private static string FileOf(LauncherPaths paths) => Path.Combine(paths.UpdatesDirectory, "staged.json");

    /// <summary>The staged update, or null when there is none or its program is gone.</summary>
    public static StagedUpdate? Load(LauncherPaths paths) =>
        UpdateStateFiles.Read<StagedUpdate>(FileOf(paths)) is { } staged && File.Exists(staged.Program) ? staged : null;

    public void Save(LauncherPaths paths) => UpdateStateFiles.Write(FileOf(paths), this);

    public static void Clear(LauncherPaths paths) => UpdateStateFiles.Delete(FileOf(paths));
}

/// <summary>How the last installation went (<c>updates/result.json</c>), for the launcher and the upgrade test.</summary>
public sealed record UpdateResult(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("message")] string Message)
{
    public static string FileOf(LauncherPaths paths) => Path.Combine(paths.UpdatesDirectory, "result.json");

    public static UpdateResult? Load(LauncherPaths paths) => UpdateStateFiles.Read<UpdateResult>(FileOf(paths));

    public void Save(LauncherPaths paths) => UpdateStateFiles.Write(FileOf(paths), this);
}

/// <summary>Versions whose installation failed for good (<c>updates/failed.json</c>); they are not offered again.</summary>
public static class FailedUpdates
{
    private static string FileOf(LauncherPaths paths) => Path.Combine(paths.UpdatesDirectory, "failed.json");

    public static IReadOnlySet<ReleaseVersion> Load(LauncherPaths paths) =>
        (UpdateStateFiles.Read<List<string>>(FileOf(paths)) ?? [])
            .Select(static v => (Ok: ReleaseVersion.TryParse(v, out ReleaseVersion version), Version: version))
            .Where(static v => v.Ok)
            .Select(static v => v.Version)
            .ToHashSet();

    public static void Add(LauncherPaths paths, string version) =>
        UpdateStateFiles.Write(FileOf(paths), Load(paths).Select(static v => v.ToString()).Append(version).Distinct().Order().ToList());
}

internal static class UpdateStateFiles
{
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    public static T? Read<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), s_json) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Write<T>(string file, T value) => AtomicFile.WriteAllText(file, JsonSerializer.Serialize(value, s_json));

    public static void Delete(string file)
    {
        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }
}
