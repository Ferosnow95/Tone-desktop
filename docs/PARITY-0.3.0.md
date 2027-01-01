# Parity check for 0.3.0

The feature list against what has actually been checked. [x] means a test or a CI screenshot shows it working.
[ ] means it has not been shown, whatever the code says.

Tests named here:

- UI: `app/Tone.UiTests`, the built app driven over UI Automation (`Tone.exe --demo`, real profile store in a temporary folder)
- engine: `app/Tone.Engine.Tests` and `engine/tests/chain_test.cpp`, the real chain on generated audio
- core: `app/Tone.Core.Tests`, most of it against results recorded from the Android app
- shot: a picture in the `screenshots` artifact of the CI run, at 1440x900 and 1100x700, with made-up data and meters

The runner has no audio device. Nothing here was heard by ear or played through real hardware.

## Tone

- [x] EQ curve V, U, Flat, Custom and depth: UI shapes-and-depth, curve-with-autoeq-and-parametric; core CurveAndPresetTests
- **Deliberately unlike Android:** with Parametric on, the curve and the parametric bands add up, in the sound and on the graph (Android uses the bands instead of the curve). A stored or phone profile with Parametric on and no `curveAndParametric` marker loads with the curve set to Flat, so it sounds as before. Core CurveAndPresetTests; engine curve check with AutoEQ
- [x] EQ presets for the parametric bands (Windows only), with Undo: UI eq-presets; core CurveAndPresetTests
- [x] Surround shown on the graph: core CurveAndPresetTests (the numbers); shot effects-space
- [x] Ten points, moved by arrow keys, all reached by Tab: UI graph-keyboard
- [ ] Dragging a point with the mouse (only the hit and drag maths, core GraphHitTestingDraggingAndShapes)
- [x] Parametric maths, all filter types, left, right and both: core ParametricEq, ParametricSidesAndGraphicBands; engine "Parametric EQ" (one peak)
- [ ] Parametric editor: choosing type and channel, 32 bands (UI cards-tone only adds a band and moves sliders)
- [x] Bass, Loudness, Balance: engine cases, UI cards-tone
- [x] AutoEQ exact filters reach the sound; remove, and the picker opens: engine "AutoEQ", UI switching-on-without-a-file-opens-the-picker
- [ ] AutoEQ: editing filters, fetching a profile from the index, a different one per output (shot editor, autoeq; core AutoEqStoreRoundTripAndLookup)
- [x] DDC import: UI cards-tone; sound: engine "DDC"
- [ ] DDC search: typing in the library (shot ddc; core DdcIndexStoreAndLookup)
- [x] Target curve and tilt: engine "Target curve", "Tilt"; UI cards-tone (tilt sliders)
- [x] Virtual bass, Adaptive loudness (Volume-aware loudness on the phone): engine cases, UI cards-tone
- [ ] Adaptive loudness following the Windows volume of a real device (core VolumeIsSentWhenItChanges)
- [x] Hearing match filters and test logic: engine "Hearing match", core HearingFiltersStaircaseToneAndStore; start and cancel: UI hearing-test-start-and-cancel; "not a medical test", saved per output: shot hearing
- [ ] Hearing test with sound: faint start, finishing it, result per output. On the runner the dialog says the tone could not be played

## Space

- [x] Room presets, adjustable and studio reverb: engine reverb cases, UI cards-space
- [ ] One-tap styles clicked in the app (core StylesApplyAndKeepTheNewEffects, shot styles)
- [x] Virtualizer, Depth surround, Crossfeed (7 in the engine), Stereo widening: engine cases, UI cards-space
- [ ] Crossfeed and virtualizer mode lists used in the app
- [x] Convolver: bundled and own responses, delete, normalise switch: UI cards-space; trim, minimum phase, normalise in the sound: engine "Convolver" cases

## Dynamics

- [x] Preamp card with switch; Lower preamp and Undo: UI cards-dynamics, lower-preamp-and-undo
- [x] Compressor, night mode, compander, tube, limiter: engine cases, UI cards-dynamics
- [x] Compander delay shown is the measured one: engine tests, chain_test
- [x] Dynamic bass, Analog warmth: engine cases, UI cards-dynamics
- [x] Ear safety estimates: engine "Ear safety auto guard", session checks
- [x] Scripts: three slots, reorder by keyboard, per-script switch, slider, remove: UI scripts
- [x] 31 bundled scripts, all parse and apply: engine "31 scripts are shown", core EveryBundledScriptParsesAndApplies
- [x] Script list in groups (Fix, Space, Movement, Colour, Utility): shot scripts
- [ ] Importing a script file (the button is in shot scripts, nothing presses it)

## Graph

