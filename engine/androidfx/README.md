# tone_afx

The effects that Tone for Android gets from the platform, ported from the Android Open Source
Project: environmental reverb and virtualizer (LVM), loudness enhancer, and dynamics processing.
The interface is `include/tone_afx.h`.

## Source

Repository: https://android.googlesource.com/platform/frameworks/av, `media/libeffects`.

| Part | Tag | Commit |
|---|---|---|
| `lvm/lib`, `lvm/wrapper` | android-16.0.0_r4 (the library is no longer in the android-17 tags) | 22fd1c5d895e45a49df5582a4b345d8e3b75e46b |
| `dynamicsproc`, `loudness` | android-17.0.0_r2 | 358ba8a2ab5cfa9316d24bce62fe5f3fd42dc50e |

## Licences

All ported and copied files carry the Apache License 2.0 (checked file by file), which is
compatible with GPL-3 and AGPL-3. NOTICE texts: `NOTICE` and `third_party/lvm/NOTICE`.
Android's dynamics processing uses Eigen (MPL-2.0); Eigen is not used or included here.
`compat/` holds small stand-ins written for this library for the Android headers that LVM expects.

## Local changes

LVM library (`third_party/lvm`, otherwise as published; `Android.bp` and tests left out):

- filters are reused when settings change (`resetBiquad`), so that nothing is allocated while
  processing;
- `Common/lib/LVM_Types.h` includes `<map>`;
- two variable length arrays have a fixed size, and `__builtin_ctz` is written out (MSVC);
- local `extern` declarations of the constant tables say `const`, as their definitions do (MSVC links by it).

Ported into `src/` (see the header of each file):

- `dynamics.cpp`: stereo only, own FFT, no allocation while processing; bins above the last EQ band
  take the input gain.
- `loudness.cpp`: a plain stereo loop; a new target gain is approached over some milliseconds.
- `reverb.cpp`: the reverb delay (pre-delay) works; Android's LVM reverb ignores it. A new decay
  time and HF ratio, level and HF level are approached block by block, to avoid clicks.
- `virtualizer.cpp`: the strength is approached block by block.

## How it matches Tone on Android

- Order: reverb, loudness, virtualizer, dynamics. Tone creates dynamics, reverb, virtualizer,
  loudness; AudioFlinger places them by their flags (reverb and loudness "insert first",
  virtualizer and dynamics "insert last").
- Reverb: as on Android, reflections level and reflections delay do nothing. Decay is limited to
  7000 ms.
- Virtualizer: LVM ConcertSound for headphones, with the 2 dB headroom the wrapper applies. It is
  more than widening: it filters each channel into the other and adds delayed reflections. There is
  no speaker (transaural) mode, as on Android.
- Bass boost is not ported: Tone does not use it.
- Dynamics: the frequency resolution variant with the default 10 ms frame, that is a block of 512
  at 44.1 and 48 kHz, 1024 at 88.2 and 96 kHz, 2048 at 176.4 and 192 kHz, with half of it
  overlapping.
- The limiter works on the RMS level of a block. It is not a peak limiter and samples can exceed
  0 dBFS; the caller has to guard the output.

## Rates and delay

LVM has tables for 8, 11.025, 12, 16, 22.05, 24, 32, 44.1, 48, 88.2, 96, 176.4 and 192 kHz. Another
rate takes the nearest one, which shifts filter frequencies and times by the ratio.

Only dynamics adds delay: 256 frames at 44.1 and 48 kHz, 768 at 88.2 and 96, 1792 at 176.4 and 192
(`tone_afx_latency_frames`).

## Building

C++20, no GNU extensions. `CMakeLists.txt`, or in a vcxproj: the files in `sources.txt`, the include
folders from `CMakeLists.txt`, and `_USE_MATH_DEFINES;NOMINMAX`. Tests: `tests/run_tests.sh` (clang
on the host, Zig and Wine for the Windows build).

## Known limits shown by the tests

The tests assert these at their measured values (the same as Android), not at the textbook target.

- Reverb decay: measured RT60 is longer than asked for (+21 %, +22 %, +64 % in the three rooms).
  This is the LVM algorithm, which is left as Android has it.
- Compressor, lowest band (up to 140 Hz): only two FFT bins wide at 48 kHz, so a low tone leaks
  into the next band; the curve is off by up to 3.5 dB. The other bands are within 0.02 dB.
