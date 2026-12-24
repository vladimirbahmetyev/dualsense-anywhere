# DualSense Lab

DualSense effects, a virtual gamepad and per-game profiles for Windows (C#, .NET 8, WinForms tray,
local web panel). Repository conventions mirror
[Custom-windows-mixer](https://github.com/vladimirbahmetyev/Custom-windows-mixer) and
[PC-Doctor](https://github.com/vladimirbahmetyev/PC-Doctor).

## Commits

English only, subject and body.

**Subject:** `<scope>: <summary>`, at most 72 characters, no trailing period.

- `<scope>` is the version for a commit that bumps it (`0.2.0: ...`), otherwise the area:
  `effects`, `engine`, `gamepad`, `mapper`, `profiles`, `games`, `panel`, `tray`, `installer`, `tests`, `ci`, `docs`.
- `<summary>` is imperative and lowercase. Name the user-visible effect, not the file you touched.

**Body** (skip it for trivial changes): a blank line after the subject, wrapped at 72. Lead with why,
then what changed; a `- ` bullet per change. Trailers go last.

One logical change per commit. A version bump ships with the change it releases; the version lives
only in `<Version>` of `src/Lab/Lab.csproj`.

## Rules

- Anything an anti-cheat may object to (keyboard input, reading game memory) must be off while the
  profile's `Safe` flag is on. Safe is the default.
- Never read memory or files of a multiplayer game. External signals only: input, rumble, sound, screen.
- Everything specific to one game lives in `games/<id>.json`. Plugins are data only: no code, no key
  presses, no way to turn `Safe` off.
- The DualSense speaker channels stay silent.
- No audio recorded from a game in the repository, only fingerprints. Tests synthesize their sounds.
- Do not start or restart the app while a game with anti-cheat is running.

## README

- English, concise, written for a user first. Order: what it is, Download, Install, Usage, How it
  works, Development. Build, test and release steps live in CONTRIBUTING.md.
- No marketing words, no emoji. UI labels in bold, with a translation while the UI is Russian only.
- Update it in the same commit when behavior or requirements change.

## Language

- The UI is Russian. Code comments are in Russian.
- `.ps1` files are UTF-8 **with BOM**: Windows PowerShell 5.1 reads BOM-less files as ANSI.
