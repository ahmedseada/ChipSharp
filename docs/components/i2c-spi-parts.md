# I2C and SPI parts

## What the parts take of the flash

The tables in the sections below give what a part adds to a program's flash, in bytes, as `chipsharp build` prints it
(Release builds, each target's own optimization): the program that calls the part's members, less one that makes the
same `ChipSharp.Hardware` calls itself (the same bus opened, the same pin, bus and wait members called); both take their
values from a `volatile` field, so that nothing is worked out at compile time, and neither writes to the console. So a
number includes what the part brings of the runtime and the library with it (a 64-bit division, the messages of a
span's bounds checks, the code of `string`), which a program that has them already pays once; a negative number is a
part that makes the bus calls in fewer places than the bare program did. The Arduino Uno is `-t uno`, the Pico
`-t pico`, the STM8S103 `-t stm8s103-board`, the CH32V003 `-t ch32v003-evt`; a dash: not measured, or not for that
chip. On the 8-bit chips every `int` operation is four bytes wide, a division by a number worked out brings the
runtime's check of the divisor and its message (about 900 bytes on the Uno), and SDCC passes a span to each of its
helpers by value: the drivers keep their arithmetic in bytes and 16 bits where the values allow, divide by constants
or with a long division of their own, and pack a few bytes in a `uint` rather than a span on their own paths.

## 74HC595 shift register

`Hc595` in `ChipSharp.Components`, a struct of 8 bytes: eight outputs (Q0 to Q7) over SPI (mode 0, up to 8 MHz) with a
latch pin of the program's, or on any three pins with no SPI; up to four in a chain, the first byte sent ending in the
farthest chip. It keeps what it sent, so one output changes alone; `SevenSegment.Pattern` is the byte for a display on
Q0 to Q7.

```csharp
var leds = new Hc595(bus: 0, latch: 17, count: 1);  // or Hc595.Pins(data: 2, clock: 3, latch: 4, count: 1)
leds.Write(0x81); leds.Write(3, true); leds.Write(bytes); uint q = leds.Outputs;   // bytes[0]: the nearest chip
```

Chips: every board with SPI, or any three pins. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `new Hc595(bus, latch)`, `Write(byte)`, over SPI | -16 | -4 | 550 |
| Every member, a chain of 2, over SPI | 582 | 132 | 1,363 |
| `Hc595.Pins(...)`, `Write(byte)`, `Write(output, high)`, `Outputs` | 2,014 | 152 | 4,471 |

On pins, the Uno and the STM8S103 link the SPI runtime too (the bus's checks and messages): `Write` has both ways in
it, and only the Pico's compiler sees that a program made its register on pins. Proven on .NET
(`tests/ChipSharp.Tests/Components/BusPartsLogicTests.cs`): a chain's bits and bytes against a model of the datasheet's
function table, bit by bit; `chipsharp check` passes it with no heap in a program for the Uno; and end to end on the
simulated Pico (`tests/ChipSharp.Tests/Pico/BusPartsSimulatorTests.cs`, no heap): over SPI on the simulators' 74HC595,
whose outputs after each latch show a byte, one output changed alone, a 7-segment pattern and a chain's nearest chip
(sent last), and on three pins, its bytes read back from the pins' log (SER at each rise of SRCLK). A board will be its first real run.

## 74HC165 shift register

`Hc165`, a readonly struct of 4 bytes: eight inputs (A to H) over SPI (mode 0; a bus of its own, as its QH always
drives) or on any three pins; up to four in a chain, the nearest chip's byte first. The load waits 1 us, so an interrupt
handler cannot read it.

```csharp
var keys = new Hc165(bus: 1, load: 13, count: 1);   // or Hc165.Pins(data: 5, clock: 6, load: 7, count: 1)
byte inputs = keys.Read(); keys.Read(bytes); uint all = keys.ReadAll(); bool h2 = Hc165.Bit(all, 15);
```

Chips: every board with SPI, or any three pins, the STM8S103 too. Proven on .NET: a chain's bits (H first, the nearest
chip first) against a model of the datasheet's function table, bit by bit; `chipsharp check` passes it with no heap for
the Uno; built for each chip below (`tests/ChipSharp.Tests/Pico/BusPartSizeTests.cs`, held to these sizes); and run on
the simulated Pico over SPI and on pins, where the pins' log shows SH/LD going low and high before the first clock, then
the 16 clocks of a chain of two. No simulator has a 74HC165, so what it reads there is its data pin's level (all ones,
held high): the order of the bits is proven on .NET only. What it adds to a program's flash, in bytes, over the same
program's own calls of `Spi` (or `Pin`), `Pin` and `Timing`:

| `Hc165` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| over SPI | 288 | 684 | 340 | 308 | 404 | 400 | 1691 |
| on pins | 1836 | 2044 | 1328 | 1692 | 1232 | 2144 | 5076 |

On pins it takes SPI's runtime too (and its few bytes of RAM), as `Read` has both ways in it: most of those figures are
that runtime's, and on the STM8S103 it leaves little of the 8 KB. No RAM of its own otherwise.

## MCP3008 analog inputs

`Mcp3008`, a readonly struct of 3 bytes: an MCP3008 (eight inputs, 10 bits) or an MCP3208 (12 bits) on SPI (mode 0, 1 MHz
at 3.3 V, up to 3.6 MHz at 5 V) with a chip select of its own; single-ended inputs or differential pairs; -1 for an input
it does not have.

```csharp
var adc = new Mcp3008(bus: 0, cs: 17, twelveBits: false);
int raw = adc.Read(0); int pair = adc.ReadDifferential(1); int mv = adc.Millivolts(2, 3300);
```

Chips: every board with SPI, the STM8S103 too. Proven on .NET: the frame for every input of both chips and the bits of
the answer, against a model of the datasheets' figure 6-1, bit by bit; `chipsharp check` passes it with no heap for the
Uno; built for each chip below (`BusPartSizeTests`); and run on the simulated Pico against the simulators' SPI loopback,
whose chip select is the converter's: the pins' log shows it low and high around each of the four frames. The loopback
sends each frame back, so the readings there are 0 (and -1 for an input it does not have): the numbers are proven on
.NET only. What it adds to a program's flash, in bytes, over the same program's own calls of `Spi` and `Pin`, and no
RAM:

| `Mcp3008` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| flash | 148 | 440 | 148 | 140 | 200 | 200 | 1187 |

## Real-time clock (DS3231)

`Ds3231`, a static class as `Ds1307` (one clock at a time): the DS1307's more exact sibling at 0x68, on 3.3 V or 5 V,
with the same seven time registers, the Century bit (2100 to 2199), OSF (`LostPower`: the time is not to be trusted;
`Write` clears it), a daily alarm on INT/SQW and a thermometer in quarters of a degree.

```csharp
if (Ds3231.Open(1) && !Ds3231.LostPower) Clock.Start(Ds3231.Read()); else Ds3231.Write(new DateTime(2026, 11, 29, 12, 0, 0));
Ds3231.Alarm(6, 30, 0); bool fired = Ds3231.AlarmFired(); int quarters = Ds3231.CelsiusQuarters; double c = Ds3231.Celsius;
```

Chips: every board with I2C but the STM8S103 (its `DateTime` code, as the DS1307's, does not fit 8 KB). Flash (see
[above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico |
|---|---|---|
| `Open`, `Read()` (into a `DateTime`), `LostPower` | 1,678 | 652 |
| Every member but `Celsius` (a `double`) | 3,654 | 2,360 |
| `Open`, `LostPower`, `CelsiusQuarters`, `Alarm`, `AlarmFired`: no `DateTime` | 1,066 | 628 |

The driver goes between the registers and the ticks with whole-number date arithmetic of its own, so a program has none
of `DateTime`'s checks of a date and their messages (some 2 KB on the Uno, and 46 bytes of its RAM); `Write` takes two
64-bit divisions where `DateTime`'s seven members take one each. Proven on .NET: the registers both ways (BCD, the
12-hour form, the Century bit) and against `DateTime`'s own members and checks for every day of 2000 to 2199, the
alarm's mask bits and the temperature's two's complement, against the datasheet; `chipsharp check` passes it with no
heap for the Uno; and its
time end to end on the simulated Pico against the simulators' DS1307 (the same seven time registers at 0x00): `Read`
gives the time the model keeps, `Write` sets it; that model's RAM from 0x08 stands for the DS3231's alarm, control,
status and temperature registers, so the bus log shows `LostPower`, `AlarmFired`, `Alarm` and the temperature byte for
byte. A board will be its first real run.

## EEPROM (AT24C)

`At24c`, a readonly struct of 4 bytes: the AT24C01 to AT24C512 at 0x50 to 0x57, given their size in bytes; one address
byte up to 2 KB (the block in the device address), two from 4 KB. Writes split at the pages and wait for each to be
stored (5 ms at most), so an interrupt handler cannot call them; each byte takes about a million writes.

```csharp
var memory = new At24c(bus: 0, address: 0x57, size: 4096);   // the AT24C32 on a DS3231 module
memory.Open(); memory.Write(0x0100, bytes); memory.Read(0x0100, bytes); memory.Write(0x10, 42); int b = memory.Read(0x10);
```

Chips: every board with I2C. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico |
|---|---|---|
| `Open`, `Write(address, byte)`, `Read(address)` | 120 | 52 |
| Every member (spans too) | 2,722 | 464 |

A byte read or written alone takes a path of its own, with no loop over pages. Proven on .NET: the page splits for
every page size and start, the 24C04 to 24C16's device addresses and the address bytes, against the datasheets;
`chipsharp check` passes it with no heap for the Uno; and end to end on the simulated Pico with the simulators' BMP280 model at 0x50 standing in for a
24C02 (256 registers behind a pointer that goes up by one each byte): 20 bytes written at 0x10 go as three pages (8, 8
and 4), each followed by the probe that waits for it to be stored, and read back as written; and the bus log of a 4 KB
part's two address bytes. A board will be its first real run.

Fujitsu's MB85RC I2C FRAMs work with `At24c` too, given their size, and wait for nothing: [External
memory](external-memory.md#i2c-fram-mb85rc-fm24-with-at24c) has their sizes and addresses.

## I/O expander (PCF8574)

`Pcf8574`, a struct of 3 bytes: eight quasi-bidirectional pins at 0x20 to 0x27 (the PCF8574A at 0x38 to 0x3F), a 1 an
input or a weak high, a 0 driven low; it keeps the byte it wrote, so one pin changes alone. `Lcd` keeps its own code
for the PCF8574 of an LCD's backpack.

```csharp
var port = new Pcf8574(bus: 0, address: 0x20);
port.Open(); port.Write(0xF0); port.Write(0, false); int levels = port.Read(); bool p7 = port.Read(7);
```

Chips: every board with I2C, the STM8S103 too. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `Open`, `Write(byte)`, `Read()` | 84 | 20 | 208 |
| Every member | 470 | 140 | 571 |

Proven on .NET: each pin's bit in the byte, against the datasheet; `chipsharp check` passes it with no heap for the Uno; and on the simulated Pico against the simulators'
LCD backpack at 0x27 (a PCF8574 that takes every byte and reads back what it holds), where the bus log shows each byte
written and read, and against an empty address, which says false. A board will be its first real run.

## I/O expander (MCP23017)

`Mcp23017`, a struct of 8 bytes: sixteen pins (GPA0 to GPB7 as 0 to 15) at 0x20 to 0x27, each an input with or without
its pull-up or a push-pull output, all sixteen at once (`WritePorts`, `ReadPorts`), and a change interrupt
(`WatchChanges`, `Changed`); GPA7 and GPB7 are outputs only on today's chips, so `Input` refuses them.

```csharp
var pins = new Mcp23017(bus: 0, address: 0x20);
pins.Open(); pins.Output(0); pins.Write(0, true); pins.Input(8, pullUp: true); bool level = pins.Read(8);
```

Chips: every board with I2C. Flash (see [above](#what-the-parts-take-of-the-flash)), every member: 1,496 bytes on the
Uno, 524 on the Pico. Proven on .NET: each of the 16 pins' registers and bits, against the datasheet's table 3-3;
`chipsharp check` passes it with no heap for the Uno; and on the simulated Pico with the BMP280
model at 0x20 as its register file: the bus log shows the bytes each method writes (`write 00 fe`, IODIRA, for
`Output(0)`; `write 14 01`, OLATA, for `Write(0, true)`), and `ReadPorts` reads back what was written to GPIOA and GPIOB
(a model's register is not a pin's level: the inputs are proven on .NET). A board will be its first real run.

## PWM board (PCA9685)

`Pca9685`, a struct of 6 bytes: sixteen 12-bit PWM outputs at one frequency (24 to 1526 Hz) at 0x40, the chip of the
16-channel servo boards. `Open` waits 500 us for its oscillator, which can be given as measured (boards run at 23 to
27 MHz), so an interrupt handler cannot call it.

```csharp
var servos = new Pca9685(bus: 0, address: 0x40);
servos.Open(50); servos.Pulse(0, 1500); servos.Duty(15, 1024); servos.Off(0);   // Duty in 4096ths; 4096 always on
```

Chips: every board with I2C, the STM8S103 too. Proven on .NET: the prescale (equation 1, for every frequency), a
pulse's ticks and a channel's counts with the always-on and always-off bits, against the datasheet; `chipsharp check`
passes it with no heap for the Uno; built for each chip below (`BusPartSizeTests`); and on the simulated Pico with the
BMP280 model at 0x40 as its register file: the bus log shows `Open`'s sequence (asleep, the prescale 121 for 50 Hz,
awake, then RESTART at least 500 us later) and `write 06 00 00 33 01` for channel 0 at 1500 us (307 is 0x133). No model
makes the pulses: their timing is the datasheet's. What it adds to a program's flash, in bytes, over the same program's
own calls of `I2c` and `Timing`, and no RAM:

| `Pca9685` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| flash | 180 | 580 | 184 | 196 | 376 | 376 | 2496 |
