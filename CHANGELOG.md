# Changelog

The newest version comes first. Dates are year-month-day.

## Unreleased

Four fixes, tested on one PC with Intel Iris Xe graphics. The CPU load is the same as before.

- The picture kept for a window that stands still can no longer be overwritten while the encoder reads it
- One more capture buffer, so comparing pictures leaves Windows enough room to draw the next one
- A graphics chip that refuses the quality settings now records without them, where recording failed before
- Sound no longer clicks when it comes back loud after a gap

## 1.0.0 - 2026-12-31

First public version.

- Records one window to MP4 (H.264 and AAC), even when it is covered or resized
- Records PC sound, the microphone, or both
- Two speeds, chosen by how much of the window changes: 60 and 30 fps, or 30 and 15
- Skips pictures when a window redraws without changing
- Ctrl+Alt+R starts and stops a recording from any app
