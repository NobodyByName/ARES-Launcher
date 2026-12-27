using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Servers;

/// <summary>Public status document served by a private server at <see cref="ServerStatusClient.Path"/>.</summary>
public sealed record ServerStatusDocument
{
    /// <summary>Feature name of the friends endpoints.</summary>
    public const string FriendsFeature = "friends";

    [JsonPropertyName("protocol")] public int Protocol { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("motd")] public string? Motd { get; init; }
    [JsonPropertyName("game_build")] public string? GameBuild { get; init; }
    [JsonPropertyName("raids")] public RaidCounts? Raids { get; init; }
    [JsonPropertyName("players_in_raids")] public int PlayersInRaids { get; init; }
    [JsonPropertyName("matchmaking")] public bool Matchmaking { get; init; }

    /// <summary>The launcher features the server serves, such as <see cref="FriendsFeature"/>; missing on older servers.</summary>
    [JsonPropertyName("features")] public IReadOnlyList<string>? Features { get; init; }

    /// <summary>Self-registration mode advertised by the server (<c>off</c>, <c>invite</c>, or <c>open</c>); missing on older servers.</summary>
    [JsonPropertyName("registration")] public string? Registration { get; init; }

    /// <summary>Normalized registration mode, defaulting to <c>off</c> when missing or unrecognized.</summary>
    public string EffectiveRegistration => Registration?.Trim().ToLowerInvariant() switch
    {
        "invite" => "invite",
        "open" => "open",
        _ => "off",
    };

    public bool Supports(string feature) => Features?.Contains(feature, StringComparer.Ordinal) == true;

    /// <summary>Concurrent raid sessions: a server hosts many independent raids, not one shared world.</summary>
    public sealed record RaidCounts
    {
        [JsonPropertyName("active")] public int Active { get; init; }
        [JsonPropertyName("capacity")] public int Capacity { get; init; }
    }
}

public enum ServerState { Unknown, Checking, Online, Offline }

public sealed record ServerStatus(ServerState State, ServerStatusDocument? Document = null, int? LatencyMs = null, string? Error = null)
{
    public static readonly ServerStatus Unknown = new(ServerState.Unknown);

    /// <summary>True when the server reports a different game build than the installed one.</summary>
    public bool BuildMismatch(string? installedBuild) =>
        State == ServerState.Online && installedBuild is not null && Document?.GameBuild is { Length: > 0 } b && b != installedBuild;
}

/// <summary>Minecraft-style server list ping over the server's public HTTP status endpoint.</summary>
public sealed class ServerStatusClient : IDisposable
{
    public const string Path = "/ares/v1/status";
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(4) };

    public async Task<ServerStatus> PingAsync(ServerProfile profile, CancellationToken cancel = default)
    {
        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            ServerStatusDocument? document = await _http.GetFromJsonAsync<ServerStatusDocument>(profile.Origin + Path, cancel);
            watch.Stop();
            if (document is null || document.Protocol < 1)
            {
                return new ServerStatus(ServerState.Offline, Error: "Not an ARES-Host.");
            }

            return new ServerStatus(ServerState.Online, document, (int)watch.ElapsedMilliseconds);
        }
        catch (HttpRequestException e) when (e.StatusCode is not null)
        {
            return new ServerStatus(ServerState.Offline, Error: $"Server answered {(int)e.StatusCode} (status page not supported).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new ServerStatus(ServerState.Offline, Error: e is TaskCanceledException ? "No answer (timed out)." : "Unreachable.");
        }
    }

    public void Dispose() => _http.Dispose();
}
