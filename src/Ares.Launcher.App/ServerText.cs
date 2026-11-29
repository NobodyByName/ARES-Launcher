using Ares.Launcher.Core.Profiles;
using Ares.Launcher.Core.Servers;

namespace Ares.Launcher.App;

/// <summary>A server's display name: the server's own name, plus the player's local name when it differs.</summary>
public readonly record struct DisplayName(string Name, string? Local)
{
    public override string ToString() => Local is null ? Name : $"{Name} ({Local})";
}

/// <summary>Display text shared by the server list and the In play page.</summary>
public static class ServerText
{
    /// <summary>The server's name (live, else last seen) with the local name; without either, the local name or address.</summary>
    public static DisplayName NameOf(ServerProfile p, ServerStatus st)
    {
        string? server = st.Document?.Name is { Length: > 0 } live ? live : p.ServerName;
        return server is null
            ? new DisplayName(p.LocalName ?? p.Address, null)
            : new DisplayName(server, p.LocalName is null || p.LocalName == server ? null : p.LocalName);
    }

    public static string Title(ServerProfile p, ServerStatus st) => NameOf(p, st).ToString();

    public static string StateLabel(ServerStatus st) => st.State switch
    {
        ServerState.Unknown => "not checked",
        ServerState.Checking => "checking…",
        ServerState.Online => "online",
        _ => "offline",
    };

    public static string Duration(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes:00} min" : $"{(int)time.TotalMinutes} min";
}
