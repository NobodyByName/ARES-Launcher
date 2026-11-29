using System.Collections.Concurrent;
using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;

namespace Ares.Launcher.App;

/// <summary>
/// The last known status of every saved server, kept for the whole launcher session and refreshed every 15 s, so
/// pages show it at once. A manual <see cref="Refresh"/> checks now and starts the 15 s wait over. A server's name from its answer is saved to its profile for when it is offline.
/// </summary>
public sealed class ServerStatusBoard : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(15);
    private readonly ProfileStore _store;
    private readonly ServerStatusClient _client;
    private readonly ConcurrentDictionary<string, ServerStatus> _status = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private CancellationTokenSource? _wait;
    private int _refreshing;

    public ServerStatusBoard(ProfileStore store, ServerStatusClient client)
    {
        _store = store;
        _client = client;
        _ = LoopAsync();
    }

    /// <summary>Raised from any thread when a status, a saved server name or <see cref="Refreshing"/> changes.</summary>
    public event Action? Changed;

    public bool Refreshing => Volatile.Read(ref _refreshing) == 1;

    public ServerStatus Of(ServerProfile profile) => _status.GetValueOrDefault(profile.Id, ServerStatus.Unknown);

    /// <summary>Drops what is known about a server whose address changed or that was removed, then checks again.</summary>
    public void Forget(string id)
    {
        _status.TryRemove(id, out _);
        Refresh();
    }

    /// <summary>Checks every server now and restarts the interval; ignored while a check is running.</summary>
    public void Refresh()
    {
        lock (_lock)
        {
            _wait?.Cancel();
        }
    }

    /// <summary>Checks every saved server; a refresh already running is not doubled.</summary>
    private async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            List<ServerProfile> profiles = _store.Load();
            foreach (ServerProfile p in profiles)
            {
                _status.TryAdd(p.Id, new ServerStatus(ServerState.Checking));
            }

            Changed?.Invoke();
            await Task.WhenAll(profiles.Select(async p =>
            {
                ServerStatus status = await _client.PingAsync(p, _stop.Token);
                _status[p.Id] = status;
                if (status.Document?.Name is { Length: > 0 } name && name != p.ServerName
                    && _store.Load().FirstOrDefault(q => q.Id == p.Id) is { } stored)
                {
                    _store.Update(stored with { ServerName = name });
                }
            }));
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }

        if (!_stop.IsCancellationRequested)
        {
            Changed?.Invoke();
        }
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            await RefreshAsync();
            CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            lock (_lock)
            {
                _wait = wait;
            }

            try
            {
                await Task.Delay(s_interval, wait.Token);
            }
            catch (OperationCanceledException)
            {
                // Refresh() or the launcher closing; the loop condition tells which.
            }
            finally
            {
                lock (_lock)
                {
                    _wait = null;
                }

                wait.Dispose();
            }
        }
    }

    public void Dispose() => _stop.Cancel();
}
