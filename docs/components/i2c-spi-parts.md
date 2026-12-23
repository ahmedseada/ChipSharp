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
or with a long division of their own, and pack a few bytes in a `uint` rather than a span on their own paths. The programs
are in [tools/size-tables](../../tools/size-tables/measure.cs), and one command there measures all of them again. Those
of the 74HC595, the DS3231, the AT24C, the PCF8574 and the MCP23017 were written again, as the first ones were not kept:
their rows moved for that reason too.

## 74HC595 shift register

`Hc595` in `ChipSharp.Components`, a struct of 8 bytes: eight outputs (Q0 to Q7) over SPI (mode 0, up to 8 MHz) with a
latch pin of the program's, or on any three pins with no SPI; up to four in a chain, the first byte sent ending in the
farthest chip. It keeps what it sent, so one output changes alone; `SevenSegment.Pattern` is the byte for a display on
Q0 to Q7.

```csharp
var leds = new Hc595(bus: 0, latch: 17, count: 1);  // or Hc595.Pins(data: 2, clock: 3, latch: 4, count: 1)
leds.Write(Picture.Row("#......#"));               // Q7 and Q0 high, the others low
leds.Write(3, true); leds.Write(bytes); uint q = leds.Outputs;   // bytes[0]: the nearest chip
```

Chips: every board with SPI, or any three pins. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `new Hc595(bus, latch)`, `Write(byte)`, over SPI | 0 | -4 | 568 |
| Every member, a chain of 2, over SPI | 600 | 144 | 1,295 |
| `Hc595.Pins(...)`, `Write(byte)`, `Write(output, high)`, `Outputs` | 1,864 | 112 | 4,403 |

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
| over SPI | 336 | 684 | 340 | 456 | 524 | 520 | 1691 |
| on pins | 1884 | 2044 | 1328 | 1840 | 1352 | 2264 | 5076 |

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
| flash | 148 | 420 | 148 | 140 | 200 | 196 | 1187 |

## MCP4822 analog outputs

