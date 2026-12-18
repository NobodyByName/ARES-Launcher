namespace Ares.Launcher.Core.Updates;

/// <summary>
/// An install that came from a release package: its package key, its location (the install folder, or the AppImage
/// file) and its install manifest. Builds without an install manifest (development builds) are not installs.
/// </summary>
public sealed record InstallInfo(string Package, string Location, InstallManifest Manifest)
{
    public bool IsAppImage => Package == PackageKeys.LinuxAppImage;

    /// <summary>The running program's install, or null when it did not come from a release package.</summary>
    public static InstallInfo? Detect()
    {
        string directory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (InstallManifest.Load(directory) is not { } manifest)
        {
            return null;
        }

        if (manifest.Package != PackageKeys.LinuxAppImage)
        {
            return new InstallInfo(manifest.Package, directory, manifest);
        }

        // The AppImage runtime names the AppImage file; the program itself runs from a temporary mount.
        return Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image && Path.IsPathRooted(image) && File.Exists(image)
            ? new InstallInfo(manifest.Package, image, manifest)
            : null;
    }

    /// <summary>
    /// The program to start this install: <c>ARES-Launcher</c> (<c>.exe</c> on Windows) in the install folder, or the
    /// AppImage.
    /// </summary>
    public string Program => IsAppImage ? Location : ProgramIn(Location);

    public static string ProgramIn(string directory) =>
        Path.Combine(directory, OperatingSystem.IsWindows() ? "ARES-Launcher.exe" : "ARES-Launcher");
}
