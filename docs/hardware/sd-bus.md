# SD bus

```csharp
SdBus.Open(clock: 44, command: 50, data0: 40, data1: 41, data2: 42, data3: 43);   // the WeAct STM32H743's microSD slot
SdBus.Command(0, 0, SdResponse.None);                        // command 0 has no answer
if (SdBus.Command(55, 0, SdResponse.Short) == SdBusResult.Done)
{
    var status = SdBus.Response(0);                          // the answer's 32 bits
}
SdBus.Close();
```

Some chips have a controller for SD cards: a clock, a command line and four data lines, with the bus's CRCs made and
checked by the hardware. `ChipSharp.Hardware.SdBus` is that bus alone. It sends commands, takes their answers, and moves
blocks of 512 bytes. It does not know what a command means.

**For an SD card, use `SdCardSdio`** from `ChipSharp.Components` instead
([SD card on the SD bus](../components/sd-card-fat.md#sd-card-on-the-sd-bus)). It knows the cards' commands, and `Fat`
and `ExFat` run on it. This page is for a program or a driver that talks to something else on the bus, and for the pins,
the clocks and the limits of each chip.

| Member | What it does |
|---|---|
| `SdBus.Open(clock, command, data0, data1, data2, data3)` | Starts the bus on its six pins, with one data line and a clock of at most 400 kHz, as every device on it wakes up. The command and data lines get the chip's own pull-ups. Opening it again starts it again |
| `SdBus.Clock(hertz)` | Runs the clock at the fastest rate the chip makes that is not above `hertz`, and returns that rate |
| `SdBus.Width(lines)` | 1 or 4 data lines, from the next block on |
| `SdBus.Command(index, argument, response)` | Sends a command (0 to 63) and takes the answer it should have (`SdResponse`) |
| `SdBus.Response(word)` | 32 bits of the last answer: word 0 is a short answer, or a long one's lowest bits; word 3 is a long one's highest |
| `SdBus.Read(index, argument, block)` | Sends a command and reads the block that follows its short answer into 512 bytes |
| `SdBus.Write(index, argument, block)` | Sends a command and a block of 512 bytes, then waits until the device has finished with it |
| `SdBus.Close()` | Stops the clock and the controller, and makes the pins inputs |
| `SdBus.BlockSize` | 512 |

| `SdResponse` | The answer a command has |
|---|---|
| `None` | None |
| `Short` | 48 bits, with the command's number and a CRC (R1, R6, R7) |
| `ShortBusy` | The same, and the device may then hold data line 0 low while it works (R1b): the call waits until it lets go |
| `ShortNoCrc` | 48 bits with no CRC to check (R3) |
| `Long` | 136 bits, with a CRC (R2) |

| `SdBusResult` | How it went |
|---|---|
| `Done` | As asked. For `Write`: the device said the block's CRC was right, and let go of data line 0 |
| `NoResponse` | No answer to the command |
| `ResponseCrc` | The answer came damaged, or for another command |
| `DataTimeout` | The block did not come, or the device did not say what it made of the block it was sent |
| `DataCrc` | The block came damaged, or the device said so of the one it was sent |
| `Busy` | The device still held data line 0 low when its time was over |
| `Controller` | The chip's own side failed: its buffer ran over or empty, its DMA stopped, or it did not finish |

After an error the controller is reset and set up as it was, so the next command goes out on a bus that works. The device
may need more than that: `SdCardSdio` asks a card where it is and stops it first. `Done` from `Write` says that the bus
did its part. Whether the device took the command at all is in its answer, `SdBus.Response(0)`.

**Every wait has an end:**

| Wait | At most | Why |
|---|---|---|
| A command's answer | 20 ms | The bits and the clocks an answer may take, at the slowest clock |
| A block to read | 300 ms | Three times the 100 ms an SD card has. `SdCard` waits as long |
| A busy device | 600 ms | An SDXC card has 500 ms to write a block, others 250 ms. `SdCard` waits as long |

The methods wait, so an interrupt handler never calls them: `chipsharp check` refuses it. Nothing allocates.

## Which boards have it

A target whose file says `"sdBus": true` among its capabilities:

| Board | Clock | Command | Data 0 | Data 1 | Data 2 | Data 3 |
|---|---|---|---|---|---|---|
| `weact-h743`, `weact-h743-usb` (the board's microSD slot) | PC12 (44) | PD2 (50) | PC8 (40) | PC9 (41) | PC10 (42) | PC11 (43) |
| `blackpill-f411-usb` | PB15 (31) | PA6 (6) | PB7 (23) or PB4 (20) | PA8 (8) | PA9 (9) | PB5 (21) |
| `esp32s3-devkitc`, `esp32s3-n16r8` | any of GPIO 1, 2, 4 to 18, 21, 38 to 42, 47 and 48, each line its own | the same | the same | the same | the same | the same |

`chipsharp check` refuses a constant pin that is not in the table, and `SdBus` on every other target. Two boards have a
chip with the controller and no `SdBus`, and the message says why:

- **`blackpill-f411`**: data line 2 can only be PA9, this board's console. `blackpill-f411-usb` is the same board with its
  console on the USB port.
- **`esp32-devkitc` and `esp32-cam`**: the ESP32's controller runs from the chip's 160 MHz PLL, which ChipSharp's programs
  do not start yet. A card works on an SPI bus there, in the ESP32-CAM's own slot too.

A program that uses `Wifi` on an ESP32-S3 has no `SdBus` yet: `check` refuses the two together.

On the ESP32-S3 the four strapping pins are not in the table. The bus's pull-ups would hold them high at reset, and
GPIO45 high at reset gives the module's 3.3 V flash 1.8 V: the board would not start. GPIO38 and GPIO48 are the RGB LED
of one board version or the other, which shows the bus's traffic as random colours.

## The clocks

| Chip | Fastest | Slowest | From |
|---|---|---|---|
| STM32H743 | 25 MHz | 48876 Hz | 100 MHz / 4 to 2046 |
| STM32F411 | 24 MHz | 186771 Hz | 48 MHz / 2 to 257 |
| ESP32-S3 | 20 MHz | 39216 Hz | The 40 MHz crystal, over 2, then over 1 or 2 to 510 |

A clock below the slowest stops the program with an `ArgumentOutOfRangeException`. 25 MHz is the default speed every SD
card takes. The 50 MHz high-speed mode is not there yet.

## Pull-ups

The command line and all four data lines need a pull-up to 3.3 V, 10 to 100 kOhm each. The clock needs none. `SdBus.Open`
turns the chip's own on (about 40 kOhm), which is enough for a slot on a few centimetres of wire. The WeAct board's slot
has its own.

## How each chip does it

- **STM32F411** (SDIO, reference manual RM0383 chapter 21): blocks go by DMA2's stream 6. The block may be at any address.
- **STM32H743** (SDMMC1, RM0433 chapter 55): blocks go through the controller's FIFO, a word at a time by the CPU. Its own
  DMA does not reach the DTCM, where a program's variables and stack are. The controller stops the clock when an interrupt
  keeps the CPU away, so nothing is lost.
- **ESP32-S3** (SD/MMC host, technical reference manual chapter 34): blocks go by the controller's own DMA, through a
  buffer of 512 bytes in the internal SRAM. The program's block may be in the PSRAM.

## How far it is proven

**Not yet tried on a real board, on any of the three chips.** The register sequences were read again against each chip's
manual. The programs also ran in emulators, with the image as it is built for the STM32H743 and the ESP32-S3:

| Chip | Where it ran | What that does not show |
|---|---|---|
| STM32H743 | Renode, with its model of the controller and of a card | CRCs, time limits, the clock and the pins |
| ESP32-S3 | Espressif's QEMU, the same | The same |
| STM32F411 | Renode, with a stand-in for the DMA, whose model has no such transfer | The same, and the DMA |
