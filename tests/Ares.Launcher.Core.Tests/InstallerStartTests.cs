using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Core.Tests;

public sealed class InstallerStartTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly TemporaryFolder _install = new();
    private readonly LauncherPaths _paths;

    public InstallerStartTests()
    {
        _paths = new LauncherPaths(_data.Path);
    }

    public void Dispose()
    {
        _data.Dispose();
        _install.Dispose();
    }

    [Fact]
    public async Task An_installer_that_keeps_running_counts_as_started()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        StagedUpdate staged = Stage("sleep 2");

        string? problem = await InstallerStart.StartAsync(staged, Install(), _paths, restart: true, TimeSpan.FromMilliseconds(300));

        Assert.Null(problem);
        Assert.NotNull(StagedUpdate.Load(_paths));
        Assert.Empty(FailedUpdates.Load(_paths));
    }

    [Fact]
    public async Task An_installer_that_stops_at_once_marks_the_version_failed_and_unstages_it()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        StagedUpdate staged = Stage("exit 3");

        string? problem = await InstallerStart.StartAsync(staged, Install(), _paths, restart: false, TimeSpan.FromSeconds(10));

        Assert.Equal("Its installer stopped right away (exit code 3).", problem);
        Assert.Null(StagedUpdate.Load(_paths));
        Assert.Contains(FailedUpdates.Load(_paths), v => v.ToString() == "2026120201");
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private StagedUpdate Stage(string script)
    {
        string program = _data.Write("updates/staging/2026120201/files/ARES-Launcher/ARES-Launcher", $"#!/bin/sh\n{script}\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        StagedUpdate staged = new("2026120201", null, PackageKeys.LinuxArchive, program);
        staged.Save(_paths);
        return staged;
    }

    private InstallInfo Install()
    {
        _install.Write("LICENSE", "old");
        return new InstallInfo(PackageKeys.LinuxArchive, _install.Path, InstallManifest.Create(_install.Path, "2026120101", PackageKeys.LinuxArchive));
    }
}
