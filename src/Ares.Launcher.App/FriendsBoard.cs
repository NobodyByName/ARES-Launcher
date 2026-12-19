using System.Collections.Concurrent;
using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;
using Ares.Launcher.Core.Social;

namespace Ares.Launcher.App;

public enum FriendsState { Loading, Offline, Unsupported, SignedOut, Ready, Failed }

/// <summary>What the Friends page shows for one server: its state, the last list read, and a message for the player.</summary>
public sealed record FriendsView(FriendsState State, FriendList? List = null, string? Message = null)
{
    public static readonly FriendsView Loading = new(FriendsState.Loading);
}

/// <summary>
/// The friends of every saved server, read while the Friends page is open (<see cref="Watch"/>): at once, then every
/// 15 s and after each action. A server is read only when its status says it is online and serves friends.
/// </summary>
public sealed class FriendsBoard : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(15);
    private readonly ProfileStore _store;
    private readonly ServerStatusBoard _statuses;
    private readonly FriendsAccess _access;
    private readonly Notifications _notifications;
    private readonly ConcurrentDictionary<string, FriendsView> _views = new();
    private readonly ConcurrentDictionary<string, ServerState> _seenStates = new();
    private readonly ConcurrentDictionary<string, byte> _reading = new();
    private readonly Lock _lock = new();
    private CancellationTokenSource? _watching;
    private int _watchers;

    public FriendsBoard(ProfileStore store, ServerStatusBoard statuses, FriendsAccess access, Notifications notifications)
    {
        _store = store;
        _statuses = statuses;
        _access = access;
        _notifications = notifications;
        _statuses.Changed += OnStatusesChanged;
    }

    /// <summary>Raised from any thread when a server's friends view changes.</summary>
    public event Action? Changed;

    public FriendsView Of(ServerProfile profile) => _views.GetValueOrDefault(profile.Id, FriendsView.Loading);

    /// <summary>Keeps the lists fresh until the returned handle is disposed.</summary>
    public IDisposable Watch()
    {
        lock (_lock)
        {
            if (_watchers++ > 0)
            {
                return new Watcher(this);
            }

            _watching = new CancellationTokenSource();
            _ = LoopAsync(_watching.Token);
        }

        return new Watcher(this);
    }

    /// <summary>Signs in for friends only and reads the list.</summary>
    /// <exception cref="InvalidOperationException">Sign-in failed; the message is meant for the player.</exception>
    public async Task SignInAsync(ServerProfile profile, SignInDetails details)
    {
        await _access.SignInAsync(profile, details.Account, details.Password, details.Remember);
        await ReadAsync(profile);
    }

    /// <summary>Sends a friend request to <paramref name="name"/> (or accepts theirs), then reads the list again.</summary>
    /// <exception cref="InvalidOperationException">The action failed; the message is meant for the player.</exception>
    public Task<FriendActionResult> RequestAsync(ServerProfile profile, string name) => ActAsync(profile, () => _access.RequestAsync(profile, name));

    /// <summary>Removes <paramref name="name"/> as a friend, or the request between you, then reads the list again.</summary>
    /// <exception cref="InvalidOperationException">The action failed; the message is meant for the player.</exception>
    public Task<FriendActionResult> RemoveAsync(ServerProfile profile, string name) => ActAsync(profile, () => _access.RemoveAsync(profile, name));

    /// <summary>Reads the server's list now, unless a read is already running.</summary>
    public async Task ReadAsync(ServerProfile profile)
    {
        if (!_reading.TryAdd(profile.Id, 0))
        {
            return;
        }

        try
        {
            ServerStatus status = _statuses.Of(profile);
            _seenStates[profile.Id] = status.State;
            FriendsView view = status switch
            {
                { State: ServerState.Offline } => new FriendsView(FriendsState.Offline, Message: status.Error),
                { State: ServerState.Online, Document: { } d } when !d.Supports(ServerStatusDocument.FriendsFeature) => new FriendsView(FriendsState.Unsupported),
                { State: ServerState.Online } => await ListAsync(profile),
                _ => Of(profile),
            };
            Set(profile, view);
        }
        finally
        {
            _reading.TryRemove(profile.Id, out _);
        }
    }

    private async Task<FriendsView> ListAsync(ServerProfile profile)
    {
        try
        {
            return new FriendsView(FriendsState.Ready, await _access.ListAsync(profile));
        }
        catch (FriendsSignInRequiredException e)
        {
            return new FriendsView(FriendsState.SignedOut, Message: e.Message);
        }
        catch (InvalidOperationException e)
        {
            return new FriendsView(FriendsState.Failed, Of(profile).List, e.Message);
        }
    }

    private async Task<FriendActionResult> ActAsync(ServerProfile profile, Func<Task<FriendActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (FriendsSignInRequiredException e)
        {
            Set(profile, new FriendsView(FriendsState.SignedOut, Message: e.Message));
            throw;
        }
        finally
        {
            if (Of(profile).State != FriendsState.SignedOut)
            {
                await ReadAsync(profile);
            }
        }
    }

    private void Set(ServerProfile profile, FriendsView view)
    {
        if (_store.Load().All(p => p.Id != profile.Id))
        {
            return;
        }

        FriendList? before = _views.TryGetValue(profile.Id, out FriendsView? old) ? old.List : null;
        _views[profile.Id] = view;
        if (before is not null && view.List is { } after)
        {
            // Requests the player sent that the other player accepted since the last read.
            foreach (Friend friend in after.Friends.Where(f => before.Outgoing.Any(o => o.Name == f.Name)))
            {
                _notifications.Show($"You and {friend.Name} are now friends.", ToastKind.Ok);
            }
        }

        Changed?.Invoke();
    }

    private Task ReadAllAsync() => Task.WhenAll(_store.Load().Select(ReadAsync));

    // A server that came online, went offline or changed its features is read again at once.
    private void OnStatusesChanged()
    {
        if (Volatile.Read(ref _watchers) == 0)
        {
            return;
        }

        foreach (ServerProfile profile in _store.Load())
        {
            ServerState state = _statuses.Of(profile).State;
            if (state is ServerState.Online or ServerState.Offline && _seenStates.GetValueOrDefault(profile.Id) != state)
            {
                _ = ReadAsync(profile);
            }
        }
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await ReadAllAsync();
            try
            {
                await Task.Delay(s_interval, stop);
            }
            catch (OperationCanceledException)
            {
                // The Friends page closed.
            }
        }
    }

    private void Unwatch()
    {
        lock (_lock)
        {
            if (--_watchers > 0)
            {
                return;
            }

            _watching?.Cancel();
            _watching?.Dispose();
            _watching = null;
        }
    }

    public void Dispose()
    {
        _statuses.Changed -= OnStatusesChanged;
        lock (_lock)
        {
            _watching?.Cancel();
        }
    }

    private sealed class Watcher(FriendsBoard board) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                board.Unwatch();
            }
        }
    }
}
