using System.Buffers.Binary;
using System.Text;

namespace Ares.Launcher.Core.Config;

/// <summary>
/// Reads the game's compiled config cache (PioneerGame/Config/BinaryConfig.ini) and writes the
/// separate bootstrap file for <c>-textconfig -IniBootstrap=&lt;file&gt;</c>. Only the
/// [EmbarkOnline] connection values and the player's own settings change; every other value is preserved and re-verified.
/// </summary>
public static class BinaryConfig
{
    /// <summary>Config branch (INI file) holding the connection values.</summary>
    public const string ConnectionBranch = "Engine";

    /// <summary>Section holding the connection values.</summary>
    public const string ConnectionSection = "EmbarkOnline";

    /// <summary>Key of the client secret the game presents when it signs in to the backend.</summary>
    public const string ClientSecretKey = "ClientSecret";

    /// <summary>Config branch (INI file) holding what the player sets in the game, such as the video options.</summary>
    private const string UserSettingsBranch = "GameUserSettings";

    /// <summary>The layer the game reads its values from.</summary>
    private const string MemoryLayer = "memory";

    // Unreal's EConfigCacheType: the game writes changed values to their files, or keeps them in memory only.
    private const byte DiskBacked = 0;
    private const byte Temporary = 1;

    private static readonly string[] s_originLayers = [MemoryLayer, "combined", "final"];

    private static readonly string[] s_knownFiles =
        ["Engine", "Game", "Input", "DeviceProfiles", "GameUserSettings", "Scalability", "RuntimeOptions", "InstallBundle", "Hardware", "GameplayTags"];

    /// <summary>The bootstrap reader's fourteen global INI names, appended after the cache.</summary>
    private static readonly string[] s_globals =
        ["", "", "", "", "", "Compat", "Lightmass", "Scalability", "Hardware", "Input", "Game", "GameUserSettings", "RuntimeOptions", "Engine"];

    public sealed record Value(string Branch, string Layer, string Section, string Key, string Text, int Start, int End)
    {
        public bool IsConnection(IReadOnlyDictionary<string, string> replacements) =>
            Branch == ConnectionBranch && Section == ConnectionSection && replacements.ContainsKey(Key);
    }

    public sealed class ParseResult
    {
        public List<Value> Values { get; } = [];
        public int End { get; internal set; }

        /// <summary>Whether the game keeps changed values in memory only.</summary>
        public bool IsTemporary { get; internal set; }

        /// <summary>The file the game keeps the player's settings in; empty for none.</summary>
        public string UserSettingsFile { get; internal set; } = "";

        internal int CacheTypeAt { get; set; }
        internal Span UserSettingsFileAt { get; set; }

        /// <summary>The sections of the player's settings, from their count to the end of the last one.</summary>
        internal Span UserSettingsAt { get; set; }

        /// <summary>The values of each of those sections, from their count to the end of the last one.</summary>
        internal List<(string Name, Span Values)> UserSettings { get; } = [];
    }

    internal readonly record struct Span(int Start, int End);

    public static ParseResult Parse(byte[] data)
    {
        if (data.Length > 8 * 1024 * 1024)
        {
            throw new InvalidDataException("Config archive exceeds the supported size");
        }

        ParseResult result = new();
        Reader r = new(data, result);
        int custom = r.Count();
        for (int i = 0; i < custom; i++)
        {
            r.Branch(r.String());
        }

        foreach (string name in s_knownFiles)
        {
            r.Branch(name);
        }

        r.Boolean();
        r.Boolean();
        result.CacheTypeAt = r.Position;
        byte type = r.Take(1)[0];
        if (type is not (DiskBacked or Temporary))
        {
            throw new InvalidDataException("Unknown config cache type");
        }

        result.IsTemporary = type == Temporary;

        r.String();
        int sets = r.Count();
        for (int i = 0; i < sets; i++)
        {
            r.String();
            int n = r.Count();
            for (int j = 0; j < n; j++)
            {
                r.String();
            }
        }
        if (r.Boolean() != 0)
        {
            int n = r.Count();
            for (int j = 0; j < n; j++)
            {
                r.String();
            }
        }
        result.End = r.Position;
        return result;
    }

    /// <summary>
    /// Builds the bootstrap file with the auth origin set to <paramref name="authOrigin"/> and the API origin set to
    /// <paramref name="apiOrigin"/> (e.g. http://host:port). A <paramref name="clientSecret"/> replaces the client
    /// secret the game presents when it signs in to the backend.
    /// </summary>
    public static byte[] BuildBootstrap(byte[] source, string authOrigin, string apiOrigin, string? clientSecret = null)
    {
        Dictionary<string, string> origins = new()
        {
            ["Endpoint"] = authOrigin.TrimEnd('/'),
            ["OpenApiUrl"] = apiOrigin.TrimEnd('/'),
        };
        if (clientSecret is not null)
        {
            origins[ClientSecretKey] = clientSecret;
        }

        ParseResult parsed = Parse(source);
        if (source.Length - parsed.End != 4 || BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(parsed.End)) != 0)
        {
            throw new InvalidDataException("Unexpected compiled-config trailer");
        }

