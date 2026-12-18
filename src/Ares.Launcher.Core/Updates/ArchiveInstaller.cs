using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ares.Launcher.Core.Updates;

/// <summary>
/// Installs a new version's files into an install folder as a transaction. New files are copied and checked in
/// <c>.update/new/</c> first; then a journal lists every move, each replaced or obsolete file goes to
/// <c>.update/backup/</c>, and the new files move into place with the launcher program and the install manifest last.
/// <see cref="RollBack"/> undoes any part of that, even after a crash; <see cref="Commit"/> removes the backup.
/// Only files the old or new install manifest lists are touched.
/// </summary>
public sealed class ArchiveInstaller(string install) : IInstallTransaction
{
    public const string WorkDirectoryName = ".update";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    private string Work => Path.Combine(install, WorkDirectoryName);
    private string Journal => Path.Combine(Work, "journal.json");
    private string Incoming => Path.Combine(Work, "new");
    private string Backup => Path.Combine(Work, "backup");

    /// <summary>Whether an installation into <paramref name="installDirectory"/> was interrupted and needs rolling back.</summary>
    public static bool HasPendingJournal(string installDirectory) =>
        File.Exists(Path.Combine(installDirectory, WorkDirectoryName, "journal.json"));

    /// <summary>
    /// Replaces the files of <paramref name="old"/> with those of the version unpacked in <paramref name="source"/>
    /// (described by <paramref name="incoming"/>). On failure everything is rolled back before the exception leaves.
    /// </summary>
    public void Install(string source, InstallManifest incoming, InstallManifest old)
    {
        RollBack();
        Directory.CreateDirectory(Incoming);
        try
        {
            foreach (InstalledFile file in incoming.Files)
            {
                string target = Path.Combine(Incoming, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(source, file.Path), target);
                if (new FileInfo(target).Length != file.Size || FileHash.Sha256(target) != file.Sha256)
                {
                    throw new InvalidDataException($"{file.Path} does not match the new install manifest.");
                }
            }

            File.WriteAllText(Path.Combine(Incoming, InstallManifest.FileName), incoming.ToJson());

            string program = Path.GetFileName(InstallInfo.ProgramIn(install));
            HashSet<string> keep = new(incoming.Files.Select(static f => f.Path), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            List<JournalEntry> entries =
            [
                .. incoming.Files.Where(f => f.Path != program).Select(f => Add(f.Path)),
                .. old.Files.Where(f => !keep.Contains(f.Path) && f.Path != InstallManifest.FileName)
                    .Where(f => File.Exists(Path.Combine(install, f.Path)))
                    .Select(static f => new JournalEntry(f.Path, Original: true, Remove: true)),
                .. incoming.Files.Where(f => f.Path == program).Select(f => Add(f.Path)),
                Add(InstallManifest.FileName),
            ];
            WriteJournal(entries);
            foreach (JournalEntry entry in entries)
            {
                Apply(entry);
            }
        }
        catch
        {
            RollBack();
            throw;
        }
    }

    /// <summary>Removes the backup and the work folder: the installation is final.</summary>
    public void Commit()
    {
        List<JournalEntry> entries = ReadJournal() ?? [];
        File.Delete(Journal);
        UpdateStager.DeleteDirectory(Work);
        foreach (JournalEntry entry in entries.Where(static e => e.Remove))
        {
            DeleteEmptyParents(entry.Path);
        }
    }

    /// <summary>Puts every file the journal moved back where it was. Does nothing when there is no journal.</summary>
    public void RollBack()
    {
        if (ReadJournal() is { } entries)
        {
            foreach (JournalEntry entry in Enumerable.Reverse(entries))
            {
                string target = Path.Combine(install, entry.Path);
                string backup = Path.Combine(Backup, entry.Path);
                if (File.Exists(backup))
                {
                    File.Move(backup, target, overwrite: true);
                }
                else if (!entry.Original && File.Exists(target))
                {
                    File.Delete(target);
                    DeleteEmptyParents(entry.Path);
                }
            }

            File.Delete(Journal);
        }

        UpdateStager.DeleteDirectory(Work);
    }

    private JournalEntry Add(string path) => new(path, File.Exists(Path.Combine(install, path)), Remove: false);

    private void Apply(JournalEntry entry)
    {
        string target = Path.Combine(install, entry.Path);
        if (entry.Original)
        {
            string backup = Path.Combine(Backup, entry.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Move(target, backup);
        }

        if (entry.Remove)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(Path.Combine(Incoming, entry.Path), target);
    }

    private void DeleteEmptyParents(string relativePath)
    {
        string root = Path.GetFullPath(install);
        for (string? dir = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(install, relativePath)));
             dir is not null && dir.Length > root.Length && dir.StartsWith(root, StringComparison.Ordinal)
                && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any();
             dir = Path.GetDirectoryName(dir))
        {
            Directory.Delete(dir);
        }
    }

    private void WriteJournal(List<JournalEntry> entries) => AtomicFile.WriteAllText(Journal, JsonSerializer.Serialize(entries, s_json));

    private List<JournalEntry>? ReadJournal() =>
        File.Exists(Journal) ? JsonSerializer.Deserialize<List<JournalEntry>>(File.ReadAllText(Journal), s_json) : null;

    /// <summary>
    /// One move: <see cref="Original"/> when a file was at <see cref="Path"/> before (it goes to the backup),
    /// <see cref="Remove"/> when nothing new replaces it.
    /// </summary>
    private sealed record JournalEntry(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("original")] bool Original,
        [property: JsonPropertyName("remove")] bool Remove);
}
