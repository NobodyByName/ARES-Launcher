using System.Diagnostics;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Game;

/// <summary>A game this launcher started and is watching. <see cref="PreviousPlayTime"/> is the profile's play time before it.</summary>
public sealed record ActiveGame(string ProfileId, string Account, DateTimeOffset Started, TimeSpan PreviousPlayTime);

/// <summary>How the last watched game ended. <see cref="ExitCode"/> is null when the launcher could not read it.</summary>
public sealed record EndedGame(string ProfileId, TimeSpan Duration, int? ExitCode);

/// <summary>
/// Tracks the running game: the one this launcher started (with its play time, saved to its profile every
/// minute and when it closes) or a copy started some other way, which blocks launching a second one.
/// </summary>
public sealed class GameSession : IDisposable
{
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_checkpoint = TimeSpan.FromMinutes(1);

    private readonly ProfileStore _store;
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _stop = new();
    private Process? _process;
    private DateTimeOffset _counted;

    public GameSession(ProfileStore store)
    {
        _store = store;
        ExternalGameRunning = GameProcesses.FindRunning().Count > 0;
        // On the thread pool: the process list scan must not run on the UI thread that resolved this service.
        _ = Task.Run(WatchAsync);
    }

    /// <summary>The game this launcher started, while it runs.</summary>
    public ActiveGame? Active { get; private set; }

    /// <summary>The last game this launcher watched close, until another one starts.</summary>
    public EndedGame? LastEnded { get; private set; }

    /// <summary>True while a copy of the game this launcher did not start is running.</summary>
    public bool ExternalGameRunning { get; private set; }

    /// <summary>True when Play must be refused because a game is already running.</summary>
    public bool Busy => Active is not null || ExternalGameRunning;

    /// <summary>Raised on a background thread when <see cref="Active"/>, <see cref="LastEnded"/> or <see cref="ExternalGameRunning"/> changes.</summary>
    public event Action? Changed;

    /// <summary>Throws when a game is running; checks the process list again instead of trusting the last poll.</summary>
    public void EnsureNotRunning()
    {
        lock (_lock)
        {
            if (Active is not null)
            {
                throw new InvalidOperationException("The game is already running.");
            }
        }

        if (GameProcesses.FindRunning().Count == 0)
        {
            return;
        }

        ExternalGameRunning = true;
        Changed?.Invoke();
        throw new InvalidOperationException("ARC Raiders is already running. Close it before playing on an ARES server.");
    }

    public void Begin(ServerProfile profile, string account, Process process)
    {
        lock (_lock)
        {
            _process = process;
            _counted = DateTimeOffset.UtcNow;
            Active = new ActiveGame(profile.Id, account, _counted, profile.PlayTime);
            LastEnded = null;
            ExternalGameRunning = false;
        }

        Changed?.Invoke();
    }

    /// <summary>Ends the watched game (the process this launcher started and any game process it left running).</summary>
    public void StopGame()
    {
        Process? process;
        lock (_lock)
        {
            process = _process;
        }

        if (process is not null)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        }

        GameProcesses.Kill(GameProcesses.FindRunning());
    }

    private async Task WatchAsync()
    {
        using PeriodicTimer timer = new(s_poll);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                Poll();
            }
        }
        catch (OperationCanceledException)
        {
            // Launcher closing.
        }
    }

    private void Poll()
    {
        bool gameRunning = GameProcesses.FindRunning().Count > 0;
        bool changed;
        lock (_lock)
        {
            if (Active is null)
            {
                changed = ExternalGameRunning != gameRunning;
                ExternalGameRunning = gameRunning;
            }
            else
            {
                // The started process may be a wrapper (Proton), so the game counts as running while either is alive.
                bool wrapperRunning = _process is { HasExited: false };
                DateTimeOffset now = DateTimeOffset.UtcNow;
                if (wrapperRunning || gameRunning)
                {
                    if (now - _counted >= s_checkpoint)
                    {
                        CountPlayTime(now);
                    }

                    return;
                }

                CountPlayTime(now);
                LastEnded = new EndedGame(Active.ProfileId, now - Active.Started, ExitCodeOf(_process));
                _process?.Dispose();
                _process = null;
                Active = null;
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    private void CountPlayTime(DateTimeOffset now)
    {
        _store.AddPlayTime(Active!.ProfileId, now - _counted);
        _counted = now;
    }

    private static int? ExitCodeOf(Process? process)
    {
        try
        {
            return process is { HasExited: true } ? process.ExitCode : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (Active is not null)
            {
                CountPlayTime(DateTimeOffset.UtcNow);
            }
        }

        _stop.Cancel();
        _stop.Dispose();
    }
}
