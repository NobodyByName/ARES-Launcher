namespace Ares.Launcher.Core.Data;

/// <summary>
/// A data migration done on a copy: <see cref="Prepare"/> migrates a copy of the player data, and only
/// <see cref="Apply"/> replaces the real files, so a failed migration never touches them.
/// </summary>
public sealed class DataMigration
{
    private readonly LauncherPaths _paths;
    private readonly IReadOnlyList<string> _changed;

    private DataMigration(LauncherPaths paths, string copy, IReadOnlyList<string> changed)
    {
        _paths = paths;
        Copy = copy;
        _changed = changed;
    }

    /// <summary>The migrated copy of the player data: a data folder the new version reads as is.</summary>
    public string Copy { get; }

    public bool HasChanges => _changed.Count > 0;

    /// <summary>Copies the player data and migrates the copy; throws <see cref="InvalidDataException"/> when it cannot.</summary>
    public static DataMigration Prepare(LauncherPaths paths)
    {
        string copy = Path.Combine(paths.UpdatesDirectory, "data-migration");
        Discard(copy);
        Directory.CreateDirectory(copy);
        try
        {
            PlayerData.Copy(paths.DataDirectory, copy, [.. PlayerData.Files(paths.DataDirectory)]);
            return new DataMigration(paths, copy, DataMigrator.Migrate(copy));
        }
        catch
        {
            Discard(copy);
            throw;
        }
    }

    /// <summary>Migrates the player data in place when any of it is in an older format, after backing it up.</summary>
    public static void MigrateInPlace(LauncherPaths paths)
    {
        if (!DataMigrator.NeedsMigration(paths.DataDirectory))
        {
            return;
        }

        DataMigration migration = Prepare(paths);
        string backup = DataBackups.Create(paths, "before-data-format-change");
        try
        {
            migration.Apply();
        }
        catch
        {
            DataBackups.Restore(paths, backup);
            throw;
        }
    }

    /// <summary>Moves the migrated files over the real ones and removes the copy.</summary>
    public void Apply()
    {
        foreach (string file in _changed)
        {
            File.Move(Path.Combine(Copy, file), Path.Combine(_paths.DataDirectory, file), overwrite: true);
        }

        Discard(Copy);
    }

    public void Discard() => Discard(Copy);

    private static void Discard(string copy)
    {
        if (Directory.Exists(copy))
        {
            Directory.Delete(copy, recursive: true);
        }
    }
}
