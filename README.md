# Window Recorder

[![Build](https://github.com/max-fcan/window-recorder/actions/workflows/build.yml/badge.svg)](https://github.com/max-fcan/window-recorder/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Records one window to MP4, with sound, on Windows 11. It keeps recording that window while other windows cover it
or while you resize it, and it is light on the CPU.

![The app, with three windows to choose from](docs/screenshot.png)

- **One window only.** What covers it, and the rest of the screen, stay out of the video.
- **Light.** About 2% of the CPU at 60 fps on the laptop it was made on ([how that was measured](docs/performance.md)).
- **PC sound, microphone, or both**, mixed into one track.
- **Nothing else to install.** It uses what comes with Windows, and builds with the compiler that does too.

## Requirements

- Windows 11, version 24H2 or newer. The code uses capture features that arrived in that version.
- A graphics chip with a hardware H.264 encoder. Only Intel Iris Xe has been tested; **AMD, NVIDIA and ARM have not**.

## Install

There is no ready-made .exe: you build it on your PC, which takes one command.

1. [Download the code](https://github.com/max-fcan/window-recorder/archive/refs/heads/main.zip) and unzip it, or clone it:

   ```powershell
   git clone https://github.com/max-fcan/window-recorder.git
   ```

2. Put the folder somewhere permanent, because the Start menu entry points into it.
3. In that folder, run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

   This builds the app and adds it to the Start menu. The option applies to this one command only; it does not change
   your PC's script policy.

**To update,** replace the files with the new ones and run the same command. **To uninstall,** run it with
`-Uninstall` at the end, then delete the folder. Your recordings stay.

## Use

1. Pick a window and press **Record**. Or press **Ctrl+Alt+R** to record the window you're using.
2. Press **Stop** on the small timer, or **Ctrl+Alt+R** again.
3. Find the video in `Videos\Window Recorder`.

File names include the window's title, so check them before you share a recording. Ask people before you record them.

| Option | What it does |
|---|---|
| **PC sound** | Records everything the PC plays, not only the chosen window. |
| **Microphone** | Records the default microphone. |
| **Up to 60 fps** | On: up to 60 while a quarter of the window or more changes, and up to 30 when only small things move. Off: 30 and 15, which is lighter, but a small webcam picture will look choppy. |

## Limits

- If the PC or the app crashes while recording, that recording is lost. Until you stop, the file is named
  "(unfinished)" and can't be played.
- The frame rate varies with what happens in the window. Players handle this well, but some video editors may not.
- A minimised window doesn't redraw, so the video holds its last picture until the window is back.
- The video keeps the size the window had at the start. If you resize the window, the picture is scaled to fit.
- A Bluetooth headset used as the microphone records your voice at telephone quality. Other sound isn't affected.

## Build

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This makes `Window Recorder.exe` in the same folder. There is no project file and nothing to restore: the script calls
the C# compiler in `C:\Windows\Microsoft.NET`.

## Learn more

- [How it works](docs/how-it-works.md): the path of a picture and of the sound, and what each source file does
- [Performance](docs/performance.md): the measurements, how they were made, and what didn't help
- [Contributing](CONTRIBUTING.md): how to report a problem or send a change
- [Changelog](CHANGELOG.md)

## About

I made this for my own use, with AI help. [MIT license](LICENSE).
