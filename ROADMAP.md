# Tone for Windows: roadmap

Tone is a Windows-first rebuild of FxSound: the same audio engine (virtual driver, audiopassthru, DfxDsp) under a new native WinUI 3 app. Licence stays AGPL-3.0.

Progress lives in `PROGRESS.md`. Work top to bottom, tick items as they land, and keep that file current so any session can pick up where the last one stopped.

## Stack

- **App:** C# WinUI 3 on the latest stable Windows App SDK (2.x) and the latest .NET. Unpackaged is fine to start. Use Mica (`MicaBackdrop`), the WinUI `TitleBar`, `NavigationView`, `InfoBar`, `TeachingTip`, `ContentDialog` (destructive actions only) and Community Toolkit `SettingsCard`/`SettingsExpander`. Always pick the newest release of every package.
- **Engine:** `engine/ToneEngine` is a native C++ DLL that wraps the existing `audiopassthru/` and `dsp/` code behind a small flat C API (`tone_*` functions, plain structs, callbacks). The app calls it through P/Invoke (`LibraryImport`). Don't rewrite the DSP; extend it.
- **Driver:** reuse the signed FxSound Audio Enhancer driver from `Installer/Drivers`. Don't touch the driver.
- **CI:** GitHub Actions on `windows-latest` builds the engine (MSBuild, x64) and the app (`dotnet build`) on every push. Linux sessions can't compile WinUI, so CI is the build check: after each push, read the run with `gh run list` / `gh run view --log-failed` and fix errors before moving on.

## Look (match the design canvas)

Warm dark palette over Mica, solid colours only, no gradients, strong type, minimal text.

| Token | Value |
|---|---|
| base (window / Mica tint) | #1F1E1D |
| shell (main panel) | #262624, border #34332F |
| card | #30302E, border #3E3D39 |
| raised / pressed | #3A3935 |
| dividers | #33322F |
| strong border | #4A4943 |
| text / secondary / labels | #FAF9F5 / #C2C0B6 / #9C9A92 |
| values | #DEDCD1 |
| accent (used sparingly: active output, focus, response line) | #D97757 |
| clipping / warning / destructive | #F87171 / #F5B759 / #D93F45 |

