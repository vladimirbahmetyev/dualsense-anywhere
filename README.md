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
  <img src="docs/panel.png" width="800" alt="The panel: a game preset, the effects that are on, effects driven by the game sound, and a live view of what the controller is doing">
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
never presses keyboard keys. It lowers the risk, it does not remove it. Media controls still work: they are
commands to Windows, not key presses.

## Usage

The app lives in the tray. A click on the icon opens the panel in the browser
(`http://127.0.0.1:5178`, reachable only from this PC unless you turn on [phone access](#phone-access)); the right-click menu has profiles,
**Запускать вместе с Windows** (start with Windows), uninstall and exit.

**Игровые пресеты** (game presets) is the main tab. Pick a game, everything below is about it:

| Section | What it does |
|---|---|
| **Игра** (game) | Saves the active effects, their settings and the gamepad type. A profile bound to a game turns on when the game starts and off when it exits |
| **Курки** (triggers) | A mode for L2 and another for R2, each with its own settings: resistance, click, bow, automatic fire and more. Kept per game |
| **Во время игры**, **Звук игры** (during the game, game sound) | Effects driven by the rumble and the sound of the game |
| **Кнопки и жесты** (buttons and gestures) | A diagram of what each button does in the game and what is free. Remaps buttons, clicks on either half of the touchpad, swipes and a shake to gamepad buttons, media controls (volume, mute, play/pause, tracks) or keyboard keys |
| **Выучить звуки** (teach sounds) | Records a fight, teaches the app a sound (a parry, a ready ultimate) and picks the response |
| **Геймпад для игр** (gamepad for games) | What games see: Xbox 360, DualShock 4 or nothing virtual. Start the game after choosing |
| **Поддерживаемые игры** (supported games) | Game plugins: turn each one on or off, open the folder for your own |

The other tabs:

| Tab | What it does |
|---|---|
| **Библиотека эффектов** (effect library) | What the controller can do: trigger modes and presets, rumble, four-point localized vibration, precise haptics, scenes. Over 50 effects to turn on and tune |
| **Свет** (lights) | The light bar and player LEDs |
| **Телефон** (phone) | Opens the panel on a phone in the same home network |
| **Что вибрирует** (what vibrates) | A live bar for every active effect and a history of the last 40 vibrations: when, which effect, how strong, how long and, for hits, why. Helps to find the one that fires for no reason |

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

### Game sounds

The app can listen to the game and turn what it hears into haptics. Eight effects under **Звук игры** do it
in different ways. **Удары**, **Шаги**, **Копыта** and **Дождь в игре** each react to one kind of event and work together; the
first two rows pass everything through:

| Effect | What it reacts to |
|---|---|
| **Звук в точную хаптику** | All sound, through a six-band equalizer with live levels: watch which band jumps and set how strong it feels. Steady sound such as music is filtered out, turn **Глушить ровные звуки** down to feel rain. **Глушить голос** weakens speech and melody but keeps steps and hits |
| **Звук в обычную вибрацию** | The same on the regular motors |
| **Шаги** (steps) | Footsteps under music and speech: short knocks in the center of the stereo image, in a steady rhythm, while the left stick is held. They land in the left and right palm in turn. Once the rhythm is known, the knock comes slightly ahead, so it does not lag behind the sound. Silent while the drops of **Дождь в игре** fall, unless **Под дождём** (in the rain) says otherwise |
| **Копыта** (hooves) | A gallop: knocks in uneven pairs that repeat about every 0.6 s. Takes a few seconds to catch, less after the mount button (Triangle by default), then **Шаги** goes silent. Like the steps, works only while the left stick is held |
| **Удары** (hits) | Sharp loud sounds right after an attack or block button or rumble from the game: weapon hits, clangs, parries. A single press waits for under a second, a series of presses longer; speech without rumble is ignored. A knock and a ring that fades with the sound |
| **Дождь в игре** (rain in the game) | A steady hiss at 7–14 kHz turns on small drops and turns them off a couple of seconds after the rain ends. A waterfall or strong wind can pass for rain |
| **Узнавать звуки** | Only sounds you taught it |
| **Звук и кнопки вместе** | Taught sounds, but only right after their button, for example a clang after R2 |

To teach a sound, turn on the profile of a running game, press **Начать запись** (start recording) and play.
Press the microphone button on the controller right after the event. Stop, listen to the suggestions, name
the right one. Two or three examples of the same sound work much better than one: the app keeps what they
have in common. Recognition adds about 0.1 s, and a sound buried under others can be missed.

Only the sound of the game process is captured. It needs Windows 11 (or Windows 10 build 20348). Recordings
stop after 10 minutes, about 115 MB, and stay in `%APPDATA%\DualSenseLab\recordings` until you delete them.

Known gaps: rumble from the game does not reach the controller in DualShock 4 mode, and gyro and
touch positions are not passed to games.

### Phone access

Change settings from a phone without leaving the game. It is off by default. In **Телефон** press **Включить**
(turn on), agree to the Windows prompt and scan the QR code. The prompt adds a firewall rule for this app only,
TCP port 5179, local network only.

The phone has to be in the same network and open the secret link once. Turning access off and on creates a new
link and disconnects every phone. The connection is plain HTTP, so use it in a network you trust.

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
- Game sound comes from Windows (process loopback capture), not from the game itself. A taught sound is a
  64 ms spectral fingerprint, compared with the live sound every 5 ms.
- Profiles and the log are in `%APPDATA%\DualSenseLab`.

## Privacy

No telemetry, no network requests, no update checks. Game sound is analyzed on this PC and saved only while
you record. The panel is served from this PC to this PC, and to
your phone over the local network if you turn that on.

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
