# Third-party code under the GPL

The native audio engine in `app/src/main/cpp`, the impulse responses in `app/src/main/assets`
and the JNI classes in `app/src/main/java/me/timschneeberger/rootlessjamesdsp` come from:

- **libjamesdsp / JamesDSPManager** by James Fung (james34602). Its licence file is the GPL version 2
  (`app/src/main/cpp/libjamesdsp/Main/LICENSE`); RootlessJamesDSP and TarnDSP distribute it as part of GPL-3.0 apps.
- **RootlessJamesDSP** by Tim Schneeberger (ThePBone), GPL-3.0.
- **TarnDSP**, a fork of RootlessJamesDSP, GPL-3.0, from which the files were taken. The Shizuku capture
  helper in `app/spaceeq/capture` is derived from it as well.

Changes made here: a per-channel peak measurement ahead of the output limiter and a non-blocking
processing entry point; the Kotlin interface is reduced to the functions used.

Because Tone links this code, the combined application is distributed under the GNU GPL version 3
(`licenses/GPL-3.0.txt`).

## Bundled scripts and DDC files

`assets/Liveprog` and `assets/DDC` come from RootlessJamesDSP / TarnDSP (GPL-3.0). Each script keeps the
author and licence notice it carries. Scripts whose notice reserves commercial rights are not included.

The parameter parser for LiveProg scripts, the listening dose estimate and the volume handling follow the
same projects.

The native sources differ from upstream: a script that returns invalid samples is switched off, and the
vacuum tube drive is applied after the effect is enabled, in decibels.
