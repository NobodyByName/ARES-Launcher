# Contributing to ARES-Launcher

Contributions from people and AI coding agents are welcome. This file is the entry point for both;
every rule below applies to both. Read the [README](README.md) first.

## Client integrity rules

ARES works with the unmodified game. Contributions that break these rules are not accepted:

- Never patch, inject into or hook the game client, its launcher, game content, DLLs or process
  memory. Do not call native functions in the client or change its live objects. Do not substitute
  modified Wine/Proton DLLs.
- Nothing players run may read or write the game's process memory, attach a debugger, inject code
  or hook the client.
- Never bypass certificate pinning, signature verification, authentication or anti-cheat.
- Connect the game through its existing configuration options. Never substitute a client listen
  host or a map preview for a real server, and never advertise a game server that is not ready.
- Do not claim that something is safe from bans without evidence.
- Do not add game files, extracted assets, memory dumps, packet captures or other raw game data.
  Decoded game structures and values belong in ARES-Server's Structs component as typed C#.

## Architecture boundaries

- ARES-Launcher depends on no ARES-Server code: players get it on its own.
- It only reads game files. It never writes to the game folder, Steam settings or the running game.
- Each player's `server.bin` is generated locally from their own installation at launch time; the
  launcher ships no game files.
- The launcher contains no game keys: it gets the archive keys from the chosen server or from
  Settings. Values tied to the game build (the verifier's expected results) are kept in one place.

## Workflow

1. For larger changes, open an issue first to agree on the approach.
2. Fork the repository and work on a branch with focused commits.
3. Run the checks below; all of them must pass.
4. If players will notice the change, add a line for it under `## Unreleased` in [CHANGELOG.md](CHANGELOG.md)
   (`### Added`, `### Changed` or `### Fixed`), written for players rather than developers.
5. Open a pull request against `dev` that says what changed and how you tested it. For tests with the game, give
   the game build, the platform and the flow you followed.

Tests with the game start from a fresh launch at the normal main menu and use normal Dam
matchmaking. Direct-start URLs, scripted travel, map previews and client listen hosts do not count.

## Commit messages

Commits follow [Conventional Commits 1.0.0](https://www.conventionalcommits.org/en/v1.0.0/), with the
[type's emoji](https://gist.github.com/parmentf/359667bf23e08a1bd8241fbf47ecdef0) before the description:

```text
feat(friends): ✨ Add a Friends tab
```

| Type | Emoji | For |
| --- | --- | --- |
| `feat` | ✨ | A new feature |
| `fix` | 🐛 | A bug fix |
| `docs` | 📚 | Documentation only |
| `style` | 💎 | Formatting, no change in behavior |
| `refactor` | 🔨 | Restructured code, neither a feature nor a fix |
| `perf` | 🚀 | Better performance |
| `test` | 🚨 | Tests only |
| `build` | 📦 | Build system or dependencies |
| `ci` | 👷 | CI workflows |
| `chore` | 🔧 | Anything else |

The scope is optional: the area of the launcher, such as `friends` or `update`. Mark a breaking change with
`!` before the colon, a `BREAKING CHANGE:` footer, or both.

Turn on the hook that checks each message as you commit, once per clone (CI checks them too):

```sh
git config core.hooksPath .githooks
```

## Checks

```sh
dotnet build ARES-Launcher.slnx
dotnet format ARES-Launcher.slnx --verify-no-changes
dotnet test --solution ARES-Launcher.slnx
dotnet tool restore
dotnet jb inspectcode ARES-Launcher.slnx --severity=HINT --no-build --format=Text --output=artifacts/inspections.txt
dotnet run --project tools/Ares.Launcher.Verify -- --keys <archive keys file>   # needs the supported game build installed
```

The inspections are ReSharper's, the ones Rider shows, and must report nothing, hints included
(`artifacts/inspections.txt` lists no issue). CI runs the build, format check, tests and inspections on every push to
`dev` and every pull request.

Before each release, and when started by hand (**Run workflow**), CI also packages two versions of the current commit
and lets the older one update itself to the newer one (`tools/Ares.Launcher.Release upgrade-test`) on Linux (tar.gz,
AppImage) and on Windows (zip), each packaged on its own system.

## Releases

Every push to `main` is a pre-release. Its notes are the `## Unreleased` section of [CHANGELOG.md](CHANGELOG.md)
(`tools/release-notes.sh` prints them), and a push with an empty section fails before anything is packaged. After a
release, rename that section to the released version on `dev` and start a new empty `## Unreleased`. Linux packages
are built on Linux and the Windows zip on Windows (`tools/package.sh` in Git Bash), each twice from two checkouts that
must give identical packages.

## Updates and saved data

Every release must install over any older one, so:

- Never rename or remove a field of `update.json` (`UpdateManifest`) or change what `--apply-update`, `--wait-pid`,
  `--data` and `--restart` mean. Older launchers rely on them to install newer ones.
- To change a player data file's shape, add a step to `DataMigrator` (format `n` to `n + 1`) with a test that
  migrates a file of the old format. Never remove steps: a launcher many versions behind runs all of them.
- A release that older launchers cannot play with (a new game build, a changed server API) needs a commit with the
  trailer `Update-Required: yes`. The release then becomes the minimum version, and older launchers show
  **Update now** instead of **Play**.

Code style is defined in `.editorconfig` (dotnet/runtime conventions; explicit types instead of
`var`) and enforced at build time; warnings are errors. Fix the code instead of suppressing
warnings. `dotnet format` applies most style fixes.

## Reporting issues

Include:

- the ARES components and their versions (or commit): `--version` prints them for ARES-Host and
  ARES-Raid, and ARES-Launcher shows its version and the game's Steam build id below the server list;
- your platform (on Linux, also the Proton version);
- how the servers run: same PC, local network or internet;
- the steps from game launch, what happened and what you expected;
- relevant ARES-Host and ARES-Raid logs.

Never post operator tokens, identity keys or other secret files, and check logs for addresses you
do not want to share. Report security problems privately through the repository's security
advisories ("Report a vulnerability"), not in a public issue.

## License

By contributing, you agree that your contributions are licensed under the GNU General Public
License, version 3 or (at your option) any later version (`GPL-3.0-or-later`), like the rest of
this repository.
