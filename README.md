# FxSound

FxSound is a digital audio program built for Windows PC's. The background processing, built on a high-fidelity audio engine, acts as a sort of digital soundcard for your system. This means that your signals will have the clean passthrough when FxSound is active. There are active effects for shaping and boosting your sound's volume, timbre, and equalization included on top of this clean processing, allowing you to customize and enhance your sound.

## General Information
* Website: https://www.fxsound.com
* Installer: https://download.fxsound.com/fxsoundlatest
* Source code: https://github.com/fxsound2/fxsound-app
* Issue tracker: https://github.com/fxsound2/fxsound-app/issues
* Forum: https://forum.fxsound.com
* [Donate to FxSound](https://www.paypal.com/donate/?hosted_button_id=JVNQGYXCQ2GPG)

## Documentation

- [Command Line Options](docs/COMMAND_LINE_OPTIONS.md)
  
## Build Instructions
### Prerequisites
* Download and install the [latest version of FxSound](https://download.fxsound.com/fxsoundlatest)
* Install [Visual Studio 2026 (toolset v145)](https://visualstudio.microsoft.com/vs)
* Install [Windows SDK](https://developer.microsoft.com/en-us/windows/downloads/windows-sdk)
* Install [Latest JUCE framework](https://api.juce.com/api/v1/download/juce/latest/windows)

FxSound application requires FxSound Audio Enhancer virtual audio driver. So, to run FxSound application built from source, we need to install FxSound which installs the audio driver.

### Build FxSound from Visual Studio
* Open [fxsound/Project/FxSound.sln](https://github.com/fxsound2/fxsound-app/blob/main/fxsound/Project/FxSound.sln) in Visual Studio
* Build the required configuration and platform and run

### Build after exporting the project from Projucer
FxSound application has three components. 
1. FxSound GUI application which uses JUCE framework
2. Audiopassthru module which is used by the application to interact with the audio devices
3. DfxDsp module which is the DSP for processing audio

Due to the some limitations with Projucer, after exporting the Visual Studio solution from Projucer, few changes have to be made in the solution to build FxSound.
1. Since the audiopassthru and DfxDsp dependency projects cannot be added to the solution when FxSound.sln is exported, open fxsound/Project/FxSound.sln in Visual Studio and add the existing projects audiopassthru/audiopassthru.vcxproj, dsp/DfxDsp.vcxproj.
2. From FxSound_App project, add reference to audiopassthru and DfxDsp.
3. If you run FxSound from Visual Studio, to let the application to use the presets, set the Working Directory to ```$(SolutionDir)..\..\bin\$(PlatformTarget)``` in FxSound_App Project->Properties->Debugging setting.

**Note:** To build x64/x86 FxSound v1.2.16.0 or older, and to build for Windows 7 from v1.2.18.0, use [JUCE 6.1.6](https://github.com/juce-framework/JUCE/releases/tag/6.1.6).

### Build for Windows 7
From v1.2.18.0, the Windows 7 build is built from the same source code with JUCE 6.1.6, using a separate Projucer project.

1. Open ```fxsound/FxSoundWin7.jucer``` in **Projucer 6.1.6**, and set the global JUCE modules path (File->Global Paths) to the JUCE 6.1.6 ```modules``` folder.
2. Save the project (File->Save Project) to export ```fxsound/ProjectWin7/FxSound.sln```.
3. Open ```fxsound/ProjectWin7/FxSound.sln``` in Visual Studio and change the Platform Toolset of FxSound_App to v145.
4. Follow steps 1-3 in the previous section to add audiopassthru.vcxproj and DfxDsp.vcxproj to the solution, add the references from FxSound_App and set the Working Directory.

**Important:** Projucer always exports the shared ```fxsound/JuceLibraryCode``` folder, so exporting FxSoundWin7.jucer overwrites the JUCE 9 versions of ```AppConfig.h```, ```BinaryData.*``` and ```JuceHeader.h```. Before building ```fxsound/Project/FxSound.sln``` again, re-export ```fxsound/FxSound.jucer``` with the latest Projucer, and do not commit the JUCE 6 versions of the ```JuceLibraryCode``` files.

## How to contribute
We welcome anyone who wants to contribute to this project. For more details on how to contribute, follow [this contributing guideline](./CONTRIBUTING.md).

## Acknowledgements
Our special thanks to Advanced Installer for supporting us with Advanced Installer Professional license to build our installer.

[![image](https://github.com/user-attachments/assets/c133fe06-619c-4c17-bce9-f1cf051c5265)](https://www.advancedinstaller.com)

This project uses the [JUCE](https://juce.com) framework, which is licensed under [AGPL v3.0](https://github.com/juce-framework/JUCE/blob/master/LICENSE.md).

Thanks to [Theremino](https://www.theremino.com) for the valuable contributions they do through major feature enhancements in FxSound.

## License
[AGPL v3.0](https://github.com/fxsound2/fxsound-app/blob/main/LICENSE)

## Tone for Windows: install

Download the latest release from https://github.com/Ferosnow95/Tone-desktop/releases:

- **Tone-Setup-x.y.z.exe** (recommended) installs Tone and the virtual audio driver it needs (the FxSound Audio Enhancer driver; skipped if it's already installed). Tone updates itself from new releases.
- **Tone-win-x64.zip** is the portable build. If the driver is missing, Tone offers to install it (one admin prompt).

Tone and FxSound share the driver, so only one of them can run at a time. If FxSound is running, Tone offers to close it.

## Tone for Windows: build and run
Tone is a Windows-first rebuild of FxSound with a WinUI 3 app on top of the same driver, `audiopassthru` and `DfxDsp` code. See `ROADMAP.md` and `PROGRESS.md` for the plan and current status. It lives on the `tone` branch and sits beside the original `fxsound/` app, which is unchanged.

Requirements: Windows 10 1809 or later, Visual Studio 2022 or newer with the "Desktop development with C++" and ".NET desktop development" workloads, and the latest .NET SDK. Running needs the FxSound virtual audio driver, installed through the normal FxSound installer.

1. Build the engine (native DLL, x64):
   ```
   msbuild engine/ToneEngine.sln /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143
   ```
   Use `v145` instead of `v143` if you have Visual Studio 2026. The DLL lands in `build/engine/x64/Release/`.
2. Build and run the app:
   ```
   dotnet build app/Tone/Tone.csproj -c Release -p:Platform=x64
   dotnet run --project app/Tone/Tone.csproj -c Release -p:Platform=x64
   ```
   You can also open `app/Tone.sln` in Visual Studio and run the `Tone` project.

GitHub Actions (`.github/workflows/windows.yml`) runs both builds on every push to `tone`.

### Running the CI build and troubleshooting
- Unzip the `Tone-win-x64` artifact somewhere writable and run `Tone.exe`. The window opens first; the audio engine starts in the background (the bar at the top says "Starting audio engine…" and gives up after 10 seconds).
- The engine needs the FxSound virtual audio driver, so install FxSound with its normal installer. Close FxSound (and any other FxSound or Tone instance) before starting Tone, because both use the same driver and only one can control it.
- Start with `Tone.exe --no-engine` to skip the engine entirely. If the window appears with that switch but not without it, the problem is in the engine; if it still does not appear, it is in the UI.
- Everything Tone does at start-up, and every error, is written to `%LOCALAPPDATA%\Tone\tone.log` (the app writes `[app]` lines and the engine writes `[engine]` lines). Unexpected errors also show a message box with the log path. Please attach that file to any bug report.
