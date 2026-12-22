# Camera bus

```csharp
var hertz = CameraBus.Open(xclk: 0, pclk: 22, vsync: 25, href: 23,          // the ESP32-CAM's camera
    data0: 5, data1: 18, data2: 19, data3: 21, data4: 36, data5: 39, data6: 34, data7: 35, frequency: 20_000_000);
// ... the camera is told over I2C what to send ...
if (CameraBus.Capture(frame, out var length) == CameraBusResult.Done)
{
    // frame[..length] is one whole frame, byte for byte as the camera sent it
}
```

A small camera sensor sends its pictures on a parallel bus: eight data lines, a pixel clock (PCLK) that says when a byte
is there, HREF, high while bytes count, and VSYNC, which changes between two pictures. The chip gives the camera its own
clock (XCLK). `CameraBus` is that bus alone: it takes one frame at a time and hands its bytes over as they came. What the
bytes mean, and how the camera is told what to send, is the camera's driver's job. For the ESP32-CAM's OV2640 that is
`Ov2640` ([Camera](../components/camera.md)), which most programs use instead of this.

**Not yet tried on a real board.**

| Member | What it does |
|---|---|
| `CameraBus.Open(xclk, pclk, vsync, href, data0 ... data7, frequency)` | Starts the bus on its twelve pins, and the camera's clock at the fastest rate the chip makes at or below `frequency`. Gives that rate |
| `CameraBus.Capture(frame, out length, timeoutMilliseconds = 1_000)` | Waits for the next whole frame and puts it in `frame`. It waits at most the timeout for the frame to begin, and as long again for it to end |
| `CameraBus.Close()` | Stops the bus and the camera's clock |

| `CameraBusResult` | What happened | `frame` and `length` |
|---|---|---|
| `Done` | The whole frame came | All of it, and its length |
| `NoFrame` | VSYNC did not change in time: no camera, or one with no power or no clock | As they were; 0 |
| `NoData` | VSYNC changed, but no byte came | As they were; 0 |
| `TooBig` | More bytes came than the buffer, or the chip, can take | The first bytes, as many as fit; how many came, 32,768 at most |
| `Overrun` | The camera sent faster than the chip could store: bytes were lost | As they were; 0 |
| `Controller` | The chip's side failed, or what it stored cannot be a camera's bytes | As they were; 0 |

A frame that lost bytes is never given as a good one, and a wait always ends.

## What a picture costs in RAM

The chip's DMA stores a frame in the chip's own RAM first, whole, and it is copied to the program's buffer once it is
over. So the program never has to keep up with the camera: neither a slow PSRAM nor an interrupt handler in the middle of a frame
loses a byte. (A handler that starts just as a frame ends and outlasts the pause before the next one can cost that one its
first bytes.) The buffer can be anywhere, the ESP32-CAM's PSRAM too, which the DMA itself cannot reach.

The price is **2 bytes of internal RAM for each byte of the biggest frame**, as the ESP32 stores each byte in 16 bits. The
runtime keeps 64 KB for it, all the time, in any program that uses a camera:

| | |
|---|---|
| The biggest frame | 32,768 bytes, whatever fills it up counted in |
| Internal RAM the bus takes | 64.4 KB of the ESP32-CAM's 192 KB of DRAM |
| What is left for the program's static fields and its stack | about 127 KB (the heap is elsewhere: the PSRAM and SRAM1) |

That is enough for JPEG pictures of 400 x 296: Espressif's own driver sets aside 23.7 KB for one, and 15.4 KB for 320 x 240.
It is not enough for a raw picture: 320 x 240 pixels of 2 bytes are 150 KB, which would take 300 KB of internal RAM.
A program that does not use a camera has none of this.

## Which boards have it

A target whose file says `"camera": true`, with the pins each line can be on (`"pinFunctions"`, `camera.xclk` to
`camera.data7`): the AI-Thinker ESP32-CAM (`esp32-cam`) so far. `chipsharp check` refuses it on every other:

```
ChipSharp.Hardware.CameraBus (the Ov2640's bus) needs a chip whose camera bus ChipSharp drives, on a board with a camera, and the target 'uno' has none (no "camera": true in its file)
```

