# Bundled sound assets

Copied unchanged from Tone for Android 0.3.3.2 (`app/src/main/assets`). `NOTICE-JamesDSP.md` and `GPL-3.0.txt` beside
this file are its notices.

| Files | From | Licence |
|---|---|---|
| `Liveprog/*.eel` | RootlessJamesDSP / TarnDSP; scripts with `author: Ali` were written for Tone | GPL-3.0; each keeps the author and licence notice in its header |
| `DDC/*.vdc` | RootlessJamesDSP / TarnDSP | GPL-3.0 |
| `Convolver/*`, `hrtf_short.flac`, `hrtf_long.flac` | libjamesdsp / JamesDSPManager, through TarnDSP | GPL, see the notice |
| `ddc_index.txt` | a list of the file names in jadilson12/Viper4Android-presets and programminghoch10/ViPER4AndroidRepackaged; the files themselves are downloaded when chosen and are not bundled | file names only |

Scripts whose notice reserves commercial rights are not included.

The factory presets in `../Presets` are not from Android: they are Tone profiles built from the equalizer curves of
FxSound's factory presets (`Installer/Resources/Factsoft/*.fac`, AGPL-3.0). Only the EQ is kept.