- Font: Segoe UI Variable (Inter for mockups). Title 22/600, card title 16/600, body 13, label 12/500.
- 8px corner radius everywhere, 6px for rows and segment tabs. Circles only for device nodes, ports and status dots.
- Headers are one line: title plus a grey qualifier separated by "·" (never "/"). Header controls are 32px tall.
- Primary button: light fill (#FAF9F5) with dark text. Secondary: outlined. Destructive: full-width red at the bottom of its panel.
- Toggles are 34×20 rounded rectangles (6px), on = light fill.

## Screens

Left rail (60px, 40px square items): Overview, Sources, Effects, Presets, Monitor; at the bottom, a processing on/off button and Settings. Main shell in the centre, details column (about 280px) on the right sitting directly on Mica.

1. **Overview:** output card (device node with volume ring, name, connection type, volume slider, output picker, mute); thin-bar spectrum; effect cards (name, toggle, slider, value) for the current chain; 10/31-band EQ with curve presets (Flat, V, U, Custom) and a Depth slider. Right column: session, signal chain list, recent switch with Undo.
2. **Sources:** cards grouped as Outputs (in failover priority order, drag to reorder), Inputs and Apps. Each card has a toggle in the top-right (outputs: use this output; inputs/apps: process with Tone), device node, name, connection type, and a stats line (priority · volume). Excluded devices are dimmed and never auto-selected; this fixes Steam Streaming Speakers grabbing the default. Right column: volume, balance, use with Tone, failover priority stepper, effects (Global / Custom / Bypass), preset, Bluetooth codec and mode (only what the driver allows), format, delay. Exclude and Forget device at the bottom.
3. **Effects:** back button plus "Effects · <source>"; Custom / Link to Global; Copy to…; Add effect. Signal chain drawn as ports and links on a dotted field, steps in order: AutoEQ, Equalizer, Bass, Fidelity, Reverb, Spatial, Limiter (always last). Below it, a grid of every effect with toggles: the original FxSound effects (Fidelity, Ambience, Surround, Dynamic Boost, Bass, EQ) and the new ones (AutoEQ, Reverb, Spatial audio, Crossfeed, Compressor, Limiter). The right column always starts with **Chain response**: the combined frequency response of the whole chain (accent line) against the Harman target (dashed), updating live, plus the AutoEQ headphone picker and switch. Under it sit the selected effect's settings, then Remove from chain.
4. **Presets:** list (name, type, used by, mini curve, modified) with Import, Export, New from current. Factory presets are locked (editing makes a copy). Right column: name, curve, applies to (sources), Apply, Duplicate, Export, Delete.
5. **Monitor:** spectrum with 0 dBFS line and clipped bars in red; L/R meters with dBTP peak and LUFS; clip log (time, source, band, peak, what happened). Right column: auto-headroom toggle, current trims, learning speed, limiter ceiling, reset.
6. **Settings:** rows grouped into General, Appearance, Devices and failover, Bluetooth, Keyboard shortcuts, Audio engine, About and support, keeping every existing FxSound option (startup, always on top, updates, notifications, help tips, theme, language, prioritize new devices, hotkeys, preset import/export/reset, debug logs, changelog, help, feedback, version). Right column: jump list plus resets.

**Outside the main window**

- **Tray flyout:** processing switch; connected outputs only, in priority order, with the active one marked in accent and showing its volume; modes (Music, Movies, Games, Voice); quick effect toggles; Open and Mini. The right-click menu has Turn off, Next output, Mode, Preset, Open and Exit.
- **Mini mode:** a small always-on-top window that replaces FxSound's Lite view.
- **Handheld layout (GPD Win 5, 1280×720 at 150%):** turns on automatically below 8 in, or from Settings. LB/RB switch sections, the D-pad and A pick an output, LT/RT change volume, X changes mode, Y mutes. Uses big tiles.
- **Xbox Game Bar widget:** a full widget (volume, outputs, mode, effects) and a compact pinned one. Do this last; it needs its own packaged widget project.

## Phases

0. Solution layout (`app/Tone.sln`, `app/Tone` WinUI project, `engine/ToneEngine`), a Windows CI workflow, a README section on building.
1. Engine C API covering what FxSound does today: init/shutdown, power, effect values, EQ bands and band count, presets (load, save, export, import), list devices, set output, spectrum values. Add device exclusion and failover priority on top of the existing `DeviceConfig` priority logic.
2. App shell: Mica, TitleBar, rail navigation, theme resources holding the tokens above, shared controls (device node, toggle, slider, card, segmented control).
3. Overview, Sources and Effects wired to the engine.
4. Presets, Monitor and Settings.
5. Tray flyout, mini mode, global hotkeys, start with Windows.
6. New DSP: limiter with auto-headroom, chain response calculation (frequency response of the active chain), AutoEQ (AutoEq project profiles, Harman target), reverb, spatial (HRTF), crossfeed, compressor.
7. Handheld layout, then the Game Bar widget.

## Rules

- Commits and code never mention AI tools. Author every commit as the repo owner (`git -c user.name="Ali Zafar" -c user.email="Ferosnow95@users.noreply.github.com"`), with no co-author trailers.
- Small commits, pushed often. Update `PROGRESS.md` in the same commit as the work.
- Don't break the existing FxSound build under `fxsound/`. The new app lives beside it until it replaces it.
- If a step can't be verified (no Windows here), say so in `PROGRESS.md` and lean on CI.
- Leave `audiopassthru/` and `dsp/` untouched where possible; wrap them from `engine/`. Any change inside them gets a "needs review" note in `PROGRESS.md`.
- Work happens on the `tone` branch; `main` stays a clean mirror of upstream.
