# jamesdsp.dll

The sound engine of Tone for Android, built for Windows. `src/` and `assets/` are copied from
[Ferosnow95/Tone](https://github.com/Ferosnow95/Tone) at commit `7db1a868` (`app/src/main/cpp` and
`app/src/main/assets`). Licences: `licenses/`, and the files next to the code.

    pip install ziglang==0.17.1
    python3 engine/jamesdsp/build.py            # build/jamesdsp/jamesdsp.dll
    python3 engine/jamesdsp/build.py --tests    # also the host test programs
    python3 engine/tests/run_dsp_tests.py       # --runner wine, or --host after build.py --host --tests

Zig targets `x86_64-windows-gnu` with the baseline x86-64 instruction set (SSE2, no AVX). The DLL imports only
kernel32 and the Universal CRT and exports only `tone_jdsp_*` (`include/tone_jdsp.h`).

## Changes to the copied code

- `Effects/eel2/cpthread.h`: on Windows, its own names for the pthread functions, a recursive mutex type and
  static initialiser, a `const` attribute argument and a final newline.
- `libjdspimptoolbox/main/JdspImpResToolbox.c`: the JNI include and functions are left out when `TONE_NO_JNI` is
  defined.

The Android JNI wrapper is not copied. `src/tone_jdsp.c` and `src/tone_jdsp_ir.c` replace it.
