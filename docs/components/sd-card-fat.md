# SD card, W25Q flash and FAT file system

A card of 64 GB or more comes formatted exFAT: [exFAT](#exfat) reads it.

**Two ways to wire an SD card.** Both are an `IBlockDevice`, so `Fat` and `ExFat` run on either, unchanged:

| | On an SPI bus: [`SdCard`](#sd-card) | On the SD bus: [`SdCardSdio`](#sd-card-on-the-sd-bus) |
|---|---|---|
| Boards | Any with an SPI bus, but the STM8S103, which has no room for it | `weact-h743` and `esp32-cam` (their microSD slots), `esp32-devkitc`, `blackpill-f411-usb`, `esp32s3-devkitc`, `esp32s3-n16r8` |
| Pins | 4, and the bus can have other devices | 6, for the card alone |
| Bits a clock | 1 | 4 |
| Clock | 4 MHz unless you ask for more, 25 MHz at most | 25 MHz (STM32H743), 24 MHz (STM32F411), 20 MHz (ESP32, ESP32-S3) |
| CRCs | On request (`crc: true`) | Always, by the hardware |
| Modules | Any, also the 6-pin ones with a level shifter | A 3.3 V breakout that brings out all four data lines |

Take the SPI bus unless the card's speed matters or the board has a slot on the SD bus.

The same `Fat` also mounts a volume in the chip's own flash, through `StorageBlocks`: see
[Storage](../hardware/storage.md#settings-and-storageblocks).

## SD card

An SD card (SD, SDHC or SDXC; a microSD is the same) on an SPI bus, in the cards' SPI mode: `SdCard` in
`ChipSharp.Components`, a struct that reads and writes the card's blocks of 512 bytes by their number. It is an
`IBlockDevice`, the blocks a file system wants:

```csharp
var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);   // the Pico's SPI0: CS made an output, high
Span<byte> block = stackalloc byte[512];                                    // the program's own 512 bytes
if (card.Open())                                       // wakes it at 400 kHz, then runs the bus at 4 MHz
{
    card.ReadBlock(0, block);                          // block 0: the partition table, on most cards
    card.WriteBlock(card.BlockCount - 1, block);       // the last block
}
else
{
    var why = card.Error;                              // NoCard, Unusable, Timeout, ...
}
```

| Member | What it does |
|---|---|
| `new SdCard(bus, sck, tx, rx, chipSelect, frequency = 4_000_000, crc = false)` | A card on an SPI bus's pins (`tx` to the card's DI, `rx` from its DO), with its chip select on `chipSelect`, which it makes an output and high; nothing on the bus yet. `frequency` is the bus's clock once the card is open (at most 25 MHz, the cards' default speed); `crc: true` has the card and the driver check every CRC |
| `Open()` | Wakes the card up and finds what it is: `true` when it is ready; `false`, with `Error` saying why, when there is none (after 1 to 3 s), it does not start, or it is not one the driver takes. Opening it again starts it again |
| `ReadBlock(block, data)` | Reads a block into 512 bytes: `true` when it did |
| `WriteBlock(block, data)` | Writes 512 bytes to a block and waits until the card has written them: `true` once it has, and said so |
| `Type`, `HighCapacity` | What `Open` found: `Sd1` (version 1, up to 2 GB), `Sdsc` (version 2, up to 2 GB) or `Sdhc` (SDHC or SDXC, up to 2 TB: `HighCapacity`); `None` before |
| `BlockCount` | How many blocks the card has, from its CSD (a "16 GB" card about 30 million); 0 before `Open` |
| `Error` | Why the last `Open`, `ReadBlock` or `WriteBlock` failed: `NotOpen`, `NoCard`, `Unusable` (a card that does not take 3.3 V, an MMC card, ...), `Timeout`, `Crc`, `Rejected`, `WriteError`, `OutOfRange` (past `BlockCount`), `BadLength` (not 512 bytes); `None` after one that did not |
| `SdCard.Frame`, `Crc7`, `Crc16`, `Blocks`, `Response`, `Accepted`, `Kind`, `DataResponse`, `ErrorToken`, `Address` | The protocol's pieces, which run on .NET too: a command's 6 bytes and their CRC7, a block's CRC16, the size a CSD gives, what an R1, R7 or R3 answer, a data response or a read's token says, and a block's address |

How it talks to the card, as the SD Association's Physical Layer Simplified Specification (version 9.10, chapter 7,
"SPI Mode") has it, with what SdFat, Arduino's SD and ChaN's FatFs do where the specification leaves things open:
`Open` runs the bus at 400 kHz in mode 0 (the chip makes the nearest at or below: 398 kHz on the Pico, 250 kHz on the
Uno, 375 kHz on the CH32V003), sends 80 clocks with chip select high, then CMD0 until the card is idle (it now talks
SPI), CMD8 (2.7-3.6 V and a pattern the card echoes; a version 1 card does not know it), ACMD41 until the card has
started, CMD58 for its capacity, CMD16 for blocks of 512 bytes on a standard capacity card, and CMD9 for its size; then
the bus runs at `frequency`. A read is CMD17; a write is CMD24, the card's data response, a wait while it writes, and
CMD13 for how that went; one block at a time. Every command goes with its right CRC7; with `crc: true` the card checks
them all, and the blocks carry a CRC16 both ways. Each wait is bounded, counted in `Timing` delays so that it lasts at
least the specification's time: 1 s of CMD0, 2 s of ACMD41, 300 ms for the card to be ready and for a block to come,
600 ms for a block to be written. Nothing allocates and nothing stops the program for a card that fails: the methods
say `false` and `Error` why; a card made with `default` has no pins and touches nothing. Every method waits, so an
interrupt handler cannot call them. A struct of 16 bytes: several cards, each with a chip select of its own, can share
a bus. `Open` sets the bus up and the reads and writes do not again, so a program that runs another device on the bus at
another clock or mode sets it back before the card's next read. The pins are checked when `Open` runs: a pin the bus
cannot use, or a clock the chip does not make (the Uno makes up to 8 MHz, the ESP32-S3 up to 20 MHz), stops the
program with `Spi.Open`'s message; `chipsharp check` sees only the constants given to `Spi.Open` itself.

