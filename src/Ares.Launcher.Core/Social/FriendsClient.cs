using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Social;

/// <summary>A player in a friends list: the account name and whether their game is connected.</summary>
public sealed record Friend(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("online")] bool Online);

/// <summary>Reply of <c>GET /ares/v1/friends</c>: friends (online first) and pending requests to and from the account.</summary>
public sealed record FriendList(
    [property: JsonPropertyName("friends")] IReadOnlyList<Friend> Friends,
    [property: JsonPropertyName("incoming")] IReadOnlyList<Friend> Incoming,
    [property: JsonPropertyName("outgoing")] IReadOnlyList<Friend> Outgoing);

/// <summary>What a friend request or removal did.</summary>
public enum FriendActionResult { Unknown, Requested, Accepted, AlreadyRequested, AlreadyFriends, Removed, NotFriends }

/// <summary>The server refused the launcher token: it expired, the server restarted with a new key, or the account was banned.</summary>
public sealed class FriendsUnauthorizedException() : InvalidOperationException("The server ended your sign-in.");

/// <summary>The server's friends endpoints (protocol 1), called with a launcher token.</summary>
public sealed class FriendsClient : IDisposable
{
    private const string ListPath = "/ares/v1/friends";
    private const string RequestPath = "/ares/v1/friends/request";
    private const string RemovePath = "/ares/v1/friends/remove";

    private readonly HttpClient _http;

    public FriendsClient()
        : this(new HttpClientHandler())
    {
    }

    internal FriendsClient(HttpMessageHandler handler)
    {
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1 << 20 };
    }

    /// <summary>The account's friends and pending requests.</summary>
    /// <exception cref="FriendsUnauthorizedException">The token was refused.</exception>
    /// <exception cref="InvalidOperationException">The list could not be read; the message is meant for the player.</exception>
    public async Task<FriendList> ListAsync(ServerProfile profile, string token, CancellationToken cancel = default)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, profile.Origin + ListPath);
        using HttpResponseMessage response = await SendAsync(request, token, null, cancel);
        return await ReadAsync(() => response.Content.ReadFromJsonAsync<FriendList>(cancel))
            ?? throw new InvalidOperationException("The server sent an invalid friends list.");
    }

    /// <summary>Sends a friend request to <paramref name="name"/>, or accepts the one they sent.</summary>
    public Task<FriendActionResult> RequestAsync(ServerProfile profile, string token, string name, CancellationToken cancel = default) =>
        ActAsync(profile.Origin + RequestPath, token, name, cancel);

    /// <summary>Ends the friendship with <paramref name="name"/>, or the pending request between you in either direction.</summary>
    public Task<FriendActionResult> RemoveAsync(ServerProfile profile, string token, string name, CancellationToken cancel = default) =>
        ActAsync(profile.Origin + RemovePath, token, name, cancel);

    private async Task<FriendActionResult> ActAsync(string url, string token, string name, CancellationToken cancel)
    {
        name = name.Trim();
        using HttpRequestMessage request = new(HttpMethod.Post, url);
        request.Content = JsonContent.Create(new { name });
        using HttpResponseMessage response = await SendAsync(request, token, name, cancel);
        return (await ReadAsync(() => response.Content.ReadFromJsonAsync<ActionReply>(cancel)))?.Result switch
        {
            "requested" => FriendActionResult.Requested,
            "accepted" => FriendActionResult.Accepted,
            "already_requested" => FriendActionResult.AlreadyRequested,
            "already_friends" => FriendActionResult.AlreadyFriends,
            "removed" => FriendActionResult.Removed,
            "not_friends" => FriendActionResult.NotFriends,
            _ => FriendActionResult.Unknown,
        };
    }

    // Sends the request with the token; returns the reply when it is 200 OK.
    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string token, string? name, CancellationToken cancel)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancel);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException("Could not reach the server.", e);
        }

        if (response.StatusCode == HttpStatusCode.OK)
        {
            return response;
        }

        using (response)
        {
            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => new FriendsUnauthorizedException(),
                HttpStatusCode.NotFound when name is not null => new InvalidOperationException($"There is no account named {name} on this server."),
                HttpStatusCode.NotFound or HttpStatusCode.NotImplemented => new InvalidOperationException("This server does not support friends in the launcher."),
                HttpStatusCode.Forbidden => new InvalidOperationException($"You can't add {name} as a friend."),
                HttpStatusCode.BadRequest => new InvalidOperationException("You can't add yourself as a friend."),
                _ => new InvalidOperationException($"The server answered HTTP {(int)response.StatusCode}."),
            };
        }
    }

    private static async Task<T?> ReadAsync<T>(Func<Task<T?>> read)
    {
        try
        {
            return await read();
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException("The server sent an invalid friends reply.", e);
        }
    }

    public void Dispose() => _http.Dispose();

    private sealed record ActionReply([property: JsonPropertyName("result")] string? Result);
}
