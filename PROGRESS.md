# Progress

Read `ROADMAP.md` first. Tick items as they land; add a dated line under Log for each session.

## Phase 0: setup
- [x] `app/Tone.sln` with a WinUI 3 C# project (latest Windows App SDK, latest .NET), Mica + TitleBar showing an empty rail
- [x] `engine/ToneEngine` native DLL project (C++20, MSBuild) referencing `audiopassthru/` and `dsp/`
- [x] `.github/workflows/windows.yml` building engine + app on `windows-latest`; first green run
- [x] README: build and run section

## Phase 1: engine C API
- [x] `tone_init` / `tone_shutdown` / `tone_set_power`
- [x] effects get/set, EQ bands and band count
- [x] presets load/save/import/export
- [x] device list, set output, exclusion, failover priority
- [x] spectrum values

## Phase 2: app shell
- [x] theme resources (tokens), rail navigation, shared controls

## Phase 3: Overview, Sources, Effects
- [x] Overview wired to the engine
- [ ] Sources wired to the engine
- [ ] Effects wired to the engine
## Phase 4: Presets, Monitor, Settings
## Phase 5: tray, mini mode, hotkeys, startup
## Phase 6: new DSP (limiter + auto-headroom, chain response, AutoEQ, reverb, spatial, crossfeed, compressor)
## Phase 7: handheld layout, Game Bar widget

