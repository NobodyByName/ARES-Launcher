using System.Collections.Concurrent;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Social;

/// <summary>No launcher token and no saved sign-in for the server: the player has to sign in.</summary>
public sealed class FriendsSignInRequiredException(string message = "Sign in to see your friends on this server.") : InvalidOperationException(message);

/// <summary>
/// Signed-in access to each server's friends. Launcher tokens are kept in memory only, one per server; when one is
/// missing, about to expire or refused, the saved sign-in gets a new one (a refused saved sign-in is forgotten).
/// </summary>
public sealed class FriendsAccess(ProfileStore store, SignInClient signIn, FriendsClient client, TimeProvider time)
{
    // A token this close to its end is replaced before use.
    private static readonly TimeSpan s_renewBefore = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, KeptToken> _tokens = new();

    /// <summary>
    /// Signs in to <paramref name="profile"/> for the launcher only (no launch key), then saves or forgets the sign-in
    /// according to <paramref name="remember"/> and stores the account name in the profile, as Play does.
    /// </summary>
    /// <exception cref="SignInRejectedException">The account name or password was refused.</exception>
    /// <exception cref="InvalidOperationException">Sign-in failed; the message is meant for the player.</exception>
    public async Task SignInAsync(ServerProfile profile, string accountName, string password, bool remember, CancellationToken cancel = default)
    {
        SignInResult account = await signIn.SignInAsync(profile, accountName, password, null, SignInPurpose.Launcher, cancel);
        if (remember)
        {
            store.SaveSignIn(profile, account.Saved);
        }
        else
        {
            store.ForgetSignIn(profile);
        }

        store.Update(profile with { AccountName = account.Name });
        Keep(profile, account.LauncherToken!);
    }

    /// <summary>Drops the server's launcher token, for example after the player signed out.</summary>
    public void Forget(ServerProfile profile) => _tokens.TryRemove(profile.Id, out _);

    /// <summary>The account's friends and pending requests.</summary>
    /// <exception cref="FriendsSignInRequiredException">The player has to sign in first.</exception>
    /// <exception cref="InvalidOperationException">The list could not be read; the message is meant for the player.</exception>
    public Task<FriendList> ListAsync(ServerProfile profile, CancellationToken cancel = default) =>
        WithTokenAsync(profile, token => client.ListAsync(profile, token, cancel), cancel);

    /// <summary>Sends a friend request to <paramref name="name"/>, or accepts the one they sent.</summary>
    public Task<FriendActionResult> RequestAsync(ServerProfile profile, string name, CancellationToken cancel = default) =>
        WithTokenAsync(profile, token => client.RequestAsync(profile, token, name, cancel), cancel);

    /// <summary>Ends the friendship with <paramref name="name"/>, or the pending request between you in either direction.</summary>
    public Task<FriendActionResult> RemoveAsync(ServerProfile profile, string name, CancellationToken cancel = default) =>
        WithTokenAsync(profile, token => client.RemoveAsync(profile, token, name, cancel), cancel);

    /// <summary>Keeps <paramref name="token"/> for <paramref name="profile"/>, valid for its lifetime from now.</summary>
    internal string Keep(ServerProfile profile, LauncherToken token)
    {
        _tokens[profile.Id] = new KeptToken(token.Value, time.GetUtcNow() + token.Lifetime);
        return token.Value;
    }

    // Runs the call with the kept token, or a new one from the saved sign-in; a refused kept token is replaced once.
    private async Task<T> WithTokenAsync<T>(ServerProfile profile, Func<string, Task<T>> call, CancellationToken cancel)
    {
        if (!_tokens.TryGetValue(profile.Id, out KeptToken? kept) || kept.ExpiresAt - s_renewBefore <= time.GetUtcNow())
        {
            return await call(await SignInSavedAsync(profile, cancel));
        }

        try
        {
            return await call(kept.Value);
        }
        catch (FriendsUnauthorizedException)
        {
            _tokens.TryRemove(new KeyValuePair<string, KeptToken>(profile.Id, kept));
        }

        return await call(await SignInSavedAsync(profile, cancel));
    }

    private async Task<string> SignInSavedAsync(ServerProfile profile, CancellationToken cancel)
    {
        if (store.LoadSignIn(profile) is not { } saved)
        {
            throw new FriendsSignInRequiredException();
        }

        SignInResult account;
        try
        {
            account = await signIn.SignInAsync(profile, saved.Name, null, saved, SignInPurpose.Launcher, cancel);
        }
        catch (SignInRejectedException)
        {
            store.ForgetSignIn(profile);
            throw new FriendsSignInRequiredException("Your saved sign-in no longer works on this server. Sign in again.");
        }

        return Keep(profile, account.LauncherToken!);
    }

    private sealed record KeptToken(string Value, DateTimeOffset ExpiresAt);
}
