using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Accounts;

/// <summary>What a sign-in is for: starting the game (it gets a launch key) or the launcher's own endpoints only.</summary>
public enum SignInPurpose { Play, Launcher }

/// <summary>A token for the server's launcher endpoints (friends) and how long it stays valid from when it was received.</summary>
public sealed record LauncherToken(string Value, TimeSpan Lifetime);

/// <summary>
/// A successful sign-in: the account name as stored on the server, the launch key for one game start (only for
/// <see cref="SignInPurpose.Play"/>), the launcher token when the server issues one, and the key that can sign in
/// again without the password (see <see cref="SavedSignIn"/>).
/// </summary>
public sealed record SignInResult(string Name, string? LaunchKey, LauncherToken? LauncherToken, SavedSignIn Saved);

/// <summary>The server refused the account name and password, or a saved sign-in no longer works.</summary>
public sealed class SignInRejectedException(string message) : InvalidOperationException(message);

/// <summary>Reply of <c>POST /ares/v1/sign-in/start</c>.</summary>
public sealed record SignInStartResponse
{
    [JsonPropertyName("session")] public string? Session { get; init; }
    [JsonPropertyName("salt")] public string? Salt { get; init; }
    [JsonPropertyName("iterations")] public int Iterations { get; init; }
    [JsonPropertyName("b")] public string? ServerPublic { get; init; }
}

/// <summary>Reply of <c>POST /ares/v1/sign-in/finish</c>.</summary>
public sealed record SignInFinishResponse
{
    [JsonPropertyName("proof")] public string? Proof { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("launch_key")] public string? LaunchKey { get; init; }
    [JsonPropertyName("launcher_token")] public string? LauncherToken { get; init; }
    [JsonPropertyName("launcher_token_expires_in")] public int LauncherTokenExpiresIn { get; init; }
}

/// <summary>Signs in to an ARES-Host account and obtains a launch key or a launcher token (sign-in protocol 1).</summary>
public sealed class SignInClient : IDisposable
{
    private const string StartPath = "/ares/v1/sign-in/start";
    private const string FinishPath = "/ares/v1/sign-in/finish";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 65536 };

    /// <summary>
    /// Signs in with <paramref name="password"/>, or with <paramref name="saved"/> when the password is empty. A sign-in
    /// for <see cref="SignInPurpose.Launcher"/> asks for no launch key and requires a launcher token.
    /// </summary>
    /// <exception cref="SignInRejectedException">The account name, password or saved sign-in was refused.</exception>
    /// <exception cref="InvalidOperationException">Sign-in failed; the message is meant for the player.</exception>
    public async Task<SignInResult> SignInAsync(ServerProfile profile, string name, string? password, SavedSignIn? saved = null,
        SignInPurpose purpose = SignInPurpose.Play, CancellationToken cancel = default)
    {
        name = name.Trim();
        if (string.IsNullOrEmpty(password) && saved?.Matches(name) != true)
        {
            saved = null;
        }

        if (name.Length == 0 || (string.IsNullOrEmpty(password) && saved is null))
        {
            throw new InvalidOperationException("Enter your account name and password.");
        }

        SrpClient srp = new();
        try
        {
            using HttpResponseMessage started = await PostAsync(profile.Origin + StartPath, new { name, a = Convert.ToBase64String(srp.PublicValue) }, cancel);
            SignInStartResponse? challenge = await started.Content.ReadFromJsonAsync<SignInStartResponse>(cancel);
            if (challenge is not { Session: { } session, Salt: { } salt, ServerPublic: { } serverPublic })
            {
                throw new JsonException("Incomplete sign-in challenge");
            }

            byte[] saltBytes = Convert.FromBase64String(salt);
            byte[] stretched;
            if (!string.IsNullOrEmpty(password))
            {
                stretched = await Task.Run(() => SrpClient.Stretch(password, saltBytes, challenge.Iterations), cancel);
            }
            else if (saved!.Salt == salt && saved.Iterations == challenge.Iterations)
            {
                stretched = Convert.FromBase64String(saved.Key);
            }
            else
            {
                throw new SignInRejectedException("Your saved password no longer works on this server. Enter your password.");
            }

            (byte[] proof, byte[] expected) = srp.Prove(name, stretched, saltBytes, Convert.FromBase64String(serverPublic));
            using HttpResponseMessage completed = await PostAsync(profile.Origin + FinishPath,
                new { session, proof = Convert.ToBase64String(proof), purpose = purpose == SignInPurpose.Launcher ? "launcher" : "play" }, cancel);
            SignInFinishResponse? finished = await completed.Content.ReadFromJsonAsync<SignInFinishResponse>(cancel);
            if (finished is not { Proof: { } serverProof, Name: { } accountName }
                || !CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(serverProof), expected))
            {
                throw new InvalidOperationException("The server could not prove it knows your account. Check the server address.");
            }

            LauncherToken? token = finished is { LauncherToken.Length: > 0, LauncherTokenExpiresIn: > 0 }
                ? new LauncherToken(finished.LauncherToken, TimeSpan.FromSeconds(finished.LauncherTokenExpiresIn))
                : null;
            SavedSignIn savedSignIn = new(accountName, salt, challenge.Iterations, Convert.ToBase64String(stretched));
            if (purpose == SignInPurpose.Launcher)
            {
                return token is not null
                    ? new SignInResult(accountName, null, token, savedSignIn)
                    : throw new InvalidOperationException("This server does not support friends in the launcher.");
            }

            return finished.LaunchKey is { Length: 44 } key
                ? new SignInResult(accountName, key, token, savedSignIn)
                : throw new InvalidOperationException("The server sent an invalid launch key.");
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or JsonException)
        {
            throw new InvalidOperationException("The server sent an invalid sign-in reply.", e);
        }
    }

    /// <summary>Posts <paramref name="body"/>; returns the reply when it is 200 OK.</summary>
    private async Task<HttpResponseMessage> PostAsync(string url, object body, CancellationToken cancel)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync(url, body, cancel);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException("Could not reach the server to sign in.", e);
        }

        if (response.StatusCode == HttpStatusCode.OK)
        {
            return response;
        }

        using (response)
        {
            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest => new SignInRejectedException("Wrong account name or password."),
                HttpStatusCode.Forbidden => new InvalidOperationException("This account is banned on this server."),
                HttpStatusCode.NotFound or HttpStatusCode.NotImplemented => new InvalidOperationException("This server does not support account sign-in."),
                _ => new InvalidOperationException($"Sign-in failed (HTTP {(int)response.StatusCode})."),
            };
        }
    }

    public void Dispose() => _http.Dispose();
}
