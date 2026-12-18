using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ares.Launcher.Core.Data;

/// <summary>
/// Brings player data files of any older format to the current one. Each file kind has a list of steps, step
/// <c>n</c> turning format <c>n</c> into <c>n + 1</c>; steps are never removed, so data from any earlier release still
/// migrates. Format 0 is the data of releases before data formats were versioned.
/// </summary>
public static class DataMigrator
{
    public const string FormatProperty = "formatVersion";

    private static readonly JsonSerializerOptions s_indented = new() { WriteIndented = true };

    private static readonly Func<JsonNode, JsonNode>[] s_profiles =
    [
        // 0 → 1: the server list was a bare array.
        static node => new JsonObject { [FormatProperty] = 1, ["servers"] = node.DeepClone() },
    ];

    private static readonly Func<JsonNode, JsonNode>[] s_settings = [AddFormat(1)];

    private static readonly Func<JsonNode, JsonNode>[] s_signIn = [AddFormat(1)];

    public static int ProfilesFormat => s_profiles.Length;
    public static int SettingsFormat => s_settings.Length;
    public static int SignInFormat => s_signIn.Length;

    /// <summary>Whether any readable player data file in <paramref name="directory"/> is in an older format.</summary>
    public static bool NeedsMigration(string directory) =>
        PlayerData.Files(directory).Any(file => TryRead(directory, file) is { } node && FormatOf(node) < StepsFor(file).Length);

    /// <summary>
    /// Migrates every player data file in <paramref name="directory"/> in place and returns the ones it changed.
    /// Throws <see cref="InvalidDataException"/> for a file it cannot read or one in a newer format than it knows.
    /// </summary>
    public static IReadOnlyList<string> Migrate(string directory)
    {
        List<string> changed = [];
        foreach (string file in PlayerData.Files(directory).ToList())
        {
            JsonNode node = Read(directory, file);
            Func<JsonNode, JsonNode>[] steps = StepsFor(file);
            int format = FormatOf(node);
            if (format > steps.Length)
            {
                throw new InvalidDataException($"{file} has data format {format}, newer than this launcher's {steps.Length}.");
            }

            if (format == steps.Length)
            {
                continue;
            }

            for (; format < steps.Length; format++)
            {
                node = steps[format](node);
                if (FormatOf(node) != format + 1)
                {
                    throw new InvalidDataException($"{file}: the step from format {format} did not produce format {format + 1}.");
                }
            }

            PlayerData.Write(Path.Combine(directory, file), node.ToJsonString(s_indented));
            changed.Add(file);
        }

        return changed;
    }

    /// <summary>The data format of a file's JSON: its <c>formatVersion</c>, or 0 when it has none.</summary>
    public static int FormatOf(JsonNode node) =>
        node is JsonObject obj && obj.TryGetPropertyValue(FormatProperty, out JsonNode? value) && value is JsonValue v && v.TryGetValue(out int format)
            ? format
            : 0;

    private static Func<JsonNode, JsonNode>[] StepsFor(string file) => Path.GetFileName(file) switch
    {
        PlayerData.ProfilesFile => s_profiles,
        PlayerData.SettingsFile => s_settings,
        _ => s_signIn,
    };

    private static JsonNode Read(string directory, string file)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(Path.Combine(directory, file))) ?? throw new InvalidDataException($"{file} is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{file} is not valid JSON: {e.Message}", e);
        }
    }

    private static JsonNode? TryRead(string directory, string file)
    {
        try
        {
            return Read(directory, file);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A step that only stamps the format: the file's shape did not change.</summary>
    private static Func<JsonNode, JsonNode> AddFormat(int format) => node =>
    {
        JsonObject copy = node.DeepClone() as JsonObject ?? throw new InvalidDataException("Expected a JSON object.");
        copy[FormatProperty] = format;
        return copy;
    };
}