## Log
- 2026-12-04: Added `engine/ToneEngine` (C++20 DLL, stub `tone.h`, references audiopassthru and DfxDsp) and `engine/ToneEngine.sln`. Unverified: no CI feedback available in this session; item stays unticked until CI is green.
- 2026-12-04: Added `app/Tone.sln` and `app/Tone` (WinUI 3, unpackaged, Windows App SDK 2.7.0, .NET 11, Mica, TitleBar, empty 60px rail). Unverified: could not compile locally; verified by CI only. If .NET 11 or the 2.7.0 package fails, fall back to net10.0.
- 2026-12-04: Added `.github/workflows/windows.yml` (checkout v7, setup-dotnet v6, setup-msbuild v3, upload-artifact v7; legacy v145 projects retargeted to v143 on the command line) and README build section.
- 2026-12-04: First `windows.yml` run (47384999419) green: engine and app both build on windows-latest. Phase 0 done.
- 2026-12-04: Phase 1: `tone_init`, `tone_shutdown`, `tone_set_power`, `tone_get_power` in `engine/ToneEngine/src/engine.cpp`, plus `app/Tone/Engine/NativeMethods.cs`. A worker thread owns AudioPassthru and DfxDsp (init, 100 ms processTimer pump while power is on, restoreDefaultPlaybackDevice on power off), mirroring FxController. verified by CI (green) (watch the engine link step for unresolved externals or missing system libs).
- 2026-12-04: Phase 1: effects get/set (0..10, five FxSound effects), EQ band count, band frequency (range-checked like FxController), range and gain in `engine/ToneEngine/src/effects.cpp`, with matching `NativeMethods.cs` entries. verified by CI (green).
- 2026-12-04: Phase 1: presets (`tone_load_preset`, `tone_save_preset`, `tone_export_preset`, `tone_import_preset`, `tone_get_preset_name`) in `engine/ToneEngine/src/presets.cpp`, UTF-16 API. Import reads the name via `getPresetInfo` and copies to `<dir>\<name>.fac`, as FxController does. verified by CI (green).
- 2026-12-04: Phase 1: devices in `engine/ToneEngine/src/devices.cpp` (refresh/list, set output, preferred output, exclusion, priority order, prioritize-new, forget). State persists to `%LOCALAPPDATA%\Tone\devices.txt`; priority order and new-device rules follow `DeviceConfig`. Added a worker-thread task queue (`RunOnWorker`) in `engine.cpp` so passthru calls stay on the COM thread. Excluded devices are refused by `tone_set_output` and skipped by `tone_select_preferred_output`. Caveat: audiopassthru itself may still pick a device on its own (not edited); the app should call `tone_select_preferred_output` on device-change events. verified by CI (green).
- 2026-12-04: Phase 1: `tone_get_spectrum` (10 bands, wraps `DfxDsp::getSpectrumBandValues`; 0.01 when power is off, as `FxController`). Phase 1 complete. Verified by CI (green).
- 2026-12-04: Fixed app build (SYSLIB1051): `tone_get_device_text` binding now declares UTF-16 marshalling for its `char[]` buffer. verified by CI (green).
- 2026-12-04: Phase 2 (1/3): `app/Tone/Themes/Tokens.xaml` with every colour as Color and SolidColorBrush, radii (8 and 6), sizes, type ramp styles and the primary, secondary and destructive button styles; merged in `App.xaml`. Note: `MicaBackdrop` has no tint property, so the #1F1E1D base is a token only for now. verified by CI (green).
- 2026-12-04: Phase 2 (2/3): rail navigation. `MainWindow` has a 60px rail with 40px items (Overview, Sources, Effects, Presets, Monitor; processing toggle and Settings at the bottom) and a `Frame`. Six placeholder pages under `app/Tone/Views/` use `Controls/ShellLayout` (shell panel, one-line "Title · qualifier" header with a 32px controls slot, 280px details column). Power toggle is not wired to the engine yet. verified by CI (green).
- 2026-12-04: Phase 2 (3/3): shared controls in `app/Tone/Controls/` as UserControls: `DeviceNode` (circle with optional volume ring), `ToneToggle` (34x20, 6px radius), `ToneSlider` (restyled via theme resource overrides), `Card`, `SegmentedControl` (comma-separated `Segments`). Not yet used by any page. verified by CI (green).
- 2026-12-04: Phase 3 sub-items added. `ToneToggle` and `DeviceNode` now read brushes through `Themes/ToneBrushes.cs` (TryGetValue with hard-coded fallbacks) instead of indexing `Application.Current.Resources`. Verified by CI (green).
- 2026-12-04: Mica now tinted #1F1E1D through `Themes/TintedMicaBackdrop.cs` (custom `SystemBackdrop` with `MicaController`), set in `MainWindow`. Verified by CI (green).
- 2026-12-04: Phase 3: `app/Tone/Engine/ToneEngine.cs` managed wrapper (checked return codes, `ToneEngineException`, `IsAvailable`/`UnavailableReason`). The app initialises it on launch and shuts it down on close. If ToneEngine.dll is missing the app still starts and shows an InfoBar. `Tone.csproj` copies `build/engine/<platform>/<config>/ToneEngine.dll` into the app output when it exists (the workflow already builds the engine first). Rail power toggle now calls `tone_set_power`. Verified by CI (green).
- 2026-12-04: Phase 3 Overview (1): output card (DeviceNode, name, connection type, ComboBox of connected non-excluded outputs calling `tone_set_output`) and a 10-bar spectrum polled every 50 ms from `tone_get_spectrum` (red when clipped). Gap: no volume/mute on the output card because the engine has no volume API yet. Risk: `tone_get_spectrum` takes the engine lock, which the worker holds during `processTimer`; watch for UI stalls. Verified by CI (green).
- 2026-12-04: Phase 3 Overview (2): five effect cards (Fidelity, Ambience, Surround, Dynamic Boost, Bass) with `ToneToggle`, `ToneSlider` (0 to 10) and value, wired to `tone_get_effect`/`tone_set_effect`. The engine has no per-effect switch, so off sets 0 and on restores the last non-zero value. Verified by CI (green).
- 2026-12-04: Phase 3 Overview (3): equalizer card with band-count picker (5/10/15/20/31, `tone_set_eq_band_count`), one vertical gain slider per band (-12 to +12 dB, `tone_set_eq_band_gain`, frequency labels from `tone_get_eq_band_frequency`) and a Flat/V/U/Custom `SegmentedControl` (Flat/V/U set gains locally; moving a slider selects Custom). Gap: no Depth slider, the engine has no such control. Verified by CI (green).
- 2026-12-04: Phase 3 Overview (4): details column with a Session card (name, processing state refreshed about once a second, output) and a Signal chain list (active effects, equalizer, output) that updates when effects are toggled. Skipped for now: "recent switch with Undo" (needs output-change history in the engine) and the Depth slider. Overview ticked. Verified by CI (green).
- 2026-12-04: All commits through a163822 build green on windows-latest (run 47390480306). Not yet run on a real machine. Runtime risks to check first: style lookups in the Overview effect and EQ code still index `Application.Current.Resources["ToneValueText"/"ToneLabelText"]`; the spectrum timer may stall the UI while the worker holds the engine lock. Open engine gaps: volume/mute, EQ depth, output-change history for Undo. Next: Phase 3 Sources.
- 2026-12-04: CI now also publishes a self-contained win-x64 build (artifact `Tone-win-x64`, includes ToneEngine.dll; no .NET install needed). Run `Tone.exe` from it; FxSound's driver must already be installed.
- 2026-12-04: Startup diagnostics (1/4). Added `app/Tone/Diagnostics/Log.cs` (`%LOCALAPPDATA%\Tone\tone.log`, never throws), a native `MessageBoxW` helper, global exception handlers registered before `InitializeComponent`, and a try/catch around `OnLaunched`. The window is now created and activated first; the engine starts on a background task with a 10 s watchdog, the InfoBar shows "Starting audio engine…" meanwhile, and `MainWindow.OnEngineStateChanged()` updates the bar, the power toggle and the current page (`IEngineAware.Refresh`). New `--no-engine` switch skips engine start. Verified by CI pending.
- 2026-12-04: Startup diagnostics (2/4). `OverviewPage` implements `IEngineAware.Refresh()`: with no engine it shows a disabled, empty state and makes no engine calls; once the engine is ready MainWindow calls `Refresh()`, which rebuilds each section inside its own try/catch (logged). Spectrum timer stops itself after an exception. All `Application.Current.Resources[...]` indexers replaced by `ToneStyles.Get`/`ToneBrushes.Get` (TryGetValue with fallback). Verified by CI pending.
- 2026-12-04: Startup diagnostics (3/4). `engine/ToneEngine/src/engine.cpp`: native log lines (prefix `[engine]`) go to the same `%LOCALAPPDATA%\Tone\tone.log` (worker start, `CoInitializeEx` HRESULT, construction, `passthru.init()` result, DSP ready, shutdown). The worker now calls `CoInitializeEx(MTA)` first and `CoUninitialize` last, as FxSound's main thread does; `CoInitializeSecurity` is deliberately not called because it is process-wide and the WinUI process has already set up COM. `DfxDsp`/`AudioPassthru` are heap-allocated and constructed, initialised, pumped (`processTimer`, `restoreDefaultPlaybackDevice`) and destroyed through a SEH guard (`SehRaw`, a function with no destructible objects, so no C2712); a structured exception returns `TONE_ERR_INIT_FAILED` with the exception code logged instead of killing the process. Tasks run through `RunOnWorker` are not SEH-guarded. No changes to `audiopassthru/` or `dsp/`. Verified by CI pending.
- 2026-12-04: Startup diagnostics (4/4). README documents the log location, `--no-engine` and that FxSound must be installed and closed. Unverified on a real machine; the fixes are verified by CI (build) only once the run is green.
- 2026-12-04: Fixed startup crash "Failed to assign to property ColumnDefinition.Width": the rail and details columns used x:Double tokens where a GridLength is needed. Added `ToneRailColumnWidth` (60) and `ToneDetailsColumnWidth` (280) GridLength tokens in `Themes/Tokens.xaml` and used them in `MainWindow.xaml` and `Controls/ShellLayout.xaml`; the x:Double tokens stay for Width/Height setters. Swept every XAML file and every code-side resource lookup for the same kind of type mismatch (Double vs GridLength/Thickness/CornerRadius, Color vs Brush, Style TargetType): no others found. Verified by CI pending.
