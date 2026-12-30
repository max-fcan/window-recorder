# Window Recorder

Records one window to MP4 with sound on Windows 11, even when the window is covered or resized. It is light on the
CPU and there is nothing else to install.

![The app, with three windows to choose from](screenshot.png)

## Install

1. Download this repository and put the folder somewhere permanent: the Start menu entry points into it.
2. In that folder, run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

   This builds the app with the C# compiler that comes with Windows and adds it to the Start menu. The option
   applies to this one command only; it does not change your PC's script policy.

To update, replace the files with the new ones and run the same command. To uninstall, add `-Uninstall` to it, then
delete the folder. Your recordings stay.

## Use

- Pick a window, then press **Record**. Or press **Ctrl+Alt+R** to record the window you're using, and again to stop.
- Recordings go to `Videos\Window Recorder`. File names include the window's title, so check them before sharing.
- **Up to 60 fps** records at up to 60 while a quarter of the window or more changes, and up to 30 when only small
  things move. Turned off, it is 30 and 15: lighter, but a small webcam picture will look choppy.
- **PC sound** records everything the PC plays, not only the chosen window.
- Ask people before you record them.

## Limits

- Windows 11 only. Tested on one Intel laptop; AMD, NVIDIA and ARM are untested.
- If the PC or the app crashes while recording, that recording is lost. Until you stop, the file is named
  "(unfinished)" and can't be played.
- The frame rate varies with what happens in the window. Players handle this well, but some video editors may not.
- A Bluetooth headset used as the microphone records your voice at telephone quality. Other sound isn't affected.

## Performance

About 2% of the CPU at 60 fps with sound, for a moving 1600×900 window on an i7-1185G7 laptop with Intel Iris Xe
graphics, and under 1% when the window is still. Measured as processor cycles over all 8 threads.

## How it works

`GpuVideo.cs` keeps every picture on the graphics chip: Windows' own window capture, colour conversion, then the
hardware H.264 encoder. Pictures are only handled when the window redraws, and an app that keeps redrawing the same
picture is noticed and skipped. `Recorder.cs` runs the recording and mixes the sound (AAC, 48 kHz, 192 kbit/s).

## About

I made this for my own use, with AI help. MIT license.
