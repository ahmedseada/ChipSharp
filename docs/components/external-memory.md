# External memory: SPI RAM, FRAM and EEPROM

Memory chips any board with SPI or I2C can add, for more RAM than the chip has or for bytes that stay when the power
goes. Each driver is a struct in `ChipSharp.Components` with no heap, so it runs on every chip, the Uno too. The W25Q
flash and SD cards are on [their own page](sd-card-fat.md), the AT24C I2C EEPROM [with the I2C parts](i2c-spi-parts.md#eeprom-at24c).

## Which memory chip for what

| Kind | Parts (driver) | Size | Writes | Wears out after | Power cut |
|---|---|---|---|---|---|
| SRAM | 23K256, 23LC1024 (`Sram23`) | 8 to 128 KB | at bus speed (20 MHz) | never | loses everything (the 23LCV1024 keeps it on its battery) |
| PSRAM | APS6404L, ESP-PSRAM64H, LY68L6400 (`Aps6404`) | 8 MB | at bus speed, in short bursts | never | loses everything |
| FRAM | MB85RS on SPI (`Mb85rs`), MB85RC on I2C (`At24c`) | 512 bytes to 2 MB | at bus speed, no wait | 10^12 writes a byte or more | keeps every byte written |
| EEPROM | 25LC on SPI (`Eeprom25`), AT24C on I2C (`At24c`) | 128 bytes to 512 KB | a page (8 to 256 bytes) in 5 to 6 ms | about 1,000,000 writes a byte | keeps it; a page being written may be lost |
| NOR flash | W25Q (`W25q`) | 2 to 16 MB | erase a 4 KB sector (45 ms), then program 256-byte pages | about 100,000 erases a sector | keeps it; a sector being erased or written is lost |

- More RAM: SRAM for up to 128 KB, simple and fast; PSRAM for megabytes. Both forget at power off.
- Settings, counters, calibration: EEPROM is cheap and enough when they change now and then.
- Data that changes all the time and must survive a power cut (an odometer, a log, a state machine's state): FRAM. It
  writes as fast as the bus and does not wear out in practice.
- Files and big data that is mostly read: W25Q flash, with `Fat` on it, or an SD card. Files on a small chip: an FRAM
  or an EEPROM with `Fat` on it ([below](#files-on-fram-and-eeprom)).
- None of them is memory-mapped: the chip is outside the processor's address space, so it is not heap and no C# object
  or array lives there. A program keeps big buffers or tables there and copies the part it needs in and out through a
  span on the stack. (The PSRAM an ESP32 board has on its flash's bus is different: the cache maps it, and the runtime
  makes it the board's heap.)

## SRAM (23K256, 23LC1024)

`Sram23`, a struct of 12 bytes: Microchip's 23-series serial SRAM. Give its size: 8192 (23K640), 32768 (23K256, 23A256),
65536 (23LC512) or 131072 (23LC1024, 23A1024, 23LCV1024).

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 16_000_000, mode: 0);
var ram = new Sram23(bus: 0, cs: 17, size: 131_072);     // a 23LC1024
if (ram.Open())                                          // sets sequential mode and reads it back
{
    ram.Write(100_000, line);                            // any address, any length that fits
    ram.Read(100_000, line);
}
```

| Member | What it does |
|---|---|
| `Open()` | Writes the mode register (sequential: a read or write goes on through the array) and reads it back: false for no chip |
| `Read(address, data)`, `Write(address, data)` | READ 03h, WRITE 02h, 128 bytes a transfer, no wait |
| `Size`, `SizeOf(size)` | The size given, 0 for one that is not of the list |

- Addresses: two bytes up to 64 KB, three for the 128 KB parts. The 23K256 starts in byte mode (one byte a read or
  write), so `Open` is needed before anything else; the driver says false until it succeeded.
- Wiring: VCC (2.7 to 3.6 V for the 23K256; 2.5 to 5.5 V for the 23LC1024, so the Uno directly), GND, SCK, SI (MOSI),
  SO (MISO), CS; HOLD to VCC. SPI mode 0 or 3, up to 20 MHz.
- Stack: 132 bytes for a read or write. Nothing waits.
- Proven on .NET against a model of the chips (the modes, the 23K256's byte mode, two and three address bytes), with
  `chipsharp check` for the Uno, and in the simulators: a 23LC1024 and a 23K256 on the Pico, a 23LC1024 on the Uno
  (`--spi 0=23lc1024@17`). A board will be its first real run.

## SPI PSRAM (APS6404L, ESP-PSRAM64H, LY68L6400)

`Aps6404`, a struct of 12 bytes: the 8 MB serial PSRAM sold under these three names (the 2 and 4 MB parts of the family
too, by what their ID says). Give it the bus's clock: the driver keeps each transfer short enough for it.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 33_000_000, mode: 0);
var ram = new Aps6404(bus: 0, cs: 17, frequency: 33_000_000);   // the clock given to Spi.Open
if (ram.Open())                                                  // reset, then Read ID: Size 8_388_608
{
    ram.Write(7_000_000, line);
    ram.Read(7_000_000, line);
}
```

| Member | What it does |
|---|---|
| `Open()`, `Id`, `Size` | Reset Enable 66h and Reset 99h, then Read ID 9Fh: true for Known Good Die (5Dh) and a size of 2, 4 or 8 MB |
| `Read(address, data)`, `Write(address, data)` | Read 03h (Fast Read 0Bh above 33 MHz), Write 02h, a burst a transfer |
| `SizeOf(id)`, `Burst(frequency)` | The size an ID says; the bytes one transfer may have at a clock |

Two limits on each transfer, which the driver keeps:

- The chip refreshes its cells only while chip select is high: it must go high again within tCEM, 8 us (4 us on the
  extended-temperature parts), or the memory fails. Chip select stays low for the bus's time and the processor's (its
  SPI code takes time for each byte too). So the driver sends no more in one transfer than takes 4 us at the clock
  given, and 16 bytes at most: 16 from 32 MHz on (12 of data), 8 at 16 MHz. Give the clock the bus really runs at,
  never a higher one.
- A burst may cross a 1 KB page only once and only at 84 MHz or less: the driver splits every transfer at the pages.

Below 10 MHz even the shortest transfer (the instruction, the address and one byte) takes longer than 4 us at the bus,
and below 5 MHz longer than tCEM. A processor much slower than the RP2040 (the AVRs, the CH32V003, the STM8) needs more
than tCEM for those 5 bytes whatever the clock: the PSRAM is for the fast chips. Read ID runs at 33 MHz at most on the
APS6404L: open the bus at 33 MHz or less for `Open`, then again faster if wanted (make the `Aps6404` with the faster
clock: its reads are then Fast Reads). A 2.7 to 3.6 V chip: a level shifter on a 5 V board. 16 bytes of stack.

Proven on .NET against a model of the chip (the reset, the ID, the pages, tCEM at several clocks), with `chipsharp
check` for the Uno, and in the simulated Pico (`--spi 0=aps6404@17`, which says when a transfer crosses a page or keeps
chip select low longer than tCEM): at 31.25 MHz and 62.5 MHz chip select was low 5.6 us at most. A board will be its
first real run.

## SPI FRAM (MB85RS, FM25)

`Mb85rs`, a struct of 12 bytes: Fujitsu's (now RAMXEED's) MB85RS16 to MB85RS4MT and the Cypress and Infineon FM25 and
CY15B parts with the same instructions. Give its size, a power of two from 512 to 2_097_152: 8192 for an MB85RS64V,
32768 for an MB85RS256B, 262144 for an MB85RS2MTA.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var memory = new Mb85rs(bus: 0, cs: 17, size: 8192);      // an MB85RS64V
if (memory.Open())
{
    memory.Read(256, counter);
    counter[0]++;
    memory.Write(256, counter);                           // stored at once
}
```

| Member | What it does |
|---|---|
| `Open()` | WREN, the status register (WEL set), WRDI, the status register (WEL clear): false for no chip |
| `Read(address, data)` | READ 03h, 128 bytes a transfer |
| `Write(address, data)` | WREN and a status read (WEL set), then WRITE 02h, 128 bytes a transfer, no wait |
| `Size`, `SizeOf(size)` | The size given, 0 for one that is not a power of two from 512 to 2 MB |

- Addresses: two bytes up to 64 KB, three from 128 KB on; the 512-byte parts (FM25L04B) take one, with the address's
  bit 8 in the op-code.
- The driver leaves the block protection (BP1, BP0) as the factory set it, none. A write into a protected block is not
  stored and the chip does not say so: a program that protects blocks reads back what matters.
- Wiring: VCC (2.7 to 3.6 V for the MB85RS64, 3.0 to 5.5 V for the MB85RS64V, so the Uno directly), GND, SCK, SI, SO,
  CS; WP and HOLD to VCC. SPI mode 0 or 3, up to 20 MHz on the MB85RS64 (more on larger parts).
- 10^12 writes a byte, kept 10 years at 85 °C (the MB85RS64). 132 bytes of stack. Nothing waits.
- Proven on .NET against a model of the chips (WEL, the block protection, one, two and three address bytes), with
  `chipsharp check` for the Uno, and in the simulators: an MB85RS64 and an MB85RS2MTA on the Pico, an MB85RS64 on the
  Uno (`--spi 0=mb85rs64@17`). A board will be its first real run.

## I2C FRAM (MB85RC, FM24): with At24c

Fujitsu's MB85RC I2C FRAMs answer as an AT24C EEPROM does, so [`At24c`](i2c-spi-parts.md#eeprom-at24c) drives them:
give the FRAM's size. Its writes are stored at once, so each page's probe is answered straight away: nothing waits. The
page splits `At24c` makes cost a little time and nothing else (an FRAM has no pages).

```csharp
var fram = new At24c(bus: 0, size: 32768);                    // an MB85RC256V (the Adafruit board), A0 to A2 low
```

| FRAM | `size` | Its address |
|---|---|---|
| MB85RC04V (512 bytes) | 512 | 80, with the A2 and A1 pins (`AddressPins.A1`, `AddressPins.A2`: the address's bit 8 is the device address's bit 0) |
| MB85RC16, MB85RC16V (2 KB) | 2048 | 80, the default (the address's bits 8 to 10 are the device address's bits 0 to 2) |
| MB85RC64TA, MB85RC64V, MB85RC128A, MB85RC256V, MB85RC512T | 8192, 16384, 32768, 65536 | 80, with the A2, A1 and A0 pins (`AddressPins`) |
| MB85RC1MT (128 KB) | 65536, twice | two: 80 with the A2 and A1 pins for the lower 64 KB, one more for the upper (A16 is the device address's bit 0) |

The MB85RC1MT is two `At24c` of 64 KB each: `new At24c(bus: 0, size: 65536)` and `new At24c(bus: 0, AddressPins.A0,
size: 65536)` (one up, the bit A16 takes, as `AddressPins.A0` adds); a write does not run from one into the other.
Cypress's FM24 FRAMs of the same sizes take the same addresses.

Proven in the simulated Pico against a model of the MB85RC (`--i2c 0:80=mb85rc256`): an MB85RC256V, both halves of
an MB85RC1MT and an MB85RC16, each page's probe answered at once. A board will be its first real run.

## SPI EEPROM (25LC, AT25, M95)

`Eeprom25`, a struct of 12 bytes: Microchip's 25AA and 25LC, Atmel's AT25 and ST's M95 EEPROMs. Give its size, a power
of two from 128 to 524_288 (32768 for a 25LC256), and its page if you know it.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
var memory = new Eeprom25(bus: 0, cs: 17, size: 32768);         // a 25LC256: pages of 64 bytes
if (memory.Open())
{
    memory.Write(256, settings);                                 // a page at a time, each waited for
    memory.Read(256, settings);
}
```

| Member | What it does |
|---|---|
| `Open()` | WREN, the status register (WEL set, WIP clear), WRDI, the status register: false for no chip or one still busy |
| `Read(address, data)` | READ 03h, 128 bytes a transfer, across the pages |
| `Write(address, data)` | A page at a time: WREN, WRITE 02h, the status register every 100 us until WIP clears (20 ms at most), then the page read back |
| `Size`, `PageSize(size)` | The size given; the smallest page any 25-series part of a size has |

- Pages: a write runs to its page's end and wraps to its start, so the driver splits at the pages. They differ between
  makers and versions of the same size (the 25LC080C's are 16 bytes, the 25LC080D's 32): without `page` the driver
  takes the smallest any part of that size has (8 bytes up to 512, 16 for 1 and 2 KB, 32 for 4 and 8 KB, 64 for 16 and
  32 KB, 128 for 64 KB, 256 above), which is right for all of them. The part's own page makes fewer write cycles:
  `new Eeprom25(bus: 0, cs: 17, size: 512, page: 16)` for a 25LC040A. Pages above 128 bytes go 128 bytes a cycle.
- Each page waits for the chip (6 ms at most on the 25LC256), so an interrupt handler cannot call `Write`. A page that
  does not read back as written (a protected block, a worn-out byte) makes it say false.
- Addresses: one byte up to 256 bytes, one with the address's bit 8 in the instruction on the 512-byte parts, two up to
  64 KB, three above.
- Wiring: VCC (2.5 to 5.5 V for the 25LC parts, so the Uno directly), GND, SCK, SI, SO, CS; WP and HOLD to VCC. SPI mode
  0 or 3, up to 5 MHz on the 25LC080C to 25LC256 (more on some parts).
- About a million writes a byte, kept 200 years (the 25LC256): write a byte when it has changed, not in a loop. 132 bytes
  of stack.
- Proven on .NET against a model of the chips (WEL and WIP, pages that wrap, the protection, the write cycle, the four
  ways of addressing), with `chipsharp check` for the Uno, and in the simulators: a 25LC256 and a 25LC040A on the
  Pico, a 25LC256 on the Uno (`--spi 0=25lc256@17`). A board will be its first real run.

## Files on FRAM and EEPROM

`Fat` reads and writes files by their path on any device of 512-byte blocks, and three structs make these memories one:
block n is the chip's 512 bytes from n * 512. A new chip holds no volume: `Format` makes one, FAT12 on all of these
(the shapes: [Format](sd-card-fat.md#format)), and the program formats once, the first time `Mount` finds nothing.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
var fram = new Mb85rs(bus: 0, cs: 17, size: 32768);             // an MB85RS256B
if (fram.Open())                                                // open it before the blocks copy it
{
    Span<byte> sector = stackalloc byte[512];
    var disk = new Fat<Mb85rsBlocks>(new Mb85rsBlocks(fram), sector);
    var mounted = disk.Mount() || (disk.Error == FatError.NoFileSystem && disk.Format());
    if (mounted && disk.Append("LOG.TXT", out var log))
    {
        disk.Write(ref log, "hello\r\n"u8);
        disk.Close(ref log);                                    // on the chip: nothing is left in RAM
    }
}
```

| Struct | Over | What a block written costs |
|---|---|---|
| `Mb85rsBlocks(fram)` | an opened `Mb85rs` (SPI FRAM) | the block, written whole as it comes: 0.6 ms at 8 MHz, no wear |
| `Eeprom25Blocks(eeprom)` | an opened `Eeprom25` (SPI EEPROM) | the block read first; only its bytes from the first that changed to the last written, a page at a time (5 ms each); nothing when none changed |
| `At24cBlocks(memory)` | an `At24c` (I2C EEPROM, or an MB85RC I2C FRAM) | as `Eeprom25Blocks`; on an FRAM the read costs time only (about 12 ms a block at 400 kHz) |

- Sizes: 2 KB (4 blocks, one cluster of 512 bytes for files) to 2 MB (4096 blocks, 4051 clusters); an EEPROM of 128 to
  1024 bytes is less than the smallest volume. 32 KB, a 25LC256's or an MB85RS256's, holds 61 clusters, 30.5 KB of
  files; 8 KB, an MB85RS64's, 13. An MB85RC1MT is two `At24c` of 64 KB: two volumes.
- Why EEPROMs compare: FAT writes whole blocks to change a few bytes (a file's directory entry, an entry of the FAT),
  and an EEPROM's page takes 5 ms and wears. Appending a line to a log and closing the file writes two pages (the line's
  and the entry's size), not 16; a block written as it is, none. In the simulated Pico a format and three lines appended
  to a new file were 17 page writes, against 88 for the blocks written whole.
- Wear (EEPROM, about a million writes a byte): the pages that change most are a log's directory entry (each `Close` or
  flush that wrote) and the FAT's (each new cluster). A log closed after every line wears its entry's page after a
  million lines: close it less often, or use an FRAM, which does not wear in practice.
- Power cuts: an FRAM holds every byte written; an EEPROM may lose the page being written. As with any FAT volume, a
  file's size reaches its entry only at `Close` or a flush.
- No flush of their own: the memory has no erase, so nothing is held in RAM; a block is on the chip when the write
  returns (unlike `W25qBlocks`, which keeps a 4 KB sector). RAM: the volume's 512-byte buffer and, on an EEPROM, 64
  bytes of stack to compare; no heap. On the Uno too: a program with `Fat` over all three passes `chipsharp check` with
  no heap.
- Structs of 16 bytes (`Mb85rsBlocks`, `Eeprom25Blocks`) and 5 (`At24cBlocks`). Make them from an opened driver: they
  keep a copy.
- `MemoryBlocks<TMemory>` is the logic they share, over any `IByteMemory` (a struct with `Size`, `Read(address, data)`
  and `Write(address, data)`): `At24c` and the cores of `Mb85rs` and `Eeprom25` are ones, and a program's own memory can
  be one too (`new MemoryBlocks<MyMemory>(memory, compare: true)`).

Proven on .NET over the test project's models of the chips (`Fat` finds no volume on a new chip, formats it, writes
files that read back after a remount, the chip's bytes whole by the tests' own FAT reader; on the 25LC256 the exact
pages written), and on the simulated Pico (`--spi 0=mb85rs256@17=fram.bin`, `--spi 0=25lc256@17`,
`--i2c 0:80=mb85rc256`): an MB85RS256 formatted and a file of 1500 bytes written across clusters and read back after
a remount, the FRAM's bytes whole after the run; a 25LC256 and an MB85RC256V as two volumes at once, a log appended to
on each and read back. The volumes `Format` makes pass fsck.fat, and mtools, 7-Zip and pyfatfs read their files. A
board will be their first real run.