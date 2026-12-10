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