- [x] Spectrum behind the curve, no text over the graph, L and R meters with clip lights: shot effects (demo data); engine session checks for meter and spectrum values
- [ ] Spectrum and meters moving with real audio; graph options changed in the app
- [x] Hold for original by Space: UI hold-for-original-by-space; level matching maths: core MetersAndCompareGain
- [ ] Level match judged by ear
- [x] Hero shape visualizer with its settings beside it: shot settings, diagnostics. There is no Overview, Monitor or Presets page
- [ ] The visualizer moving with sound, and its settings changed

## App

- [x] Master switches "Tone and Dynamics" and "Space", page and mini window: UI cards-*, mini-window-masters
- [ ] The same in the tray menu, the Game Bar widget and the local API (builds only)
- [x] Settings per output: Custom, Link to Global, copy to another output, Forget: UI custom-link-copy-forget
- [x] Device cards (0.3.1): off stays listed in place, Use by button, double click, menu and keyboard, one output and one input "In use": UI outputs-off-stay-listed, choose-what-plays, cards-of-devices-do-not-move, left-out-and-refused; core DeviceListTests
- [ ] The same with real devices (CI checks only disable and enable, where the runner has one)
- [x] Saved outputs list, Outputs column folded and reopened below 1250 px, Undo visible while folded: UI custom-link-copy-forget, narrow-window
- [x] Pipeline under Settings, Diagnostics, with full names, opening the effect: UI pipeline-and-self-check, settings-and-back, core EveryStageHasItsFullName
- [x] Status and failure reasons with no driver: UI no-audio-device, engine `noaudio`
- [x] Event log export: UI event-log-export
- [x] Self-check measures each effect: engine session checks. In the demo it only reports that the engine is not running
- [x] Preset list in the header: save, apply, undo, rename, delete, export, import of a phone profile: UI presets
- [x] Effect cards keep their place when switched on and off: UI cards-do-not-move
- [x] Text centred in buttons and segments, even gaps around the chosen segment, hover over a whole card, at 100 % and 150 %: UI pixels-100, pixels-150
- [x] Keyboard control of the graph: UI graph-keyboard
- [ ] Gamepad control with a controller (key mapping only: core AmountBarsAndGamepad)
- [ ] Windows notification on output change, listening reminder

CI run 52921154896 (full workflow) passed with all of the UI and engine tests named above.

In earlier runs a single change was now and then not stored (once each: a reverb slider, the Depth surround switch,
the convolver's normalise switch, which showed as on). The likely cause is Windows refusing to replace the settings
file while something else had it open; the write is now retried, and a core test holds the file open to check it.
The app log of those runs was not kept, so the cause is not confirmed.

## Soak

30 minutes each, 480 frames every 10 ms at 48 kHz from a time-critical thread, everything on, an edit every 10 s,
on shared CI runners with 4 logical processors, which are slower and noisier than a PC.

| Run | Compander | Late (> 10 ms) | Worst | Missed blocks | Non-finite | Private memory, 1 to 30 min |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | on | 0 | 8.75 ms | 0 | 0 | +15.7 MB |
| 1 | off | 0 | 8.16 ms | 0 | 0 | +15.9 MB |
| 2 | on | 106 | 28.78 ms | 0 | 0 | +15.9 MB |
| 2 | off | 0 | 5.20 ms | 0 | 0 | +16.0 MB |

The late callbacks of run 2 came mostly in one minute (105 of them); processing alone went over 10 ms 78 times.
The cause is not known. A shared runner is one possibility, not a finding.

Memory grows about 0.3 MB a minute with one step of 6 MB. No .NET collection ran in the 30 minutes, and on Linux the
test program allocates at about that rate, so this is most likely its own uncollected objects. It does not rule out a
slow leak on Windows. The soak runs the chain in the test program, not in Tone.exe and not through a device.

## Needs a person with a real PC

1. Play music: every effect by ear, level-matched compare, no clicks on edits or output switches, compander delay with video.
2. Real outputs: plug, unplug and switch devices, per-output settings, multichannel, the Windows volume.
3. Install on a clean machine with the driver; start with Windows; sleep and resume.
4. Tray menu, mini window by hand, Game Bar widget, notifications.
5. Gamepad, mouse dragging, a screen reader, other display scales.
6. Hearing test with headphones from start to finish.
7. Several hours of running, watching Tone.exe memory and dropouts.

## Known and left as it was

At 1100x700 the "Switched to ... Undo" notice lies at the bottom of the main panel while it shows, and the page makes room for it.


The local API (127.0.0.1:47820) answers with `Access-Control-Allow-Origin: *` and takes commands without
authentication, so a web page open in a browser on the same PC could control Tone. It is the same on the `tone` branch.
