using System.Text.Json.Nodes;
using Ares.Launcher.Core.Data;
using Ares.Launcher.Core.Profiles;

namespace Ares.Launcher.Core.Tests;

public sealed class DataMigrationTests : IDisposable
{
    /// <summary>profiles.json as releases before data format versions wrote it.</summary>
    private const string Format0Profiles =
        """[{"Id":"home","Name":"Home","Host":"192.0.2.1","Port":18080,"Settings":"Shared","PlayTime":"02:00:00","AccountName":"raider"}]""";

    private readonly TemporaryFolder _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public void Format_0_data_migrates_without_losing_a_server()
    {
        _data.Write("profiles.json", Format0Profiles);
        _data.Write("settings.json", """{"GameDirectory":"/games/arc"}""");
        string signIn = _data.Write("profiles/home/sign-in.json", """{"name":"raider","salt":"c2FsdA==","iterations":1000,"key":"a2V5"}""");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(signIn, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        LauncherPaths paths = new(_data.Path);
        Assert.True(DataMigrator.NeedsMigration(_data.Path));
        DataMigration.MigrateInPlace(paths);

        Assert.False(DataMigrator.NeedsMigration(_data.Path));
        ServerProfile server = Assert.Single(new ProfileStore(paths).Load());
        Assert.Equal(("home", "Home", "192.0.2.1", "raider"), (server.Id, server.LocalName, server.Host, server.AccountName));
        Assert.Equal(TimeSpan.FromHours(2), server.PlayTime);
        Assert.Equal("/games/arc", LauncherSettings.Load(paths).GameDirectory);
        Assert.Equal(1, DataMigrator.FormatOf(JsonNode.Parse(_data.Read("profiles/home/sign-in.json"))!));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(signIn));
        }

        string backup = Assert.Single(Directory.EnumerateDirectories(paths.BackupsDirectory));
        Assert.Equal(Format0Profiles, File.ReadAllText(Path.Combine(backup, "profiles.json")));
    }

    [Fact]
    public void A_failed_migration_leaves_the_data_untouched()
    {
        _data.Write("profiles.json", Format0Profiles);
        _data.Write("settings.json", """{"formatVersion":99}""");
        LauncherPaths paths = new(_data.Path);

        Assert.Throws<InvalidDataException>(() => DataMigration.Prepare(paths));

        Assert.Equal(Format0Profiles, _data.Read("profiles.json"));
        Assert.False(Directory.Exists(Path.Combine(paths.UpdatesDirectory, "data-migration")));
    }

    [Fact]
    public void Current_data_is_left_alone()
    {
        LauncherPaths paths = new(_data.Path);
        ProfileStore store = new(paths);
        store.Add("Home", "192.0.2.1", SettingsMode.Shared);
        new LauncherSettings { GameDirectory = "/games/arc" }.Save(paths);

        Assert.False(DataMigrator.NeedsMigration(_data.Path));
        Assert.Empty(DataMigrator.Migrate(_data.Path));
        DataMigration.MigrateInPlace(paths);
        Assert.False(Directory.Exists(paths.BackupsDirectory));
    }

    [Fact]
    public void Backups_keep_the_newest_few()
    {
        _data.Write("profiles.json", Format0Profiles);
        LauncherPaths paths = new(_data.Path);
        for (int i = 0; i < DataBackups.Keep + 3; i++)
        {
            DataBackups.Create(paths, $"test{i}");
        }

        Assert.Equal(DataBackups.Keep, Directory.EnumerateDirectories(paths.BackupsDirectory).Count());
    }
}
