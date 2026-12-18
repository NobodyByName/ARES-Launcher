using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Ares.Launcher.App;

/// <summary>
/// Checks, before the window is created, that the web view it needs is installed (WebKitGTK on Linux, the
/// WebView2 Runtime on Windows). When it is missing, it tells the user what to install, in a native dialog
/// because the launcher window itself cannot open.
/// </summary>
internal static partial class WebRuntimeCheck
{
    private const string Title = "ARES-Launcher";
    private const string WebView2Download = "https://developer.microsoft.com/microsoft-edge/webview2/";
    private const string WebView2ClientKey = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

    private const uint MessageBoxYesNo = 0x4;
    private const uint MessageBoxIconError = 0x10;
    private const int MessageBoxResultYes = 6;

    private static readonly LinuxLibrary[] s_linuxLibraries =
    [
        new("libwebkit2gtk-4.1.so.0", "WebKitGTK 4.1", "webkit2gtk4.1", "libwebkit2gtk-4.1-0", "webkit2gtk-4.1", "libwebkit2gtk-4_1-0"),
        new("libnotify.so.4", "libnotify", "libnotify", "libnotify4", "libnotify", "libnotify4"),
    ];

    /// <summary>Whether the web runtime the window needs is installed, without telling anyone.</summary>
    public static bool IsAvailable() =>
        OperatingSystem.IsWindows() ? HasWebView2() : !OperatingSystem.IsLinux() || s_linuxLibraries.All(static library => CanLoad(library.FileName));

    /// <summary>Returns <see langword="true"/> when the window can start; otherwise shows what to install.</summary>
    public static bool Passes()
    {
        if (OperatingSystem.IsWindows())
        {
            if (HasWebView2())
            {
                return true;
            }

            ReportWindows();
            return false;
        }

        if (!OperatingSystem.IsLinux())
        {
            return true;
        }

        LinuxLibrary[] missing = [.. s_linuxLibraries.Where(static library => !CanLoad(library.FileName))];
        if (missing.Length == 0)
        {
            return true;
        }

        ReportLinux(LinuxMessage(missing, ReadFamily()));
        return false;
    }

    [SupportedOSPlatform("windows")]
    private static bool HasWebView2()
    {
        return HasWebView2(RegistryHive.LocalMachine, RegistryView.Registry32)
            || HasWebView2(RegistryHive.LocalMachine, RegistryView.Registry64)
            || HasWebView2(RegistryHive.CurrentUser, RegistryView.Default);
    }

    [SupportedOSPlatform("windows")]
    private static bool HasWebView2(RegistryHive hive, RegistryView view)
    {
        using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
        using RegistryKey? client = root.OpenSubKey(WebView2ClientKey);
        return client?.GetValue("pv") is string { Length: > 0 } and not "0.0.0.0";
    }

    [SupportedOSPlatform("windows")]
    private static void ReportWindows()
    {
        const string Message = "ARES-Launcher needs the Microsoft Edge WebView2 Runtime, which is not installed.\n\n"
            + "Download and install it from:\n" + WebView2Download + "\n\n"
            + "Then start ARES-Launcher again. Open the download page now?";
        if (MessageBox(0, Message, Title, MessageBoxYesNo | MessageBoxIconError) == MessageBoxResultYes)
        {
            Process.Start(new ProcessStartInfo(WebView2Download) { UseShellExecute = true })?.Dispose();
        }
    }

    private static bool CanLoad(string fileName)
    {
        if (!NativeLibrary.TryLoad(fileName, out nint handle))
        {
            return false;
        }

        NativeLibrary.Free(handle);
        return true;
    }

    private static LinuxFamily ReadFamily()
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines("/etc/os-release");
        }
        catch (IOException)
        {
            return LinuxFamily.Unknown;
        }
        catch (UnauthorizedAccessException)
        {
            return LinuxFamily.Unknown;
        }

        string ids = string.Join(' ', lines
            .Where(static line => line.StartsWith("ID=", StringComparison.Ordinal) || line.StartsWith("ID_LIKE=", StringComparison.Ordinal))
            .Select(static line => line[(line.IndexOf('=') + 1)..].Trim('"', '\'')));
        string[] words = ids.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(static id => id is "fedora" or "rhel" or "centos"))
        {
            return LinuxFamily.Fedora;
        }

        if (words.Any(static id => id is "debian" or "ubuntu"))
        {
            return LinuxFamily.Debian;
        }

        if (words.Any(static id => id is "arch" or "steamos"))
        {
            return LinuxFamily.Arch;
        }

        return words.Any(static id => id.Contains("suse", StringComparison.Ordinal)) ? LinuxFamily.Suse : LinuxFamily.Unknown;
    }

    private static string LinuxMessage(LinuxLibrary[] missing, LinuxFamily family)
    {
        string names = string.Join(" and ", missing.Select(static library => library.Name));
        string packages = string.Join(' ', missing.Select(library => library.Package(family)));
        string? command = family switch
        {
            LinuxFamily.Fedora => $"sudo dnf install {packages}",
            LinuxFamily.Debian => $"sudo apt install {packages}",
            LinuxFamily.Arch => $"sudo pacman -S {packages}",
            LinuxFamily.Suse => $"sudo zypper install {packages}",
            _ => null,
        };
        (string verb, string pronoun) = missing.Length == 1 ? ("is", "it") : ("are", "them");
        string install = command is null
            ? $"Install {pronoun} with your distribution's package manager ({string.Join(", ", missing.Select(static library => library.FileName))})."
            : $"Install {pronoun} with:\n\n    {command}";
        return $"ARES-Launcher needs {names}, which {verb} not installed.\n\n{install}\n\nThen start ARES-Launcher again.";
    }

    private static void ReportLinux(string message)
    {
        Console.Error.WriteLine(message);
        _ = TryRun("kdialog", "--title", Title, "--error", message)
            || TryRun("zenity", "--error", "--no-markup", "--title", Title, "--text", message)
            || TryRun("notify-send", "--urgency=critical", Title, message);
    }

    private static bool TryRun(string program, params string[] arguments)
    {
        ProcessStartInfo info = new(program);
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using Process? process = Process.Start(info);
            if (process is null)
            {
                return false;
            }

            process.WaitForExit();
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    [SupportedOSPlatform("windows")]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);

    private enum LinuxFamily
    {
        Unknown,
        Fedora,
        Debian,
        Arch,
        Suse,
    }

    /// <summary>A shared library the window needs, with the package that provides it in each distribution family.</summary>
    private sealed record LinuxLibrary(string FileName, string Name, string Fedora, string Debian, string Arch, string Suse)
    {
        public string Package(LinuxFamily family) => family switch
        {
            LinuxFamily.Fedora => Fedora,
            LinuxFamily.Debian => Debian,
            LinuxFamily.Arch => Arch,
            LinuxFamily.Suse => Suse,
            _ => FileName,
        };
    }
}
