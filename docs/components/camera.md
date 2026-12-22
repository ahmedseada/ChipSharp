# Camera (OV2640)

```csharp
var camera = new Ov2640(CameraModule.Esp32Cam);     // the ESP32-CAM's own camera, 320 x 240
var buffer = Buffer(32_768);
if (camera.Open() && camera.Capture(buffer, out var length))
{
    // buffer.AsSpan(0, length) is a JPEG file, as it is
}
else
{
    Console.WriteLine(camera.Error);
}

static byte[] Buffer(int size) => new byte[size];   // on the heap: the ESP32-CAM's PSRAM
```

The buffer's little method matters: an array of a fixed size that is made and used in one method goes on the stack
([Arrays](../language/what-compiles.md)), and 32 KB is twice the ESP32-CAM's. `chipsharp check` and `build` warn of such an
array ([Memory](../language/memory.md), Arrays on the stack).

`Ov2640` in `ChipSharp.Components` takes JPEG pictures with OmniVision's OV2640, the camera on the AI-Thinker ESP32-CAM. The
camera makes the JPEG itself; the program gets a file it can store or send. **Not yet tried on a real board.**

`chipsharp check` takes it on `esp32-cam` only ([which boards, and why](../hardware/camera-bus.md#which-boards-have-it)).

| Member | What it does |
|---|---|
| `new Ov2640(module, size = Qvga, compression = 12)` | A camera on `module`'s pins. Touches nothing yet |
| `Open()` | Powers the camera, checks that it is an OV2640, and sets it. Takes about 0.4 s. `false`, with `Error`, when there is none; its power is off again then |
| `Capture(picture, out length, timeoutMilliseconds = 1_000)` | The next whole picture, `length` bytes of JPEG. `false`, with `Error`, when there is no good one |
| `Close()` | Stops the camera's clock and takes its power away |
| `Error` | Why the last one said `false` |

| `Ov2640Size` | Pixels |
|---|---|
| `Qqvga` | 160 x 120 |
| `Qvga` | 320 x 240 |
| `Cif` | 400 x 296, all the camera gives in this mode |

`compression` is 4 to 63: the lower, the finer the picture and the bigger. A picture can take 32,768 bytes at most
([what it costs in RAM](../hardware/camera-bus.md#what-a-picture-costs-in-ram)).

`CameraModule.Esp32Cam` has the ESP32-CAM's pins. `new CameraModule(xclk: ..., pclk: ..., ...)` takes others, with the
camera's register bus (`sda`, `scl`), its power switch (`power`, on while low, -1 for none) and the I2C bus to use
(`i2cBus`, 1 unless told). The camera keeps that I2C bus for itself; a program's other I2C parts go on the other one.

## When there is no picture

| `Ov2640Error` | What it means | What to try |
|---|---|---|
| `NoCamera` | Nothing answers on the camera's register bus | The ribbon all the way in, the connector's latch closed; the board's supply |
| `OtherCamera` | A camera answers, and it is not an OV2640 | Boards are sold with others too (an OV3660, say); this driver does not know them |
| `NoFrame` | It answers, but no picture begins or ends in time | A longer timeout; else the camera's clock or VSYNC does not get through |
| `NoData` | Pictures begin and end, with nothing in them | HREF or PCLK does not get through |
| `TooBig` | The picture is good as far as it goes, but does not fit. `length` is what the camera sent, or 32,768 | A bigger buffer, more `compression`, a smaller size |
| `Damaged` | What came is no whole JPEG | Take the next one. If all are, a data line is bad |
| `Overrun` | The camera was faster than the chip, and bytes were lost | It should not happen at the clocks used: report it |
| `Bus` | The chip's camera bus failed | Report it |
| `NotOpen` | `Capture` before `Open` said `true` | |

A picture is good only when its structure is a JPEG's from start to end. That finds one that was cut short or is too big for
sure, but not a byte changed in the middle: on made-up damage most single changed bits still passed. What protects the
middle is the bus, which says so when it loses a byte.

The first pictures after `Open` can be dark or tinted: the camera is still adjusting itself to the light.

## The camera's settings

OmniVision's datasheet (version 1.6) describes only part of the camera's registers and says to ask the maker for the rest.
The values `Open` writes are Espressif's, from its esp32-camera driver (Apache License 2.0), in a file of their own with
their licence: `src/ChipSharp.Components/Ov2640Settings.cs`
([third-party notices](../../THIRD-PARTY-NOTICES.txt)). The clocks are ChipSharp's own: the camera sends at half the
speed Espressif's driver uses, 2.5 MHz, which the ESP32's bus needs at this XCLK.

## How far it is proven

The driver ran on the PC over a made-up camera, with real JPEG files put through the chip's own frame code: whole pictures,
filled-up ones, cut ones, damaged ones, ones too big for the buffer and for the chip, a camera that stops answering at each
of its 223 register transfers, and other cameras. After `Open` the made-up camera's registers are what Espressif's own order of writes leaves,
but for the slower pixel clock. In Espressif's QEMU, which has no camera, a program says that none answers and goes on.
**No real camera has answered it, and no real picture has been taken.**

Not there yet: sizes above 400 x 296, raw pictures, and the camera's own settings for brightness, white balance, mirroring
and the like.

An example: [esp32cam-snapshot](../../examples/esp32cam-snapshot/README.md).
