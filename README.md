<p align="center">
  <img src="docs/icon.png" width="96" alt="">
</p>

<h1 align="center">DualSense Lab</h1>

<p align="center">
  DualSense in games that only support Xbox controllers: virtual gamepad, adaptive triggers, precise haptics and per-game profiles.
</p>

<p align="center">
  <a href="https://github.com/vladimirbahmetyev/dualsense-anywhere/actions/workflows/tests.yml"><img src="https://github.com/vladimirbahmetyev/dualsense-anywhere/actions/workflows/tests.yml/badge.svg" alt="Tests"></a>
  <a href="https://github.com/vladimirbahmetyev/dualsense-anywhere/actions/workflows/release.yml"><img src="https://github.com/vladimirbahmetyev/dualsense-anywhere/actions/workflows/release.yml/badge.svg" alt="Release"></a>
  <a href="https://github.com/vladimirbahmetyev/dualsense-anywhere/releases/latest"><img src="https://img.shields.io/github/v/release/vladimirbahmetyev/dualsense-anywhere" alt="Latest release"></a>
</p>

<p align="center">
  <img src="docs/panel.png" width="800" alt="The panel: game profiles, a controller diagram with free and remapped buttons, and a live view of what the controller is doing">
</p>

## Download

| Platform | File | |
|---|---|---|
| Windows 10/11, x64 | [DualSenseLab.exe](https://github.com/vladimirbahmetyev/dualsense-anywhere/releases/latest/download/DualSenseLab.exe) | single exe: installs itself or runs without installing |

All versions: [Releases](https://github.com/vladimirbahmetyev/dualsense-anywhere/releases).

This is an early version, developed with one DualSense on one PC. You need:

- a DualSense or DualSense Edge connected **by USB** (Bluetooth is not supported);
- [ViGEmBus 1.22](https://github.com/nefarius/ViGEmBus/releases) for the virtual gamepad. The driver is
  no longer developed. Effects work without it.

## Install

Run the exe and choose **Установить** (install) or **Запустить без установки** (run without installing).
Releases are not code-signed, so SmartScreen may warn: **More info → Run anyway**.
It installs for the current user (no admin rights), adds a Start menu shortcut and an entry in
**Installed apps**. Uninstall from there or from the tray menu; profiles are kept unless you tick the box.

The UI is in Russian only for now.

## Anti-cheat warning

**In multiplayer games with anti-cheat, third-party tools can get your account banned.** The app does
not touch game files or memory, but an anti-cheat may object to a virtual gamepad as well.

Every profile has **Безопасный режим** (safe mode), on by default: the app only acts as a gamepad and
never presses keyboard keys. It lowers the risk, it does not remove it.

## Usage

The app lives in the tray. A click on the icon opens the panel in the browser
(`http://127.0.0.1:5178`, reachable only from this PC); the right-click menu has profiles,
**Запускать вместе с Windows** (start with Windows), uninstall and exit.

| Section | What it does |
|---|---|
| **Профили игр** (game profiles) | Saves the active effects, their settings and the gamepad type. A profile bound to a game turns on when the game starts and off when it exits |
| **Поддерживаемые игры** (supported games) | Game plugins: turn each one on or off, open the folder for your own |
| **Кнопки и жесты** (buttons and gestures) | A diagram of what each button does in the game and what is free. Remaps buttons, clicks on either half of the touchpad, swipes and a shake |
| **Геймпад для игр** (gamepad for games) | What games see: Xbox 360, DualShock 4 or nothing virtual. Start the game after choosing |
| Effects | Over 50 effects to turn on and tune: trigger modes and presets, rumble, four-point localized vibration, scenes, precise haptics, lights |

The right column shows the live state: force per trigger zone, finger position, motors, lights and
the exact bytes sent to the controller.

### Supported games

| Game | Anti-cheat | What the plugin sets up |
|---|---|---|
| Silver Palace | AntiCheatExpert | Rumble becomes short precise hits, L2 clicks, R2 pulls. Labels for the default layout (Scheme 1) |

Other games work too: create a profile in the panel. Each supported game is one JSON file with ready
settings, no code. To add your own, put a file into `%APPDATA%\DualSenseLab\games` and restart the
app; the format is in [games/README.md](games/README.md). A plugin cannot turn safe mode off or press
keyboard keys.

| Effects |
|---|
| <img src="docs/effects.png" width="560" alt="Firmware trigger modes, each with a description and a switch"> |

Known gaps: rumble from the game does not reach the controller in DualShock 4 mode, and gyro and
touch positions are not passed to games.

### Precise haptics

They need the DualSense audio device to be enabled in Windows: `mmsys.cpl` → **Playback** →
**Show Disabled Devices** → **Enable**. The app sends silence to the speaker channels. Regular rumble and
precise haptics drive the same motors, so only one of them works at a time.

## How it works

```
DualSense ──USB──► DualSense Lab ──► virtual Xbox 360 / DualShock 4 ──► game
    ▲                    │                                               │
    └── triggers, haptics, lights ◄────────── rumble from the game ◄─────┘
```

- Triggers, rumble and lights are one HID report. A trigger effect is 11 bytes over 10 zones of
  travel, and the controller firmware runs it.
- Precise haptics are audio: channels 3 and 4 of the DualSense sound device are the left and right
  motors.
- The virtual gamepad uses ViGEmBus through [ViGEm.Client](https://github.com/nefarius/ViGEm.NET).
- Games are recognized by process name only.
- Profiles and the log are in `%APPDATA%\DualSenseLab`.

## Privacy

No telemetry, no network requests, no update checks. The panel is served from this PC to this PC.

## Development

```powershell
.\run.cmd     # run from source
.\build.cmd   # dist\DualSenseLab.exe
```

Layout, tests and releases: [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE).

## Credits

Trigger effect encoding: [TriggerEffectGenerator](https://gist.github.com/Nielk1/6d54cc2c00d2201ccb8c2720ad7538db)
by John "Nielk1" Klein (MIT). Report layout: the Linux `hid-playstation` driver.
Libraries: [HidSharp](https://www.zer7.com/software/hidsharp), [NAudio](https://github.com/naudio/NAudio),
[ViGEm.Client](https://github.com/nefarius/ViGEm.NET).

Not affiliated with Sony or Microsoft. DualSense and DualShock are trademarks of Sony Interactive Entertainment.
