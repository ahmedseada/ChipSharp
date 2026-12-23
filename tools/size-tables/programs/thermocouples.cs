// page: docs/components/i2c-spi-parts.md
// counts: image
// rows: Max6675 Max31855 SpiRead: uno pico esp32s3-devkitc nrf52840-supermini
// held: Max6675 uno: | `Max6675` | # |
// held: Max6675 pico: | `Max6675` | ... | # |
//
// The thermocouple converters: the bus opened, one read, its result on an LED.

Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#if Max6675
var oven = new Max6675(Board.SpiBus, cs: Board.Cs);
var ok = oven.Read() && oven.CelsiusHundredths > 0 || oven.IsOpen;
#elif Max31855
var kiln = new Max31855(Board.SpiBus, cs: Board.Cs);
var ok = kiln.Read() ? kiln.CelsiusHundredths > kiln.ColdJunctionHundredths : kiln.Faults == Max31855Faults.Open;
#elif SpiRead
Pin.Write(Board.Cs, true);
Pin.Output(Board.Cs);
Span<byte> bytes = stackalloc byte[4];
Pin.Write(Board.Cs, false);
Spi.Read(Board.SpiBus, bytes);
Pin.Write(Board.Cs, true);
Timing.DelayMilliseconds(bytes[0]);
var ok = bytes[1] == 1;
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
