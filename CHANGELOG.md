# Changelog

What changed for players in each ARES-Launcher release, newest first. Versions are release dates with a counter
(`YYYYMMDDNN`). Downloads are on the [Releases](https://github.com/NobodyByName/ARES-Launcher/releases) page.

## Unreleased

### Changed

- The Windows zip is now built and tested on Windows.

### Fixed

- The game keeps what you change in its settings, such as the video options. Until now it started with its defaults
  every time and forgot the changes. They are the same settings as in official play.

## 2026121901

### Added

- **Friends tab:** your friends on every reachable server, with who is online. Send, accept, decline and cancel friend
  requests and remove friends without starting the game; a running game sees the change at once. The server must run
  an ARES-Host with friends for the launcher; otherwise the tab says it is not supported there yet.
- **Automatic updates:** new versions download in the background and show in the top bar. They install when you close
  the launcher, or right away with **Restart to update**. Your servers, settings and saved sign-ins carry over, with a
  backup taken first. If a new version does not start, the previous one is put back and the launcher tells you.
- **Required updates:** when the current servers need a newer launcher, the top bar says so and **Play** waits until
  you choose **Update now**.
- The ping now shows in milliseconds next to its bars.

### Changed

- This is the first release that updates itself. Launchers from older releases need to download it once by hand.
