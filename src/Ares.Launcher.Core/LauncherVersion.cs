using System.Reflection;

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
}