The wiring the tests build, each board's SPI pins as its pinout names them (the card's pins are CS, DI, DO, SCLK, VDD
and VSS; a module's CS, MOSI, MISO, SCK, VCC and GND):

| Board | Bus | SCK | MOSI (`tx`), to DI | MISO (`rx`), from DO | CS | Power |
|---|---|---|---|---|---|---|
| `pico` | 0 (SPI0) | GPIO18 | GPIO19 | GPIO16 | GPIO17 | 3V3 |
| `uno`, `nano` | 0 | D13 | D11 | D12 | D10 | **a level-shifting module** (below), on 5V |
| `ch32v003-evt` | 0 (SPI1) | PC5 (21) | PC6 (22) | PC7 (23) | PC4 (20) | 3V3; a level-shifting module when the board runs on 5 V |
| `esp32c5-devkitc` | 0 (GP-SPI2) | GPIO6 | GPIO8 | GPIO9 | GPIO10 | 3V3 (none of the four is a strapping, JTAG or UART pin) |
| `esp32-devkitc` | **1** (SPI3) | GPIO18 | GPIO23 | GPIO19 | GPIO5 | 3V3. Not bus 0, whose MISO GPIO12 is a strapping pin: a card's pull-up there at reset selects 1.8 V flash, and the board does not start |
| `esp32s3-devkitc` | 0 (GP-SPI2) | GPIO12 | GPIO11 | GPIO13 | GPIO10 | 3V3 |

