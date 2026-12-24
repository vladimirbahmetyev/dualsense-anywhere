---
name: add-game
description: Add a game to DualSense Lab as a plugin in the games folder - find its process, anti-cheat and default gamepad layout, study its sounds and gameplay in YouTube videos, and pick the trigger and haptic effects that suit it. Use whenever the user names a game they want supported, set up or tuned ("добавь игру", "хочу поиграть в ...", "сделай профиль под ...", "подбери эффекты для ...", "какая раскладка в ..."), even if they do not say "plugin".
---

# Add a game

The result is `games/<id>.json`, a row in **Supported games** of the README, and the plugin installed
and tried by the user. Talk to the user in Russian. The format and field names are in
[games/README.md](../../../games/README.md); read it first, and `games/silver-palace.json` as the example.

## 1. Facts about the game

Search the web for each fact and keep the source. Do not fill gaps from memory: a wrong process name means
the profile never turns on, and a wrong button label misleads the user in the panel.

| Fact | Where |
|---|---|
| Native DualSense support | PCGamingWiki, the store page. If the game has it over USB, say so first: the user may not need a plugin, and a virtual Xbox pad would hide the native effects |
| Process name | The running game is the best source: `Get-Process \| Where-Object MainWindowTitle \| Select-Object Name, MainWindowTitle`. Launchers and `*-Shipping` differ. Otherwise PCGamingWiki or SteamDB, marked as unconfirmed |
| Anti-cheat | PCGamingWiki, Are We Anti-Cheat Yet |
| Gamepad it accepts | Xbox 360 works almost everywhere. `DualShock4` only for games with PlayStation icons: rumble does not reach the app through it yet |
| Default layout | See below |

## 2. Default layout

Look for the official controls page, a wiki, or a screenshot of the settings screen. Prefer the current
version of the game: layouts change in patches. Translate Xbox names: A Cross, B Circle, X Square,
Y Triangle, LB L1, RB R1, LT L2, RT R2, View Create, Menu Options.

Labels are short, in Russian, two meanings at most ("Атака / действие"). Leave out a button that has no
confirmed action, it shows as free. If there are several schemes, take the default and name it in `notes`.
Show the user the table and ask them to correct it: they have the game open and you do not.

## 3. What the game sounds like

The point is a list of events worth feeling, not a list of all sounds. Fewer is better: effects that fire
all the time blur into noise.

1. Search YouTube for gameplay without commentary ("no commentary", "ambient", "combat", "sound design")
   and note time stamps for: footsteps on several surfaces, hits and parries, mount or vehicle, rain and
   wind, damage taken, a ready ability, dialogue.
2. Never download video or audio, and do not save a recording of it. To measure a moment, ask the user
   to play it in a visible browser window (background tabs do not play) and read the numbers from the sound:
   `dotnet run --project tools/sound -c Release -- listen <browser process> 30`. Music and voice-over added by
   the author spoil the numbers, and video compression changes high frequencies, so rain can look different.
3. The game itself is a better source as soon as the user can run it. Ask for a minute of the event with
   nothing else going on.

## 4. Choose effects

Ids, keys and ranges are in `src/Lab/Catalog.cs`, or at `http://127.0.0.1:5178/api/effects` while the app runs.

| In the game | Effect |
|---|---|
| Rumble from the game is a dull hum | `game-hits` |
| Walking and running are audible | `sound-steps` |
| Riding a horse | `sound-hooves`, `mount` = the mount button |
| Melee, clangs, parry | `sound-hits` |
| Weather with rain | `sound-rain` |
| Dodge or dash | `dash`, `button` = the button from the layout |
| One sound that matters (parry, ultimate ready) | `sound-events`, or `sound-confirm` when a button precedes it. The user teaches the sound in the panel |
| Vehicles or explosions, nothing above fits | `sound-haptics` with an equalizer |

Triggers, one per side, by what L2 and R2 do: gun `weapon`, `pistol`, `rifle`, `magazine`; bow `bow`, `tremble`;
aim or block `feedback`; car `brake`, `abs` on L2 and `slope` on R2; charge `charge`; hold `tension`;
click on L2 and pull on R2 together `click-pull`.

Check before writing:

- Haptic effects stack, but not with `Rumble` ones (`sound-rumble`): the motors are the same.
- Start with three or four effects at default values. List a value only when there is a reason for it.
- A shooter needs no `sound-hits`: its button rule is made for melee.
- For a multiplayer game use input, rumble, sound and screen only. Never read its memory or files.
  `Safe` stays on and a plugin cannot turn it off.

## 5. Write and check

1. Write `games/<id>.json` and the README row. `notes` in Russian: which layout, what is unconfirmed.
2. `dotnet test tests\Tests` validates every plugin.
3. For a quick try without a build, put the file in `%APPDATA%\DualSenseLab\games` and restart the app; the panel
   lists errors. Remove that copy afterwards: it overrides the built-in one.
4. Ask the user to walk, fight and talk for a few minutes, then open the **Что вибрирует** tab. For anything that
   fires for no reason, or stays silent, use the `debug-sound` skill.

Finish with a short summary: effects and why, what is confirmed and what is a guess, what to try in the game.
Commit, push and release only when the user asks.
