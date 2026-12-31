# Third-party notices

Tone for Windows is distributed under the GNU Affero General Public License 3.0 (`LICENSE`). It is a fork of
[FxSound](https://github.com/fxsound2/fxsound-app) and combines it with code under the licences below. The source of
every part built from source is in https://github.com/Ferosnow95/Tone-desktop. Paths in the first column are those of
an installed copy.

## Engines

| File | Built from | Licence |
|---|---|---|
| `ToneEngine.dll` | Tone's host code with FxSound's `audiopassthru` and `dsp` (FxSound LLC) | AGPL-3.0 |
| `ToneEngine.dll` (effects ported from Android) | [AOSP `frameworks/av`, `media/libeffects`](https://android.googlesource.com/platform/frameworks/av): LVM reverb and virtualizer, loudness enhancer, dynamics processing; The Android Open Source Project and NXP Software | Apache-2.0 (`Licenses/Android-NOTICE.txt`, `Licenses/LVM-NOTICE.txt`) |
| `jamesdsp.dll` | [libjamesdsp](https://github.com/james34602/JamesDSPManager) by James Fung, as used by RootlessJamesDSP and TarnDSP | libjamesdsp's own file is GPL-2.0 (`Licenses/JamesDSP-LICENSE.txt`); distributed here as part of GPL-3.0 work (`Licenses/GPL-3.0.txt`, `Licenses/NOTICE-JamesDSP.md`) |

`jamesdsp.dll` also contains these libraries from the libjamesdsp tree, each under the notice in its source files:
EEL2 from WDL (Cockos, Nullsoft), libsamplerate (Erik de Castro Lopo), PFFFT (Julien Pommier, Hayati Ayguen and
others), dr_libs (David Reid), HPFloat (Daniel A. Atkinson, Ivano Primi), and smaller parts credited in their files.

Eigen (MPL-2.0), which Android's own dynamics processing uses, is **not** included: the port uses its own FFT.

## Data and scripts

| File | From | Licence |
|---|---|---|
| `Assets/Sound/Liveprog/*.eel` | RootlessJamesDSP / TarnDSP; scripts marked `author: Ali` were written for Tone. Each keeps its author and licence notice | GPL-3.0 |
| `Assets/Sound/DDC/*.vdc` | RootlessJamesDSP / TarnDSP | GPL-3.0 |
| `Assets/Sound/Convolver/*` (impulse responses), `hrtf_short.flac`, `hrtf_long.flac` (HRTF) | libjamesdsp / JamesDSPManager, through TarnDSP | GPL, see `Assets/Sound/NOTICE-JamesDSP.md` |
| `Assets/Sound/ddc_index.txt` | File names only, from jadilson12/Viper4Android-presets and programminghoch10/ViPER4AndroidRepackaged. The files are not bundled | |
| `Assets/Presets/*.tone.json` | The equalizer curves of FxSound's factory presets | AGPL-3.0 |
| `Assets/Tone.ico` | Tone | AGPL-3.0 |

## Audio driver

`Driver/` holds the FxSound Audio Enhancer virtual audio driver, its device tool (`fxdevcon64.exe`) and
`DfxSetupDrv.exe`, unchanged from FxSound (AGPL-3.0). Tone's `install-driver.ps1` runs them.

## Fonts

None are bundled. The interface uses Windows' Segoe fonts.

## Downloaded when asked for, not bundled

- Headphone corrections from [AutoEq](https://github.com/jaakkopasanen/AutoEq) by Jaakko Pasanen (MIT).
- DDC files from the two repositories named above, under their own terms.

## NuGet packages and runtimes

| Package | Licence |
|---|---|
| .NET runtime (self-contained publish) | MIT |
| Microsoft.WindowsAppSDK | Microsoft Software License Terms |
| Microsoft.Graphics.Win2D | MIT |
| CommunityToolkit.WinUI.Controls.SettingsControls | MIT |
| H.NotifyIcon.WinUI and the packages it brings | MIT |
| Microsoft.Gaming.XboxGameBar (Game Bar widget) | Microsoft Software License Terms |
| Microsoft.NETCore.UniversalWindowsPlatform (Game Bar widget) | MIT |
