using Ares.Launcher.Core;
using Ares.Launcher.Core.Accounts;
using Ares.Launcher.Core.Game;
using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;
using Ares.Launcher.Core.Social;
using Ares.Launcher.Core.Updates;
using Microsoft.Extensions.DependencyInjection;
using Photino.Blazor;

namespace Ares.Launcher.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        CommandLine command = new(args);
        LauncherPaths paths = new(command.Value(UpdateOptions.Data));
        if (UpdateCommands.Run(command, paths) is { } exitCode)
        {
            Environment.ExitCode = exitCode;
            return;
        }

        if (!WebRuntimeCheck.Passes())
        {
            Environment.ExitCode = 1;
            return;
        }

        if (UpdateCommands.HandOffBeforeStart(paths, args))
        {
            return;
        }

        string? dataProblem = UpdateCommands.MigrateData(paths);

        PhotinoBlazorAppBuilder builder = PhotinoBlazorAppBuilder.CreateDefault(command.Without(UpdateOptions.Data, UpdateOptions.HealthMarker));
        builder.Services.AddSingleton(paths);
        builder.Services.AddSingleton<ProfileStore>();
        builder.Services.AddSingleton<GameStarter>();
        builder.Services.AddSingleton<ServerStatusClient>();
        builder.Services.AddSingleton<ArchiveKeysClient>();
        builder.Services.AddSingleton<SignInClient>();
        builder.Services.AddSingleton<GameSession>();
        builder.Services.AddSingleton<LaunchService>();
        builder.Services.AddSingleton<Notifications>();
        builder.Services.AddSingleton<ServerStatusBoard>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<FriendsClient>();
        builder.Services.AddSingleton<FriendsAccess>();
        builder.Services.AddSingleton<FriendsBoard>();
        builder.Services.AddSingleton<UpdateService>();
        builder.RootComponents.Add<App>("app");

        PhotinoBlazorApp app = builder.Build();
        app.MainWindow
            .SetTitle("ARES-Launcher")
            .SetIconFile(Path.Combine(AppContext.BaseDirectory, "wwwroot", "img", OperatingSystem.IsWindows() ? "ares.ico" : "ares-icon.png"))
            .SetSize(1100, 720)
            .SetMinSize(640, 480)
            .Center();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            app.MainWindow.ShowMessage("Error", e.ExceptionObject.ToString());

        if (dataProblem is not null)
        {
            app.Services.GetRequiredService<Notifications>().Show(dataProblem, ToastKind.Error);
        }

        UpdateService updates = app.Services.GetRequiredService<UpdateService>();
        updates.HealthMarker = command.Value(UpdateOptions.HealthMarker);
        updates.CloseWindow = () => app.MainWindow.Close();
        updates.Start();
        _ = Task.Run(() => UpdateCleanup.Run(paths, InstallInfo.Detect()));

        app.Run();
        app.Services.GetRequiredService<GameSession>().Dispose();
        updates.OnExit();
    }
}