**An SD card is a 3.3 V part** (2.7 to 3.6 V), and takes up to 100 mA while it writes. On a 3.3 V board (the Pico, the
ESP32s, the CH32V003 on 3V3) a bare socket goes on 3V3 with its pins straight on the bus's; DO needs a pull-up (10 to
100 kOhm to 3V3), which modules have. **On the Uno or the Nano, whose pins are 5 V, it needs a module with a 3.3 V
regulator and a level shifter**, on 5V (Adafruit's MicroSD card breakout board+, Pololu's microSD breakout with 3.3 V
regulator and level shifters, SparkFun's level shifting microSD breakout, or the common 6-pin "Micro SD Card Adapter"):
the Uno's pins straight on a card drive it past what it stands. The 6-pin module's buffer (a 74LVC125A) keeps driving
MISO while its CS is high, so no other device on the same bus can answer: with the card alone on the bus it works.

It costs, over the bus's own runtime (which any SPI device takes): 1.9 KB of flash on the CH32V003, 1.9 KB of SRAM on
the ESP32-C5, 2.1 KB of flash on the Pico, 2.6 KB of IRAM on the ESP32 and the ESP32-S3, and 4.3 KB of flash on the
Uno (this page's sizes are measured with the programs in [tools/size-tables](../../tools/size-tables/measure.cs)); no
RAM of its own but the struct and the program's 512 bytes, and nothing in a program that does not use it. It does not
fit the STM8S103's 8 KB, and the build says so. The driver is plain C# over `Spi`, `Pin` and `Timing`
(`src/ChipSharp.Components/SdCard.cs`). **How far it is proven:** the protocol's pieces are tested on .NET against the
specification's own values (its CRC7s of CMD0, CMD8 and CMD17, its CRC16 of 512 bytes of 255, CSDs of both versions).
The SPI conversation itself is proven by building it for each board above (it compiles, links and fits) and, in
the Pico's and the Uno's simulators: with no card, by `Open` saying `false` once its bound has passed, and with a model of
a card (`--spi 0=sdcard@17=card.img`, [Buses in the simulator](../hardware/simulator.md#buses-in-the-simulator)), which it
starts, reads and writes. The model does what this driver's sources say a card does, and was not checked against a card, so
the owner's board will be its first real run.

## SD card on the SD bus

`SdCardSdio` in `ChipSharp.Components` is the same card on the chip's own 4-bit SD bus
([SD bus](../hardware/sd-bus.md)), four bits a clock instead of one:

```csharp
var card = new SdCardSdio(clock: 44, command: 50, data0: 40, data1: 41, data2: 42, data3: 43);   // the WeAct H743's slot
Span<byte> sector = stackalloc byte[512];
if (card.Open())
{
    var disk = new Fat<SdCardSdio>(card, sector);
    if (disk.Mount() && disk.Append("LOG.TXT", out var log))
    {
        disk.Write(ref log, "hello\r\n"u8);
        disk.Close(ref log);
    }
}
else
{
    var why = card.Error;                              // NoCard, Unusable, Timeout, ...
}
```

| Member | What it does |
|---|---|
| `new SdCardSdio(clock, command, data0, data1, data2, data3, frequency = 25_000_000)` | A card on the bus's six pins, not touched yet. `frequency` is the clock once the card is open, 25 MHz at most: the chip makes the nearest at or below |
| `Open()` | Starts the card and finds what it is, with one data line and a clock below 400 kHz, then switches it to four lines and the faster clock |
| `ReadBlock(block, data)`, `WriteBlock(block, data)` | A block of 512 bytes, as `SdCard`'s |
| `Type`, `HighCapacity`, `BlockCount`, `Error` | As `SdCard`'s |
| `Result` | What the bus said last (`SdBusResult`), for more than `Error` tells |

**A write is done only when all of this went well:** the card took the command with no error, said that the block's CRC
was right, let go of data line 0, and then reported no error and that it is ready again. Anything else makes `WriteBlock`
`false`, and `Error` says why. The driver then brings the card back to where the next block can work. It tries nothing
again by itself.

**The wiring.** A card is a 3.3 V part, on 3V3 (2.7 to 3.6 V, up to 100 mA while it writes). All six lines are needed:
the common 6-pin SD modules bring out only the four of an SPI bus. Take a 3.3 V breakout with all four data lines, for
example Adafruit's Micro SD SPI or SDIO Card Breakout Board, and keep the wires short, under 10 cm.

| Board | CLK | CMD | DAT0 | DAT1 | DAT2 | DAT3 |
|---|---|---|---|---|---|---|
| `weact-h743`, `weact-h743-usb` | PC12 (44) | PD2 (50) | PC8 (40) | PC9 (41) | PC10 (42) | PC11 (43) |
| `blackpill-f411-usb` | PB15 (31) | PA6 (6) | PB7 (23) | PA8 (8) | PA9 (9) | PB5 (21) |
| `esp32-cam`, `esp32-devkitc` | GPIO14 | GPIO15 | GPIO2 | GPIO4 | GPIO12 | GPIO13 |
| `esp32s3-devkitc`, `esp32s3-n16r8` | GPIO12 | GPIO11 | GPIO13 | GPIO14 | GPIO9 | GPIO10 |

- On the WeAct board and the ESP32-CAM the slot is wired already: only a card goes in. The ESP32-CAM's bright flash LED
  shares a line with it, and flickers with the data.
- On the Black Pill the target is `blackpill-f411-usb`: DAT2 can only be PA9, which is the console on `blackpill-f411`.
- On the ESP32-S3 other pins work too, but not the strapping pins 0, 3, 45 and 46
  ([which, and why](../hardware/sd-bus.md#which-boards-have-it)).
- **On an ESP32-DevKitC a pull-up on DAT2 keeps the board from starting**, and many breakouts have one. Read
  [The ESP32's pins](../hardware/sd-bus.md#the-esp32s-pins) first, or put the card on an SPI bus.
- The ESP32-CAM's slot works on an SPI bus too: `new SdCard(bus: 1, sck: 14, tx: 15, rx: 2, chipSelect: 13)`. That needs no
  PLL, so it is the one to try when the SD bus does not work.

**Pull-ups.** CMD and DAT0 to DAT3 need 10 to 100 kOhm each to 3.3 V; CLK needs none. The WeAct board has them. On a
breakout without them add 10 kOhm to each (not to DAT2 on an ESP32), on DAT3 above all: a card that sees DAT3 low when it is reset goes into its
SPI mode and does not answer on this bus. `Open` turns the chip's own pull-ups on as well, which is enough on short
wires.

**Where the protocol is from.** The SD Association's specification is offered only against accepting its licence, so it
was not read for this driver. The commands and their order come from the card makers' own documents and ST's reference
manual, which the source names fact by fact (`src/ChipSharp.Components/SdCardSdio.cs`).

**How far it is proven:** not yet tried on a real board or a real card. The driver ran on .NET against a scripted card:
cards of the three kinds, starts that fail and blocks that fail, each followed by one that works. With `Fat` it ran in
Renode (STM32H743, STM32F411) and in Espressif's QEMU (ESP32, ESP32-S3)
([what that shows](../hardware/sd-bus.md#how-far-it-is-proven)). Not there yet: the 50 MHz high-speed mode, several
blocks in one command, one data line, and the slot's card-detect switch.

## W25Q flash (SPI NOR)

`W25q`, a struct of 8 bytes: a Winbond W25Q16 to W25Q128 (2 to 16 MB, 3-byte addresses; not the W25Q256) on SPI, mode 0
or 3, its /CS on any pin. 256-byte pages programmed (bits from 1 to 0 only: erase first), 4 KB sectors and 32 or 64 KB
blocks erased to 255 (every bit 1), read from any address.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var flash = new W25q(bus: 0, cs: 17);
if (flash.Open())                                  // Size 4_194_304 on a W25Q32, from its JedecId
{
    flash.EraseSector(4096);                       // 45 ms, at most 400
    flash.Program(4096, "hello"u8);                // split at the 256-byte pages itself
    flash.Read(4096, bytes);                       // FastRead for SPI above 50 MHz
}
```

| Member | What it does |
|---|---|
| `Open()`, `JedecId`, `Size` | Release Power-down, then the JEDEC ID: true for a capacity byte of 15h to 18h; false for no chip or a busy one |
| `Read(address, data)`, `FastRead(address, data)` | 03h (up to 50 MHz) or 0Bh, 256 bytes a transfer |
| `Program(address, data)` | Page Program, a page at a time, each waited for (3 ms at most) |
| `EraseSector`, `EraseBlock32`, `EraseBlock64`, `EraseChip()` | 20h, 52h, D8h, C7h, waited for at most 400 ms, 1.6 s, 2 s, 25 s per 2 MB |
| `IsBusy()`, `ReadStatus(1..3)`, `WriteStatus(1..3, value)` | BUSY; the status registers; a write never sets the one-time LB1-LB3 or SRL, and is read back |
| `Protect(on)` | BP2-BP0 111 with CMP 0 (all read-only) or 000 (none) |
| `Sleep()` | Power-down; `Open` wakes it |

Every program and erase sends Write Enable and checks WEL first, and waits on BUSY for the datasheet's maximum after; WEL
still set after one means the chip refused it (a protected area): Write Disable, and false. Wiring: VCC 3.3 V (2.7 to
3.6 V: on the Uno a level shifter on SCK, MOSI and CS), GND, CLK, DI (MOSI), DO (MISO), /CS; /WP and /HOLD high (the
modules pull them up). A read or program takes 261 bytes of stack; no heap; about 100,000 erases a sector. Proven on
.NET against a model of the chip, with `chipsharp check` for the Uno, and end to end on the simulated Pico and Uno
(`--spi 0=w25q32@17`). A board will be its first real run.

### As a FAT volume (W25qBlocks)

`W25qBlocks` makes the flash 512-byte blocks for `Fat`. A block written is read, modified and written back as its 4 KB
sector through one buffer: writes to the same sector are put together (a cluster's blocks cost one erase), a sector is
erased, programmed and read back when another is written or on `Flush`, and reads never move the buffer.

```csharp
var blocks = new W25qBlocks(flash);                // an opened W25q
var disk = new Fat<W25qBlocks>(blocks, stackalloc byte[512]);
if (disk.Mount() && disk.Append("LOG.TXT", out var log))
{
    disk.Write(ref log, "hello\r\n"u8);
    disk.Close(ref log);
    blocks.Flush();                                // the last sector, still in RAM, to the flash
}
```

- RAM: a 4 KB buffer (a static array of the program's) and about 0.5 KB of stack while it writes a sector: the RP2040,
  the ESP32s or an STM32, not the Uno.
- Wear: FAT on bare NOR has no wear levelling. Each new cluster erases its data's sector and the FAT's sector in each
  FAT, so the FAT's sectors wear out first (about 100,000 erases each): for occasional writes, not a constant log. A
  volume with one FAT (`mkfs.fat -f 1`) saves an erase a cluster.
- `Fat` has no flush of the device's own: call `blocks.Flush()` after `Close`. Every copy of the blocks shares the buffer.
- The volume: a W25Q16's 2 MB is FAT12, a W25Q32's and up FAT16. Make it on a PC (`mkfs.fat -C -F 16 -S 512 -s 1 -f 1
  flash.img 4096` for a W25Q32) and write it to the chip with a programmer, or let the program make it: `disk.Format()`,
  then `blocks.Flush()` ([Format](#format), one FAT and clusters of 512 bytes).

Proven on .NET (`Fat` over a model of the chip holding an mkfs.fat volume: every file read to the byte, files written,
appended and deleted read back after a remount; one erase for a sector's eight blocks; a protected chip's flush refused,
then retried) and on the simulated Pico (`--spi 0=w25q32@17=flash.bin`: a file read, a log appended, the image whole
after the run).

## FAT file system

The files on an SD card, as a PC, a camera or a phone formats it (FAT16, or FAT32 as cards up to 32 GB come), or on a
small memory the program formats itself (FAT12: an FRAM, an EEPROM, [external memory](external-memory.md#files-on-fram-and-eeprom)):
`Fat` in `ChipSharp.Components`, over any `IBlockDevice` (an `SdCard`) and a buffer of 512 bytes the program gives it. It opens,
reads, writes, appends to, lists and deletes files and directories by their path, so a log the chip writes opens on the
PC as it is, and a file the PC puts on the card the chip reads:

```csharp
var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);   // the Pico's SPI0
Span<byte> sector = stackalloc byte[512];                                   // the volume's one buffer
if (card.Open())
{
    var disk = new Fat<SdCard>(card, sector);
    disk.Time = Fat.Stamp(2026, 11, 29, 12, 0, 0);       // the files' time; 1 January 2000 when the program sets none
    if (disk.Mount() && disk.Append("DATA/LOG.TXT", out var log))   // at its end; made, empty, when it is not there
    {
        disk.Write(ref log, "hello\r\n"u8);
        disk.Close(ref log);                              // the line, the file's size and the FAT on the card
    }
}
```

| Member | What it does |
|---|---|
| `new Fat<TDevice>(device, sector)` | A volume on a device the program has opened, with 512 bytes of the program's as its buffer (`stackalloc byte[512]`, or a `static byte[]`); it reads nothing yet |
| `Mount()` | Finds the volume: on block 0, for a card with no partition table, or in the first of the MBR's four partitions that holds a FAT boot sector, whatever its type byte says; checks its boot sector. FAT12, FAT16 or FAT32. `false` with `Error` `NoFileSystem` (a blank card, a new memory chip), `Unsupported` (exFAT, which [`ExFat`](#exfat) reads; sectors of other than 512 bytes; a damaged boot sector) or `Device` |
| `Format()` | A new, empty volume over the whole device, then mounted: FAT12 up to 2 MB, FAT16 above, up to about 2 GB ([Format](#format)). What the device held is gone. `false` with `Unsupported` (fewer than 4 blocks, or more than about 2 GB) or `Device` |
| `Open(path, out file)` | A file that is there, at its start, to read and write (a READ_ONLY one to read) |
| `Create(path, out file)` | A file made empty: a new one, or one that is there cut to nothing, its clusters freed |
| `Append(path, out file)` | A file at its end, to add to; made, empty, when it is not there |
| `Read(ref file, data)`, `Write(ref file, data)` | From and to the file's `Position`, which moves on: the bytes read (0 at its end) or written; fewer than asked on a failure, with `Error` set (`Full`, `Device`, ...) |
| `Seek(ref file, position)` | The file's `Position`, anywhere from 0 to its `Size` |
| `Flush(ref file)`, `Close(ref file)` | Put the buffer's block, the file's size, first cluster and time, and FAT32's free count on the device; `Close` then closes the file (and leaves it open when that failed, to try again) |
| `Find(path, out entry)` | A file's or a directory's entry: its `Name` (into a span of chars), `Size`, `Attributes`, `IsDirectory`, `FirstCluster` and `Modified` |
| `OpenDirectory(path, out directory)`, `Next(ref directory, out entry)` | A directory ("" or "/" for the root), then its files and directories one at a time, in the order of their entries; `Next` says `false` at its end, with `Error` `None` |
| `CreateDirectory(path)` | A directory: a zeroed cluster with its "." and ".." entries |
| `Delete(path)` | A file, or a directory with nothing in it, deleted with its long name, its clusters freed |
| `FreeClusters()` | The clusters free (times `ClusterBytes`: the bytes free): FAT32's count when it is in range, else counted in the FAT once, which reads all of it (seconds on a big card) |
| `Flush()` | The buffer's block and FAT32's free count on the device |
| `Type`, `Clusters`, `ClusterBytes`, `Error`, `Device` | `Fat12`, `Fat16` or `Fat32` (`None` before `Mount`); the volume's size in clusters, and a cluster's in bytes; why the last call failed, `None` when it did not; the device as the volume holds it, a copy (an `SdCard`'s own `Error`) |
| `Time`, `Fat.Stamp(year, month, day, hour, minute, second)` | The time a file or directory created or written gets, as FAT keeps one: the date in the top 16 bits, the time to 2 seconds in the low 16, the years 1980 to 2107 |
| `Fat.ShortName(name, into)` | Whether a name is an 8.3 name, and its 11 bytes as an entry has them |

A path is 8.3 names with '/' or '\' between them, in any case (`"data/logs/log1.txt"`, a '/' in front or none): a name
of 1 to 8 chars, then a dot and up to 3 more for an extension, each an ASCII letter, a digit, a backtick or one of
`$ % ' - _ @ ~ ! ( ) { } ^ # &`. Any other name, two separators in a row, or one at the end is `BadName`; a name that
is not there is `NotFound`.

What it does, as Microsoft's FAT specification (fatgen103, version 1.03) and ChaN's FatFs (R0.16) do it: the kind comes
from the number of clusters alone (fewer than 4085 is FAT12, fewer than 65525 FAT16, else FAT32), never from the text
in the boot sector or the partition's type; a FAT12 entry is 12 bits, two entries in three bytes (an even cluster's the low
12 bits of its two bytes, an odd one's the high 12, the other entry's 4 bits in a shared byte kept when one is written),
so one entry in three where a FAT's block ends has a byte in each block, and it reads and writes both; the boot sector is checked as FatFs checks it; clusters are taken as FatFs
takes them (the one after a growing file's last when it is free, else the first free one after the last taken, which
FAT32's FSInfo keeps); each change of the FAT goes to both FATs (to the one in use, when FAT32's mirroring is off), with
the top four bits of a FAT32 entry kept; FAT32's free count is used when it is in range and kept right as clusters are
taken and freed, so fsck.fat finds the volume clean (one that was wrong it writes as not known); a new directory's
cluster is zeroed; a file is created with the ARCHIVE attribute, and a READ_ONLY one is read but not written, cut or
deleted (`ReadOnly`).

What it leaves out: **long names**: it writes 8.3 names only, in upper case, and reads directories that have long names
without them, so a file with one is found by its 8.3 alias (`"LONGFI~1.TXT"`); a name the card keeps in lower case
(Windows' `lower.txt`) `Name` shows so. **exFAT**: a card of 64 GB or more comes exFAT; read it with [`ExFat`](#exfat), or format it FAT32 to write it. **A FAT32
format**: `Format` makes FAT12 and FAT16 only, up to about 2 GB; format a bigger card FAT32 on a PC. Sectors other than 512 bytes, GPT and the MBR's extended partitions; renaming and moving; cutting a file to any size
but 0; a `Seek` past the end (`OutOfRange`); reading or writing several blocks in one command; FAT32's backup boot
sector and the "clean" bits of the FAT, which it leaves as they are; the time of day, which is the program's to set in
`Time`. A chain that ends before its file does, or points outside the volume, is `Damaged`: fsck.fat repairs that.

**One buffer.** The 512 bytes the program gives it are the volume's only buffer: it holds one block of the device at a
time, which it writes back (when it changed) before it reads another, and in `Flush` and `Close`. So:

- A `FatFile` is 24 bytes of numbers and no buffer: a program has as many files open as it likes at no cost in RAM,
  but reading or writing two of them by turns sends the buffer back and forth between their blocks, a read (and a
  write, when it changed) at each turn. Writing a whole block, or past the file's end, writes it without reading it
  first.
- What a file wrote reaches the card when its block leaves the buffer, but its size and first cluster reach its
  directory entry only in `Flush` or `Close`: if the power goes before, the clusters written are in no file (fsck.fat
  finds them). A log that closes the file after each line, or flushes it, loses nothing.
- A `FatFile` goes by `ref`: a copy is a second view of the file, which does not see what the first one writes. Open a
  file once to write it.
- The volume is a `ref struct` over the buffer: it lives in a method (`Main`), not in a field, and an interrupt handler
  cannot use it. Two volumes, or two cards, need two buffers.

Nothing allocates and nothing stops the program: each method says `false` (or -1, or fewer bytes than asked) and
`Error` why. Nothing waits but the device. It costs no RAM of its own but the struct and
the program's 512 bytes, and nothing in a program that does not use it; a program that only reads has none of the code
that writes. The driver is plain C# over `IBlockDevice`, with no call of `ChipSharp.Hardware`
(`src/ChipSharp.Components/Fat.cs`). What it takes of each chip, as `chipsharp build` measures it, over the same program
without it (a RAM disk of the program's own, its two methods and the printing: `tests/ChipSharp.Tests/Pico/FatPrograms.cs`):

| Board | Reading (`Mount`, `Open`, `Read`, `OpenDirectory`, `Next`) | Appending to a log (`Mount`, `Append`, `Write`, `Close`) | Every member |
|---|---|---|---|
| `pico` | 6.7 KB of flash | 9.9 KB | 13.3 KB |
| `uno` (and the Nano, the same chip) | 12.9 KB of flash: 32-bit numbers on an 8-bit chip | 18.7 KB | 25.9 KB (the whole program 27.9 KB, of the Uno's 31.5 and the Nano's 30) |
| `ch32v003-evt` | 7.8 KB of flash | 11.1 KB | does not fit: the whole program needs 17.2 KB of the chip's 16, and the build says so |
| `esp32c5-devkitc` | 7.5 KB of SRAM (code and constants, which the chip runs from its SRAM) | 10.8 KB | 14.8 KB |
| `esp32-devkitc`, `esp32s3-devkitc` | 8.1 KB of IRAM | 12.0 KB | 16.6 KB |

FAT12 added 0.2 to 0.5 KB to each of these (1.1 KB on the Uno), its 12-bit entries and the checks that take it;
`Format` is in a program only when it calls it.

Of RAM it takes no variable of its own: one byte of the library's (`BitConverter.IsLittleEndian`, which `BinaryPrimitives`'
reads use), 4 or 8 with its alignment but on the Uno; on the ESP32 and the ESP32-S3, whose images load everything into
RAM, 0.8 to 0.9 KB of DRAM more, of constants (the runtime's messages for a span used wrongly, which it never is) that
the other chips keep in flash. The buffer, a `FatFile` and the volume are on the stack. A logger with a card
(`SdCard` and `Fat`, as `examples/pico-sd-log`) takes 20.9 KB on the Pico; the same program does not fit the Uno
(33.3 KB of 31.5; 29.1 KB without its console lines) nor the CH32V003 (21.1 KB of 16).

**How far it is proven:** on .NET, against 19 disk images that mkfs.fat 4.2, mformat and mtools 4.0.50 made
(`tests/ChipSharp.Tests/Pico/FatImages`, whose `make-images.sh` makes them again): FAT12 (a 1.44 MB floppy's shape, one
of 2 KB clusters, one whose file's chain crosses both of its FAT's block boundaries), FAT16 and FAT32, with no partition
table and in an MBR, fragmented, nearly full, with a wrong or an unknown FSInfo, and four that hold no volume. It
mounts each with the layout fsck.fat, 7-Zip and pyfatfs read in it, reads each file to the byte, lists each directory,
and refuses the others, exFAT with the reason. What it writes (new files in pieces, appends past clusters,
cuts, deletes with long names, directories in directories, a full volume, a full FAT16 root, a growing FAT32 root)
passes the tests' own reading of the FAT (chains, FAT copies, FSInfo, "." and "..", long names) and, where the tools
are installed, `check-image.sh`: fsck.fat 4.2 `-n` finds it clean, and mtools, 7-Zip and pyfatfs read back the tree it
should hold. So do the volumes `Format` makes (FAT12 of 8 KB, 32 KB, 512 KB and 2 MB, FAT16 of 4 MB) with files written
to them, and a FAT12 volume mkfs.fat made with files mtools put there, which `Fat` reads to the byte and writes to. On FAT12
alone: two files' chains interleaved, a cluster each by turns, so that every byte two entries share holds half of each,
then one file deleted and the other's every entry whole; a full volume; a full root of 16 entries. ChipSharp compiles it with no heap for a chip without one, and on each board in the table it runs in the simulators
(rp2040js, avr8js, chipsim's ch32v003, esp32c5, esp32 and esp32s3) over that RAM disk, a FAT16 volume the program makes
up block by block: it reads `HELLO.TXT` to the byte and lists the root, appends a line to `LOG.TXT`, and calls every
member (but on the CH32V003, where that does not fit), printing exactly what the same program prints on .NET. It has
not run on a real card yet: on the simulated Pico `examples/pico-sd-log` appends its lines to a FAT16 volume on the model of a
card (above), and the owner's card will be its first real run.

### Format

`disk.Format()` makes a new, empty volume over the whole device, for a device nobody can format on a PC: a memory chip
on the board (an FRAM, an EEPROM: [files on FRAM and EEPROM](external-memory.md#files-on-fram-and-eeprom)), or a piece of
the chip's own flash. It writes no partition table, and the volume is mounted when it returns `true`. A new chip holds no
volume, so a program formats it once, the first time `Mount` finds nothing:

```csharp
var disk = new Fat<Mb85rsBlocks>(new Mb85rsBlocks(fram), stackalloc byte[512]);
var mounted = disk.Mount() || (disk.Error == FatError.NoFileSystem && disk.Format());
```

The shape is the smallest that fits, so the most of a small device holds files:

- One reserved block (the boot sector) and one FAT. A second FAT is a copy that this driver never reads; on a small
  memory it would take room, and every change of the FAT would be written twice (twice the wear on an EEPROM).
  fsck.fat, mtools, 7-Zip and pyfatfs read a volume with one FAT.
- A root directory of 16 entries (one block) for each 64 KB of the device, from 16 to 512. A subdirectory has no limit.
- Clusters of one block (512 bytes): FAT12 while that makes at most 4084 clusters (a device of up to 2 MB), FAT16 from
  4087 (up to 32 MB). Some drivers count 4085 and 4086 clusters as FAT12, so `Format`, like mkfs.fat, makes neither: a
  device just above 2 MB gets FAT12 with clusters of two blocks. Above 32 MB the clusters grow (two blocks to 64 MB, ...,
  64 blocks, 32 KB, up to about 2 GB).
- The FAT, then the root directory, then the boot sector last, so that a power cut while it formats leaves no boot
  sector over a half-made volume. The volume ID is `Time`, the label "NO NAME".

| Device | Blocks | Kind | Root entries | FAT blocks | Clusters of 512 bytes (for files) |
|---|---|---|---|---|---|
| 2 KB (MB85RS16, MB85RC16, 24C16) | 4 | FAT12 | 16 | 1 | 1 (512 bytes) |
| 4 KB (AT24C32) | 8 | FAT12 | 16 | 1 | 5 (2.5 KB) |
| 8 KB (MB85RS64, AT24C64) | 16 | FAT12 | 16 | 1 | 13 (6.5 KB) |
| 16 KB (AT24C128) | 32 | FAT12 | 16 | 1 | 29 (14.5 KB) |
| 32 KB (25LC256, MB85RS256, MB85RC256V, AT24C256) | 64 | FAT12 | 16 | 1 | 61 (30.5 KB) |
| 64 KB (24C512, MB85RC512T) | 128 | FAT12 | 16 | 1 | 125 (62.5 KB) |
| 128 KB (25LC1024, MB85RS1MT) | 256 | FAT12 | 32 | 1 | 252 (126 KB) |
| 256 KB (MB85RS2MT) | 512 | FAT12 | 64 | 2 | 505 (252.5 KB) |
| 512 KB (MB85RS4MT, a 512 KB 25-series part) | 1024 | FAT12 | 128 | 3 | 1012 (506 KB) |
| 1 MB (CY15B108QN) | 2048 | FAT12 | 256 | 6 | 2025 (1012.5 KB) |
| 2 MB (CY15B116QN, W25Q16) | 4096 | FAT12 | 512 | 12 | 4051 (2025.5 KB) |
| 4 MB (W25Q32) | 8192 | FAT16 | 512 | 32 | 8127 |

mkfs.fat makes nothing under 64 KB, and on 64 KB to 2 MB it takes two FATs, 512 root entries (32 blocks) and clusters
of 2 KB: 23 clusters of a 64 KB device, against `Format`'s 125. `Format` refuses (`Unsupported`) a device of fewer than
4 blocks, or of more than about 2 GB (4,193,826 blocks), which wants FAT32. It writes the boot sector, the FAT and the root
directory, nothing else: 3 blocks on 32 KB, 45 on 2 MB; on an EEPROM through `Eeprom25Blocks` or `At24cBlocks` only the
bytes that change. Proven on .NET for every size in the table and more (up to 2 GB, over a device that keeps only the blocks
written), the volumes checked by fsck.fat, mtools, 7-Zip and pyfatfs as above, and on the simulated Pico on an
MB85RS256 FRAM, a 25LC256 EEPROM and an MB85RC256V FRAM.

## exFAT

SDXC cards, 64 GB and up, come formatted exFAT, and so may a USB stick or a smaller card that a PC formatted so. `Fat`
refuses such a card (`Unsupported`); `ExFat` in `ChipSharp.Components` reads it: its files and directories by their path,
with long names, files over 4 GB, and the same method names as `Fat`. **It only reads**: it has no code that writes a
block, so it cannot harm the card, and every call that would write is refused with `ReadOnly`. To log on a big card, format
it FAT32 on a PC.

```csharp
var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);   // the Pico's SPI0
Span<byte> sector = stackalloc byte[512];                                   // the volume's one buffer
Span<byte> data = stackalloc byte[64];
if (card.Open())
{
    var disk = new ExFat<SdCard>(card, sector);
    if (disk.Mount() && disk.Open("Data/Settings 2026.txt", out var file))
    {
        int read;
        while ((read = disk.Read(ref file, data)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                Console.Write((char)data[i]);
            }
        }
    }
}
```

A program that takes a card of either kind tries `Fat` first, then `ExFat` over the same 512 bytes:

```csharp
var fat = new Fat<SdCard>(card, sector);
if (fat.Mount())
{
    // FAT12, FAT16 or FAT32: fat reads and writes it
}
else if (fat.Error == FatError.Unsupported)
{
    var exFat = new ExFat<SdCard>(card, sector);     // fat is not used after this: they share the buffer
    var mounted = exFat.Mount();                     // false, too, for a card that is neither: exFat.Error says why
}
```

| Member | What it does |
|---|---|
| `new ExFat<TDevice>(device, sector)` | A volume on a device the program has opened, with 512 bytes of the program's as its buffer; it reads nothing yet |
| `Mount()` | Finds the volume: on block 0, or in the first of the MBR's four partitions that holds an exFAT boot sector; checks its boot region's checksum (and takes the backup region when the first is damaged) and its numbers. `false` with `Error` `NoFileSystem` (a blank card), `Unsupported` (another file system: try `Fat`; sectors of other than 512 bytes; a later major revision), `Damaged` or `Device` |
| `Open(path, out file)`, `Open(entry, out file)` | A file at its start, to read: by its path, or one that `Next` or `Find` gave, with no search |
| `Read(ref file, data)` | From the file's `Position`, which moves on: the bytes read, 0 at its end; fewer than asked on a failure, with `Error` set, and -1 when it read none |
| `Seek(ref file, position)` | The file's `Position`, anywhere from 0 to its `Size`; it reads nothing, the next `Read` finds the place |
| `Close(ref file)` | Closes it; nothing is left to write, so a file needs no close |
| `file.Size`, `file.ValidSize`, `file.Position` | 64-bit numbers (`ulong`). `ValidSize` is how much of the file was ever written: what is after it reads as zeros |
| `Find(path, out entry)` | A file's or a directory's entry: `Size`, `ValidSize`, `Attributes`, `IsDirectory`, `FirstCluster`, `NameLength` and `Modified` (as `Fat.Stamp` has a time, in the local time of what wrote it) |
| `OpenDirectory(path, out directory)`, `OpenDirectory(entry, out directory)`, `Next(ref directory, out entry)` | A directory ("" or "/" for the root), then its files and directories one at a time; `Next` says `false` at its end, with `Error` `None` |
| `Name(entry, into)` | The entry's name into a span of chars: how many it wrote, the whole name or as much as fits (255 chars hold any). The names stay on the card until a program asks for one |
| `Clusters`, `ClusterBytes`, `Error`, `Device` | The volume's size in clusters, and a cluster's in bytes (up to 32 MB); why the last call failed, `None` when it did not; the device as the volume holds it, a copy |
| `Create`, `Append`, `Write`, `Delete`, `CreateDirectory` | Refused: `false` (0 for `Write`) with `Error` `ReadOnly`, and the card is not touched |

A path is names with '/' or '\' between them: 1 to 255 chars each, any but the control characters and `" * : < > ? |`. The
case of its letters does not matter, ASCII's or not: the volume has a table of upper case letters, which it reads when a
letter outside ASCII differs. An entry is found by its path from the root each time; to read many files of a big
directory, go through it with `Next` and open each entry it gives.

As Microsoft's exFAT file system specification has it (revision 1.00, 26 August 2019:
https://learn.microsoft.com/windows/win32/fileio/exfat-specification), it reads files in one run of clusters (the usual way:
a `Seek` in one costs nothing) and files in a chain of the FAT (a `Seek` back follows it from its start), one FAT or two,
and any volume up to 2 TB, the most `IBlockDevice`'s block numbers reach. It leaves out sectors of other than 512 bytes, a
GPT, the volume's label and the free space.

**A damaged card, or one made to do harm,** gives `Damaged`: never a hang, a read outside the volume or a write. A boot
region and each file's entries are used only when their checksum is right; sizes and cluster numbers are checked against
the volume, and a chain that goes round is found. `Next` says `Damaged` at a file whose entries are damaged, and goes on
after it when it is called again, so a loop over a directory can keep on until `false` with `None`. Two things are the
program's to mind: a directory can hold itself, so a program that goes down into every directory needs a limit to its
depth; and a name from such a card can hold characters that no name should have.

What it takes, over the same program with `SdCard` alone (`Mount`, `Open`, `Read`, `OpenDirectory`, `Next`, `Name`), next
to the same program on `Fat`:

| Board | `ExFat`, reading | `Fat`, reading | The whole program: `SdCard` and `ExFat` | `SdCard`, `Fat` and `ExFat`, the second example above |
|---|---|---|---|---|
| `pico` | 7.1 KB of flash | 7.3 KB | 14.7 KB | 19.4 KB |
| `uno` | 15.4 KB of flash | 16.7 KB | 25.9 KB of 31.5 | does not fit (36.4 KB) |
| `esp32s3-devkitc` | 9.6 KB of IRAM | 9.4 KB | 19.6 KB | 26.5 KB |
| `nrf52840-supermini` | 6.5 KB of flash | 7.3 KB | 15.9 KB | 20.6 KB |
| `ch32v003-evt` | 8.8 KB of flash | 8.8 KB | 15.6 KB of 16 | does not fit (21.6 KB) |

It is a type of its own, so a program that uses only `Fat` is the same, byte for byte, as before there was an `ExFat`. It
takes no RAM but the struct, the program's 512 bytes and what is on the stack: an `ExFatFile` is 48 bytes.

**How far it is proven:** on .NET over volumes that a script makes from the specification (its own up-case table, whose
checksum the specification gives): with an MBR and without, clusters of 512 bytes to 32 MB, two FATs, a damaged main boot
region, files in one run and in pieces, names of 255 chars, letters outside ASCII and sizes past what was written, every
byte compared; two files of 4.5 and 5 GB on a 128 GB volume (at their start, on both sides of 4 GB and at their end) and
the last block of a 2 TB one; about 50 volumes with one thing wrong in each, and 12,000 with bytes changed at random, with
no hang, no write and no read outside the volume. And over 18 of the test images of exfatprogs (made by another
implementation, most damaged on purpose): what is whole in them is read, and what is damaged is said to be. On the
simulated Pico, RP2350 and Uno, with `SdCard` on the model of a card, a program that calls every member prints what the
same program prints on .NET. On the ESP32-S3, the nRF52840 and the CH32V003 it is built only. Not yet tried on a real
board or a real card.