It refuses a constant pin that is not the line's, too, and a camera in an interrupt handler. A program that uses `Wifi` on
the ESP32-CAM has no camera yet, and `check` says so. The camera is the native code's alone: a build for the interpreter
(`--engine interpreter`) is refused too ("ChipSharp.Hardware.CameraBus is the native code's only, and this build of the
target 'esp32-cam' is for the interpreter").

## What cannot be used together

| With a camera on the ESP32 | |
|---|---|
| `I2s` | The camera takes I2S bus 0 whole. Bus 1 is free for a microphone or an amplifier; `check` refuses bus 0, and so does the chip when the bus is not a constant |
| `I2c`, `I2cTarget` | An `Ov2640` keeps one of the two I2C buses for the camera's registers (bus 1, or as told). The other is the program's; `check` refuses the camera's |
| `Adc` | Works, but starting it disturbs two of the camera's data lines for a moment (ESP32 errata 3.12). In a program with a camera `Adc.Input` starts it, so call that before the first picture. The first `Adc.Input` in the middle of a picture, from an interrupt handler, stops the program with a message |
| `Pwm`, `Spi`, `Uart`, `PulseCounter`, `Bitstream`, `Storage` | Nothing in common but the pins. The camera uses no interrupt of the chip's, so it takes none from them |
| `SdBus`, `SdCardSdio` (the microSD slot) | Other pins, and one clock in common, the chip's PLL: whichever opens first starts it, once, so a picture can go on a card |
| GPIO 0 | The camera's clock. `check` refuses it for anything else in a program with a camera. The MB's IO0 button shorts it to ground: leave it alone while pictures are taken |

## The ESP32

The bus is I2S0 in its camera mode (`esp32_camera.h` in `src/ChipSharp.Runtime.Esp32`, with the reference manual's
sections). Its clock comes from the chip's 160 MHz PLL alone, which the first `Open` starts, as `I2s` does; the CPU stays
on the 40 MHz crystal. No ChipSharp program has started that PLL on a real board yet:
[esp32cam-i2s-probe](../../examples/esp32cam-i2s-probe/README.md) shows whether it works.

- **XCLK** is the I2S module's own clock, put out on GPIO 0, the only pin of the board that can: 160 MHz over an even
  number, so 20 and 10 MHz exactly. The LED PWM, which other drivers use for it, would be past the manual's limit at this
  chip's 40 MHz (5 MHz at most), and an OV2640 needs 6.
- **PCLK** must be an eighth of XCLK or less: the manual's rule for an I2S that follows somebody else's clock. At an XCLK of
  20 MHz that is 2.5 MHz, 2.5 million bytes a second. The camera's driver sets the camera to that.
- **A frame** is what comes between two falling edges of VSYNC while HREF is high, so VSYNC may be high during a picture or
  between two.
- **Lost bytes** show in the I2S's own flags: its FIFO full, or its DMA out of blocks. Both are looked at while the frame
  comes, and when both are there the frame counts as one that lost bytes.

## How far it is proven

| What | How |
|---|---|
| Finding a frame's start and end, unpacking it, the limits, the timeouts, and each result | The chip's own C code (`esp32_camera.h`, `esp32_camera_frame.h`) run on the PC over a made-up I2S, DMA and camera: whole frames with VSYNC either way round, too big, with lost bytes, with none, with VSYNC stuck, with interrupt handlers in between |
| The registers | Read a second time against the ESP32's reference manual, field by field. No simulator has this part of the chip |
| A chip with no camera | In Espressif's QEMU: `NoFrame` after the timeout, no hang |
| **A real camera** | **Never**: no frame has come through this bus yet |

What only a board can show: that the PLL starts, that the I2S takes bytes in the order Espressif's driver says, that XCLK's
high and low times are even enough for the camera (45 to 55%), and that the camera's bytes come clean over its short ribbon.

## Coming later

- Raw pictures (RGB565, grayscale), copied while they come instead of after.
- Bigger pictures, and a camera in a program that uses `Wifi`.
- The ESP32-S3's camera peripheral, which is another one.
