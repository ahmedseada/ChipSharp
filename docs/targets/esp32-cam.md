# AI-Thinker ESP32-CAM

Not yet tried on a real board: built and checked on the PC only, in chipsim and Espressif's QEMU (December 2026).

The AI-Thinker ESP32-CAM is an ESP32 board with a camera and a microSD slot. It plugs into the ESP32-CAM-MB, a small
USB board. What [ESP32](esp32.md) and [ESP32 and ESP32-S3 (Xtensa)](esp32-esp32s3.md) say holds for it: the runtime,
the clock, the console, the peripherals, the two images and the boot. The heap differs: it is the board's PSRAM and the
chip's SRAM1. What
differs is in its board file, `targets/board/esp32-cam.json`, from AI-Thinker's schematic (ESP32_CAM_V1.6) and
Espressif's camera pins for this board (arduino-esp32's `camera_pins.h`, `CAMERA_MODEL_AI_THINKER`):

| | `esp32-cam` | `esp32-devkitc`, beside it |
|---|---|---|
| Module | ESP32-S (ESP32-D0WDQ6, 40 MHz crystal, 4 MB of flash) | ESP32-WROOM-32 (the same chip, crystal and flash) |
| PSRAM | 4 MB on the board: the program's heap, all of it, with SRAM1 ([The heap in the PSRAM](#the-heap-in-the-psram)) | none |
| USB | None on the board: the ESP32-CAM-MB's CH340 (`1A86:7523`) on UART0 | A USB-to-UART bridge on UART0 (CP2102N, CH340 or CH9102) |
| Buttons | RST on the ESP32-CAM; IO0 and RST on the MB | EN and Boot |
| LEDs a program can switch | The red LED on GPIO 33 (lit when low); the flash LED on GPIO 4 (lit when high) | None |
| Heap | 4224 KB: the PSRAM (4 MB) and SRAM1 (128 KB); DRAM (SRAM2's 192 KB) keeps the static fields and the stack | 256 KB of DRAM's 320 KB (SRAM2's 192 KB and SRAM1) |
| Pins a program has | GPIO 0-4, 12-15 (the headers) and 33 (the red LED) | GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 |
| Analog inputs | GPIO 13 and 14 | 12: GPIO 32-36, 39, 4, 13, 14 and 25-27 |
| On the board | An OV2640 camera (`Ov2640`), a microSD slot (on its 4-bit SD bus with `SdCardSdio`, or on an SPI bus) | Nothing |
| Wokwi's part | `board-esp32-cam` | `board-esp32-devkit-c-v4` |

```powershell
cd examples\esp32cam-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32CamBlink.dll -t esp32-cam      # Esp32CamBlink.rom.bin (ROM-direct) and Esp32CamBlink.bin (the ESP-IDF app)
chipsharp flash bin\Release\net10.0\Esp32CamBlink.dll -t esp32-cam      # builds, then esptool writes Esp32CamBlink.rom.bin at 0x1000
chipsim esp32 chipsharp-output\esp32-cam\Esp32CamBlink.rom.bin --ms 1600  # or run it in the simulator
```

```
...\chipsharp-output\esp32-cam\Esp32CamBlink.rom.bin
iram 3.8 KB of 128 KB (2.9%), dram 568 bytes of 192 KB (stack 16 KB reserved)
Esp32CamBlink.bin: the ESP-IDF app: upload it to Wokwi, or flash it at 0x10000 behind ESP-IDF's bootloader; Esp32CamBlink.rom.bin: the ROM-direct image: chipsharp flash writes it at 0x1000, no bootloader
```

## Setting up for the ESP32-CAM

`chipsharp setup -t esp32-cam` installs what the ESP32-DevKitC needs: Espressif's LLVM, with `--with-fallback` esptool
(for `chipsharp flash --flasher esptool`; `flash` itself writes the board with ChipSharp's own
[esp-rom](../tools/esp-rom.md)), and with `--with-emulators` Espressif's QEMU ([Setting up the
tools](../tools/setup.md)). It names one driver: the CH340's on the MB (USB `1a86:7523`), WCH's, which Windows Update
installs when the MB is plugged in.

## Flashing through the ESP32-CAM-MB

Plug the ESP32-CAM into the MB, and the MB into the PC by USB.

