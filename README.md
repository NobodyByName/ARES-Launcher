<div align="center">

<img src="src/Ares.Launcher.App/wwwroot/img/ares-logo.svg" alt="ARES logo" width="96">

# ARES-Launcher

**Play ARC Raiders on community ARES servers, with your own unmodified game.**

[![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](global.json)
[![Game: ARC Raiders](https://img.shields.io/badge/game-ARC%20Raiders-738456)](#requirements)
[![Chat on Fluxer](https://img.shields.io/badge/chat-Fluxer-4641d9)](https://fluxer.gg/8OkAz5OZ)

<img src="docs/screenshots/1-server-list.png" alt="Server list with an online, a custom, a local and an offline server" width="820">

[Features](#features) · [Getting started](#getting-started) · [Build from source](#build-from-source) · [More details](#more-details) · [Contributing](#contributing)

</div>

> [!NOTE]
> **Unofficial project.** ARES is independent and is not affiliated with, endorsed by or sponsored by
> Embark Studios. ARC Raiders and all related names and trademarks belong to their respective owners.
> ARES works only with an installed, unmodified copy of the game. The servers in the screenshots are
> made-up examples.

## Features

- **Server list:** every saved server checked every 15 s, with name, your own label for it, message
  of the day, ping, raids running, players in raids and your play time there.
- **One-click Play:** signs in and starts the original game pointed at that server. The password is
  never stored, and "Remember me" makes the next Play instant.
- **In play page:** session and total play time, live server status, and a guard against starting the
  game twice, even when it was started outside the launcher.
- **Friends:** your friends on every reachable server, one section each, with who is online. Send, accept, decline
  and cancel friend requests and remove friends without starting the game; a running game sees the change at once.
- **Nothing modified:** the per-server config is built from your own install at launch. Game files,
  game memory and the official setup are never touched, and launching the game normally still
  connects to the official servers.
- **Build check:** a warning when a server runs a different game build than yours.
- **Automatic updates:** new versions download in the background and install when you close the launcher, or
  right away with **Restart to update**. Your servers, settings and saved sign-ins carry over.

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/2-in-play.png" alt="In play page with session time, total play time and server status"></td>
    <td width="50%"><img src="docs/screenshots/3-sign-in.png" alt="Sign-in dialog over the server list"></td>
  </tr>
  <tr>
    <td align="center">In play</td>
    <td align="center">Sign-in, only when there is no saved one</td>
  </tr>
</table>

## Status

| Area | State |
| --- | --- |
| Linux (Proton) | ✅ Signs in to an ARES-Host, reaches the main menu and joins a Dam raid |
| Windows | ✅ Built from source; signs in to an ARES-Host, reaches the main menu and joins a Dam raid |
| Over the internet | ✅ Players on Linux and Windows joined a remote ARES server and raided together |
| Per-server game settings | ⚠️ Settings are shared with official play; separate settings are planned |

> [!TIP]
> **Help wanted:** if you have ARC Raiders and want to join test raids on an ARES server,
> say hi in the [Fluxer server](https://fluxer.gg/8OkAz5OZ).
> Windows players are especially welcome.

## Getting started

### Requirements

- **ARC Raiders, Steam build 27291732** installed.
- Linux: Steam with Proton, the game launched once from Steam (this creates its Proton prefix), and WebKitGTK 4.1
  (`webkit2gtk-4.1` or `libwebkit2gtk-4.1-0`). If it is missing, the launcher says which package to install.
- Windows: the Microsoft Edge WebView2 Runtime (included in current Windows 10 and 11). If it is missing, the
  launcher offers the download page.
- An account on an ARES server, from its operator.

### Download

Get the latest build from [Releases](https://github.com/NobodyByName/ARES-Launcher/releases). Every build is a
pre-release for now, and the Windows build is untested. What changed in each release is in
[CHANGELOG.md](CHANGELOG.md).

- Linux: `ARES-Launcher-x86_64.AppImage` (make it executable and run it), or the `linux-x64.tar.gz`
  (extract and run `ARES-Launcher`).
- Windows: extract the `win-x64.zip` and run `ARES-Launcher.exe`.

After that the launcher keeps itself up to date (see [How updates work](#more-details)). Versions released before
automatic updates existed need one more manual download.

Each release lists SHA-256 checksums in `SHA256SUMS.txt` and has a GitHub build attestation
(`gh attestation verify <file> --repo NobodyByName/ARES-Launcher`).

### Play

1. Run the launcher ([Download](#download), or [Build from source](#build-from-source)).
2. **+ Add server**: enter the address (`host`, `host:port` or `http://host:port`, default port 18080).
3. Press **Play** and sign in with the account the operator gave you.

Folders and archive keys are detected or fetched automatically; overrides are in **Settings**.

## Build from source

```sh
dotnet build ARES-Launcher.slnx
dotnet run --project src/Ares.Launcher.App
```

Self-checks against your install (archive reading, `server.bin` generation, address parsing, crypto):

```sh
dotnet run --project tools/Ares.Launcher.Verify -- --keys <archive keys file> [<game directory>]
```

## More details

<details>
<summary><b>How sign-in works</b></summary>

Each Play signs in with SRP-6a (`POST /ares/v1/sign-in/start` and `/finish`): the password never
leaves your computer and is never stored, and only the account name is remembered per server. The
server returns a launch key for this one game start, which goes into that server's `server.bin` as
the game's client secret.

With "Remember me", the launcher keeps the stretched SRP key (PBKDF2 of the password with the
server's salt) in that server's folder as `sign-in.json`, readable only by your system user. It is
not the password, but it signs in to that account on that server until the password changes.
**Sign out** in the server's menu, removing the server, or unchecking "Remember me" (on the next Play)
deletes it.

The Friends tab signs in the same way but asks for no launch key. The server returns a launcher token
instead, valid for one hour and kept in memory only, which the launcher sends to `GET /ares/v1/friends`,
`POST /ares/v1/friends/request` and `POST /ares/v1/friends/remove`. With a saved sign-in it gets a new one
on its own; signing in there with "Remember me" also saves the sign-in for Play. Servers list these
endpoints as the `friends` feature in their status.

</details>

<details>
<summary><b>How the game is started</b></summary>

The launcher builds each server's bootstrap config (`server.bin`) from the config in your own game
archive and starts the original game with `-textconfig -IniBootstrap=<server.bin>`. Reading the
archive needs its archive keys, which the launcher fetches from the chosen ARES-Host
(`GET /ares/v1/archive-keys`) unless they are entered in Settings. The launcher contains no game
keys. Server status comes from `GET /ares/v1/status`; the ping is measured to the server's backend.

</details>

<details>
<summary><b>Where data lives</b></summary>

`~/.local/share/ARES-Launcher` on Linux (`XDG_DATA_HOME` overrides the base) or
`%APPDATA%\ARES-Launcher` on Windows:

| File | Contents |
| --- | --- |
| `profiles.json` | Saved servers, order, labels and play time |
| `settings.json` | Folder and archive-key overrides |
| `profiles/<id>/server.bin` | Generated at each Play |
| `profiles/<id>/sign-in.json` | Only with "Remember me" |
| `backups/` | Copies of the files above, taken before each update (the newest 5) |
| `updates/` | Downloaded updates and the last update's log |

Each of these JSON files records its `formatVersion`. A newer launcher converts older files when it updates and
keeps a backup first.

</details>

<details>
<summary><b>How updates work</b></summary>

The launcher checks this repository's releases (pre-releases included) when it starts and every four hours. When
there is a newer version for your package (tar.gz, AppImage or zip), it downloads it in the background, checks its
size and SHA-256 against the release's `update.json`, and unpacks it into `updates/`. Nothing changes until you
close the launcher or choose **Restart to update**; starting the launcher never waits for an update.

The new version then installs itself. It converts a copy of your data to its format, backs your data up, replaces
the program files (only files a release installed; anything else in the folder stays), checks itself with
`--self-test`, and only then puts the converted data in place. If anything fails, the previous version and your data
are put back, and the launcher tells you at its next start. The AppImage is replaced in place, keeping its name.
If the folder needs administrator rights, the launcher asks for them (the Windows prompt, or `pkexec` on Linux).

When a release is required to keep playing with current servers, older launchers show **Update now** instead of
**Play**. Builds from source never update themselves.

</details>

<details>
<summary><b>When the game updates</b></summary>

ARES supports one game build at a time. After an update, ARES-Raid refuses players on another build,
and the launcher warns when a server's build differs from yours. Players on the new build can join
once the server runs an ARES release for it.

For a new build, run the verifier with the new build's archive keys, check that a generated
`server.bin` works, then update the supported build id and the two expected fingerprints in
`tools/Ares.Launcher.Verify`.

</details>

<details>
<summary><b>Project layout and versions</b></summary>

| Path | What it is |
| --- | --- |
| `src/Ares.Launcher.Core` | Archive reading, config rewrite, profiles, install detection, game start and tracking |
| `src/Ares.Launcher.App` | Photino.Blazor desktop UI (`ARES-Launcher` executable) |
| `tests/Ares.Launcher.Core.Tests` | Unit tests (updates, data formats) |
| `tools/Ares.Launcher.Verify` | Self-checks against a stock install of the supported build |
| `tools/Ares.Launcher.Release` | Release helpers: install manifests, `update.json`, the upgrade test |

Versions are release dates with a counter, `YYYYMMDDNN` (for example `2026110201`). Every push to `main` is a
release: the release workflow picks the next version and tags it, and builds from source show `dev`. The .NET
assembly and file versions stay `1.0.0.0`, because .NET limits each version part to 65534. Builds map source
paths to `/_/ARES-Launcher/`, and `tools/package.sh` makes the release packages.

</details>

## ARES repositories

| Repository | What it is |
| --- | --- |
| [ARES-Server](https://github.com/NobodyByName/ARES-Server) | ARES-Host (sign-in, main menu, matchmaking) and ARES-Raid (runs the raid) |
| **ARES-Launcher** | This player app |
| [ARES-Editor](https://github.com/NobodyByName/ARES-Editor) | Operator tool: a map's loot containers in 3D and the server's loot content |

## Contributing

See [CONTRIBUTE.md](CONTRIBUTE.md).

## License

[GPL-3.0-or-later](LICENSE). Third-party material keeps its own licenses and notices
([THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)).
