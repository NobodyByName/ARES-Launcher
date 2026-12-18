namespace Ares.Launcher.Core.Updates;

/// <summary>
/// Replaces an AppImage file in place, keeping its path. The new file is written next to it as
/// <c>.&lt;name&gt;.update</c> and renamed over it in one step; the old one stays as <c>.&lt;name&gt;.previous</c> until
/// <see cref="Commit"/>.
/// </summary>
public sealed class AppImageInstaller(string image) : IInstallTransaction
{
    private string Incoming => Sibling("update");

    private string Previous => Sibling("previous");

    /// <summary>Replaces the AppImage with <paramref name="source"/>; on failure the old one stays in place.</summary>
    public void Install(string source)
    {
        CleanUp();
        try
        {
            File.Copy(source, Incoming);
            using (FileStream stream = new(Incoming, FileMode.Open, FileAccess.ReadWrite))
            {
                stream.Flush(flushToDisk: true);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Incoming, File.GetUnixFileMode(image) | UnixFileMode.UserExecute | UnixFileMode.UserRead);
            }

            File.Copy(image, Previous + ".tmp", overwrite: true);
            File.Move(Previous + ".tmp", Previous);
            File.Move(Incoming, image, overwrite: true);
        }
        catch
        {
            RollBack();
            throw;
        }
    }

    /// <summary>Puts the previous AppImage back, if it was replaced, and removes the work files.</summary>
    public void RollBack()
    {
        if (File.Exists(Previous))
        {
            File.Move(Previous, image, overwrite: true);
        }

        if (File.Exists(Incoming))
        {
            File.Delete(Incoming);
        }
    }

    public void Commit()
    {
        if (File.Exists(Previous))
        {
            File.Delete(Previous);
        }
    }

    /// <summary>Removes work files a crash left next to the AppImage. The installed AppImage is complete either way.</summary>
    public void CleanUp()
    {
        foreach (string file in new[] { Previous, Previous + ".tmp", Incoming }.Where(File.Exists))
        {
            File.Delete(file);
        }
    }

    private string Sibling(string suffix) => Path.Combine(Path.GetDirectoryName(image)!, $".{Path.GetFileName(image)}.{suffix}");
}
