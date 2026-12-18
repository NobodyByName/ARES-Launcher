using System.Reflection;
using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Core;

/// <summary>
/// The launcher's version: <c>YYYYMMDDNN</c> for release builds (set by the release workflow as <c>AresVersion</c>),
/// <c>dev</c> for every other build.
/// </summary>
public static class LauncherVersion
{
    /// <summary>This build's version.</summary>
    public static string Current { get; } =
        typeof(LauncherVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>The version as shown to people: <c>v2026120101</c> for a release, the plain value otherwise.</summary>
    public static string Label { get; } = Current.All(char.IsAsciiDigit) ? $"v{Current}" : Current;

    /// <summary>This build's release version, or null for a development build.</summary>
    public static ReleaseVersion? Release { get; } = ReleaseVersion.TryParse(Current, out ReleaseVersion version) ? version : null;

    /// <summary>Whether this build may update itself (<c>AresSelfUpdate</c>, on unless a package manager owns the install).</summary>
    public static bool SelfUpdate { get; } = typeof(LauncherVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(static a => a.Key == "AresSelfUpdate")?.Value != "false";
}