`Mcp4822`, a struct of 4 bytes: an MCP4822 (two outputs, 12 bits), MCP4812 (10 bits, `bits: 10`) or MCP4802 (8 bits,
`bits: 8`) on SPI (mode 0, up to 20 MHz) with a chip select of its own: two voltages for a board without a DAC, against
the chip's own 2.048 V reference, so nothing else to wire. A program sets a step, or millivolts:

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 8_000_000, mode: 0);   // the DAC only listens
var dac = new Mcp4822(bus: 0, cs: 17);          // (bus, cs, ldac = -1, bits = 12); nothing sent yet
dac.Write(0, 2048);                             // VOUTA: 2048 of 4096 steps of 2.048 V: 1.024 V
dac.Write(1, 3000, doubleGain: true);           // VOUTB: 3000 of 4096 steps of 4.096 V: 3.000 V
dac.Millivolts(0, 1500);                        // VOUTA: 1.500 V, the step and the gain worked out
dac.Shutdown(1);                                // VOUTB off (500 kOhm to GND) until its next write
```

What the chip takes (Microchip's datasheet, DS20002249B): one 16-bit word a write, CS low around it (sections 5.1 and
5.2), its bits as Register 5-1 has them (5-2 and 5-3 for the 10- and 8-bit chips):

| Bit | 15 | 14 | 13 | 12 | 11 to 0 |
|---|---|---|---|---|---|
| | A/B: 0 VOUTA, 1 VOUTB | not used | GA: 1 a gain of 1x, 0 of 2x | SHDN: 1 on, 0 off | the step (the MCP4812's in 11 to 2, the MCP4802's in 11 to 4) |

The output is 2.048 V × step / 4096 × the gain on the MCP4822 (Equation 4-1; / 1024 and / 256 on the others): 0 to
2.0475 V in 0.5 mV steps at 1x, 0 to 4.095 V in 1 mV steps at 2x (Table 4-1), never above the chip's own supply.
`Write(channel, value, doubleGain = false)` takes a step (0 to `Highest`, 4095, 1023 or 255; outside, the nearest end)
and the gain; `Millivolts(channel, millivolts)` works out both, 1x while the step fits (up to 2.047 V on the MCP4822),
2x above, the nearest step a half step up. `Mcp4822.Command` (the word) and `Mcp4822.Step` (the step and the gain for a
voltage) are the arithmetic, static, for a program that keeps its own. A channel other than 0 and 1 writes nothing.

LDAC: tie it to GND (`ldac` -1, the default) and each output changes as its write ends (section 3.5). Give it a pin
instead and `new` holds it high: writes wait in the chip, and `Latch()` takes LDAC low for 1 us (the datasheet's least
is 100 ns), so both outputs change at once:

```csharp
var pair = new Mcp4822(bus: 0, cs: 20, ldac: 21);
pair.Write(0, 1000); pair.Write(1, 3000); pair.Latch();   // VOUTA and VOUTB together
```

At power-on both outputs are off (500 kOhm to GND, section 4.1.3) until each is written. Wiring:

| MCP4822 (DIP-8) | Pico (3.3 V) | Uno (5 V) |
|---|---|---|
| 1 VDD | 3V3 (pin 36) | 5V |
| 2 CS | GPIO 17 (`cs`) | D10 (`cs: 10`) |
| 3 SCK | GPIO 18 | D13 |
| 4 SDI | GPIO 19 (TX) | D11 (TX) |
| 5 LDAC | GND (or a pin, `ldac:`) | GND (or a pin) |
| 6 VOUTB, 8 VOUTA | the outputs | the outputs |
| 7 VSS | GND | GND |

Power it from the board's own logic voltage: its inputs take 0.7 × VDD as high (section 1.0), which a 3.3 V board does
not reach on a chip at 5 V. At 3.3 V the outputs reach about 3.26 V (VDD - 40 mV, the datasheet's output swing), so 2x
steps above that stay at the top; on the Uno, at 5 V, the whole 4.095 V. A 0.1 uF capacitor from VDD to GND, close to
the chip (section 3.1). On the Uno: `Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: 8_000_000, mode: 0)`.

A write is 16 clocks (2 us at 8 MHz) and does not wait, so an interrupt handler can write; `Latch` waits 1 us. Chips:
every board with SPI. Proven on .NET (`tests/ChipSharp.Tests/Components/Mcp4822LogicTests.cs`): the driver's logic over
a model of the chip that reads each frame as Register 5-1 to 5-3 has it and keeps the input and output registers and
LDAC as sections 3.5 and 5.2 have them, for all three chips, both outputs, both gains, shutdown and LDAC, with each
output's volts by Equation 4-1; and `chipsharp check` passes it with no heap in a program for the Uno and the Pico.
Builds, sizes and runs in the simulators and on a board come later.

## Thermocouples (MAX6675, MAX31855)

Two chips that turn a thermocouple's voltage into degrees, on SPI with a chip select of their own: the MAX6675 (type K,
0 to 1023.75 °C) and the newer MAX31855 (type K, J, N, T, S, R or E by the last letter of its name, temperatures below
0 °C too, and what is wrong with the wires). Both measure in steps of 0.25 °C and add their own temperature, the cold
junction, by themselves. They only talk: the bus's TX is not wired to them.

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
var oven = new Max6675(bus: 0, cs: 17);                    // a struct of 12 bytes; not in a readonly field
if (oven.Read()) Console.WriteLine(oven.CelsiusHundredths);   // 2575: 25.75 °C
else if (oven.IsOpen) Console.WriteLine("no thermocouple");
```

| `Max6675` member | What it does |
|---|---|
| `Read()` | Reads the last measurement and starts the next: true with a temperature, false when the thermocouple is open or no chip answers (the values stay) |
| `CelsiusQuarters`, `CelsiusHundredths`, `Celsius` | The temperature: 103, 2575, 25.75 |
| `IsOpen` | The chip answered, and its thermocouple is open (its T- pin must be tied to ground, as modules have it) |
| `Max6675.Decode(answer, out quarters, out open)` | The two bytes taken apart, for a program that reads them itself |

A MAX6675 measurement takes up to 0.22 s, starts when CS goes high and is stopped when CS goes low, so a program that
read it in a fast loop would never see a new one. `Read` keeps that from happening: sooner than 0.22 s after the last it
touches nothing and says what the last said, and the very first waits for the first measurement.

