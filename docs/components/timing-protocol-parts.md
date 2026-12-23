# Timing-protocol parts

## Timing-protocol parts: what they share

Seven parts in `ChipSharp.Components` below talk to their pins in pulses of microseconds rather than over a bus: an
HC-SR04's echo, a DHT sensor's 40 bits, a 1-Wire bus's slots (and the DS18B20 on it), an HX711's clock, an IR remote's
bursts and a keypad's matrix. Each is a struct with no heap, so several at once, the Uno and the CH32V003 too: `new`
sets its pins up, a part made with `default` has no pins and touches nothing, and nothing stops the program (a part
that does not answer says `false` or 0, after a bound). Their timing is ChipSharp.Hardware's (see
[Interrupts off, open-drain lines and pulses](../hardware/interrupts-open-drain-pulses.md)): `Pin.PulseIn` times the
HC-SR04's echo and the DHT's bits, `Pin.Low` and `Pin.Release` drive the open-drain lines (1-Wire, DHT), and
`Interrupts.Off` holds the handlers back for a 1-Wire slot (60 µs at most), an HX711's pulses (under a millisecond) and a DHT's
answer (4 to 5 ms, during which a serial port loses the bytes past its hardware FIFO). Every answer that can be checked
is: a 1-Wire ROM's and a scratchpad's CRC (`Crc8.Maxim`, 16 bytes of table in flash), the DHT's checksum, an NEC
frame's inverted bytes; the DS18B20 and the DHT try once more after a bad one. Their logic is public static methods
(and the NEC decoder a struct) that run on .NET too. None declares an `[Interrupt]` method: the IR receiver's pin event
is the program's handler calling `IrNec.OnPinChanged()`. The parts that wait cannot be called from a handler, and
`chipsharp check` refuses `Pin.PulseIn` in one, and on the PFS154, which times no pulses.

