# External memory: SPI RAM, FRAM and EEPROM

Memory chips any board with SPI or I2C can add, for more RAM than the chip has or for bytes that stay when the power
goes. Each driver is a struct in `ChipSharp.Components` with no heap, so it runs on every chip, the Uno too. The W25Q
flash and SD cards are on [their own page](sd-card-fat.md), the AT24C I2C EEPROM [with the I2C parts](i2c-spi-parts.md#eeprom-at24c).

## SRAM (23K256, 23LC1024)

`Sram23`, a struct of 12 bytes: Microchip's 23-series serial SRAM. Give its size: 8192 (23K640), 32768 (23K256, 23A256),
65536 (23LC512) or 131072 (23LC1024, 23A1024, 23LCV1024).

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 16_000_000, mode: 0);
var ram = new Sram23(bus: 0, cs: 17, size: 131_072);     // a 23LC1024
if (ram.Open())                                          // sets sequential mode and reads it back
{
    ram.Write(0x1F000, line);                            // any address, any length that fits
    ram.Read(0x1F000, line);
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
    ram.Write(0x700000, line);
    ram.Read(0x700000, line);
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
