---
name: debug-sound
description: Find out why DualSense Lab vibrates for no reason, stays silent or lags on game sounds, and fix the detector (steps, hooves, hits, rain, taught sounds). Use whenever the user complains about a vibration in a game - "фантомная вибрация", "дождь работает во время разговора", "шаги не чувствуются", "последнюю минуту были вибрации кроме шагов", "отстаёт от звука" - or wants a new sound recognized, even if they do not say which effect it is.
---

# Debug game sound

Answer three questions in order: which effect fired, what it heard, which rule let it through. Tuning
thresholds before the first question is answered fixes the wrong effect: "phantom rain" once turned out to be
hits, then hooves, then a dash bound to the button that skips dialogue. Talk to the user in Russian.

The tool is `tools/sound`; it prints numbers and saves no audio.

```powershell
dotnet build tools/sound -c Release -v q
$sound = "tools\sound\bin\Release\net8.0-windows\sound.exe"
& $sound history                                  # what vibrated in the running app, newest first, with settings
& $sound listen <game process> 30                 # what the detectors hear right now
& $sound replay <recording folder> sound-steps sound-hits:sense=0.3   # detectors and effects on a recording
```

## 1. Which effect

Run `history` at once: it keeps 40 entries and is lost when the app restarts. Match the times with what the user
says they were doing. "Во время разговора" matters: note the time now and count back.

- Not in the history: the app did not do it. Think of the game's own rumble (`game`), Steam Input, another tool.
- `game-hits`, `game`: the game sent rumble. Not a sound problem.
- `dash`: a button press. Compare the `button` setting with the layout of the game.
- `L2` or `R2` in the side column: a trigger mode that trembles while held.
- `sound-*`: go on.

If it happens right now, watch buttons and history together through `http://127.0.0.1:5178/api/live` (server-sent
events, `input.buttons` and `felt.log`). Rapid Cross with no stick is dialogue.

## 2. What it heard

`listen` prints a line every two seconds; `%APPDATA%\DualSenseLab\log.txt` has a line for each start and end of rain.

| Effect | Lets a sound through when | Usual false alarm |
|---|---|---|
| `sound-steps` | a short knock in the center, in a steady rhythm, left stick held | music with a beat |
| `sound-hooves` | knocks in uneven pairs every ~0.6 s; a softer rule for 20 s after the mount button | speech after that button was pressed for something else |
| `sound-hits` | a sharp onset within 0.7 s of a button, 2.5 s in a series or after rumble | syllables after an interact button. The history shows the reason |
| `sound-rain` | even hiss at 7-14 kHz, louder than about -81 dB against the game, for 5 s | the game's own quiet noise (-91 to -95 dB, evenness above 0.8), wind, waterfall |
| `sound-events` | a match with a taught fingerprint | similar sounds: more samples, or `sound-confirm` |

Real rain lasts minutes in one piece. Many bursts of a few seconds are a false alarm or an edge case, and which one
only the user can tell: ask if it was raining.

If the numbers are not enough, ask the user to record the event: **Выучить звуки** → **Начать запись**, a minute, the
microphone button right after the event. Recordings land in `%APPDATA%\DualSenseLab\recordings`. They hold the
sound of a commercial game: they stay on this computer and never go into git. Ask what is on the recording before
drawing conclusions; do not guess "riding" from the rhythm.

## 3. Fix the rule

Prefer, in this order:

1. A setting the user can change now (`sense`, `when`, `button`). Say which slider and where.
2. A signal that separates the cases, such as the stick, the button, rumble, or speech. It beats a threshold because
   it holds in other scenes and games.
3. A threshold, placed in the middle of a gap you measured. Write the numbers of both sides in a comment. No gap, no
   threshold: look for another feature.

Limits: external signals only (input, rumble, sound, screen), never the memory or files of a game. The speaker
channels stay silent.

Then prove both directions, because every fix for a phantom can kill the real thing:

- `replay` the same recordings before and after. The real events must stay in the same places. `replay` runs each effect
  alone and assumes the hero walks, so it does not show steps giving way to hits or the stick rule.
- Add a test in `tests/Tests/SoundTests.cs` with synthesized sound: one case that must fire, one that must not. If
  synthetic sound does not trigger the detector, compare its numbers with the real ones and fix the sound, not the
  detector.
- Run all tests: `dotnet test tests\Tests -warnaserror`.

## 4. Lag

The haptics output alone takes about 12 ms and cannot go much lower; capture and detection come on top. For rhythmic sounds raise
**Опережение** (`lead`) in steps of 5 ms; it acts only after the rhythm is caught. A single hit cannot be predicted
from sound: use a button effect.

## 5. Hand over

Build and install so the user can try it in the game, and keep their active effects and unsaved values: read
`active` from `/api/live` before, and send each one to `POST /api/start` (`id`, `side`, `values`) after. Do not install
while a recording is running (`sound.seconds` is not null).

Say what fired and when, why, what changed, and what was not checked. A quiet half a minute is not proof: ask the user
to repeat the situation, and read `history` again. Commit and release only when asked.