**How they are proven:** by PC unit tests of their logic (`tests/ChipSharp.Tests/Components/TimingLogicTests.cs`: the
DS18B20 datasheet's Table 1, Maxim's Application Note 27 CRC, the AM2302 datasheet's examples, the NEC frames of Wokwi's
remote, times off by a fifth and by two fifths, the keypad's ghosts and debounce), the 1-Wire search and the DS18B20's
exchanges over a bus of simulated devices in the test project (`FakeOneWire.cs`: several devices, two that differ in one
bit, one that comes loose, a spoiled CRC), and by a PC test that checks and lowers them all in one program as `chipsharp
check` and `chipsharp build` do for the Uno and the CH32V003 (`TimingPartsProgramTests`: no heap, no floating-point
code); by builds for each chip, their sizes below (`*DriverSizeTests`); and end to end in the simulators, the sensor's
answer driven on the pin on a schedule (`--input`): a simulated program is deterministic, so a first run gives the times
of what it drives (a start pulse's release, a keypad row's turn, a clock's edges) and a second answers at times after
them (`TimingScenarios`; `TimingSimulatorTests`, `UnoTimingTests`, `Esp32c5TimingTests`, `Ch32v003TimingTests`). On the
Pico (rp2040js), the Uno (avr8js), the ESP32-C5 and the CH32V003 (chipsim): an HC-SR04's echo of 5827 µs, after a TRIG
high 10 µs or more (9 in rp2040js, whose alarms fire up to a microsecond early), is 100 cm and 1000 mm, and no echo 0; a
DHT22's 40 bits, 30 µs after its start's release (1.1 ms low), are 23.5 °C and 45.0 %, and a wrong checksum is false
after a second try; an NEC frame of Wokwi's remote's Power key and its repeat code are received, polled and from the
program's pin event; a keypad's rows go low in turn and a column held low is no key; an HX711 held ready reads 0 in 25
clock pulses, each under 50 µs high, and one never ready says false; and the 1-Wire bus's reset, write and read slots
are timed (below, on all seven chips) and a presence pulse driven after its reset is seen, none without it. On the Uno,
the ESP32-C5 and the CH32V003, where a keypad row's turn and the clock's low phases are long enough for the pin log, a
key held for 20 ms (its column driven low only during its row's turn) is said once after the debounce, and a value is
served to the HX711 a bit in each low phase and read back. What no simulator can do with a schedule is a device that
answers as it goes: a DS18B20 (its read slots after CONVERT T, its scratchpad) and a 1-Wire search, which answer each
read slot within microseconds of its fall; there is no model of one, so the DS18B20's exchanges and the search are
proven on the PC over `FakeOneWire`, and a real bus on a board will be their first run. The DHT11 (a 20 ms start, the
same code) is not run. A real part on a board will be each one's first run there.

What each takes, over the program's own calls of `Pin`, `Interrupts`, `Stopwatch` and `Timing`:

| Part | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Ultrasonic` | 240 | 742 | 292 | 220 (4) | 316 | 320 | 1360 |
| `Dht` | 344 | 846 | 440 | 396 (4) | 552 | 548 (12) | 3191 (1) |
| `OneWire` (with its search) | 2032 | 3048 (1) | 2332 | 2152 | 3440 (16) | 3452 (20) | 5536 (2) |
| `Ds18b20` with its `OneWire` | 3580 (4) | 4562 (1) | 4216 (8) | 4112 (8) | 6116 (20) | 6120 (32) | does not fit |
| `Hx711` | 356 | 952 | 440 | 372 (4) | 460 | 464 | 2160 (1) |
| `IrNec` (polled) | 580 | 1230 | 600 | 592 | 720 | 724 (12) | 1978 |
| `Keypad` | 556 | 700 | 492 | 420 (4) | 880 | 864 | 2404 (1) |

Bytes of flash (of IRAM on the ESP32 and the ESP32-S3, of the SRAM the ESP32-C5 runs its code from), and in parentheses
of RAM where the part adds any (on the ESP32 its constants, which sit in DRAM; on the ESP32-S3 what its DRAM grows by
beyond the code), built as `chipsharp build -t` does on the board's own pins, over the same program's calls without the
part; the tests hold each within about a tenth more. The programs are in
[tools/size-tables](../../tools/size-tables/measure.cs). The DS18B20 with its bus does not fit the STM8S103 (10.1 KB with
the program's other calls); the bus alone does.

| Part | What it is | Pins |
|---|---|---|
| `Ultrasonic` | HC-SR04 distance sensor | TRIG, ECHO |
| `Dht` | DHT22 (AM2302) or DHT11 temperature and humidity sensor | DATA, open drain |
| `OneWire` | A 1-Wire bus, with the search for its devices' ROMs | DQ, open drain, 4.7 kΩ to the supply |
| `Ds18b20` | DS18B20 thermometer (a DS1822 too), on a `OneWire` | the bus's |
| `Hx711` | HX711 load-cell (scale) amplifier | PD_SCK, DOUT |
| `IrNec` | 38 kHz IR receiver module, NEC remotes (`NecDecoder`: the protocol alone) | OUT |
| `Keypad` | 4x4 membrane keypad | R1 to R4, C1 to C4 |

## Ultrasonic distance (HC-SR04)

TRIG high 10 µs; the module sends 40 kHz and holds ECHO high for the sound's way there and back, which `Pin.PulseIn`
times: microseconds / 58 is centimetres (the datasheet's), or millimetres by the speed of sound at a temperature
(331.3 + 0.606 × T m/s, halved), in 32-bit integers.

```csharp
var sonar = new Ultrasonic(trigger: 14, echo: 15);
var cm = sonar.Centimeters();                    // 0: no echo within reach (30 ms, about 5 m), or no sensor
var mm = sonar.Millimeters(celsius: 25);         // Microseconds(timeout = 30_000); Ultrasonic.Millimeters(us, celsius)
```

ECHO already high before the trigger (the last echo still running) is 0 at once; leave 60 ms between measurements.
Interrupts stay on (an echo lasts up to 30 ms), so a handler that runs during it adds its time. The HC-SR04's ECHO is
5 V: on a 3.3 V board give it a divider (1 kΩ and 2 kΩ) or use a 3.3 V module (HC-SR04P, RCWL-1601). A struct of 2
bytes. Its size on each chip is in the table above.

## Temperature and humidity (DHT22, DHT11)

One open-drain data line with the module's pull-up. `Read` pulls it low (1.1 ms; a DHT11's 20 ms), lets go, and with
interrupts off times the sensor's answer with `Pin.PulseIn`: 40 bits, each a 1 when its high outlasts the 50 µs low
before it; the five bytes' checksum is checked, and a bad one read once more.

```csharp
var air = new Dht(pin: 15);                      // a DHT22; new Dht(15, dht11: true)
if (air.Read()) Console.WriteLine(air.CelsiusTenths);   // 235: 23.5 °C; HumidityTenths 450; Celsius, Humidity doubles
```

`Dht.Decode(five, dht11, out celsiusTenths, out humidityTenths)` and `Dht.Bit(highMicroseconds)` are the decoding: a
DHT22's tenths in 16 bits, the temperature's top bit its sign; a DHT11's whole units and tenths, bit 7 of the tenths
the sign (the newer ones go below 0 °C). A DHT22 measures every 2 s, a DHT11 every second: a sooner `Read` says what the
last said. The answer's 4 to 5 ms run with interrupts off. The sensors take 3.3 to 5.5 V: power the module from the
board's logic voltage, so its pull-up goes there. A struct of 12 bytes. Its size on each chip is in the table above.

## 1-Wire bus

Maxim's 1-Wire on one pin with a 4.7 kΩ pull-up, for devices with VDD wired (no parasite power): `Reset` and its
presence pulse, write and read slots with `Pin.Low` and `Pin.Release`, each slot with interrupts off; bytes least
significant bit first; the ROM commands; and the search of Maxim's Application Note 187.

```csharp
var bus = new OneWire(pin: 15);
var search = default(OneWireSearch);
while (bus.Search(ref search, out var rom)) { ... }     // each ROM once; its byte 0 the family (Ds18b20.Family: a DS18B20)
bus.Reset(); bus.Select(rom); bus.Write(Ds18b20.ConvertT);   // Skip(), Read(), WriteBit(bit), ReadBit()
```

A slot's short times (a low of at least 1 µs, the read before 15 µs from its start) are made of `Pin.Read` calls, as
many as `Reset` counts in its 480 µs low (a low of about 3 µs, the read about 6 µs after the release but no later than
about 12 µs after the fall, the slot's own three calls counted), so the same code fits a fast chip (a Pico's call is a
tenth of a microsecond) and a slow one. Measured in the simulators (the pin log; each read's time from 64 slots with
the line driven low at known times after their falls; see
[Interrupts off, open-drain lines and pulses](../hardware/interrupts-open-drain-pulses.md)):

| Chip | Reset's low | Write slot of a 1: low | Of a 0: low | Read slot: low | Read after the fall |
|---|---|---|---|---|---|
| Pico (rp2040js) | 481 µs | 2 to 3 µs | 60 µs | 2 µs | 7 to 8.5 µs |
| Uno (avr8js) | 582 µs | 5 to 6 µs | 69 µs | 4 µs | 6.5 to 7.5 µs |
| CH32V003 (chipsim) | 533 µs | 2.3 µs | 63 µs | 2.25 µs | 4.7 to 6.2 µs |
| ESP32-C5 (chipsim) | 486 µs | 2.9 µs | 61 µs | 2.75 µs | 7.6 to 9.1 µs |
| ESP32 (chipsim) | 492 µs | 3.1 µs | 64 µs | 2.85 µs | 9.5 to 9.8 µs |
| ESP32-S3 (chipsim) | 496 µs | 3.6 µs | 63 µs | 3.3 µs | 9.1 to 11.2 µs |
| STM8S103 (chipsim) | 588 µs | 7.1 µs | 74 µs | 6.6 µs | 10.7 to 11.4 µs |

Every slot lasts 60 µs or more with 6 µs or more high between slots, and a presence pulse driven 30 µs after the
reset's release is seen on all seven.

Two things these runs found, and fixed: the reset worked out its counts after letting go of the line, which took the
STM8S103 (SDCC's 32-bit division) past a device's presence pulse, and the read slot's stretching call came on top of
the slot's own, so the STM8S103 read 19 to 22 µs after the fall, past the 15 µs. Now the counts are worked out while
the line is low, with one division, and the read comes no later than about 12 µs after the fall.

`OneWire.Next<TBus>(ref bus, ref state, out rom)` is the search over any `IOneWireBus` (the PC tests run it over
simulated devices); `OneWire.Valid(rom)` checks a ROM's CRC; a ROM is a `ulong` of its 8 bytes as they come. A struct
of 3 bytes (the search's state 16); its size on each chip, with and without a DS18B20, is in the table above.

## Thermometer (DS18B20)

On a `OneWire`, by its ROM or (with 0) the only device: CONVERT T, then read slots until the sensor says it has done
(750 ms at 12 bits), then READ SCRATCHPAD, its CRC checked and read once more after a bad one.

```csharp
var water = new Ds18b20(bus);                    // new Ds18b20(bus, rom) for one of several
if (water.ConvertAndWait() && water.Read()) Console.WriteLine(water.CelsiusHundredths);   // 2506: 25.06 °C
water.Resolution(10);                            // 9 to 12 bits: 94, 188, 375 or 750 ms a measurement
```

`CelsiusSixteenths` is the datasheet's own number (Table 1: 401 is +25.0625 °C, -880 is -55 °C), its undefined low
bits cleared at 9 to 11 bits; `Celsius` is a double. +85 °C right after power-up is the sensor's value before its first
conversion. Only the CRC is checked, not the reserved bytes, which clones send otherwise. Several at once:
`Ds18b20.Start(ref bus, 0)` starts them all, `Ds18b20.Wait(ref bus, 750)` waits, then each `Read`s its own. A struct of
16 bytes. Its size on each chip, with the bus, is in the table above.

## Load cell (HX711)

The 24-bit converter of scale modules: DOUT goes low when a reading is ready (10 a second), then 25 to 27 pulses on
PD_SCK shift it out and choose the next channel and gain (128, 32 on channel B, or 64), with interrupts off, so that
no high reaches the 60 µs that powers the chip down.

```csharp
var scale = new Hx711(clock: 14, data: 15);      // gain 128; new Hx711(14, 15, gain: 64)
scale.CountsPerUnit = 420;                       // your load cell's counts a gram, from a known weight
if (scale.Tare() && scale.Units(out var grams)) Console.WriteLine(grams);
```

`Read(out raw, timeoutMilliseconds = 200)`, `Average(times, out raw)`, `Offset`, `PowerDown()` and `PowerUp()`;
`Hx711.SignExtend`, `Hx711.Pulses(gain)` and `Hx711.ToUnits` are the arithmetic. A new gain counts from the reading
after. Power the module from the board's logic voltage. A struct of 12 bytes. Its size on each chip is in the table
above.

## Infrared remote (NEC)

A 38 kHz receiver module (VS1838B, TSOP382xx) and the NEC protocol of most small remotes: a 9 ms burst, a 4.5 ms
space, 32 bits (the address, its inverse, the command, its inverse), and repeat codes while a key is held; each time
taken within a quarter. Polled, or from the program's pin event:

```csharp
var ir = new IrNec(pin: 15);
if (ir.Receive(out var address, out var command, out var repeat)) { ... }   // 162: Power, on Wokwi's remote

IrNec.Watch(15);                                                  // or the pin event, the program's own handler:
[Interrupt(Event.Pin)] static void Changed() => IrNec.OnPinChanged();
if (IrNec.TryRead(out address, out command, out repeat)) { ... }
```

`NecDecoder` is the protocol alone, fed bursts and spaces with their lengths (`Feed(burst, microseconds)` says `Frame`
or `Repeat`), touching no pin. A command whose inverse is wrong is no frame; an address without its inverse is extended
NEC (16 bits). The pin-event receiver is one, in static fields. A struct of 16 bytes. Its size on each chip (polled) is
in the table above.

## Keypad (4x4)

Sixteen keys, "123A" "456B" "789C" "*0#D", on eight pins: each row in turn driven low and its four columns read
(inputs with the pull-up), one key at a time (several, or the ghost a rectangle of three makes, are no key), debounced
for 10 ms.

```csharp
var keys = new Keypad(firstRow: 2, firstColumn: 6);   // or its eight pins: (r1, r2, r3, r4, c1, c2, c3, c4)
var key = keys.Read();                                 // a key once, as it is pressed; '\0' otherwise
```

`Update()` and `Pressed` give the key held; `Scan()` the 16 keys as bits; `Keypad.Decode(scan, out row, out column)`
and `Keypad.Key(row, column)` the decoding, and `Update(scan, milliseconds)` the debounce over numbers. Call it every
10 to 20 ms. A struct of 16 bytes. Its size on each chip is in the table above.
