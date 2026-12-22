# esp32cam-snapshot

Takes a JPEG picture with the AI-Thinker ESP32-CAM's own camera, an OV2640, every five seconds, and prints how big it is and its first and last bytes. The picture is in the board's PSRAM, where a program can do with it what it likes: put it on a card, or send it over a serial port.

**Not yet tried on a real board: no ChipSharp program has taken a real picture yet.** The camera's clock comes from the chip's 160 MHz PLL, which none has started on a real board either. So run [esp32cam-i2s-probe](../esp32cam-i2s-probe/README.md) first: if it does not print `PASSED`, this example cannot work, and it is the PLL to look at and not the camera.

## Wiring

Nothing to wire: the camera is on the board's connector. Its ribbon goes all the way in, and the connector's latch closes over it.

| Board | To |
|---|---|
| the 24-pin camera connector | the OV2640's ribbon |

The camera's pins are on no header, but for `IO0` (GPIO 0): the camera's clock goes out on it while the program runs, so leave the header pin open and the MB's **IO0** button alone.

## Build, flash, read the result

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32CamSnapshot.dll -t esp32-cam
chipsharp flash bin\Release\net10.0\Esp32CamSnapshot.dll -t esp32-cam
```

It takes **24.3 KB** of IRAM, where the code runs, and **69.5 KB** of DRAM, 64 KB of it what the camera's bus keeps for a picture on its way in (`build` says `iram 24.3 KB of 128 KB (19.0%), dram 69.5 KB of 192 KB (stack 16 KB reserved)`), and 32 KB of the PSRAM for the picture. Flashing the board through its ESP32-CAM-MB, and what to do when esptool cannot connect, is in [esp32cam-blink](../esp32cam-blink/README.md#build-flash-simulate).

Then open the MB's serial port in any terminal at **115200 baud**, 8 data bits, no parity, 1 stop bit. This is what it should print, with other sizes:

```
The camera is ready: pictures of 320 x 240
Picture 1: 8214 bytes. It starts 255 216 255 224 0 16 74 70 73 70 and ends 255 217: a JPEG
Picture 2: 8390 bytes. It starts 255 216 255 224 0 16 74 70 73 70 and ends 255 217: a JPEG
```

Every JPEG file starts with 255 216 and ends with 255 217; 74 70 73 70 are the letters JFIF. The size changes with what the camera sees: point it at a plain wall and at something with a lot of detail, and the second should be clearly bigger. That is the simplest sign that the pictures are real.

| What it prints | What it means | What to do |
|---|---|---|
| `no camera answers` | Nothing answers on the camera's register bus | Take the power off, press the ribbon in again, close the latch. If it stays: the I2S clock (the probe), then another camera |
| `it is not an OV2640` | The board came with another camera | This driver does not know it |
| `sends no pictures` | It answers, but no picture begins or ends in a second | Report it: its clock or VSYNC does not get through |
| `the camera's pictures are empty` | Pictures begin and end, with nothing in them | Report it: HREF or PCLK does not get through |
| `came damaged` three times | What comes is no JPEG | Another supply first; then report it. If it is so every time, the chip may put the bytes in another order than Espressif's driver says |
| `too big` | The picture needs more than 32,768 bytes | More compression: `new Ov2640(CameraModule.Esp32Cam, Ov2640Size.Qvga, compression: 20)` |
| `faster than the chip could store` | Bytes were lost | Report it: it should not happen at these clocks |

The first picture can be dark or tinted, as the camera is still adjusting itself to the light.

## How far it is proven

It builds, and in Espressif's QEMU, which boots the image with the chip's own ROM and has the board's PSRAM but no camera, it prints `No picture: no camera answers...` every five seconds and goes on. The driver and the chip's code for taking a frame ran on the PC over a made-up camera, with real JPEG files ([Camera](../../docs/components/camera.md#how-far-it-is-proven)). Everything the real camera does is for the board to show.

`diagram.json` is the board alone, on Wokwi's `board-esp32-cam`: not tried there.
