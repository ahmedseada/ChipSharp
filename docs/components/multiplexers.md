# Multiplexers

A multiplexer ("mux") lets one pin of the board reach many signals, one at a time, as a rotary switch the program turns.
ChipSharp.Components has two drivers, each for a whole family of chips:

- `AnalogMux`: the select-pin muxes, 74HC4051, CD74HC4067, CD4051B, CD4067B, 4052 and 4053. 2 to 16 sensors, buttons or
  signals on one analog input (or one digital pin), picked with 1 to 4 select pins.
- `I2cMux`: the I2C muxes, TCA9548A, PCA9548A, PCA9546A, PCA9545A, PCA9544A, PCA9542A and PCA9547. One I2C bus of the
  board fanned out to 2, 4 or 8 buses, so that chips with the same address each get a bus of their own: two BME280s at
  the same address, or eight identical sensors.

Both are structs of a few bytes with nothing on a heap, so they run on the smallest chips (the Uno, the CH32V003) too.

## Select-pin multiplexers (`AnalogMux`)

### The chips it covers

| Chip | Channels | Select pins | Supply | Notes |
|---|---|---|---|---|
| 74HC4051, CD74HC4051 | 8 | S0 to S2 | 2 V to 6 V | VEE pin: tie to GND (it may go below, for signals under GND) |
| 74HCT4051, CD74HCT4051 | 8 | S0 to S2 | 4.5 V to 5.5 V | Takes 2 V as a high select level |
| CD4051B | 8 | A, B, C | 3 V to 20 V | Slower; inhibit pin INH |
| CD74HC4067, CD74HCT4067 (the usual 16-channel breakout) | 16 | S0 to S3 | 2 V to 6 V (HCT: 4.5 V to 5.5 V) | The breakout's pins: SIG, S0 to S3, EN |
| CD4067B | 16 | A to D | 3 V to 20 V | Slower |
| 74HC4052, CD4052B | 2 × 4 | S0, S1 | as the 4051 | Two 4-channel muxes on the same select pins: two `AnalogMux` |
| 74HC4053, CD4053B | 3 × 2 | S0, S1, S2 | as the 4051 | Three 2-channel switches, one select pin each: three `AnalogMux` |

