# Contributing

## Layout

| Path | What |
|---|---|
| [src/DualSense/](src/DualSense/) | library without UI: trigger encoding, HID reports, USB connection, haptics audio, virtual gamepad |
| [src/Lab/Catalog.cs](src/Lab/Catalog.cs) | all effects; a new entry appears in the panel by itself |
| [src/Lab/Engine.cs](src/Lab/Engine.cs) | merges the active effects into one report, about 250 times a second |
| [games/](games/), [src/Lab/Games.cs](src/Lab/Games.cs) | supported games as JSON plugins; loading and validation |
| [src/Lab/Profiles.cs](src/Lab/Profiles.cs), [Mapper.cs](src/Lab/Mapper.cs), [MediaCommands.cs](src/Lab/MediaCommands.cs) | game profiles; button and gesture remapping; volume and player commands |
| [src/Lab/SoundMonitor.cs](src/Lab/SoundMonitor.cs), [SoundAnalyzer.cs](src/Lab/SoundAnalyzer.cs), [StepDetector.cs](src/Lab/StepDetector.cs), [RainDetector.cs](src/Lab/RainDetector.cs), [SoundRecorder.cs](src/Lab/SoundRecorder.cs) | game sound: capture, analysis and recognition, recordings |
| [src/Lab/WebPanel.cs](src/Lab/WebPanel.cs), [wwwroot/index.html](src/Lab/wwwroot/index.html) | local server and the panel (one file, no bundler) |
| [src/Lab/PhoneAccess.cs](src/Lab/PhoneAccess.cs), [Firewall.cs](src/Lab/Firewall.cs), [QrCode.cs](src/Lab/QrCode.cs) | the panel on a phone: second server, secret link, firewall rule |
| [src/Lab/Tray.cs](src/Lab/Tray.cs), [TrayMenu.cs](src/Lab/TrayMenu.cs), [Installer.cs](src/Lab/Installer.cs), [Setup.cs](src/Lab/Setup.cs) | tray icon, install and uninstall |
| [tests/Tests/](tests/Tests/) | xUnit tests, no controller needed |
| [tools/sound/](tools/sound/) | console tool for sound detection: vibration history, live numbers, replay of a recording |
| [.claude/skills/](.claude/skills/) | Claude Code skills: add a game, debug sound detection |

## Build

```powershell
winget install Microsoft.DotNet.SDK.8
.\run.cmd      # run from source, no install prompt
.\build.cmd    # self-contained dist\DualSenseLab.exe
```

Options of the exe: `--tray` (do not open the panel), `--portable` (do not offer to install),
`--install`, `--uninstall`, `--quiet` (no dialogs, with the previous two), `--quit` (close the running copy).

The icon is generated: `powershell -File tools\make-icon.ps1`.

## Test

```powershell
dotnet test tests\Tests
```

CI ([tests.yml](.github/workflows/tests.yml)) builds with warnings as errors, runs the tests, then
installs the built exe, starts it, opens the panel and uninstalls it. The runner has no controller:
check triggers, haptics and the virtual gamepad by hand.

Close games with anti-cheat first: a source run creates a virtual gamepad.

README screenshots show made-up data only. Regenerate them in the same commit as a visible UI change.

## Add a game

Add `games/<id>.json` ([format](games/README.md)) and a row to **Supported games** in the README.
The file is built into the exe, and the tests validate it.

## Release

Bump `<Version>` in [src/Lab/Lab.csproj](src/Lab/Lab.csproj) and push to `main`.
[release.yml](.github/workflows/release.yml) runs the tests, builds the exe and publishes release `vX.Y.Z`
with `DualSenseLab.exe`. It skips versions that already have a release. Re-run via
Actions → Release → Run workflow (**force** deletes the release of the current version and rebuilds it).

There is no self-update: running a newer exe offers to update the installed copy.

## Commits

See [CLAUDE.md](CLAUDE.md#commits).
