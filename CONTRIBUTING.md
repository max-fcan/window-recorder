# Contributing

Problem reports and small, focused changes are welcome.

## Report a problem

[Open an issue](https://github.com/max-fcan/window-recorder/issues/new/choose) and say which Windows version and
graphics chip you have. Reports from AMD, NVIDIA and ARM PCs help the most, because the app has only been tested on
Intel. That includes reports that it works.

Issues are public. Don't attach a recording or a file name that shows something private.

## Send a change

1. Fork the repository and make a branch.
2. Build with `build.ps1`, then try the app by hand (see below).
3. Open a pull request that says what changes for the person using the app, and what you tested it on.

GitHub builds every pull request. That only shows that the code compiles: there are no automated tests.

### What to try by hand

Record each of these for a few seconds and watch the result:

- a window that doesn't move, then changes once just before you stop: the last change must be in the video
- a window that is covered, resized, or minimised and brought back
- a video with sound: picture and sound must match at the end as well as at the start
- PC sound and the microphone together

If a change is meant to make the app lighter, measure before and after on the same content.
[Performance](docs/performance.md) says how the existing numbers were made.

### Things to know about the code

- It must build with the C# compiler that ships with Windows, so the language is **C# 5**: no `?.`, no `$"..."`, no
  `nameof`.
- No packages and no other downloads.
- `Com.Call` and `Com.Try` call Windows' graphics functions by slot number. A wrong number or a missing argument
  crashes the app without a message, so check each one against the Windows SDK headers.
- [How it works](docs/how-it-works.md) explains the rest.
