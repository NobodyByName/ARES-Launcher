# ARES-Launcher

Player app for ARES servers. It keeps a list of servers, builds each server's bootstrap config
(`server.bin`) from the player's **own** installation at launch time and starts the **original**
game with `-textconfig -IniBootstrap=<server.bin>`. No game files, Steam settings or game memory are
modified, and ordinary Steam launches keep connecting to the official servers.

> **Unofficial project.** ARES is independent and is not affiliated with, endorsed by or sponsored
> by Embark Studios. ARC Raiders and all related names and trademarks belong to their respective
> owners. ARES works only with an installed, unmodified copy of the game.

## Screenshots

The servers, accounts and addresses below are made-up examples.

**Server list:** each entry shows the server's name with your own name for it, its status, ping,
message of the day, the account you are signed in with and your play time there.

![Server list with an online, a custom, a local and an offline server](docs/screenshots/1-server-list.png)

**In play:** while the game runs, the launcher shows the session and the server's live status, and
refuses to start the game a second time.

![In play page with session time, total play time and server status](docs/screenshots/2-in-play.png)

**Sign-in:** Play only asks for an account and password when there is no saved sign-in.

![Sign-in dialog over the server list](docs/screenshots/3-sign-in.png)

## Help wanted: multiplayer testers

The launcher has only ever connected from one PC. If you have ARC Raiders and
want to try joining an ARES server over the internet with me, say hi in the
[Matrix room](https://matrix.to/#/#ares-arc-raiders-emulation-server:matrix.org) and we'll set up
a test session. Reports from Windows players are especially welcome, since Windows hasn't been
tested at all.

## Status

- Verified on Linux (Proton, the game's normal prefix): a launcher-started game signs in to an
  ARES-Host, reaches the main menu and joins a Dam raid on ARES-Raid.
- `server.bin` is extracted and generated from the installed game; Steam, game and Proton folders
  are detected automatically. Reading the game's encrypted archive needs its archive keys, which
  the launcher fetches from the chosen ARES-Host (`GET /ares/v1/archive-keys`) unless they are
  entered in Settings. The launcher itself contains no game keys.
- The server list checks each server every 15 s (`GET /ares/v1/status`): online/offline, latency
  (to the server's backend, shown as bars), raids active/capacity, players in raids, name and message
  of the day, and a warning when the server's game build differs from the installed one. Each entry
  shows "server name (local name)", the account it is signed in with and the play time counted on
  it; entries are edited from their ⋯ menu and reordered by their drag handle.
- Play signs in with the saved sign-in, or asks for the account and password when there is none.
  While the game runs the launcher shows an "In play" page (session and total play time, live
  server status, Close game); the server list stays editable with Play disabled, and an "In play"
  badge in the header leads back. It returns to the list when the game closes. Play is refused while any
  copy of the game is running, including one started outside the launcher (found by its command
  line in the process list).

Limitations:

- Windows launching has not been tested yet.
- Tested on one PC only (servers on loopback or its own LAN address).
- Settings: "Shared" uses the game's normal Proton prefix / user folder, so options and key
  bindings are shared with official play. Graphics are not read from `GameUserSettings.ini` under
  `-IniBootstrap`; adding graphics settings to `server.bin` is planned. "Copy of official" and
  "Default" (separate settings per profile) are not implemented yet.

## Layout

- `src/Ares.Launcher.Core`: pak/container reading, compiled-config rewrite, profiles,
  Steam/Proton detection and game start.
- `src/Ares.Launcher.App`: Photino.Blazor desktop UI (Servers, Settings).
- `tools/Ares.Launcher.Verify`: checks archive reading and `server.bin` generation against a stock
  install of the supported game build, plus address parsing and crypto self-tests.

## ARES repositories

| Repository | What it is |
| --- | --- |
| [ARES-Server](https://github.com/NobodyByName/ARES-Server) | The servers: ARES-Host (backend: sign-in, main menu, matchmaking) and ARES-Raid (runs the raid) |
| ARES-Launcher | This player app: server list; starts the stock game for the chosen server |
| [ARES-Editor](https://github.com/NobodyByName/ARES-Editor) | Operator tool: shows a map's loot containers in 3D and edits the server's loot content |

The client target for this trial is **ARC Raiders 2.6.0, Steam build 26619995**. The launcher verifier
passes against this install. A stock-client connection to ARES-Host and a raid still need live verification.

## Requirements

- The .NET 10 SDK (version in `global.json`) to build and run from source.
- An installed copy of the supported game build to run the launcher and its self-checks.
- The game's archive keys: provided by the ARES-Host you play on, or entered in Settings. The
  self-checks take them as a file.
- Linux: Steam with Proton, the game launched once from Steam (this creates its Proton prefix), and
  WebKitGTK 4.1 for the window (often packaged as `webkit2gtk-4.1` or `libwebkit2gtk-4.1-0`).
- Windows: not tested yet.

## Build and run

```sh
dotnet build ARES-Launcher.slnx
dotnet run --project tools/Ares.Launcher.Verify -- --keys <archive keys file> [<game directory>]
dotnet run --project src/Ares.Launcher.App
```

The verifier uses the auto-detected Steam install unless a game directory is given, and stops if the
installed build is not the supported one. Its checks need no server.

In the launcher, add a server by address (`host`, `host:port` or `http://host:port`; the default
port is 18080), enter the account name and password the server's operator gave you, then press
Play. Game, Steam and Proton folders can be overridden in Settings.

Each Play signs in to the server with SRP-6a (`POST /ares/v1/sign-in/start` and `/finish`): the
password never leaves your computer and is never stored; only the account name is remembered per
server. The server returns a launch key for this one game start, which goes into that server's
`server.bin` as the game's client secret.

With "Remember me" checked, Play also keeps the stretched SRP key (PBKDF2 of the password with the
server's salt) in that server's profile folder as `sign-in.json`, readable only by the system user
running the launcher, so the next Play works with an empty password field. That key is not the
password, but it signs in to that account on that server until its password changes. Unchecking
"Remember me" deletes it on the next Play, and removing the server deletes it too.

## Configuration and data

Data lives in `~/.local/share/ARES-Launcher` (Linux) or `%APPDATA%\ARES-Launcher` (Windows):
`profiles.json`, `settings.json`, `profiles/<id>/server.bin` and, with "Remember me",
`profiles/<id>/sign-in.json`. `XDG_DATA_HOME` overrides the Linux base directory.

The desktop executable is `ARES-Launcher` (`ARES-Launcher.exe` on Windows). Assemblies, namespaces
and embedded resource names use `Ares.Launcher`. Builds map authored source paths to
`/_/ARES-Launcher/`.

## When the game updates

Steam updates ARC Raiders automatically, and ARES supports one build at a time. After an update:

- ARES-Raid refuses players whose game build differs from the supported one (connection handshake).
- ARES-Launcher warns when a server's game build differs from the installed one.
- Players on the new build cannot join until the server runs an ARES release for it. Players update
  ARES-Launcher if that release includes a new one.

For a new build, run the verifier with the new build's archive keys (it reports keys that do not open
the game archives) and check that a generated `server.bin` works with the new game. Then update the
supported build id and the two expected fingerprints in `tools/Ares.Launcher.Verify`.

## Versions

Versions are release dates with a counter: `YYYYMMDDNN`, for example `2026110201` for the first
release on 2 November 2026 and `2026110202` for the second. The version is set in one place,
`AresVersion` in `Directory.Build.props`. It is the only version shown to people. The .NET assembly
and file versions stay `1.0.0.0`, because .NET limits each version part to 65534.

## Contributing

See [CONTRIBUTE.md](CONTRIBUTE.md).

## License

ARES contributions in this repository are licensed under the GNU General Public License,
version 3 or (at your option) any later version (`GPL-3.0-or-later`). See [LICENSE](LICENSE).
Third-party material retains its applicable licenses and notices.
