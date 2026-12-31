# Performance

Every number here comes from one PC, on December 30, 2026 unless it says otherwise:

- Intel i7-1185G7 (4 cores, 8 threads) with Intel Iris Xe graphics
- Windows 11, 1080p screen at 60 Hz

## How it was measured

**CPU** is the processor cycles the app used (`QueryProcessCycleTime`), divided by what all 8 threads could do at the
processor's nominal speed. So 1% is a hundredth of the whole processor, not of one core. Work done for the app by
Windows' desktop process (`dwm.exe`) or by the kernel isn't counted.

Runs lasted 2 to 5 seconds, so treat differences under about 15% as noise. The test programs aren't in this repository.

## Results

| What is recorded | CPU |
|---|---|
| Moving window at 60 fps, with sound | 1.7 to 2.1% |
| Window that doesn't change | 0.05 to 0.2% |
| Small video, 60 fps limit, then 30 | 1.24%, then 0.63% |
| Small video, 30 fps limit, then 15 | 0.77%, then 0.37% |
| Window that redraws the same picture at 60 fps, without and with the comparison | 1.5 to 1.9%, then 0.65 to 0.85% |

At 60 fps the cost was roughly 0.77% encoding, 0.42% colour conversion, 0.32% capture and 0.25% sound.

Size matters little for the CPU: ten times as many pixels cost 25 to 38% more. The graphics chip does more work,
though. Its encoder went from 1.7% to 14.9% busy at 60 fps.

### Changes made after those runs

- The shader that converts colours made moving content 13 to 16% cheaper.
- A window that keeps redrawing the same picture went from 0.26% to 0.17% at the 30 fps setting.

The test windows only reached about 40 fps during these last runs. On December 31 the current version was measured at a
full 60 fps, as the median of six runs: **2.1%** with the whole window moving, and 1.4% with a small area moving.

## What didn't help

| Idea | Result |
|---|---|
| Rewriting the same steps in C++ | 1.35% instead of 1.46%, within the noise |
| Giving the encoder RGB pictures directly | 1.51% instead of 1.55%, and more work for the 3D part of the chip |
| Using Intel's encoder without Media Foundation | about the same time per picture |
| Windows' efficiency mode (EcoQoS) | about 30% more cycles |
| Handling pictures in groups | worse |
| Faster encoder settings, or reading the sound less often | no gain |

## Not tested

AMD, NVIDIA and ARM PCs, and screens faster than 60 Hz.
