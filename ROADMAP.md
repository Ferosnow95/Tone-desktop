# Tone for Windows: roadmap

Tone is a Windows-first rebuild of FxSound: the same virtual driver and `audiopassthru`, a WinUI 3 app, and the effects of Tone for Android. Licence stays AGPL-3.0. Progress is in `PROGRESS.md`.

## Parts

- `app/Tone`: the WinUI 3 app. `app/Tone.Core`: everything that needs no Windows, tested on any OS.
- `engine/ToneEngine`: C++ host around `audiopassthru/` and `dsp/`, with the effects ported from Android (`engine/androidfx`).
- `engine/jamesdsp`: the Android app's sound engine as `jamesdsp.dll`.
- `widget/ToneGameBar`: the Xbox Game Bar widget. `installer/`: Inno Setup.

## 0.3.0 (done, waiting for a run on real hardware)

Effects parity with Tone for Android 0.3.3.2, the new Effects page, `.tone.json` presets, migration from 0.2.1, notices, install and update checks in CI.

## Next

- Try on real hardware: driver, sound of every effect, migration, notifications, Game Bar widget.
- Export a profile from the phone app (it has no export yet).
- Handheld layout for the GPD Win 5.

## Rules

- Commits are authored by the repo owner, with no trailers.
- Leave `audiopassthru/`, `dsp/` and `fxsound/` alone.
- If something cannot be verified, say so in `PROGRESS.md`.
