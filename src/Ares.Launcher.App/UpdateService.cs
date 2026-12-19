using System.Text.Json;
using Ares.Launcher.Core;
using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.App;

/// <summary>
/// Keeps a release install up to date: checks for a newer release at start and every few hours, downloads and stages
/// it in the background, and installs it when the launcher closes or on "Restart to update". Never delays a start.
/// </summary>
public sealed class UpdateService(LauncherPaths paths, Notifications notifications) : IDisposable
{
    private static readonly TimeSpan s_interval = TimeSpan.FromHours(4);

    private readonly InstallInfo? _install = InstallInfo.Detect();
    private readonly HttpClient _http = CreateHttpClient();
    private readonly CancellationTokenSource _stop = new();
    private bool _handedOff;

    /// <summary>Raised from any thread when <see cref="Staged"/> or <see cref="Required"/> changes.</summary>
    public event Action? Changed;

    /// <summary>The update waiting to be installed, or null.</summary>
    public StagedUpdate? Staged { get; private set; }

    /// <summary>Whether this launcher is older than the newest release's minimum version: it must update to play.</summary>
    public bool Required { get; private set; }

    /// <summary>Closes the window; set once the window exists.</summary>
    public Action? CloseWindow { get; set; }

    /// <summary>The file to create once the window shows (<c>--health-marker</c>), when an update started this launcher.</summary>
    public string? HealthMarker { get; set; }

    private bool Enabled => _install is not null && LauncherVersion.Release is not null && LauncherVersion.SelfUpdate;

    public static HttpClient CreateHttpClient()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ARES-Launcher/{LauncherVersion.Current}");
        return http;
    }

    /// <summary>The GitHub releases, or the folder in <c>ARES_LAUNCHER_UPDATE_FEED</c> (for tests).</summary>
    public static IReleaseFeed DefaultFeed(HttpClient http) =>
        Environment.GetEnvironmentVariable(FolderReleaseFeed.EnvironmentVariable) is { Length: > 0 } folder
            ? new FolderReleaseFeed(folder)
            : new GitHubReleaseFeed(http);

    public void Start()
    {
        if (!Enabled)
        {
            return;
        }

        ShowLastResult();
        Staged = StagedUpdate.Load(paths);
        if (Staged is not null && (!ReleaseVersion.TryParse(Staged.Version, out ReleaseVersion staged) || staged <= LauncherVersion.Release!.Value))
        {
            StagedUpdate.Clear(paths);
            Staged = null;
        }

        Required = Staged is not null && ReleaseVersion.TryParse(Staged.MinimumVersion, out ReleaseVersion minimum) && LauncherVersion.Release < minimum;
        _ = CheckLoopAsync(_stop.Token);
    }

    /// <summary>Whether "Restart to update" is starting the installer.</summary>
    public bool Restarting { get; private set; }

    /// <summary>Installs the staged update now and starts the launcher again; the window stays open if the installer fails.</summary>
    public async Task RestartToUpdateAsync()
    {
        if (Restarting || Staged is not { } staged || _install is null)
        {
            return;
        }

        Restarting = true;
        Changed?.Invoke();
        string? problem = await InstallerStart.StartAsync(staged, _install, paths, restart: true, InstallerStart.Grace);
        if (problem is null)
        {
            _handedOff = true;
            CloseWindow?.Invoke();
            return;
        }

        Staged = null;
        Restarting = false;
        Changed?.Invoke();
        notifications.Show($"The launcher update to v{staged.Version} failed: {problem} This version was kept.", ToastKind.Error);
    }

    /// <summary>After the window closed: installs the staged update, if any; a failure shows at the next start.</summary>
    public void OnExit()
    {
        if (_handedOff || _install is null || !Enabled || StagedUpdate.Load(paths) is not { } staged)
        {
            return;
        }

        if (InstallerStart.StartAsync(staged, _install, paths, restart: false, InstallerStart.Grace).GetAwaiter().GetResult() is { } problem)
        {
            new UpdateResult(staged.Version, Ok: false, problem).Save(paths);
        }
    }

    /// <summary>The window is showing: tells the installer that started this launcher that it works.</summary>
    public void ReportHealthy()
    {
        if (HealthMarker is not { } marker)
        {
            return;
        }

        HealthMarker = null;
        try
        {
            File.WriteAllText(marker, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The installer then waits out its timeout and keeps this version.
            return;
        }

        _ = ShowResultOnceWrittenAsync(_stop.Token);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _http.Dispose();
    }

    // The installer writes how it went only once it has seen this window, after Start() looked for the result.
    private async Task ShowResultOnceWrittenAsync(CancellationToken cancellationToken)
    {
        try
        {
            for (int i = 0; i < 40 && !File.Exists(UpdateResult.FileOf(paths)); i++)
            {
                await Task.Delay(250, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        ShowLastResult();
    }

    private void ShowLastResult()
    {
        if (UpdateResult.Load(paths) is not { } result)
        {
            return;
        }

        File.Delete(UpdateResult.FileOf(paths));
        switch (result)
        {
            case { Ok: true } when result.Version == LauncherVersion.Current:
                notifications.Show($"Launcher updated to {LauncherVersion.Label}.", ToastKind.Ok);
                break;
            case { Ok: false }:
                notifications.Show($"The launcher update to v{result.Version} failed: {result.Message} This version was kept.", ToastKind.Error);
                break;
        }
    }

    private async Task CheckLoopAsync(CancellationToken cancellationToken)
    {
        IReleaseFeed feed = DefaultFeed(_http);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await CheckAsync(feed, cancellationToken);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
                                          or InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // Offline or a bad download: try again at the next check.
            }

            try
            {
                await Task.Delay(s_interval, cancellationToken);
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }
    }

    private async Task CheckAsync(IReleaseFeed feed, CancellationToken cancellationToken)
    {
        ReleaseVersion current = LauncherVersion.Release!.Value;
        if (_install is null || (!_install.IsAppImage && ArchiveInstaller.HasPendingJournal(_install.Location)))
        {
            return;
        }

        AvailableUpdate? update = await UpdateFinder.FindAsync(feed, current, _install.Package, includePrereleases: true, FailedUpdates.Load(paths), cancellationToken);
        if (update is null)
        {
            return;
        }

        bool required = update.Minimum is { } minimum && current < minimum;
        if (required != Required)
        {
            Required = required;
            Changed?.Invoke();
        }

        if (Staged?.Version == update.Version.ToString())
        {
            return;
        }

        // The top bar shows the ready update; no toast.
        Staged = await UpdateStager.StageAsync(feed, update, paths, cancellationToken);
        Changed?.Invoke();
    }
}
