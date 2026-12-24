# Game plugins

One file per game. The file name is the id: lowercase letters, digits and hyphens, for example
`silver-palace.json`. Files from this folder are built into the exe. Your own go to
`%APPDATA%\DualSenseLab\games`; a file with the same name replaces the built-in one.
The app reads plugins at startup and lists files with errors in the panel.

```json
{
  "name": "My Game",
  "process": "MyGame-Win64-Shipping",
  "antiCheat": "EasyAntiCheat",
  "pad": "Xbox360",
  "notes": "Для стандартной раскладки.",
  "effects": [
    { "id": "game-hits", "values": { "punch": 0.8 } },
    { "id": "click-pull" }
  ],
  "controls": { "R1": "Рывок", "Square": "Атака" }
}
```

| Field | Required | Meaning |
|---|---|---|
| `name` | yes | Name in the panel, up to 60 characters |
| `process` | yes | Process name without `.exe`, as in Task Manager → **Details** |
| `antiCheat` | no | Name of the anti-cheat. The panel shows it next to the ban warning |
| `pad` | no | `Xbox360` (default), `DualShock4` or `Off` |
| `notes` | no | One or two sentences for the panel, in Russian |
| `effects` | no | Effect `id`, and optionally `values` and `side` (`L2`, `R2`, `both`, for triggers; the same trigger effect may be listed once per side). Omitted values keep their defaults |
| `controls` | no | What a button does in the game, in Russian. Anything not listed is shown as free |
| `sounds` | no | Sounds to recognize: `name`, `samples` (1 to 8 fingerprints in base64), optional `button`, `reaction` (`Hit`, `Ring`, `Double`, `Rise`, `Trigger`) and `strength` (0 to 1) |

Teach sounds in the panel, then copy `Sounds` of the profile from `%APPDATA%\DualSenseLab\settings.json`,
with field names in lowercase. Fingerprints are numbers, not audio: do not add recordings of a game to the repository.

Effect ids and value ranges are in [Catalog.cs](../src/Lab/Catalog.cs), or at
`http://127.0.0.1:5178/api/effects` while the app runs.

Control names: `L1` `R1` `L2` `R2` `L3` `R3` `Up` `Down` `Left` `Right` `Square` `Cross` `Circle`
`Triangle` `Create` `Options` `PS` `Mic` `TouchLeft` `TouchRight` `SwipeUp` `SwipeDown` `SwipeLeft`
`SwipeRight` `Shake`.

A plugin cannot remap buttons, press keys or turn safe mode off: those stay the player's choice.
Changes made in the panel are stored in the player's settings, not in the plugin.
