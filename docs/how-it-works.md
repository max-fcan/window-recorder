# How it works

The app has two parts: a small window to choose what to record, and a recorder that runs on its own thread.

| File | What it does |
|---|---|
| [`App.cs`](../src/App.cs) | The app window, the small timer shown while recording, and Ctrl+Alt+R |
| [`Main.xaml`](../src/Main.xaml), [`Pill.xaml`](../src/Pill.xaml) | How those two windows look |
| [`Recorder.cs`](../src/Recorder.cs) | Runs one recording: decides when a picture is written, captures and mixes the sound |
| [`GpuVideo.cs`](../src/GpuVideo.cs) | Everything that touches a picture: capture, comparison, colour conversion, encoding |
| [`Com.cs`](../src/Com.cs) | Calls Direct3D and Media Foundation functions directly, by slot number |
| [`Native.cs`](../src/Native.cs) | Other Windows functions, and the list of windows you can record |

## The path of a picture

```mermaid
flowchart LR
    A[Window redraws] --> B[Windows Graphics Capture]
    B --> C{Changed?}
    C -- no --> D[Skipped]
    C -- yes --> E[Colour conversion]
    E --> F[H.264 encoder]
    F --> G[MP4 file]
```

Pictures stay on the graphics chip from start to finish. The processor only gives the orders.

1. **Capture.** Windows hands over a picture each time the window redraws. The title bar and borders are left out.
2. **Comparison.** Some apps redraw the same picture again and again. Comparing every pair would cost about half as
   much as encoding, so normally one picture in 16 is compared with the one before it. After a match, every picture
   is compared until 16 in a row were different. A picture that wasn't compared counts as changed, so a real change is
   never thrown away as a duplicate.
3. **Colour conversion.** A small shader turns the screen's colours (RGB) into the encoder's (NV12, BT.709). It can't
   scale, so a resized window goes through Windows' own video processor, as does everything on a chip that can't run
   the shader.
4. **Encoding.** Media Foundation runs the hardware H.264 encoder at constant quality and writes the MP4.

### Timing

MP4 stores how long each picture lasts, so a picture is written only once the next one arrives and its end is known.
When nothing changes for a second, the current picture is written again so that sound never waits long for video.

### Two speeds

Windows reports which parts of the window changed. While they add up to a quarter of the window or more, recording runs
at full speed. After a second of smaller changes it drops to half, and the next big change brings full speed back.

## The path of the sound

PC sound and the microphone are captured with WASAPI as 48 kHz stereo, each on its own thread, and encoded as AAC at
192 kbit/s.

- **Keeping time.** Windows says when each packet of sound happened, on the same clock as the pictures. Gaps are
  filled with silence. A sound card's clock runs slightly fast or slow, so now and then a packet is made one sample
  longer or shorter to stay in step.
- **Mixing.** Two sources together can be too loud for the file. The volume then dips over 5 ms and comes back over
  200 ms, instead of cutting off the peaks.
- **Bluetooth headsets.** While a headset's microphone is in use, it plays everything at telephone quality. PC sound is
  then taken from the apps, before it reaches the headset.
- **Changing devices.** If the default device changes or disappears, capture moves to the new one.

## Ending a recording

Until you stop, the file is named "(unfinished)". An MP4 can't be played without the index written at the end, so the
file gets its real name only after that. If an error stops the recording, the unfinished file is deleted.