How they work (TI's function tables: CD74HC4051 Table 7-1, SCHS122O; CD74HC4067 Table 4-1, SCHS209D; CD4051B Table
7-1, SCHS047O): the select pins spell the channel's number in binary, S0 the lowest bit, and that channel is connected
to the common pin (SIG on the breakouts, COM in TI's tables). While the enable pin (E, EN, INH; active low) is high, no channel is connected. The
switches pass a signal both ways: many sensors into one ADC pin, or one output of the board out to one of many places.

### Wiring

A CD74HC4067 breakout on an Arduino Uno (5 V) or a Raspberry Pi Pico (3.3 V):

| Breakout | Uno | Pico |
|---|---|---|
| VCC | 5V | 3V3 (OUT) |
| GND | GND | GND |
| SIG (the common) | A0 (pin 14) | GPIO 26 (ADC0) |
| S0, S1, S2, S3 | D2, D3, D4, D5 | GPIO 2, 3, 4, 5 |
| EN | D6 (or GND: always on) | GPIO 6 (or GND) |
| C0 to C15 | your sensors, potentiometers, buttons | the same, at no more than 3.3 V |

A 74HC4051 the same way with three select pins (TI's CD74HC4051, Table 4-1: S0 to S2 on pins 11, 10, 9; E on pin 6;
VEE, pin 7, to GND; the common on pin 3). A, B, C (and D) are the CD4051B's and CD4067B's names for S0 to S3, INH its
enable (CD4067B Table 7-1).

### The code

```csharp
using ChipSharp.Components;

// a CD74HC4067 on the Uno: SIG on A0, S0 to S3 on D2 to D5, EN on D6
var sensors = new AnalogMux(common: 14, s0: 2, s1: 3, s2: 4, s3: 5, enable: 6);
for (var channel = 0; channel < sensors.Channels; channel++)
    Console.WriteLine($"{channel}: {sensors.Read(channel)}");    // 0 to 1023 on the Uno, 0 to 4095 on the Pico

// eight buttons to GND on a 74HC4051 read as a digital pin (D7), a 10 kΩ pull-up from the common to 5V
var buttons = new AnalogMux(common: 7, s0: 8, s1: 9, s2: 10, analog: false, settleMicroseconds: 1);
bool pressed = !buttons.ReadDigital(3);
```

| Member | What it does |
|---|---|
| `new AnalogMux(common, s0, s1 = -1, s2 = -1, s3 = -1, enable = -1, analog = true, settleMicroseconds = 5)` | Sets every pin up once: the enable high (off) first, the select pins low, the common an analog input (`analog: false`: a digital input). Give the select pins the chip has, from S0; `common: -1` when the common goes elsewhere and the mux only switches; `enable: -1` when EN is tied to GND |
| `Channels` | 2, 4, 8 or 16; 0 for one with no select pins |
| `Channel` | The channel connected now; -1 while off |
| `Select(channel)` | Connects that channel and waits for it to settle |
| `Read(channel)` | Selects it, waits, and returns `Adc.Read` of the common |
| `ReadDigital(channel)` | Selects it, waits, and reads the common's level (a digital mux) |
| `Write(channel, high)` | Drives the common to that level and connects it to that channel (a digital mux) |
| `Off()` | Drives the enable high: no channel connected. False with no enable pin |

Every call says false (or -1) and touches no pin for a channel the mux does not have, or a reading of the other kind;
select pins with a gap (S2 given, S1 not) make a mux of no channels, which touches nothing.

### Settling time

After each switch the driver waits `settleMicroseconds`, 5 by default, before it reads. The switch itself turns on
within 490 ns on a CD74HC4051 at 2 V (SCHS122O 5.8; much less at 5 V), 450 ns on a CD74HC4067 at 2 V and 90 ns at
4.5 V (SCHS209D section 11), and 720 ns on a CD4051B at 5 V (SCHS047O 5.5), the slowest. Then the common pin's
capacitance (50 pF on the CD74HC4067, section 13; 25 pF on the 74HC4051, 5.9) has to charge to the new channel's
voltage through the sensor: from a 10 kΩ source, the most the Uno's ATmega328P ADC is made for (datasheet 7810D,
23.6.1), within one step of 10 bits in about 4.2 µs. A low-impedance source (a potentiometer, an op-amp's output)
needs less, so give `settleMicroseconds: 1`, or 0; a slower source or a CD4051B at 3.3 V more. The ADC's own sampling
comes on top, inside `Adc.Read` (about 104 µs a reading on the Uno, 2 µs on the Pico).

With an enable pin, each switch turns the mux off while the select pins change, so no other channel is connected for a
moment: the CD4067B's channels overlap briefly as its address changes (SCHS052D 8.1.1); the HC parts break before they
make (SCHS122O 7.3). For a digital output through the mux (`Write`), that keeps the other channels from seeing a
glitch.

### 3.3 V and 5 V

- Power the mux from the board's own supply: 3.3 V on a Pico, an ESP32 or an STM32; 5 V on an Uno or a Nano. A
  channel's signal must stay between GND (VEE) and the mux's VCC (SCHS209D section 7; SCHS122O 5.4), and the common goes
  straight to the board's pin: a mux at 5 V lets 5 V onto a 3.3 V pin.
- The 74HC parts at 5 V want at least 3.15 V on a select pin as high (VIH at 4.5 V, SCHS209D section 8), which 3.3 V
  logic barely gives; powered at 3.3 V they are fine (they run from 2 V). The 74HCT parts take 2 V as high, but need a
  4.5 V to 5.5 V supply, so their signals may reach 5 V.
- The CD4051B and CD4067B run from 3 V, but their tables start at 5 V: slower switching and more resistance at 3.3 V.

### The 4052 and the 4053

A 74HC4052 (CD74HC4052 Table 7-2) is two 4-channel muxes whose S0 and S1 are the same pins: channels A0 to A3 on
common A (pin 13 of TI's CD74HC4052; X on the CD4052B), B0 to B3 on common B (pin 3; Y). Make two `AnalogMux` with the
same select and enable pins:

```csharp
var x = new AnalogMux(common: 26, s0: 2, s1: 3, enable: 6);    // common A: A0 to A3
var y = new AnalogMux(common: 27, s0: 2, s1: 3, enable: 6);    // common B: B0 to B3
int ax = x.Read(2), by = y.Read(2);                            // each sets both sections to channel 2
```

A 74HC4053 (Table 7-3) is three 2-channel switches, A on S0, B on S1, C on S2, sharing the enable: make three, one select
pin each (`new AnalogMux(common: 26, s0: 2, enable: 6)`, `... s0: 3 ...`, `... s0: 4 ...`). The enable is shared, so
`Off()` on one opens all of them, and the next `Select` on any turns them all on.

## I2C multiplexers (`I2cMux`)

### The chips it covers

| Chip (`I2cMuxChip`) | Buses | At once | Address | RESET | Interrupts |
|---|---|---|---|---|---|
| TCA9548A (TI), PCA9548A (NXP): `Tca9548a`, the default | 8 | any set | 112 to 119 | yes | no |
| PCA9546A: `Pca9546a` | 4 | any set | 112 to 119 | yes | no |
| PCA9545A: `Pca9545a` | 4 | any set | 112 to 115 | yes | yes |
| PCA9544A: `Pca9544a` | 4 | one | 112 to 119 | no | yes |
| PCA9542A: `Pca9542a` | 2 | one | 112 to 119 | no | yes |
| PCA9547: `Pca9547` | 8 | one | 112 to 119 | yes | no |

How they work (TCA9548A, SCPS207H, 7.5.3 and 7.5.4; NXP's datasheets, 6.2): the chip is a single register, written as
the one byte after its address (no register number) and read back the same way. The switches (TCA9548A, PCA9548A,
PCA9546A, PCA9545A) take a bit for each bus, bit n for bus n, any set at once. The multiplexers take the bus's number and
an enable bit, one bus at a time: 4 + n on the PCA9544A and PCA9542A, 8 + n on the PCA9547 (each one's Table 4).
The address is 1110 A2 A1 A0: 112 with A0 to A2 to GND, up to 119 (TCA9548A Table 7-1); the PCA9545A has no A2, so
112 to 115.

### Your other I2C drivers work unchanged

After `Select`, the board's SDA and SCL are wired straight through to that bus: the chip connects it once the write's
STOP is on the bus (TCA9548A 7.5.4). Every I2C driver then works on it as it is, on the same ChipSharp bus number, as if
its chip were on the board's own bus: `Bme280`, `Ssd1306`, `Lcd`, `Ds3231`, anything over `I2c`. Only the chips on the
buses connected see the transfers. The others keep their state (a BME280 keeps its settings) and answer again when
their bus is selected again. So two BME280s, both at the same address, are two `Bme280` structs on bus 0, one used after
`Select(0)`, the other after `Select(1)`:

```csharp
using ChipSharp.Components;
using ChipSharp.Hardware;

I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);     // the Pico; on the Uno: I2c.Open(0, sda: 18, scl: 19, ...)
var mux = new I2cMux(bus: 0);                        // a TCA9548A, A0 to A2 to GND
var inside = new Bme280(bus: 0);                     // SDO low, on the mux's SD0/SC0
var outside = new Bme280(bus: 0);                    // SDO low too, on SD1/SC1

mux.Select(0); inside.Open();
mux.Select(1); outside.Open();
while (true)
{
    mux.Select(0);
    if (inside.Read()) Console.WriteLine($"inside {inside.Celsius:F1} C");
    mux.Select(1);
    if (outside.Read()) Console.WriteLine($"outside {outside.Celsius:F1} C");
    Timing.DelayMilliseconds(1000);
}
```

Keep one `Bme280` per sensor (each holds its own calibration), and select its bus before each of its calls.

### Wiring

A TCA9548A breakout on a Pico (3.3 V) or an Uno (5 V):

| Breakout | Pico | Uno |
|---|---|---|
| VIN (VCC) | 3V3 (OUT) | 5V |
| GND | GND | GND |
| SDA, SCL | GPIO 4, GPIO 5 | A4 (SDA), A5 (SCL) |
| A0, A1, A2 | GND for 112 (A0 to VCC adds 1, A1 adds 2, A2 adds 4: `AddressPins`) | the same |
| RST | a pin of yours (`reset:`), or VCC through a resistor (many breakouts have one on it already) | the same |
| SD0/SC0 to SD7/SC7 | a sensor's SDA/SCL on each | the same |

Each downstream bus needs pull-ups to its own chips' voltage; most sensor breakouts have them. The chip's supply sets
the highest voltage its switches pass, so with the TCA9548A at 3.3 V a 3.3 V board and 5 V sensors can share it
(TCA9548A 8.2.1; NXP's 6.5). The chips run from 1.65 V (TCA9548A) or 2.3 V (NXP's) to 5.5 V, take 5 V on every pin, and
run the bus at up to 400 kHz.

### The members

| Member | What it does |
|---|---|
| `new I2cMux(bus, address = 112, chip = I2cMuxChip.Tca9548a, reset = -1)` | Keeps the bus and address; makes the RESET pin an output, high, if one is given. Writes nothing to the chip. An address the chip cannot have makes one that answers nothing |
| `new I2cMux(bus, pins, chip = I2cMuxChip.Tca9548a, reset = -1)` | The same, the address by its pins: `AddressPins.A0 \| AddressPins.A2` for A0 and A2 high, A1 low ([Names, not numbers](../hardware/names.md#i2c-parts-by-name)) |
| `Select(channel)` | Connects that bus alone, the others off |
| `Connect(mask)` | Connects the buses whose bits are set (bit n for bus n); 0 connects none. A multiplexer takes one at most |
| `Connect(channels)` | The same, the buses by name: `I2cMuxChannels.Channel0 \| I2cMuxChannels.Channel3` |
| `Disconnect()` | No bus (writes 0) |
| `Connected()` | The buses connected, read back: bit n for bus n; -1 when the chip does not answer |
| `Interrupts()` | PCA9544A, PCA9545A, PCA9542A: which interrupt inputs are low (bit n for bus n), whatever bus is connected; 0 on the others |
| `Reset()` | RESET low for 1 µs, then high: every bus off, the chip's I2C state cleared. False with no RESET pin |
| `Address`, `Chip`, `Channels` | As made; `Channels` 8, 4 or 2 |
| `I2cMux.Command(chip, mask)`, `Buses(chip, control)`, `Interrupts(chip, control)` | The control byte for a set of buses, and what a byte read back says; they run on .NET too |

Every transfer says whether the chip answered, as I2C transfers do: true when it took the byte, false when nothing
answered at the address. A bus the chip does not have, or two buses on a one-at-a-time chip, say false and send nothing.

Things to know:

- No downstream chip may have the mux's own address: on a bus that is connected it would answer the mux's bytes too.
- With several buses connected at once (the switches), chips with different addresses on them answer together, and the
  board's lines carry all their pull-ups and capacitance: keep within the bus's 400 pF (NXP's Table 9).
- RESET: at least 6 ns low on the TCA9548A (4 ns on NXP's), the reset done within 500 ns, and a START may follow at once
  (TCA9548A 5.7 and 5.8); `Reset()` holds it 1 µs. It is the way out when a downstream chip holds SDA low. The PCA9544A
  and the PCA9542A have no RESET pin: power-on reset only.
- The PCA9547 starts with bus 0 connected, after power-up and after a reset (PCA9547 6.3 and 6.4); the others with none.

## How far they are proven

Both drivers' logic runs on .NET in PC unit tests (`tests/ChipSharp.Tests/Components/AnalogMuxLogicTests.cs`,
`I2cMuxLogicTests.cs`), against models of the chips built from the tables above: for `AnalogMux`, fake pins that decode
the select and enable pins as TI's function tables do (every channel of 2, 4, 8 and 16, the enable, no other channel
while switching, the wait before each reading, digital reads and writes, a 4052 and a 4053); for `I2cMux`, a fake chip
that keeps the control register as each datasheet's Table 4 has it (every bus's byte on every chip, several at once,
one at a time, the read-back with its don't-care and interrupt bits masked, the interrupt bits, RESET, the addresses, a
chip that does not answer). `chipsharp check` passes a program of each for the Uno with no heap. Builds for each chip,
their sizes, runs in the simulators and on real boards come later.

## Sources

- TI, CD74HC4051, CD74HC4052, CD74HC4053 (and HCT) datasheet, SCHS122O (January 2026): 5.4, 5.8, 5.9, 7.3, Tables 7-1 to 7-3.
- TI, CD74HC4067, CD74HCT4067 datasheet, SCHS209D (December 2024): Table 4-1, sections 7, 8, 11 and 13.
- TI, CD4051B, CD4052B, CD4053B datasheet, SCHS047O (May 2026): features, 5.5, Table 7-1.
- TI, CD4067B, CD4097B datasheet, SCHS052D (August 2024): 8.1.1.
- Microchip (Atmel), ATmega328P datasheet, 7810D-AVR-01/15: 23.6.1.
- TI, TCA9548A datasheet, SCPS207H (September 2024): 5.7, 5.8, 7.4.1, 7.5.2 to 7.5.5, Tables 7-1 and 7-2, 8.2.1.
- NXP, PCA9548A rev. 5.1 (1 October 2015), PCA9546A rev. 6 (30 April 2014), PCA9545A rev. 10 (27 September 2022),
  PCA9544A rev. 5 (23 April 2014), PCA9542A rev. 5.1 (15 July 2015), PCA9547 rev. 4 (1 April 2014): 6.1 to 6.5,
  Tables 4, 5 and 9.
