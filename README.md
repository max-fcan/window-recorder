<p align="center">
  <img src="docs/icon.svg" width="88" alt="">
</p>
<h1 align="center">Window Recorder</h1>
<p align="center">
  Record a single window on Windows 11, with sound, and nothing else on your screen.
</p>
<p align="center">
  <a href="#install"><b>Install</b></a> ·
  <a href="#use">Use</a> ·
  <a href="docs/how-it-works.md">How it works</a> ·
  <a href="docs/performance.md">Performance</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>
<p align="center">
  <a href="https://github.com/max-fcan/window-recorder/actions/workflows/build.yml"><img src="https://github.com/max-fcan/window-recorder/actions/workflows/build.yml/badge.svg" alt="Build status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT license"></a>
</p>
<p align="center">
  <img src="docs/screenshot.png" width="100%" alt="Window Recorder with three open windows to choose from. The one called Sunset over the lake is selected, next to a red Record button.">
</p>

Pick a window, press **Record**, and get an MP4 of that window. You can keep working: other windows can cover it and
you can resize it, and the video still shows only the window you chose.

- **One window only:** whatever covers it, and the rest of your screen, stay out of the video.
- **Light:** about 2% of the CPU at 60 fps on the laptop it was made on. See [how that was measured](docs/performance.md).
- **Sound included:** what the PC plays, your microphone, or both mixed together.
- **One shortcut:** <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>R</kbd> starts and stops recording the window you're using.
- **Nothing else to install:** it uses what comes with Windows, down to the compiler that builds it.
- **Private:** no account and no internet connection. Recordings stay on your PC.

## Install

You need **Windows 11, version 24H2 or newer**, and a graphics chip that can encode H.264 video.

1. [Download the code](https://github.com/max-fcan/window-recorder/archive/refs/heads/main.zip) and unzip it somewhere
   permanent, because the Start menu entry points into that folder.
2. Open a terminal in the folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

3. Open **Window Recorder** from the Start menu.

The command builds the app on your PC, since there is no ready-made .exe, and adds it to the Start menu. The
`Bypass` option applies to this one command only and doesn't change your PC's script policy.

> [!NOTE]
> Only Intel Iris Xe graphics have been tested. If you try it on AMD, NVIDIA or ARM, please
> [say how it went](https://github.com/max-fcan/window-recorder/issues/new/choose).

<details>
<summary>Update, uninstall or only build</summary>

- **Update:** replace the files with the new ones and run the same command.
- **Uninstall:** run the command with `-Uninstall` at the end, then delete the folder. Your recordings stay.
- **Only build:** run `build.ps1` the same way. It makes `Window Recorder.exe` in the same folder.

</details>

## Use

1. Pick a window and press **Record**, or press <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>R</kbd> in the window you want.
2. Press **Stop** on the small timer, or the same shortcut again.
3. Find the video in `Videos\Window Recorder`.

| Option | What it does |
|---|---|
| **PC sound** | Records everything the PC plays, not only the chosen window. |
| **Microphone** | Records the default microphone. |
| **Up&nbsp;to&nbsp;60&nbsp;fps** | Up to 60 while a lot of the window changes, up to 30 when only small things move. Off halves both: lighter, but a small webcam picture will look choppy. |

File names include the window's title, so check them before you share a recording. Ask people before you record them.

## Good to know

- If the PC or the app crashes while recording, that recording is lost: until you stop, the file can't be played.
- A minimised window doesn't redraw, so the video holds its last picture until the window is back.
- The video keeps the size the window had at the start. If you resize the window, the picture is scaled to fit.
- The frame rate varies with what happens in the window. Players handle this well, but some video editors may not.
- A Bluetooth headset used as the microphone records your voice at telephone quality. Other sound isn't affected.

## Documentation

- [How it works](docs/how-it-works.md): the path of a picture and of the sound, and what each source file does
- [Performance](docs/performance.md): the measurements, how they were made, and what didn't help
- [Contributing](CONTRIBUTING.md): how to report a problem or send a change
- [Changelog](CHANGELOG.md): what changed in each version

## License

[MIT](LICENSE). I made this for my own use, with AI help.
