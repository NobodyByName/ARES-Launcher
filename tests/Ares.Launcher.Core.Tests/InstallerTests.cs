using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Core.Tests;

public sealed class InstallerTests : IDisposable
{
    private static readonly string s_program = Path.GetFileName(InstallInfo.ProgramIn(""));
    private readonly TemporaryFolder _install = new();
    private readonly TemporaryFolder _source = new();

    public void Dispose()
    {
        _install.Dispose();
        _source.Dispose();
    }

    [Fact]
    public void Installs_the_new_files_and_removes_only_obsolete_listed_ones()
    {
        InstallManifest old = Package(_install, "2026120101", ("old-only/a.txt", "a"), ("shared.txt", "old"), (s_program, "old program"));
        old.Write(_install.Path);
        _install.Write("player-file.txt", "keep me");
        InstallManifest incoming = Package(_source, "2026120201", ("shared.txt", "new"), ("added/b.txt", "b"), (s_program, "new program"));

        ArchiveInstaller installer = new(_install.Path);
        installer.Install(_source.Path, incoming, old);
        installer.Commit();

        Assert.Equal("new", _install.Read("shared.txt"));
        Assert.Equal("b", _install.Read("added/b.txt"));
        Assert.Equal("new program", _install.Read(s_program));
        Assert.Equal("keep me", _install.Read("player-file.txt"));
        Assert.False(Directory.Exists(Path.Combine(_install.Path, "old-only")));
        Assert.False(Directory.Exists(Path.Combine(_install.Path, ArchiveInstaller.WorkDirectoryName)));
        Assert.Equal("2026120201", InstallManifest.Load(_install.Path)?.Version);
        Assert.Empty(InstallManifest.Load(_install.Path)!.Differences(_install.Path));
    }

    [Fact]
    public void Roll_back_restores_the_old_install_exactly()
    {
        InstallManifest old = Package(_install, "2026120101", ("old-only/a.txt", "a"), ("shared.txt", "old"), (s_program, "old program"));
        old.Write(_install.Path);
        InstallManifest incoming = Package(_source, "2026120201", ("shared.txt", "new"), ("added/b.txt", "b"), (s_program, "new program"));

        ArchiveInstaller installer = new(_install.Path);
        installer.Install(_source.Path, incoming, old);
        Assert.True(ArchiveInstaller.HasPendingJournal(_install.Path));
        installer.RollBack();
        installer.RollBack();

        Assert.Equal("old", _install.Read("shared.txt"));
        Assert.Equal("a", _install.Read("old-only/a.txt"));
        Assert.Equal("old program", _install.Read(s_program));
        Assert.False(Directory.Exists(Path.Combine(_install.Path, "added")));
        Assert.Equal("2026120101", InstallManifest.Load(_install.Path)?.Version);
        Assert.False(Directory.Exists(Path.Combine(_install.Path, ArchiveInstaller.WorkDirectoryName)));
    }

    [Fact]
    public void A_file_that_does_not_match_the_manifest_leaves_the_old_install()
    {
        InstallManifest old = Package(_install, "2026120101", ("shared.txt", "old"), (s_program, "old program"));
        old.Write(_install.Path);
        InstallManifest incoming = Package(_source, "2026120201", ("shared.txt", "new"), (s_program, "new program"));
        _source.Write("shared.txt", "tampered");

        Assert.Throws<InvalidDataException>(() => new ArchiveInstaller(_install.Path).Install(_source.Path, incoming, old));

        Assert.Equal("old", _install.Read("shared.txt"));
        Assert.False(ArchiveInstaller.HasPendingJournal(_install.Path));
    }

    [Fact]
    public void An_AppImage_is_replaced_in_place_and_can_be_rolled_back()
    {
        string image = _install.Write("ARES-Launcher-x86_64.AppImage", "old image");
        string source = _source.Write("new.AppImage", "new image");

        AppImageInstaller installer = new(image);
        installer.Install(source);
        Assert.Equal("new image", File.ReadAllText(image));
        installer.RollBack();
        Assert.Equal("old image", File.ReadAllText(image));

        installer.Install(source);
        installer.Commit();
        Assert.Equal("new image", File.ReadAllText(image));
        Assert.Single(Directory.EnumerateFileSystemEntries(_install.Path));
    }

    [Theory]
    [InlineData("a/b.txt", true)]
    [InlineData("../b.txt", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("a\\b.txt", false)]
    [InlineData("a//b.txt", false)]
    [InlineData("C:/b.txt", false)]
    public void Install_manifest_paths_stay_inside_the_install(string path, bool safe) =>
        Assert.Equal(safe, InstallManifest.IsSafeRelativePath(path));

    private static InstallManifest Package(TemporaryFolder folder, string version, params (string Path, string Content)[] files)
    {
        foreach ((string path, string content) in files)
        {
            folder.Write(path, content);
        }

        return InstallManifest.Create(folder.Path, version, PackageKeys.LinuxArchive);
    }
}
