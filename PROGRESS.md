# Progress

Read `ROADMAP.md` first. Tick items as they land; add a dated line under Log for each session.

## Phase 0: setup
- [ ] `app/Tone.sln` with a WinUI 3 C# project (latest Windows App SDK, latest .NET), Mica + TitleBar showing an empty rail
- [ ] `engine/ToneEngine` native DLL project (C++20, MSBuild) referencing `audiopassthru/` and `dsp/`
- [ ] `.github/workflows/windows.yml` building engine + app on `windows-latest`; first green run
- [ ] README: build and run section

## Phase 1: engine C API
- [ ] `tone_init` / `tone_shutdown` / `tone_set_power`
- [ ] effects get/set, EQ bands and band count
- [ ] presets load/save/import/export
- [ ] device list, set output, exclusion, failover priority
- [ ] spectrum values

## Phase 2: app shell
- [ ] theme resources (tokens), rail navigation, shared controls

## Phase 3: Overview, Sources, Effects
## Phase 4: Presets, Monitor, Settings
## Phase 5: tray, mini mode, hotkeys, startup
## Phase 6: new DSP (limiter + auto-headroom, chain response, AutoEQ, reverb, spatial, crossfeed, compressor)
## Phase 7: handheld layout, Game Bar widget

## Log
- 2026-12-04: Added `engine/ToneEngine` (C++20 DLL, stub `tone.h`, references audiopassthru and DfxDsp) and `engine/ToneEngine.sln`. Unverified: no CI feedback available in this session; item stays unticked until CI is green.
- 2026-12-04: Added `app/Tone.sln` and `app/Tone` (WinUI 3, unpackaged, Windows App SDK 2.7.0, .NET 11, Mica, TitleBar, empty 60px rail). Unverified: could not compile locally; verified by CI only. If .NET 11 or the 2.7.0 package fails, fall back to net10.0.
- 2026-12-04: Added `.github/workflows/windows.yml` (checkout v7, setup-dotnet v6, setup-msbuild v3, upload-artifact v7; legacy v145 projects retargeted to v143 on the command line) and README build section. BLOCKER: this session's GitHub API access to Ferosnow95/tone-desktop is disabled (HTTP 403 from `gh api`), so CI runs could not be read. git push works. Next session must check the first run and fix failures.