        List<Value> selected = [.. parsed.Values.Where(v => v.IsConnection(origins))];
        HashSet<(string l, string k)> expected = [.. s_originLayers.SelectMany(l => origins.Keys.Select(k => (l, k)))];
        if (selected.Count != expected.Count || !selected.Select(v => (v.Layer, v.Key)).ToHashSet().SetEquals(expected))
        {
            throw new InvalidDataException("Unexpected connection-key layout in this game version");
        }

        byte[] output = [.. source.AsSpan(0, parsed.End)];
        foreach (Value value in selected.OrderByDescending(v => v.Start))
        {
            byte[] replacement = EncodeString(origins[value.Key]);
            output = [.. output.AsSpan(0, value.Start), .. replacement, .. output.AsSpan(value.End)];
        }

        // Reject any unexpected layout effect; every unrelated value must be unchanged.
        ParseResult check = Parse([.. output, 0, 0, 0, 0]);
        if (check.End != output.Length || check.Values.Count != parsed.Values.Count)
        {
            throw new InvalidDataException("Generated config did not round-trip");
        }

        for (int i = 0; i < parsed.Values.Count; i++)
        {
            (Value old, Value now) = (parsed.Values[i], check.Values[i]);
            if ((old.Branch, old.Layer, old.Section, old.Key) != (now.Branch, now.Layer, now.Section, now.Key))
            {
                throw new InvalidDataException("Generated config changed a configuration key");
            }

            if (now.Text != (old.IsConnection(origins) ? origins[old.Key] : old.Text))
            {
                throw new InvalidDataException("Generated config changed an unrelated value");
            }
        }
        using MemoryStream stream = new();
        stream.Write(output);
        foreach (string name in s_globals)
        {
            stream.Write(EncodeString(name));
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Lets the game keep the player's settings in the game's own file, as it does without a bootstrap file. The game's
    /// config is marked as temporary and names no file for them, so the game would start with its defaults and forget what
    /// the player changes. Only the mark, the file's name and the values of <paramref name="saved"/> change.
    /// </summary>
    /// <param name="bootstrap">The bootstrap file, from <see cref="BuildBootstrap"/>.</param>
    /// <param name="file">Where the game finds the settings file.</param>
    /// <param name="saved">What that file says now; empty when there is none yet.</param>
    public static byte[] KeepUserSettings(byte[] bootstrap, string file, string saved)
    {
        ParseResult parsed = Parse(bootstrap);
        if (!parsed.IsTemporary || parsed.UserSettingsFile.Length > 0)
        {
            throw new InvalidDataException("Unexpected settings layout in this game version");
        }

        List<(Span At, byte[] Bytes)> edits =
        [
            (new Span(parsed.CacheTypeAt, parsed.CacheTypeAt + 1), [DiskBacked]),
            (parsed.UserSettingsFileAt, EncodeString(file)),
        ];
        List<byte> added = [];
        int sections = parsed.UserSettings.Count;
        foreach ((string name, List<(string Key, string Text)> values) in ReadIni(saved))
        {
            if (parsed.UserSettings.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { Name: not null } section)
            {
                added.AddRange([.. EncodeString(name), .. EncodeValues(values), .. EncodeInteger(0)]);
                sections++;
                continue;
            }

            HashSet<string> set = values.Select(v => v.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            IEnumerable<(string, string)> defaults = parsed.Values
                .Where(v => v.Start >= section.Values.Start && v.End <= section.Values.End && !set.Contains(v.Key)).Select(v => (v.Key, v.Text));
            edits.Add((section.Values, EncodeValues([.. defaults, .. values])));
        }

        edits.Add((parsed.UserSettingsAt with { End = parsed.UserSettingsAt.Start + 4 }, EncodeInteger(sections)));
        edits.Add((parsed.UserSettingsAt with { Start = parsed.UserSettingsAt.End }, [.. added]));
        byte[] output = bootstrap;
        foreach ((Span at, byte[] bytes) in edits.OrderByDescending(e => e.At.Start))
        {
            output = [.. output.AsSpan(0, at.Start), .. bytes, .. output.AsSpan(at.End)];
        }

        ParseResult check = Parse(output);
        return check.IsTemporary || check.UserSettingsFile != file || !Others(check).SequenceEqual(Others(parsed))
            ? throw new InvalidDataException("Keeping the settings changed an unrelated value")
            : output;

        static IEnumerable<Value> Others(ParseResult config) => config.Values
            .Where(v => v is not { Branch: UserSettingsBranch, Layer: MemoryLayer }).Select(v => v with { Start = 0, End = 0 });
    }

    /// <summary>The values of each section of an INI file the game saved, in order; a key can come more than once.</summary>
    private static OrderedDictionary<string, List<(string Key, string Text)>> ReadIni(string text)
    {
        OrderedDictionary<string, List<(string, string)>> sections = new(StringComparer.OrdinalIgnoreCase);
        List<(string, string)>? values = null;
        foreach (string line in text.Split('\n', StringSplitOptions.TrimEntries).Where(l => !l.StartsWith(';')))
        {
            int equals = line.IndexOf('=');
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                string name = line[1..^1];
                if (!sections.TryGetValue(name, out values))
                {
                    sections.Add(name, values = []);
                }
            }
            else if (equals > 0)
            {
                values?.Add((line[..equals], line[(equals + 1)..].Trim('"')));
            }
        }

        return sections;
    }

    private static byte[] EncodeValues(List<(string Key, string Text)> values) =>
        [.. EncodeInteger(values.Count), .. values.SelectMany(v => (byte[])[.. EncodeString(v.Key), .. EncodeString(v.Text)])];

    private static byte[] EncodeInteger(int value)
    {
        byte[] result = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(result, value);
        return result;
    }

    /// <summary>A string as Unreal stores it: its length and text, or for more than ASCII its negative length and UTF-16.</summary>
    public static byte[] EncodeString(string text)
    {
        text += "\0";
        return Ascii.IsValid(text)
            ? [.. EncodeInteger(text.Length), .. Encoding.ASCII.GetBytes(text)]
            : [.. EncodeInteger(-text.Length), .. Encoding.Unicode.GetBytes(text)];
    }

    private sealed class Reader(byte[] data, ParseResult result)
    {
        public int Position { get; private set; }

        public byte[] Take(int size)
        {
            if (size < 0 || size > data.Length - Position)
            {
                throw new InvalidDataException($"Config archive bounds at offset {Position}");
            }

            byte[] taken = [.. data.AsSpan(Position, size)];
            Position += size;
            return taken;
        }

        private int Integer() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        public int Count()
        {
            int n = Integer();
            return n is < 0 or > 100000 ? throw new InvalidDataException($"Invalid count at offset {Position - 4}") : n;
        }

        public int Boolean()
        {
            int n = Integer();
            return n is not (0 or 1) ? throw new InvalidDataException($"Invalid boolean at offset {Position - 4}") : n;
        }

        public string String()
        {
            int n = Integer();
            if (n is <= -1000000 or >= 1000000)
            {
                throw new InvalidDataException($"Invalid string size at offset {Position - 4}");
            }

            byte[] raw = Take(Math.Abs(n) * (n < 0 ? 2 : 1));
            if (raw.Length > 0 && (n < 0 ? raw[^1] != 0 || raw[^2] != 0 : raw[^1] != 0))
            {
                throw new InvalidDataException($"Missing string terminator at offset {Position}");
            }

            return (n < 0 ? Encoding.Unicode.GetString(raw) : Encoding.UTF8.GetString(raw)).TrimEnd('\0');
        }

        private void File(string branch, string layer)
        {
            bool userSettings = branch == UserSettingsBranch && layer == MemoryLayer;
            int fileStart = Position;
            int sections = Count();
            for (int s = 0; s < sections; s++)
            {
                string section = String();
                int valuesStart = Position;
                int keys = Count();
                for (int k = 0; k < keys; k++)
                {
                    string key = String();
                    int start = Position;
                    string text = String();
                    result.Values.Add(new Value(branch, layer, section, key, text, start, Position));
                }

                if (userSettings)
                {
                    result.UserSettings.Add((section, new Span(valuesStart, Position)));
                }

                int extra = Count();
                for (int e = 0; e < extra; e++)
                { String(); String(); }
            }

            if (userSettings)
            {
                result.UserSettingsAt = new Span(fileStart, Position);
            }

            Boolean();
            Boolean();
            Boolean();
            String();
            String();
            int groups = Count();
            for (int g = 0; g < groups; g++)
            {
                String();
                int n = Count();
                for (int j = 0; j < n; j++)
                { String(); String(); }
            }
        }

        public void Branch(string name)
        {
            Boolean();
            File(name, MemoryLayer);
            int hierarchy = Count();
            for (int h = 0; h < hierarchy; h++)
            {
                Integer();
                Take(Count()); // UE5.7 hierarchy paths: length-prefixed UTF-8 without a NUL
            }
            Integer(); // hierarchy key generation
            File(name, "combined");
            File(name, "final");
            String();
            int path = Position;
            string file = String();
            if (name == UserSettingsBranch)
            {
                (result.UserSettingsFile, result.UserSettingsFileAt) = (file, new Span(path, Position));
            }
        }
    }
}