- `chipsharp flash Name.dll -t esp32-cam` builds, then writes `Name.rom.bin` at 0x1000 with ChipSharp's own client of
  the chip's ROM loader ([esp-rom](../tools/esp-rom.md)), as for the DevKitC; `--flasher esptool` writes it with esptool
  instead.
- It finds the port by the CH340's USB ids; `--port COM7` says which when there is more than one.
- It puts the chip into the ROM's download mode through the MB's DTR and RTS lines, checks the write with the ROM's MD5,
  and resets the chip when it is done: the program starts then.
- If it cannot connect: hold the MB's **IO0** button, press and release **RST**, release **IO0**, and flash
  again. `flash`'s own messages say so too, and name the MB's micro-USB port (the board file's `"esptool"` settings:
  [Flashing an ESP board](index.md#flashing-an-esp-board-its-ports-and-buttons)).
- **Without the MB**: a 3.3 V USB-serial adapter on `U0R` (GPIO 3) and `U0T` (GPIO 1), the board powered from `5V`.
  Wire `IO0` to `GND`, press **RST**, flash, then take the wire off and press **RST** again. GPIO 0 must be low at
  reset for the download mode, and nothing but the MB pulls it low by itself.

The console is UART0 at 115200 baud, through the same CH340: `Console.Write` and `Console.Read` as on the DevKitC.

## The ESP32-CAM's pins

`Pin`, `Pwm`, `Adc`, `I2c`, `Spi` and `Uart` take GPIO numbers. The headers are `5V`, `GND`, `IO12`, `IO13`, `IO15`,
`IO14`, `IO2`, `IO4` on one side, and `3V3`, `IO16`, `IO0`, `GND`, `VCC`, `U0R`, `U0T`, `GND` on the other.
`chipsharp check -t esp32-cam` leaves a program GPIO 0-4, 12-15 and 33, and refuses the rest. Each refusal gives the
pin's use on this board as its reason (the board file's `"pinUses"`):

```
GPIO 26 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 26 is the camera's SIOD. A pin a program uses can be GPIO 0 to 4, 12 to 15 or 33.
GPIO 16 cannot be a pin a program uses on the target 'esp32-cam'. GPIO 16 is the PSRAM's CS (IO16 on the header): the runtime's, for the heap. ...
GPIO 4 cannot be an analog input on the target 'esp32-cam'. GPIO 4 is the flash LED's switch (high lights it) and the microSD slot's D1. ...
```

| GPIO | On the board | What `chipsharp check` does |
|---|---|---|
| 0 | `IO0`; the camera's XCLK; a 10 kOhm pull-up; the MB's IO0 button | Allowed. Strapping: low at reset starts the download mode |
| 1, 3 | `U0T`, `U0R`: UART0, the console (the MB's CH340) | Allowed. `Pin` on them takes them from the console |
| 2 | `IO2`; the microSD slot's D0; a 47 kOhm pull-up | Allowed. Strapping (low with GPIO 0 for the download mode) |
| 4 | `IO4`; the flash LED (high lights it, through a transistor); the slot's D1; a 47 kOhm pull-up | Allowed, also for PWM (it dims the flash LED). Not an analog input: a voltage on it lights the LED |
| 12 | `IO12`; the slot's D2, no pull-up | Allowed. Strapping: high at reset sets the flash's voltage to 1.8 V, and the board does not start |
| 13 | `IO13`; the slot's D3; a 47 kOhm pull-up | Allowed, also as an analog input |
| 14 | `IO14`; the slot's CLK | Allowed, also as an analog input |
| 15 | `IO15`; the slot's CMD; a 47 kOhm pull-up | Allowed. Strapping: low at reset silences the ROM's messages |
| 33 | The red LED, from 3V3 through 1 kOhm: lit when low. On no header | Allowed for `Pin` and PWM. Not for the buses or serial ports |
| 6-11 | The module's flash (and the PSRAM's data lines) | Refused (`the module's SPI flash (its CLK)`, ...) |
| 16, 17 | The PSRAM's CS (`IO16` on the header) and its clock: the runtime's, for the heap | Refused |
| 5, 18, 19, 21, 36, 39, 34, 35 | The camera's D0-D7 | The camera's only (`Ov2640`, `CameraBus`); refused for the rest (`the camera's D0` ... `the camera's D7`) |
| 22, 23, 25 | The camera's PCLK, HREF, VSYNC | The camera's only |
| 26, 27 | The camera's SIOD and SIOC (its I2C-like bus) | The camera's only |
| 32 | The camera's power: low powers it (esp32-camera calls it PWDN) | The camera's only |
| 37, 38 | Not brought out by the module | Refused |

- **Analog inputs**: GPIO 13 and 14 only (ADC2). ADC2's other header pins are strapping pins or the flash LED's; ADC1's
  pins are the camera's.
- **Bit streams** (`Bitstream`, `Ws2812Pin`): PWM's pins, GPIO 0-4, 12-15 and 33; `chipsharp check` refuses the
  camera's, the flash's and the PSRAM's (see [Bit streams](../hardware/bitstream.md#the-esp32)).
- **Analog outputs**: none. The ESP32's DACs are on GPIO 25 and 26, the camera's VSYNC and SIOD: `chipsharp check`
  refuses `Dac` on them (see [Analog outputs](../hardware/dac.md)).
- **Serial ports, I2C and SPI**: UART1 and UART2, both I2C buses and both SPI buses on the headers' pins (0-4, 12-15),
  through the GPIO matrix. SPI2's own pins, 14 (SCK), 13 (MOSI) and 12 (MISO), are on the headers, for 40 MHz.
- **The microSD slot's pins** are allowed, as they are most of the headers. A card in the slot is on them.
  `chipsharp check` and `build` warn where a program uses one, or a strapping pin (GPIO 0, 2, 4 and 12-15: the board
  file's `"pinWarnings"`), but not GPIO 0 read (the MB's IO0 button) nor GPIO 4 driven or dimmed (the flash LED);
  `--quiet-warnings` leaves the warnings out. A program that gives the pins to the SD bus gets warnings of its own, which
  say what matters to a card on them (the board file's `"sdBus.pinWarnings"`).

## The heap in the PSRAM

The board's 4 MB of PSRAM and the chip's SRAM1 (128 KB of internal RAM) are the program's heap, two regions of one heap
(see [Memory](../language/memory.md)). Every object, array and string a program makes is in one of them. DRAM keeps the
static fields and the stack, and has all of SRAM2's 192 KB for them.

- **How much.** A heap of 4224 KB. The garbage collector's marks take 1/32 of it (132 KB, in the PSRAM), so about
  4 MB is for objects. An object goes into the smallest free block that holds it: small objects fill SRAM1 first,
  where they are faster than in the PSRAM and readable while the cache is off. `chipsharp build` says where the heap is:
  ```
  iram 12.5 KB of 128 KB (9.8%), dram 2.3 KB of 192 KB (stack 16 KB reserved), heap 4096 KB in psram (4096 KB) + 128 KB in sram1: 4224 KB in all
  ```
- **The board file.** No key of its own, the same keys as the H743's heap in its AXI SRAM and SRAM1-SRAM4:
  - `memory.psram`: the window the cache maps the PSRAM to, `0x3F800000`, 4 MB.
  - `memory.sram1`: SRAM1 on the data bus, `0x3FFE0000`, 128 KB.
  - `memory.dram`: SRAM2's 192 KB from `0x3FFB0000`, the chip's DRAM without SRAM1.
  - `link.heap`: `["psram", "sram1"]`, the heap in those regions, not in DRAM.
  - `capabilities.heap`: `"4224K"`, all of both.
  - `clang.flags`: the architecture's flags and `-mfix-esp32-psram-cache-issue` (older chips, below). The build stops
    when a board's heap is in the PSRAM without it, or in a region the ESP32 cannot map.
- **At start.** A program that makes objects brings the PSRAM up before its first object (`esp32_psram.c`), the way
  ESP-IDF's driver does it:
  - CS on GPIO16 and the clock on GPIO17, the data on the flash's lines (GPIO 7-10), all through the GPIO matrix;
  - SPI1 sends the PSRAM's commands at 40 MHz: out of QPI mode (`0xF5`), the ID (`0x9F`), into QPI mode (`0x35`);
  - SPI0, the cache's controller, reads with `0xEB` and writes with `0x38`, on four lines;
  - the PRO CPU's cache maps the PSRAM at `0x3F800000` (its MMU's entries 1152-1279, 32 KB pages);
  - four words are written and read back through the PSRAM.

  A program with no object never touches the PSRAM.
- **When the PSRAM does not answer**, the program stops before it runs, with a fatal error on the console:
  ```
  Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: its ID read 0x000000 (a PSRAM's is its maker, 0x5d, then its size). Is there one, CS on GPIO16 and CLK on GPIO17?
  ```
  It does not carry on without the PSRAM: on this board the heap starts in the PSRAM (the collector's marks are there),
  and the program was built for 4 MB of it. It stops the same way, saying why, on a chip that is not an ESP32-D0WD, with the flash on other pins
  (eFuse), with a PSRAM smaller than the heap, or with one that does not keep what is written to it.
- **Older chips.** ESP32 revisions 0 to 2 can lose a store to the PSRAM when an interrupt comes at the wrong time.
  Many ESP32-CAMs carry revision 1 chips. Espressif's LLVM has the fix ESP-IDF builds with for those revisions,
  `-mfix-esp32-psram-cache-issue`: a `memw` after each store that a load follows. The board builds all its code with
  it, so the PSRAM works on every revision. It costs code and a little speed: 64 bytes in the blink, about 1.1 KB in
  a program of 9 KB that makes arrays.
- **Speed.** The PSRAM is read and written through the CPU's 32 KB cache. A miss reads 32 bytes on four lines at
  40 MHz, so code that walks a big array is slower than in SRAM. A collection reads the whole heap: it takes longer
  with 4 MB than with 128 KB.
- **DMA.** DMA cannot reach the PSRAM. ChipSharp's ESP32 runtime uses it for `I2s`, the camera and the SD bus alone, into buffers of its
  own in internal RAM (SPI, the UARTs and I2C move their bytes with the CPU), so nothing changes there. A program that sets up DMA itself through `Registers` must not give it an
  array: on this board an array may be in the PSRAM.
- **Not done.** 80 MHz (the CPU runs on the 40 MHz crystal); the upper 4 MB of an 8 MB PSRAM (the cache maps 4 MB).

## The camera and the microSD slot

- **The camera** (OV2640): JPEG pictures of up to 400 x 296 with `new Ov2640(CameraModule.Esp32Cam)`
  ([Camera](../components/camera.md)), over the chip's camera bus ([Camera bus](../hardware/camera-bus.md)); not yet tried
  on a real board. A program that uses it gives up 64 KB of DRAM, I2S bus 0 and one of the two I2C buses. Its pins are
  refused for everything else (above), so a program cannot fight its outputs.
- **The microSD slot** is wired for the 4-bit SD bus:
  `new SdCardSdio(clock: 14, command: 15, data0: 2, data1: 4, data2: 12, data3: 13)`
  ([SD card on the SD bus](../components/sd-card-fat.md#sd-card-on-the-sd-bus)). Not yet tried on a real board. Its clock
  comes from the chip's PLL, as I2S's and the camera's does, and no ChipSharp program has started that on a real board:
  run `esp32cam-i2s-probe` first, then `esp32cam-sd-card`
  ([what to look at first](../hardware/sd-bus.md#the-clocks)).
  - The bright flash LED (GPIO 4) shares a line with the slot. It glows while the bus is open and flickers with the data.
  - If the board does not start or cannot be flashed with a card in, take the power off and on, or take the card out
    ([why](../hardware/sd-bus.md#the-esp32s-pins)).
  - The card works on an SPI bus too, through `SdCard`: `new SdCard(bus: 1, sck: 14, tx: 15, rx: 2, chipSelect: 13)`. That
    needs no PLL and leaves GPIO 4 and 12 alone.

## Examples for the ESP32-CAM

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t esp32-cam` in its folder, or flashed with
`chipsharp flash ... -t esp32-cam`. Each README has the commands; the blink's has a `chipsim esp32` command too, which its
test runs as written.

| Example | What it does | IRAM (code), DRAM |
|---|---|---|
| `esp32cam-blink` | Blinks the board's red LED (GPIO 33, lit when low) with a delay loop. Nothing to wire | 3.8 KB, 568 bytes |
| `esp32cam-snapshot` | Takes a JPEG picture every five seconds and prints its size and its first and last bytes, or why there is none. Nothing to wire | 24.3 KB, 69.5 KB + the picture in the PSRAM |
| `esp32cam-i2s-probe` | Checks that the I2S clock, which audio and the camera need, runs and at the right speed, and prints `PASSED` or which check failed. Nothing to wire; no card in the slot. The first thing to run on a new board | 12.1 KB, 23.6 KB |
| `esp32cam-sd-card` | Reads the card in the board's slot over the 4-bit SD bus: times the bus's clock, says what card it is and lists its files. It writes only when you type `w`: one line, to `CAM.TXT`. Nothing to wire | 34.2 KB, 5.2 KB |

How the blink is checked (`tests/ChipSharp.Tests/Xtensa/Esp32CamTests.cs`):

- **In chipsim's `esp32`**: GPIO 33 low at the start, high at once, then a change every 500 ms.
- **In Espressif's QEMU**: the ROM boots `Esp32CamBlink.rom.bin` from flash, and the program starts. QEMU models no
  GPIO, so the test reads QEMU's memory trace: GPIO 33 set up as an output, a write of `GPIO_OUT1` for each toggle,
  and between two toggles one alarm of TIMG0's timer, 500 ms after the one before.
- `diagram.json` is the board alone, on Wokwi's `board-esp32-cam`; not tried in Wokwi.

The heap in the PSRAM (`tests/ChipSharp.Tests/Xtensa/Esp32CamTests.Psram.cs`):

- **In Espressif's QEMU with 4 MB of PSRAM** (`-m 4M`: QEMU's `esp32` machine answers the PSRAM's commands on SPI1's CS1
  and maps it at `0x3F800000` once the cache is on): a program makes 1 MB of arrays (16 of 16384 ints) and checks
  them, then 3 MB more, each round garbage once checked, so the collector makes room; every value comes back as
  written. It runs booted by the ROM, and as an app behind ESP-IDF's bootloader, which leaves the cache on.
- **QEMU's memory trace** has the bring-up's writes: the pins, the PSRAM's commands, SPI0's read and write commands,
  the 128 MMU entries, the cache's modes. QEMU maps the PSRAM whatever the MMU's entries say, so the trace is how
  they are checked.
- **In QEMU without PSRAM** the program stops with the fatal error above.
- chipsim's `esp32` has no PSRAM: the blink (no objects) runs there, a program with objects for this board does not.

## Limits on the ESP32-CAM

| What | Where it stands |
|---|---|
| The camera | JPEG only, up to 400 x 296 and 32,768 bytes; no raw pictures, and not in a program that uses `Wifi`. Not yet tried on a real board |
| The microSD slot | On the 4-bit SD bus at up to 20 MHz, or on an SPI bus; not in a program that uses `Wifi` (the SD bus). Not yet tried on a real board |
| The PSRAM | The heap, all 4 MB, at 40 MHz, through the PRO CPU's cache; a program stops when it does not answer. Not 80 MHz, not an 8 MB part's upper half; chipsim has no PSRAM |
| Pins | GPIO 0-4, 12-15 and 33 only; most are strapping pins or the slot's. GPIO 16 is on a header but is the PSRAM's |
| Storage | The flash after the program's image (at 0x1000), to the end of its 4 MB. With the heap in the PSRAM, each of the ROM's flash calls masks the interrupts and switches the PRO CPU's cache off (a 4 KB sector's erase: 45 ms typical), as the PSRAM and the flash share the SPI lines; the program's bytes go through a buffer in internal RAM ([Storage](../hardware/storage.md)) |
| Wi-Fi | A program that uses `Wifi` is built as an ESP-IDF app, as on the DevKitC ([A program that uses Wi-Fi](esp32.md#a-program-that-uses-wi-fi-the-esp-idf-build)): the same block, flash and setup (`chipsharp setup -t esp32-cam --with-wifi`). There the PSRAM is the heap too (Wi-Fi wave 2, piece E3): ESP-IDF brings it up (quad, CS GPIO16, CLK GPIO17) and the heap is the largest block of it, up to 4 MB (4,128,768 bytes, 4032 KB, measured in QEMU with the network up); Storage and `ConsolePort` are there as without Wifi ([ESP-IDF builds](esp-idf.md#storage-consoleport-and-the-heap-in-the-psram-in-a-wi-fi-program)). Proven in QEMU's esp32 machine (a join over QEMU's Ethernet), not on the board |
| The rest | The ESP32's: see [The ESP32 and ESP32-S3 limits](esp32-esp32s3.md#the-esp32-and-esp32-s3-limits) |
| **Not yet tried on a real board** | Everything here runs in chipsim and Espressif's QEMU only: the boot from the module's flash, flashing through the MB (esptool never run against the board), the LEDs, the PSRAM |
