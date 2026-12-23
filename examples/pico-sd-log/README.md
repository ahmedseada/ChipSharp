# pico-sd-log

A data logger: once a second the Raspberry Pi Pico reads a potentiometer on GPIO 26 (`Adc.Read`, 0 to 4095 for 0 to 3.3 V) and appends a line to `LOG.TXT` on an SD card, which a PC formatted and then opens as it is:

```
1: 2048 (1650 mV)
2: 2051 (1652 mV)
3: 2049 (1651 mV)
```

the reading's number, the ADC's reading and its millivolts, each line ending in CR LF. `SdCard` (`ChipSharp.Components`) talks to the card on SPI0 and `Fat` finds the FAT16 or FAT32 volume on it (on block 0, or in the MBR's first partition: a card as it comes, or as a PC formats it) and appends to the file: made, empty, the first time; the line at its end; then closed, which puts the file's size and the FAT on the card. So taking the card out (or the power away) between two lines loses none. No heap: the volume's 512-byte buffer and the line are on the stack.

Each line goes to the console too (UART0, GPIO 0, 115200 baud), after a first one that says what the card holds (`Logging to LOG.TXT on the card's Fat32 volume, 7580 MB`, say, for a card sold as 8 GB), and the LED toggles for each line written. When there is no card, the card holds no FAT volume, or a line cannot be written, the console says why (`No SD card to log on: NoCard`, `No FAT16 or FAT32 volume on the card: NoFileSystem`, `LOG.TXT not written: Full (the card: None)`) and the LED blinks fast, for good. A card of 64 GB or more comes formatted exFAT, which `Fat` does not read: format it FAT32.

## Wiring

The card's pins are CS, DI, DO, SCLK, VDD and VSS; a microSD module's CS, MOSI, MISO, SCK, VCC and GND:

| Pico | To |
|---|---|
| `GP18` (pin 24), SPI0's SCK | the card's SCK (SCLK) |
| `GP19` (pin 25), SPI0's TX | the card's DI (MOSI) |
| `GP16` (pin 21), SPI0's RX | the card's DO (MISO) |
| `GP17` (pin 22) | the card's CS |
| `GP26` (pin 31), ADC0 | the potentiometer's wiper (its middle pin) |
| `3V3` (pin 36) | the card's VCC (VDD), and one end of the potentiometer |
| `GND` | the card's GND (VSS), and the potentiometer's other end |
| `GP0` (pin 1), UART0's TX | a 3.3 V USB-to-serial adapter's RX, for the console lines (**115200 baud**) |

These are the Pico's pins in the SD card wiring of the docs' [SD card](../../docs/components/sd-card-fat.md#sd-card), which the tests build `SdCard` on. An SD card is a 3.3 V part, as the Pico is: a bare socket goes on 3V3 with its pins straight on GPIO 16 to 19, but DO needs a pull-up (10 to 100 kOhm to 3V3), which a module has. A card takes up to 100 mA while it writes; the Pico's 3V3 gives 300 mA.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoSdLog.dll -t pico
chipsharp flash bin\Release\net10.0\PicoSdLog.dll -t pico
```

It takes **20.5 KB** of the Pico's 2 MB of flash and **36 bytes** of its 264 KB of RAM (`build` says `flash 20.5 KB of 2048 KB (1.0%), RAM 36 bytes of 264 KB (stack 8 KB reserved)`); the buffer and the line are on the stack, not in those 36 bytes. `flash` builds it, then copies `PicoSdLog.uf2` to the Pico's `RPI-RP2` drive (hold BOOTSEL while plugging it in).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with no card, as the simulator has none:

```
chipsim rp2040 chipsharp-output\pico\PicoSdLog.uf2 --ms 1600
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoSdLog.uf2 --ms 1600
```

It prints `SPI0 mode 0, 398089 Hz` (the card's 400 kHz, the nearest the Pico makes), then, after `Open` has tried for its second, `UART0: No SD card to log on: NoCard` at 1008 ms, and the LED (`GPIO25`) toggling every 100 ms.

## How far it is proven

No real card has run it yet. With a model of a card in rp2040js (`--spi 0=sdcard@17=card.img`, a FAT16 image) it appends its lines to `LOG.TXT`, which reads back whole. The tests build it as this README says (and check the size it gives), check that the program's pins, the table above and `diagram.json` are the SD card wiring's for the Pico, run it in rp2040js with no card (`Open` says `false` with `NoCard` after its 1 s bound, and the LED blinks fast), and build its program on the Uno's and the CH32V003's SPI pins. `SdCard` and `Fat` are proven on their own: `Fat` on .NET against disk images that mkfs.fat and mtools made, and on each chip in the simulators over a RAM disk (a device in the program), where it prints what .NET prints; `SdCard`'s commands and CRCs on .NET against the SD specification's own values. The owner's card will be its first real run.

The same program on other boards, its pins changed to their SPI buses (as the docs' [SD card](../../docs/components/sd-card-fat.md#sd-card) wires them) and the LED and the knob to free pins, does not fit:

| Board | Flash | |
|---|---|---|
| `pico` | 20.5 KB of 2048 KB | this example |
| `uno` | 32.6 KB of 31.5 KB | 1.1 KB too many; with no console lines (and so no enum names) it takes 28.4 KB, which fits the Uno and the Nano's 30 KB |
| `ch32v003-evt` | 19.7 KB of 16 KB | 3.7 KB too many; with no console lines, 16.7 KB, still 0.7 KB too many |

`Fat` itself is most of it: on the Uno a program that appends to a file takes 17.9 KB more than the same program without `Fat` (the docs' [FAT file system](../../docs/components/sd-card-fat.md#fat-file-system)).

## Wokwi

Wokwi has the card (`wokwi-microsd-card`: pins `CD`, `DO`, `GND`, `SCK`, `VCC`, `DI` and `CS`, in its SPI mode only), and `diagram.json` here is the circuit: the card's `SCK`, `DI`, `DO` and `CS` on `pico:GP18`, `GP19`, `GP16` and `GP17`, its `VCC` on 3V3 and `GND` on `GND.8`; a `wokwi-potentiometer` on 3V3, GND and `GP26`; UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which this example was written without): it was written from the parts' pin names alone, and how Wokwi's card answers each of `SdCard`'s commands (CMD8, CMD58, CMD16, CMD9) has not been seen. On wokwi.com the card is a FAT16 volume of up to 8 MB that Wokwi makes of the project's files at each start, and forgets at the end. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoSdLog.uf2`; the serial monitor shows the lines as they are written.
