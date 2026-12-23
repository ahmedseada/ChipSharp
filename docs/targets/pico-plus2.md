# Pimoroni Pico Plus 2

Not yet tried on a real board: built and checked on the PC only, in rp2350js (December 2026).

The Pimoroni Pico Plus 2 (PIM724) is a board of the Pico's shape with an RP2350B, 16 MB of flash and 8 MB of PSRAM.
What [RP2350](rp2350.md) says holds for it: the runtime, the clock, the console, the peripherals, the boot. The heap
differs: it is the board's PSRAM, then 480 KB of the chip's SRAM. What differs is in its board file,
`targets/board/pico-plus2.json`, from Pimoroni's schematic, pico-sdk 2.2.0's board header
(`pimoroni_pico_plus2_rp2350.h`) and CircuitPython's board files:

| | `pico-plus2` | `rp2350-zero`, beside it |
|---|---|---|
| Chip | RP2350B (QFN-80: GPIO 0-47) | RP2350A (QFN-60: GPIO 0-29) |
| Flash | 16 MB (a W25Q128JV) | 4 MB |
| PSRAM | 8 MB (an APS6404L), its chip select on GPIO 47: the heap ([The heap in the PSRAM](#the-heap-in-the-psram)) | none |
| Heap | 8672 KB: the PSRAM (8 MB) and 480 KB of SRAM; the last 40 KB of SRAM keep the static fields and the stack | 480 KB of SRAM |
| USB | USB-C, the chip's own USB: the bootrom's drive `RP2350` | the same |
| Buttons | BOOT (also a user switch on GPIO 45) and RESET | BOOT and RESET |
| The board's LED | GPIO 25, green, lit when high (`LED`) | a WS2812 on GPIO 16 |
| Pins a program has | GPIO 0-29 (the headers have GP0-GP22 and GP26-GP28) | GPIO 0-29 |
| Analog inputs | None yet: on the B they are GPIO 40-47 (below) | GPIO 26-29 and the temperature sensor |
| Connectors | Qw/ST (I2C0 on GPIO 4 and 5), SP/CE (GPIO 32-36), debug | none |

```powershell
cd examples\rp2350zero-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroBlink.dll -t pico-plus2     # chipsharp-output\pico-plus2\Rp2350ZeroBlink.uf2
chipsharp flash bin\Release\net10.0\Rp2350ZeroBlink.dll -t pico-plus2     # builds, then copies it to the drive RP2350
chipsim rp2350 chipsharp-output\pico-plus2\Rp2350ZeroBlink.uf2 --ms 1200 --psram
```

The READMEs of `rp2350zero-blink` and `rp2350zero-traffic-light-m3` have a section on this board, the M3 traffic light
with its heap in the PSRAM. A program that makes objects reports its heap in both places:

```
flash 13.1 KB of 16384 KB (0.1%), RAM 1.3 KB of 40 KB (stack 8 KB reserved), heap 8192 KB in psram (8192 KB) + 480 KB in SRAM: 8672 KB in all
```

## Setting up and flashing

The same as the RP2350-Zero's ([Setting up for the RP2350](rp2350.md#setting-up-for-the-rp2350)): LLVM to build,
nothing more to flash, and for the simulator chipsim, built with ChipSharp, with the RP2350's boot ROM ([In the
simulator](#in-the-simulator)). To flash:

- `chipsharp flash Name.dll -t pico-plus2` builds, then copies `Name.uf2` to the drive `RP2350`.
- For the drive: hold **BOOT** while plugging the board in, or while pressing **RESET**.
- The console is UART0 on GPIO 0 (TX) and GPIO 1 (RX) at 115200 baud, through a USB-UART adapter, as on the
  RP2350-Zero.

## The Pico Plus 2's pins

`Pin`, `Pwm`, `I2c`, `Spi` and `Uart` take GPIO numbers, as on the RP2350-Zero. The runtime has GPIO 0-29, the
RP2350A's. `chipsharp check -t pico-plus2` refuses a constant pin past 29 and says what it is on the board (the
board file's `"pinUses"`):

```
GPIO 47 cannot be a pin a program uses on the target 'pico-plus2'. GPIO 47 is the PSRAM's chip select (the QMI's CS1, function 9): the runtime's, for the heap. A pin a program uses can be GPIO 0 to 29.
```

It warns of a use of GPIO 23 and 29 (on no pin of the board) and of driving GPIO 24, the VBUS sense, which a program
reads (the board file's `"pinWarnings"`).

| GPIO | On the board | What a program has |
|---|---|---|
| 0-22 | The headers' GP0-GP22; GP4 and GP5 also on the Qw/ST connector | Pins, PWM, the serial ports, I2C and SPI, as on the RP2350-Zero |
| 23, 29 | On no pin of the board | Allowed, but nothing is there: `chipsharp check` warns |
| 24 | VBUS sense (high when USB powers the board) | A pin to read; driving it, `chipsharp check` warns |
| 25 | The green LED, lit when high (`LED`) | A pin, PWM |
| 26-28 | The headers' GP26-GP28, also wired through 1 kOhm to GPIO 40-42 (the B's ADC0-2) | Pins, PWM, I2C, SPI; not analog inputs |
| 32-36 | The SP/CE connector (SPI0 on 32-35, its backlight on 36; or a modem's TX, RX, NETLIGHT, RESET and PWRKEY) | Refused: the runtime's pins end at 29 |
| 43 | VSYS sense (ADC3 on the B) | Refused |
| 45 | The user switch (the BOOT button) | Refused |
| 47 | The PSRAM's chip select (the QMI's CS1, function 9): the runtime's, for the heap | Refused, saying so |

- **Analog inputs**: none yet. On the RP2350B the ADC's inputs are GPIO 40-47 and its temperature sensor is input 8
  (the datasheet's Table 1172). The runtime reads inputs 0-3 for GPIO 26-29 and input 4 for the temperature, the A's.
  On the B those would be other pins, so `chipsharp check` refuses `Adc` and `Adc.Temperature` on this board.
- **GPIO 30-47** are the B's alone. A program cannot use them yet: the user switch, the SP/CE connector, VSYS sense.

## The heap in the PSRAM

The board's 8 MB of PSRAM and 480 KB of the chip's SRAM are the program's heap, two regions of one heap (see
[Memory](../language/memory.md)). Every object, array and string a program makes is in one of them. The last 40 KB of
SRAM keep the static fields (32 KB) and the stack (8 KB, SRAM8 and SRAM9, as on the RP2350-Zero).

- **How much.** A heap of 8672 KB. The garbage collector's marks take 1/32 of it (271 KB, in the PSRAM). An object goes
  into the smallest free block that holds it: small programs fill SRAM first, where objects are faster.
- **The board file.** No key of its own, the same keys as the ESP32-CAM's heap in its PSRAM:
  - `memory.psram`: the QMI's window for chip select 1, `0x11000000`, 8 MB. It is the cached window.
  - `memory.sram`: SRAM from `0x20000000`, 480 KB.
  - `memory.ram`: the last 40 KB of SRAM, from `0x20078000`, for the variables and the stack.
  - `memory.flash.size`: `16M`, so the link and the storage area run to the end of the 16 MB.
  - `link.heap`: `["psram", "sram"]`.
  - `capabilities.heap`: `"8672K"`, all of both.
- **At start.** A program that makes objects brings the PSRAM up before its first object (`rp2350_psram.c`). The steps
  are those of MicroPython's and CircuitPython's drivers for these boards (no code of theirs):
  - GPIO 47 becomes the QMI's chip select 1;
  - in the QMI's direct mode, at 5 MHz: out of QPI mode (`0xF5`), a reset (`0x66`, `0x99`), the ID (`0x9F`), into QPI
    mode (`0x35`);
  - window 1 reads with `0xEB` and writes with `0x38`, on four lines, at 75 MHz;
  - writes to window 1 allowed (`XIP_CTRL.WRITABLE_M1`);
  - three words are written and read back, at the start, the middle and the end of the PSRAM.

  This part runs from RAM with interrupts off: while the QMI is in direct mode, the flash cannot be read. A program
  with no object never touches the PSRAM.
- **The timing.** At the runtime's 150 MHz, from the APS6404L's datasheet:

  | Setting | Value | Why |
  |---|---|---|
  | Clock divisor | 2: 75 MHz | The first at or under 84 MHz, the PSRAM's lowest limit (109 MHz at 3.3 V) |
  | Read delay | 2 half cycles | Data arrives about 16 ns after the clock's rise; sampled at 20 ns |
  | Longest select | 17 x 64 cycles, 7.25 us | The PSRAM must be deselected every 8 us to refresh, and the transfer under way may add 0.4 us |
  | Shortest deselect | 2 cycles + half a clock, 20 ns | At least 18 ns between two transfers |
  | Page break | 1024 bytes | No burst crosses the PSRAM's 1 KB page |

- **When the PSRAM does not answer**, the program stops before it runs, with a fatal error on the console:
  ```
  Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: its ID read 0xffffff (an APS6404L's is 0x0d, 0x5d, then its size). Is there one, its CS on GPIO47?
  ```
  It does not carry on without the PSRAM: the heap starts in the PSRAM (the collector's marks are there), and the
  program was built for 8 MB of it. It stops the same way with a PSRAM smaller than the heap, or one that does not keep
  what is written to it.
- **Speed.** Objects in the PSRAM go through the XIP cache (16 KB, shared with the program's code in flash). A miss
  reads 8 bytes on four lines at 75 MHz, so code that walks a big array is slower than in SRAM. A collection reads the
  whole heap: it takes longer with 8 MB than with 480 KB.
- **Storage.** `Storage` writes the flash through the bootrom, which empties the XIP cache and sets window 1 back to a
  slow serial read. On this board, with a heap, the runtime first writes the PSRAM's data out of the cache, keeps
  window 1's settings, and puts them back after each sector or page ([Storage](../hardware/storage.md)). Its area is the
  flash after the program, to the end of the 16 MB.
- **DMA.** ChipSharp's RP2350 runtime uses no DMA. A program that sets up DMA itself through `Registers` and gives it an
  array in the PSRAM must clean the cache first.
- **Not done.** Other clock speeds (the runtime runs at 150 MHz); the APS6404L's extended grade (4 us refresh); GPIO
  30-47 and the B's analog inputs for programs.

## In the simulator

`chipsim rp2350` runs the board's programs in chipsim, rp2350js ported to .NET, through the chip's own bootrom, which
`chipsharp setup -t pico-plus2 --with-emulators` fetches (or the file `CHIPSHARP_RP2350_BOOTROM` names: [The RP2040 and
RP2350 in chipsim](../hardware/simulator.md#the-rp2040-and-rp2350-in-chipsim)); `tools/rp2350-sim/run.mjs` runs them in
rp2350js itself, in Node.js, with the same options and lines, the reference chipsim is checked against:

- `--psram`: the board's PSRAM, checked (`tools/rp2350-sim/psram.mjs`). rp2350js has a PSRAM at `0x11000000`, but it
  answers whatever the program did. The model answers only once the bring-up is right: GPIO 47 as chip select 1, the
  PSRAM in QPI mode, window 1's commands, widths and timing within the APS6404L's limits, writes allowed. While the QMI is
  in direct mode, any flash or PSRAM access stops the run. It prints the settings at the first access:
  ```
  PSRAM: QPI, window 1 reads 0xeb and writes 0x38 on four lines, SCK 75.00 MHz (CLKDIV 2, RXDELAY 2), CS1 low at most 7.25 us (MAX_SELECT 17) and high at least 20.0 ns (MIN_DESELECT 2), page break 1024, cooldown 1, writable
  ```
  It also checks flash writes: the cache must be cleaned before the bootrom empties it, and window 1 put back after.
- `--no-psram`: nothing answers on chip select 1.
- Without either: rp2350js's own PSRAM, unchecked (the RP2350-Zero's programs never touch it).

How it is checked (`tests/ChipSharp.Tests/Rp2350/Rp2350PsramTests.cs`):

- The board file, the link (the heap's two regions, the 40 KB for the variables and the stack), the runtime's files
  (the PSRAM's only for a program with objects on this board), the refusals, the registers against Raspberry Pi's SVD.
- In rp2350js with `--psram`: 1 MB of arrays kept and 8 MB of garbage collected, every value as written; `Storage`
  writing from and reading into arrays in the PSRAM.
- With `--no-psram`: the fatal error above.
- The runtime built with a step left out (no QPI, no write permission, no cache clean, no restore of window 1): each
  run stops, saying why.

## Limits on the Pico Plus 2

| What | Where it stands |
|---|---|
| The PSRAM | The heap, all 8 MB, at 75 MHz, through the XIP cache; a program stops when it does not answer |
| Pins | GPIO 0-29 only. GPIO 30-47 (the SP/CE connector, the user switch, VSYS sense) are refused |
| Analog inputs | None: the B's are GPIO 40-47, which the runtime does not reach yet |
| The rest | The RP2350's: see [The RP2350 limits](rp2350.md#the-rp2350-limits) |
| **Not yet tried on a real board** | Everything here runs in rp2350js only: the PSRAM's bring-up and timing, the 16 MB flash, Storage with the PSRAM |
