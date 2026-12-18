using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Data;

namespace Ares.Launcher.Core.Profiles;

/// <summary>Stores profiles as one JSON file plus a folder per profile (generated config lives there).</summary>
public sealed partial class ProfileStore(LauncherPaths paths)
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _file = Path.Combine(paths.DataDirectory, PlayerData.ProfilesFile);

    private string ProfilesDirectory { get; } = Path.Combine(paths.DataDirectory, "profiles");

    public List<ServerProfile> Load()
    {
        if (!File.Exists(_file))
        {
            return [];
        }

        List<ServerProfile> profiles = JsonSerializer.Deserialize<ProfilesFile>(File.ReadAllText(_file), s_json)?.Servers ?? [];
        // Older launchers stored the address as the name when none was given.
        return [.. profiles.Select(p => p.LocalName is { } name && (name.Trim().Length == 0 || name == $"{p.Host}:{p.Port}") ? p with { LocalName = null } : p)];
    }

    private void Save(List<ServerProfile> profiles)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        PlayerData.Write(_file, JsonSerializer.Serialize(new ProfilesFile { Servers = profiles }, s_json));
    }

    public string DirectoryFor(ServerProfile profile) => Path.Combine(ProfilesDirectory, profile.Id);

    private string SignInFile(ServerProfile profile) => Path.Combine(DirectoryFor(profile), PlayerData.SignInFile);

    /// <summary>The "Remember me" sign-in for this server, or null when there is none or the file is unreadable.</summary>
    public SavedSignIn? LoadSignIn(ServerProfile profile)
    {
        if (!File.Exists(SignInFile(profile)))
        {
            return null;
        }

        try
        {
            SavedSignIn? saved = JsonSerializer.Deserialize<SavedSignIn>(File.ReadAllText(SignInFile(profile)));
            return saved is { Name.Length: > 0, Salt.Length: > 0, Iterations: > 0 }
                && Convert.TryFromBase64String(saved.Key, new byte[SrpClient.StretchedBytes], out int length) && length == SrpClient.StretchedBytes
                ? saved
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Saves the sign-in so this server's Play works without the password (readable by the current user only).</summary>
    public void SaveSignIn(ServerProfile profile, SavedSignIn saved)
    {
        string file = SignInFile(profile);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        File.Delete(temp);
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (StreamWriter writer = new(temp, options))
        {
            writer.Write(JsonSerializer.Serialize(saved));
        }

        File.Move(temp, file, overwrite: true);
    }

    public void ForgetSignIn(ServerProfile profile)
    {
        if (File.Exists(SignInFile(profile)))
        {
            File.Delete(SignInFile(profile));
        }
    }

    public ServerProfile Add(string? localName, string address, SettingsMode settings)
    {
        (string? host, int port) = ServerProfile.ParseAddress(address);
        List<ServerProfile> profiles = Load();
        localName = string.IsNullOrWhiteSpace(localName) ? null : localName.Trim();
        string baseId = NonIdCharacters().Replace((localName ?? $"{host}-{port}").ToLowerInvariant(), "-").Trim('-');
        if (baseId.Length == 0)
        {
            baseId = "server";
        }

        string id = baseId;
        for (int i = 2; profiles.Any(p => p.Id == id); i++)
        {
            id = $"{baseId}-{i}";
        }

        ServerProfile profile = new()
        {
            Id = id,
            LocalName = localName,
            Host = host,
            Port = port,
            Settings = settings,
        };
        profiles.Add(profile);
        Save(profiles);
        Directory.CreateDirectory(DirectoryFor(profile));
        return profile;
    }

    public void Update(ServerProfile profile)
    {
        List<ServerProfile> profiles = Load();
        int index = profiles.FindIndex(p => p.Id == profile.Id);
        if (index < 0)
        {
            throw new KeyNotFoundException(profile.Id);
        }

        profiles[index] = profile;
        Save(profiles);
    }

    /// <summary>Changes the address, local name and settings; a new address forgets the saved sign-in, which belongs to the old server.</summary>
    public ServerProfile Edit(string id, string? localName, string address, SettingsMode settings)
    {
        (string host, int port) = ServerProfile.ParseAddress(address);
        ServerProfile profile = Load().FirstOrDefault(p => p.Id == id) ?? throw new KeyNotFoundException(id);
        if (profile.Host != host || profile.Port != port)
        {
            ForgetSignIn(profile);
        }

        profile = profile with
        {
            LocalName = string.IsNullOrWhiteSpace(localName) ? null : localName.Trim(),
            Host = host,
            Port = port,
            Settings = settings,
        };
        Update(profile);
        return profile;
    }

    /// <summary>Saves the list order given by <paramref name="ids"/>; profiles missing from it keep their place at the end.</summary>
    public void Reorder(IReadOnlyList<string> ids)
    {
        Dictionary<string, int> rank = ids.Select((id, index) => (id, index)).ToDictionary(e => e.id, e => e.index);
        Save([.. Load().OrderBy(p => rank.GetValueOrDefault(p.Id, int.MaxValue))]);
    }

    /// <summary>Adds <paramref name="time"/> to the profile's play time; a removed profile is ignored.</summary>
    public void AddPlayTime(string id, TimeSpan time)
    {
        ServerProfile? profile = Load().FirstOrDefault(p => p.Id == id);
        if (profile is not null && time > TimeSpan.Zero)
        {
            Update(profile with { PlayTime = profile.PlayTime + time });
        }
    }

    /// <summary>Removes the profile and only its own folder; nothing else is touched.</summary>
    public void Remove(string id)
    {
        List<ServerProfile> profiles = Load();
        ServerProfile? profile = profiles.FirstOrDefault(p => p.Id == id);
        if (profile is null)
        {
            return;
        }

        profiles.Remove(profile);
        Save(profiles);
        string dir = DirectoryFor(profile);
        if (Directory.Exists(dir) && Path.GetFullPath(dir).StartsWith(Path.GetFullPath(ProfilesDirectory)))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary><c>profiles.json</c>: the saved servers in list order.</summary>
    private sealed record ProfilesFile
    {
        [JsonPropertyName(DataMigrator.FormatProperty)]
        public int FormatVersion { get; init; } = DataMigrator.ProfilesFormat;

        [JsonPropertyName("servers")]
        public List<ServerProfile> Servers { get; init; } = [];
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonIdCharacters();
}