```csharp
var kiln = new Max31855(bus: 0, cs: 20);                   // a struct of 8 bytes
if (kiln.Read())
    Console.WriteLine($"{kiln.CelsiusHundredths} chip {kiln.ColdJunctionHundredths}");   // -2575 chip 2506
else if (kiln.Faults == Max31855Faults.None) Console.WriteLine("no chip");
else if ((kiln.Faults & Max31855Faults.Open) != 0) Console.WriteLine("no thermocouple");
```

| `Max31855` member | What it does |
|---|---|
| `Read()` | Reads the last measurement, never waiting: true with a temperature, false on a fault or when no chip answers |
| `CelsiusQuarters`, `CelsiusHundredths`, `Celsius` | The thermocouple: -103, -2575, -25.75 |
| `ColdJunctionSixteenths`, `ColdJunctionHundredths`, `ColdJunctionCelsius` | The chip's own temperature, right with a fault too: 401, 2506, 25.0625 |
| `Faults` | `Open`, `ShortToGround`, `ShortToSupply`, one or more; `None` after a good read, and when no chip answers |
| `Max31855.Decode(answer, out quarters, out sixteenths, out faults)` | The four bytes taken apart |

It measures all the time, every 70 to 100 ms; give it 200 ms after power-up. It takes the thermocouple for a straight
line, which none is, so far from room temperature the reading is some degrees off (the datasheet's "Temperature
Conversion"); a program that needs better corrects it with NIST's tables for its thermocouple.

What they send (Maxim's datasheets: MAX6675, 19-2235, Rev 1, "Serial Interface"; MAX31855, 19-5793, Rev 2, tables 2 to
5), most significant bit first, CS low around it:

| Chip | Bits |
|---|---|
| MAX6675, 16 | 15 always 0; 14 to 3 the temperature, quarters of a degree; 2 open; 1 always 0; 0 not driven |
| MAX31855, 32 | 31 to 18 the thermocouple, signed quarters; 17 always 0; 16 any fault; 15 to 4 the chip, signed sixteenths; 3 always 0; 2 shorted to VCC; 1 shorted to GND; 0 open |

A missing chip whose line reads high sets the bits that are always 0, and `Read` says false. One whose line reads low
reads as 32 zeros on the MAX31855, which `Read` takes as no chip too; the MAX6675's 16 zeros are 0 °C, and cannot be
told from it.

| Module | Pico (3.3 V) | Uno (5 V) |
|---|---|---|
| VCC | 3V3 (pin 36) | 5V for a MAX6675; a MAX31855 takes 3.0 to 3.6 V: 3.3V, or a module with a regulator |
| GND | GND | GND |
| SCK | GPIO 18 | D13 (a bare MAX31855 needs a level shifter) |
| CS | GPIO 17 (`cs`) | D10 (`cs: 10`; the same) |
| SO (DO) | GPIO 16 (RX) | D12 (RX) |

SPI mode 0, at most 4.3 MHz for the MAX6675 and 5 MHz for the MAX31855. Chips: every board with SPI. Proven so far: built
for the Uno, the Pico, the ESP32-S3 and the nRF52840; run on the simulated Uno and Pico against models of the two chips
(`--spi 0=max6675@17=25.75,open@700ms`, `--spi 0=max31855@17=-0.25/25.0625`): the datasheets' example temperatures, the
faults, the measurement time. The models were written from the same datasheets by the same hand as the drivers, so they
show the two at work on a chip's bus, not that the datasheets were read right. Not yet tried on a real board.

What a whole program takes of the flash, in bytes (the bus opened, one read, its result on an LED; no console), and no
RAM of the parts' own; on the ESP32-S3 it is IRAM and DRAM:

| | `uno` | `pico` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Max6675` | 4779 | 4868 | 8747 | 5572 |
| `Max31855` | 4261 | 4224 | 7715 | 5216 |
| the same with `Spi.Read`, `Pin` and `Timing` alone | 4395 | 4288 | 8075 | 5428 |

## Touch screen (XPT2046)

`Xpt2046`, a readonly struct of 6 bytes: the touch controller of the resistive screens sold with TFT modules (the
ILI9341 ones with a pen, their pins T_CLK, T_CS, T_DIN, T_DO and T_IRQ), on SPI with a chip select of its own. It says
where the screen is pressed and how hard, in the chip's own measure; `TouchCalibration` turns that into pixels. TI's
ADS7846 works the same.

```csharp
Spi.Open(1, sck: 10, tx: 11, rx: 12, frequency: 2_000_000, mode: 0);     // 2 MHz at most
var screen = new Xpt2046(bus: 1, cs: 13, irq: 14);                       // (bus, cs, irq = -1, threshold = 400)
screen.Open();
var map = new TouchCalibration(left: 300, right: 3800, top: 3700, bottom: 250, width: 320, height: 240);
if (screen.Read(out var touch)) tft.Pixel(map.X(touch), map.Y(touch), Color.White);
```

| Member | What it does |
|---|---|
| `Open()` | Puts the chip to sleep with T_IRQ on: needed when it is wired, harmless without |
| `Read(out touch)` | True while the screen is pressed, with where and how hard; false, and zeros, when it is not |
| `IsTouched` | The same question alone: by T_IRQ when it is wired (no traffic on the bus), else by a measurement |
| `touch.X`, `touch.Y` | The place on the panel, 0 to 4095 each way, not pixels |
| `touch.Pressure` | 0 for none, more the harder, up to 4095, the same all over the screen |
| `touch.Ohms(plateOhms)` | The contact's resistance by the datasheet's equation 3, for a panel whose X plate you measured |
| `Xpt2046.Command`, `Decode`, `Middle`, `TouchPoint.Press`, `TouchCalibration.Map` | The arithmetic, static |

**Calibrate it once.** Every panel differs a little, and which way each axis runs depends on how the screen is turned.
Draw three marks, `margin` pixels in from the top left, top right and bottom right corners, press each, and
`TouchCalibration.FromTaps` works out the measurements at the four edges and whether the two axes are swapped. Print
`map.Left`, `Right`, `Top`, `Bottom` and `Swapped`, and write them in the program: `examples/pico-touch-paint` does it.

```csharp
var map = TouchCalibration.FromTaps(topLeft, topRight, bottomRight, width: 320, height: 240, margin: 20);
```

How it measures (Xptek's "XPT2046 Data Sheet", 2007.5): a control byte, then 16 clocks that bring 12 bits, the most
significant first (figure 12), with the panel itself as the reference, so the supply does not matter. A `Read` is 14 of
them, 42 bytes, 0.17 ms at 2 MHz: the pressure, X, Y, and the pressure again, so that a finger that lifts halfway is no
touch. The first of each kind is thrown away while the panel settles, with the panel kept on for the next ("Touch Screen
Settling", option 2); X and Y are the middle one of three, which drops one spoiled by the display's noise.

The pressure is the contact's resistance over the X plate's, r, turned round: 4095 / (1 + r), so 2047 is a contact of as
many ohms as the plate. A `threshold` of 400, a light touch, is this driver's choice, not the datasheet's: take less for a
panel that misses presses, more for one that reports touches by itself. T_IRQ also goes low during measurements, so a
`Pin.WatchFalling` on it sees each `Read` too. With no chip there, nothing is ever touched.

A display on the same bus runs far faster than 2 MHz: give each a bus of its own, as below, or call `Spi.Open` again with
each one's clock before using it. On a board with one bus (the Uno) that is the way.

| Module | Pico (bus 1) | Uno (bus 0) |
|---|---|---|
| T_CLK | GPIO 10 (SCK) | D13 |
| T_DIN | GPIO 11 (TX) | D11 |
| T_DO | GPIO 12 (RX) | D12 |
| T_CS | GPIO 13 (`cs`) | D4 (`cs: 4`) |
| T_IRQ | GPIO 14 (`irq`) | D2 (`irq: 2`), or not wired |

The chip takes 2.7 to 5.25 V, but the display beside it is a 3.3 V part: on the Uno the module needs level shifters. Chips:
every board with SPI. Proven so far: built for the Uno, the Pico, the ESP32-S3 and the nRF52840; run on the simulated Uno
and Pico against a model of the chip's conversions with a panel of two resistor plates (`--spi
0=xpt2046@17,22=1200/3000/400@50ms,up@300ms`): presses from light to firm in the middle and in two corners, a press too
light to count, none, and no chip at all. The model was written from the same datasheet by the same hand as the driver.
Not yet tried on a real board.

A whole program that opens the bus, reads the screen, turns the place into pixels and lights an LED takes 6365 bytes of
flash on the Uno, 5576 on the Pico, 9327 on the ESP32-S3 (IRAM and DRAM) and 6960 on the nRF52840; the same with `Spi` and
`Pin` alone 4503, 4400, 7975 and 5820. No RAM of its own.

## Real-time clock (DS3231)

`Ds3231`, a static class as `Ds1307` (one clock at a time): the DS1307's more exact sibling at 104, on 3.3 V or 5 V,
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
| `Open`, `Read()` (into a `DateTime`), `LostPower` | 1,432 | 604 |
| Every member but `Celsius` (a `double`) | 3,618 | 2,256 |
| `Open`, `LostPower`, `CelsiusQuarters`, `Alarm`, `AlarmFired`: no `DateTime` | 860 | 480 |

The driver goes between the registers and the ticks with whole-number date arithmetic of its own, so a program has none
of `DateTime`'s checks of a date and their messages (some 2 KB on the Uno, and 46 bytes of its RAM); `Write` takes two
64-bit divisions where `DateTime`'s seven members take one each. Proven on .NET: the registers both ways (BCD, the
12-hour form, the Century bit) and against `DateTime`'s own members and checks for every day of 2000 to 2199, the
alarm's mask bits and the temperature's two's complement, against the datasheet; `chipsharp check` passes it with no
heap for the Uno; and its
time end to end on the simulated Pico against the simulators' DS1307 (the same seven time registers from register 0): `Read`
gives the time the model keeps, `Write` sets it; that model's RAM from register 8 stands for the DS3231's alarm, control,
status and temperature registers, so the bus log shows `LostPower`, `AlarmFired`, `Alarm` and the temperature byte for
byte. A board will be its first real run.

## EEPROM (AT24C)

`At24c`, a readonly struct of 4 bytes: the AT24C01 to AT24C512 at 80 to 87 (by their pins, `AddressPins`), given their
size in bytes; one address byte up to 2 KB (the block in the device address), two from 4 KB. Writes split at the pages and wait for each to be
stored (5 ms at most), so an interrupt handler cannot call them; each byte takes about a million writes.

```csharp
var memory = new At24c(bus: 0, AddressPins.A0 | AddressPins.A1 | AddressPins.A2, size: 4096);   // the AT24C32 on a DS3231 module
memory.Open(); memory.Write(256, bytes); memory.Read(256, bytes); memory.Write(16, 42); int b = memory.Read(16);
memory.Write(20, 1, 2, 3);                                   // bytes given one by one: kept on the stack
```

The address by its pins: that AT24C32 has its three pads open, so all three are named (`AddressPins` names the pins
wired high; [Names, not numbers](../hardware/names.md#i2c-parts-by-name)); `new At24c(bus: 0, size: 4096)` is one with
all three low.

Chips: every board with I2C. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico |
|---|---|---|
| `Open`, `Write(address, byte)`, `Read(address)` | 186 | 60 |
| Every member (spans too) | 2,830 | 600 |

A byte read or written alone takes a path of its own, with no loop over pages. Proven on .NET: the page splits for
every page size and start, the 24C04 to 24C16's device addresses and the address bytes, against the datasheets;
`chipsharp check` passes it with no heap for the Uno; and end to end on the simulated Pico with the simulators' BMP280 model at 80 standing in for a
24C02 (256 registers behind a pointer that goes up by one each byte): 20 bytes written at address 16 go as three pages (8, 8
and 4), each followed by the probe that waits for it to be stored, and read back as written; and the bus log of a 4 KB
part's two address bytes. A board will be its first real run.

Fujitsu's MB85RC I2C FRAMs work with `At24c` too, given their size, and wait for nothing: [External
memory](external-memory.md#i2c-fram-mb85rc-fm24-with-at24c) has their sizes and addresses.

## I/O expander (PCF8574)

`Pcf8574`, a struct of 3 bytes: eight quasi-bidirectional pins at 32 to 39 (the PCF8574A at 56 to 63), by its pins, a
1 an input or a weak high, a 0 driven low; it keeps the byte it wrote, so one pin changes alone. `Lcd` keeps its own code
for the PCF8574 of an LCD's backpack.

```csharp
var port = new Pcf8574(bus: 0);                    // A0 to A2 low
port.Open(); port.Write(Picture.Row("####...."));   // P7 to P4 high, P3 to P0 low
port.Write(0, false); int levels = port.Read(); bool p7 = port.Read(7);
```

The address by its pins: `new Pcf8574(bus: 0, AddressPins.A0)` for A0 high and A1, A2 low, and
`new Pcf8574(bus: 0, AddressPins.None, Pcf8574Chip.Pcf8574A)` for a PCF8574A with every pin low.

Chips: every board with I2C, the STM8S103 too. Flash (see [above](#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | STM8S103 |
|---|---|---|---|
| `Open`, `Write(byte)`, `Read()` | 158 | 24 | -90 |
| Every member | 384 | 104 | 192 |

Proven on .NET: each pin's bit in the byte, against the datasheet; `chipsharp check` passes it with no heap for the Uno; and on the simulated Pico against the simulators'
LCD backpack at 39 (a PCF8574 that takes every byte and reads back what it holds), where the bus log shows each byte
written and read, and against an empty address, which says false. A board will be its first real run.

## I/O expander (MCP23017)

`Mcp23017`, a struct of 8 bytes: sixteen pins (GPA0 to GPB7 as 0 to 15) at 32 to 39 (by its pins), each an input with
or without its pull-up or a push-pull output, all sixteen at once (`WritePorts`, `ReadPorts`), and a change interrupt
(`WatchChanges`, `Changed`); GPA7 and GPB7 are outputs only on today's chips, so `Input` refuses them.

```csharp
var pins = new Mcp23017(bus: 0);                  // A0 to A2 low
pins.Open(); pins.Output(0); pins.Write(0, true); pins.Input(8, pullUp: true); bool level = pins.Read(8);
```

The address by its pins: `new Mcp23017(bus: 0, AddressPins.A0 | AddressPins.A1)` for A0 and A1 high, A2 low.

Chips: every board with I2C. Flash (see [above](#what-the-parts-take-of-the-flash)), every member: 1,560 bytes on the
Uno, 572 on the Pico. Proven on .NET: each of the 16 pins' registers and bits, against the datasheet's table 3-3;
`chipsharp check` passes it with no heap for the Uno; and on the simulated Pico with the BMP280
model at 32 as its register file: the bus log shows the bytes each method writes (`write 00 fe`, IODIRA, for
`Output(0)`; `write 14 01`, OLATA, for `Write(0, true)`), and `ReadPorts` reads back what was written to GPIOA and GPIOB
(a model's register is not a pin's level: the inputs are proven on .NET). A board will be its first real run.

## I/O expander (PCF8575)

`Pcf8575`, a struct of 4 bytes: the PCF8574's sibling with sixteen pins (P00 to P07 as 0 to 7, P10 to P17 as 8 to 15), at 32
to 39 by its pins, used the same way: a 1 is an input or a weak high, a 0 is driven low.

```csharp
var port = new Pcf8575(bus: 0);                    // A0 to A2 low; new Pcf8575(bus: 0, AddressPins.A0) with A0 high
port.Open(); port.Write(0, false);                 // every pin high, then P00 low: an LED from 3.3 V lights
int levels = port.Read(); bool p17 = port.Read(15); ushort written = port.Outputs;
```

It sinks up to 25 mA a pin and gives next to nothing out, so an LED goes from the supply through its resistor to the pin.

## Touch controller (MPR121)

`Mpr121`, a struct of 3 bytes: NXP's MPR121 and its twelve touch pads (copper, foil, fruit), at 90 to 93 by what its ADDR pin
is wired to (`Mpr121Address.Gnd`, `Vdd`, `Sda`, `Scl`).

```csharp
var pads = new Mpr121(bus: 0);                     // new Mpr121(bus: 0, Mpr121Address.Vdd)
pads.Open(touch: 15, release: 10);                 // the thresholds, 15 and 10 unless said: smaller is keener
int touched = pads.Read(); bool three = pads.Touched(3);   // bit 0 for pad 0 ... bit 11; -1 when it does not answer
pads.Filtered(3); pads.Baseline(3); pads.Thresholds(10, 6);
```

`Open` writes the settings of NXP's own quick start guide (AN3944) and lets the chip set each pad's charge itself, as it
starts: nobody should touch a pad then. The first reading comes 64 ms later. `Read` also says -1 when the chip has stopped
because too much current flowed at its REXT pin: `Open` starts it again. It takes 3.6 V at most.

## MCP4725 analog output

`Mcp4725`, a struct of 3 bytes: Microchip's MCP4725, one voltage from 0 to its own supply in 4096 steps, with a memory for the
voltage it starts with. At 96 or 97 (by its A0 pin); Adafruit's board has the MCP4725A1, at 98 or 99.

```csharp
var dac = new Mcp4725(bus: 0);                     // new Mcp4725(bus: 0, AddressPins.None, Mcp4725Chip.Mcp4725A1): Adafruit's
dac.Open(); dac.Write(2048);                       // half the supply
dac.Millivolts(1000, supplyMillivolts: 3300);      // 1.000 V from a 3.3 V supply
dac.Store(0);                                      // 0 V now, and at each power-on from now on (up to 50 ms)
int step = dac.Read(), kept = dac.ReadStored(); dac.PowerDown(Mcp4725PowerDown.Kilohms500);
```

From the factory it starts at half its supply, until the first write: `Store(0)` once if that is unwelcome. Its reference is
its supply, so the voltage is only as exact as that is; the MCP4822 [above](#mcp4822-analog-outputs) has a reference of its own.

Chips, for the three: every board with I2C. Flash they add (a program that opens the part and reads or writes it once):

| Part | `pico` | `uno` | `esp32s3-devkitc` | `nrf52840-supermini` |
|---|---|---|---|---|
| `Pcf8575` | 44 | 232 | 64 | 44 |
| `Mpr121` | 264 | 1055 | 388 | 276 |
| `Mcp4725` | 48 | 168 | 92 | 48 |

Each was checked against its datasheet and run on the simulated Pico and Uno against a model written from it (`mpr121@9`: pads
0 and 3 touched). **Not yet tried on a real board.** The three together: `examples/pico-touch-pads`.

## PWM board (PCA9685)

`Pca9685`, a struct of 6 bytes: sixteen 12-bit PWM outputs at one frequency (24 to 1526 Hz) at 64, the chip of the
16-channel servo boards. `Open` waits 500 us for its oscillator, which can be given as measured (boards run at 23 to
27 MHz), so an interrupt handler cannot call it.

```csharp
var servos = new Pca9685(bus: 0);                 // A0 to A5 low
servos.Open(50); servos.Pulse(0, 1500); servos.Duty(15, 1024); servos.Off(0);   // Duty in 4096ths; 4096 always on
```

The address by its pins: `new Pca9685(bus: 0, AddressPins.A0)` for a second board with its A0 pad bridged high (A0
to A5).

Chips: every board with I2C, the STM8S103 too. Proven on .NET: the prescale (equation 1, for every frequency), a
pulse's ticks and a channel's counts with the always-on and always-off bits, against the datasheet; `chipsharp check`
passes it with no heap for the Uno; built for each chip below (`BusPartSizeTests`); and on the simulated Pico with the
BMP280 model at 64 as its register file: the bus log shows `Open`'s sequence (asleep, the prescale 121 for 50 Hz,
awake, then RESTART at least 500 us later) and `write 06 00 00 33 01` for channel 0 at 1500 us (307: `33 01`, the low byte first, in the hex the bus log prints). No model
makes the pulses: their timing is the datasheet's. What it adds to a program's flash, in bytes, over the same program's
own calls of `I2c` and `Timing`, and no RAM:

| `Pca9685` | `pico` | `uno` | `ch32v003-evt` | `esp32c5-devkitc` | `esp32-devkitc` | `esp32s3-devkitc` | `stm8s103-board` |
|---|---|---|---|---|---|---|---|
| flash | 180 | 580 | 184 | 196 | 376 | 376 | 2496 |
