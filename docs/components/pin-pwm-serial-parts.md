# Pin, PWM and serial parts

## Pin, PWM and serial parts: what they share

The parts in `ChipSharp.Components` below are each a struct, so a program has as many of each as it has pins, with
no heap (the Uno and the CH32V003 too): `new` sets the pins up, a part made with `default` has no pins and does
nothing, nothing allocates and nothing stops the program (a value out of range is the nearest end). Each is plain C#
over `ChipSharp.Hardware` and whole numbers only, so none of them links floating-point code unless a program asks
for a member that gives a `double` (`Gps.LatitudeDegrees`); every decision is in a `public static` method that runs on
.NET too. Times come from `Stopwatch.GetTimestamp()` (microseconds on every chip, kept as its low 32 bits). None
declares an `[Interrupt]` method: a program that wants one to run a part keeps the part in a static field its handler
alone uses, made in the field's initializer, and shares what it finds in a `static volatile int` (a struct field cannot
be volatile, and `chipsharp check` refuses one that a handler and `Main` share):

```csharp
static Encoder knob = new Encoder(a: 2, b: 3);   // made before Main, used by the handler alone
static volatile int position;

[Interrupt(Event.Pin)]
static void Turned() => position += knob.Update();   // Main: Pin.Watch(2); Pin.Watch(3); then reads position
```

**How they are proven:** by PC unit tests of their logic (`tests/ChipSharp.Tests/Components`: the debouncing, the
quadrature table, the notes, the servo's angles, the motor drivers' truth tables, the stepper sequences, the ramp, the
NMEA parser with u-blox's own example sentences) and by a PC test that checks and lowers all nine in one program as
`chipsharp check` and `chipsharp build` do for the Uno and the CH32V003 (no heap, no floating-point code, their tables
constant data); by builds for each chip, their sizes below (`*DriverSizeTests`); and end to end on the simulated Pico
(rp2040js), Uno (avr8js) and ESP32-C5 (chipsim) with only the simulators' own pin schedules (`--input`), serial input
(`--send`), pin log and PWM measuring (`PinPartsSimulatorTests`, `UnoPinPartsTests`, `Esp32c5PinPartsTests`): a button
bouncing on a schedule is pressed once, 10 ms after its last bounce, and released once; an encoder's quadrature
schedule turns it three detents clockwise and one back (polled, and on the Pico from the program's pin event); a relay
is off from the start and switches at the program's times; a buzzer's 440 and 523 Hz, servos' 50 Hz pulses of their
angles and a motor's 1000 Hz at 60 % are measured on their pins (on the Uno pin 9, and Timer0's 977 Hz on pin 5), the
motor's IN1 and IN2 in the pin log at each move; a 28BYJ-48's half-steps come 2 ms apart, back and forth, its coils off
after; an A4988's DIR comes before its STEP pulses, 1 ms apart, with a ramp on the Pico; and the GPS parser reads an RMC
and a GGA sent to the UART at 9600 baud. A real part on a board will be each one's first run there.

What each takes, over the program's own calls of `Pin`, `Pwm` or `Uart`:

| Part | Pico | Uno | CH32V003 | ESP32-C5 | ESP32 | ESP32-S3 | STM8S103 |
|---|---|---|---|---|---|---|---|
| `Button` | 104 | 224 | 96 | 96 | 152 | 152 (8) | 694 |
| `Encoder` | 104 | 220 | 120 | 112 | 128 (28) | 128 (24) | 1484 (1) |
| `Relay` | 32 | 48 | 32 | 24 | 56 | 56 (8) | 315 |
| `Buzzer` | 72 | 352 | 76 | 68 | 152 | 152 | 734 |
| `Servo` | 48 | 368 | 48 | 44 | 76 | 76 | 841 |
| `Motor` | 132 | 480 | 116 | 92 | 244 | 244 | 1290 |
| `Gps` | 1544 | 2560 (20) | 1728 | 1784 | 1652 (120) | 1660 (124) | 3431 |

Bytes of flash (of IRAM on the ESP32 and the ESP32-S3, of the SRAM the ESP32-C5 runs its code from), and in parentheses
of RAM where the part adds any (on the ESP32 its constants, which sit in DRAM; on the ESP32-S3 what its DRAM grows by
beyond the code), built as `chipsharp build -t` does on the board's own pins, over the same program's calls without the
part; the tests hold each within about a tenth more. With the GPS parser and a program's other calls the STM8S103's 8 KB
are full (181 bytes are left). Stepper and StepDir are sized apart. The programs of all these sizes are in
[tools/size-tables](../../tools/size-tables/measure.cs).

## Button

A push button (or any switch) on a pin, debounced as Bounce2 does: a change counts once the pin has stayed at its
new level for 10 ms (a contact bounces for a few ms; Ganssle measured most under 6). Active low by default: the
button between the pin and GND, with the pin's own pull-up.

```csharp
var button = new Button(pin: 2);                 // (pin, activeLow = true, debounceMilliseconds = 10)
button.Update();                                 // call it often: true when the debounced state changed
if (button.Pressed) { ... }                      // Pressed, Released: at that Update; Down: the state
```

`Button.Step(state, down, now, ref since, debounce)` is the debouncing over whole numbers, for a program that keeps
the state itself. `Update` does not wait. A struct of 12 bytes (11 on the Uno). Written for every chip with a pin; its size on each in
the table above.

## Rotary encoder (KY-040)

A knob with two contacts, A (CLK) and B (DT), to GND: `Position` counts its detents, up clockwise (A falls before
B), decoded with Ben Buxton's full-step table, which counts a detent only after a whole valid cycle, so bounces, a jump
of both at once and half a cycle and back count nothing. The knob's push switch (SW) is a `Button`.

```csharp
var knob = new Encoder(a: 2, b: 3);              // both inputs with their pull-ups
var moved = knob.Update();                       // -1, 0 or +1; knob.Position moves by as much (settable)
```

`Encoder.Step(state, a, b, out delta)` is the table's step, for a program that keeps the state itself. `Update`
must see every change: call it every millisecond or less, or from the pin event (above). On the CH32V003 A and B need
pins of different numbers (PC3 and PD4, not PC3 and PD3): it watches one pin of each number. A struct of 8 bytes (7 on
the Uno), its table 28 bytes of flash. Written for every chip with two pins; its size on each in the table above.

## Relay

A relay module (or any load through a transistor, an active buzzer too) on a pin: off at `new`, then `On`, `Off`,
`Set(on)`, `Toggle`, `IsOn`. Most modules are "low level trigger" (IN low is on), the default.

```csharp
var pump = new Relay(pin: 7);                    // (pin, activeLow = true): an output, off
pump.On(); pump.Off(); pump.Toggle();            // Relay.Level(on, activeLow) is the pin's level
```

`Pin.Output` starts a pin low on every chip, so an active-low relay's IN is low for one `Pin.Write` at `new` (0.15 us
on the Pico, 7.6 us on the Uno), far shorter than the 5 to 10 ms a relay takes to pull in. The coil's 5 V and 70 mA
come from the module's supply; a 5 V module may not quite switch off at a 3.3 V board's high. A struct of 3 bytes. Written
for every chip with a pin; its size on each in the table above.

## Buzzer

A passive buzzer on a PWM pin: a square wave at the pitch, high half of each period, and `Note`'s pitches (C4 262 Hz to
C6 1047 Hz, sharps as `Cs4`, `Rest` 0: equal temperament from A4 = 440 Hz, rounded as Arduino's pitches.h).

```csharp
var buzzer = new Buzzer(pin: 15);                // on the Uno: pin 9, the one that makes any frequency
buzzer.Play(Note.A4, 200); buzzer.Tone(2000); buzzer.Off();   // Play waits; Tone and Off do not
```

The pulse is half the period to the microsecond (`Buzzer.HalfPeriod`: 1136 us at 440 Hz). On the Pico any GPIO plays,
the two pins of a PWM slice at one frequency; on the Uno pins 3, 5, 6 and 11 make a few fixed frequencies only. `Off`
leaves the pin a plain output, low. An active buzzer is a `Relay`. A struct of 8 bytes (5 on the Uno). Written for every
chip with a PWM pin; its size on each in the table above.

## Servo

A hobby servo on a PWM pin: a pulse every 20 ms, 1000 us at 0 degrees and 2000 at 180 by default (this repository's
examples' range), or the servo's own (`minMicroseconds: 544, maxMicroseconds: 2400`, Arduino's Servo library's).

```csharp
var arm = new Servo(pin: 22);                    // (pin, minMicroseconds = 1000, maxMicroseconds = 2000): the middle
arm.Angle(45); arm.Pulse(1500); arm.Stop();      // Servo.Microseconds(degrees, min, max) is the arithmetic
```

An angle outside 0 to 180, or a pulse outside the range, is the nearest end; a minimum above the maximum turns it the
other way. `Angle` and `Pulse` do not restart the period; `Stop` ends the pulses (the servo stops holding), the next
`Angle` starts them again. On the Uno use pin 9 (Timer1's exact pulses). A struct of 6 bytes. Written for every chip with a
50 Hz PWM pin; its size on each in the table above.

## DC motor (L298N, TB6612FNG, DRV8833, MX1508)

`Motor` is one channel of an H-bridge with an enable pin: a PWM pin for the speed, IN1 and IN2 for the direction, and
a TB6612FNG's STBY (set high). `TwoPinMotor` (below) is one with two inputs and no enable pin: a DRV8833 or an "L298N
mini".

```csharp
var motor = new Motor(pwm: 2, in1: 3, in2: 4);   // (pwm, in1, in2, standby = -1, frequency = 1000): free
motor.Speed(60); motor.Speed(-100); motor.Brake(); motor.Coast();
```

`Motor.Drive(percent, brake, out in1, out in2)` is the truth table, the same for both chips: forward IN1 high, back
IN2 high, 0 both low and the PWM low (free on the L298, outputs off on the TB6612FNG), a brake both high and the PWM
high (a fast stop on the L298, a short brake on the TB6612FNG). The duty cycle is a pulse of whole microseconds of the
period of the frequency asked for; on the Uno pin 9 makes 1000 Hz exactly, pins 5 and 6 977 Hz (ask 977 for exact
shares). A struct of 8 bytes. Written for every chip with a PWM pin and two more; its size on each in the table above.

### Two inputs, no enable pin (DRV8833, "L298N mini")

A DRV8833 module, and the small red boards sold as "L298N mini" (their chip is an MX1508 or a copy of it, whatever the
name says), have two inputs a motor and no enable pin: the inputs carry the speed and the direction together. Both go to
PWM pins; the members are `Motor`'s, so a program reads the same:

```csharp
var left = new TwoPinMotor(in1: 2, in2: 3);   // (in1, in2, standby = -1, frequency = 1000): both PWM, low: free
left.Speed(60); left.Speed(-100); left.Brake(); left.Coast();
```

Both chips take their inputs the same way (the DRV8833's datasheet, TI SLVSAR1E, section 7.3.2, Table 1 "H-Bridge
Logic"; the MX1508's own truth table):

| IN1 | IN2 | The motor |
|---|---|---|
| low | low | free (coast: the outputs off) |
| high | low | forward |
| low | high | backward |
| high | high | brake (both outputs low) |

The DRV8833's Table 2 "PWM Control of Motor Speed" gives two ways to run part speed: the PWM on one input with the other
low (fast decay: between pulses the motor coasts), or the other input high (slow decay: between pulses it brakes).
`TwoPinMotor` takes slow decay, as `Motor` does on a TB6612FNG: in TI's words, in slow decay "the motor winding is
shorted", so its current keeps flowing between pulses, the speed follows the share asked for about in proportion and the
motor keeps its pull at low speeds; with fast decay the current dies away each period and a low share may not turn the
motor at all. So `Speed(60)` holds IN1 high and runs IN2 low 60% of each period (driving) and high 40% (braking);
`Speed(-60)` is the same the other way round; `Speed(0)` and `Coast()` set both low, `Brake()` both high.
`TwoPinMotor.Drive(percent, brake, out in1, out in2)` gives each input's share of each period, in percent (0 always low,
100 always high), and `TwoPinMotor.Pulse` is `Motor.Pulse`.

Wiring a DRV8833 module (pins as most boards mark them):

| DRV8833 module | Board |
|---|---|
| VCC / VM | the motor's supply, 2.7 to 10.8 V (4 AA cells, a 2-cell battery); a small motor may run from the board's 5 V, a bigger one pulls it down |
| GND | the supply's minus and the board's GND, both |
| AIN1, AIN2 | two PWM pins (`in1`, `in2`); BIN1 and BIN2 two more for a second motor |
| AOUT1, AOUT2 | the motor (swap them, or `in1` and `in2`, if it turns the wrong way) |
| SLP / EEP / nSLEEP | usually pulled high on the board: leave it, or give it a pin (`standby:`), set high by `new` |
| FLT / ULT / nFAULT | an output, low on a fault (too much current, too hot, too low a supply); leave it, or read it on an input with a pull-up |

The "L298N mini" has `+` and `-` for the supply (sellers say 2 to 10 V; the MX1508's datasheet 2 to 9.6 V for its motor
side), IN1 to IN4 (IN1 and IN2 motor A, IN3 and IN4
motor B) and two screw terminals a motor; its GND (`-`) goes to the board's GND too. Both chips take 2 V and more as high,
so a 3.3 V board drives them, and pull their inputs low, so a motor stays free until its pins are driven.

Two pins whose PWM shares one counter suit one motor: on the Pico GPIO 2n and 2n + 1 (one PWM slice: 2 and 3, 4 and 5,
...); on the Uno D5 and D6 (Timer0, 977 Hz) or D3 and D11 (Timer2, 980 Hz; D11 is not a PWM pin while the SPI bus is
open): ask `frequency: 977` or `980` there for exact shares. A big L298N module with its ENA and ENB jumpers on, or a
TB6612FNG with PWMA tied high, takes the same two inputs; on the L298 both low is a stop too, so there `Coast()` brakes.
A separate struct rather than a constructor of `Motor`: ChipSharp compiles what a program's calls reach, so a program
of `Motor` builds to the same image as before. A readonly struct of 8 bytes, no heap, nothing waits. Proven so far on
the PC: `Drive` against both chips' tables (each input's level through a period, the share of it that drives and that
brakes), and a program of it checked and lowered for the Uno, the CH32V003 and the Pico (no heap, no floating-point
code). Builds for each chip, their sizes and the simulators come later; a DRV8833 or an "L298N mini" with a motor on a
board will be its first real run.

## Stepper motor (28BYJ-48 on a ULN2003)

Four coils on IN1 to IN4, in half-steps (4096 a turn, as the datasheet counts them; 4076 by the gears' true ratio) or
full steps, 500 half-steps a second by default.

```csharp
var motor = new Stepper(in1: 2, in2: 3, in3: 4, in4: 5);   // (in1, in2, in3, in4, halfStep = true): coils off
motor.Step(Stepper.HalfStepsPerTurn / 4); motor.Release();  // or Move(steps, stepsPerSecond) + Update() + Moving
```

The half-step sequence is 1000, 1100, 0100, 0110, 0010, 0011, 0001, 1001 over IN1 to IN4 (`Stepper.Coils`); a
positive count goes forward through it (which way the shaft turns depends on the wiring). `Step` waits; `Move` and
`Update` do not. The steps are timed from the clock, each an interval after the one before. `Release` turns the coils
off between moves (each draws about 250 mA). A struct of 24 bytes (21 on the Uno). Written for every chip with four pins.
Flash (see [What the parts take of the flash](i2c-spi-parts.md#what-the-parts-take-of-the-flash)), every member: 1,038
bytes on the Uno, 636 on the Pico, 320 on the CH32V003 (its program and `StepDir`'s were written again, as the first
ones were not kept).

## Step/direction driver (A4988, DRV8825)

A pulse on STEP for each (micro)step, DIR for the way, ENABLE (active low) maybe; DIR set and each pulse at least 2 us
(both chips' timing), and a ramp at an acceleration: David Austin's intervals, as AccelStepper has them
(`StepDir.FirstInterval`, `NextInterval`, `Ramp`), in whole numbers.

```csharp
var axis = new StepDir(step: 2, dir: 3, enable: 4);        // (step, dir, enable = -1): enabled
axis.Step(3200, stepsPerSecond: 2000, acceleration: 4000);  // or Move(...) + Update() + Moving; Enable(false)
```

A ramped move speeds up evenly, holds its speed and slows down to end as it began; a move too short to reach its
speed turns round half way. `StepDir.A4988Mode(divisor)` and `Drv8825Mode(divisor)` give the microstep pins' levels,
`StepDir.Microsteps(pin0, pin1, pin2, mode)` sets them. A TMC2209 has the same two pins, and takes its current and
microsteps over a serial port: [`Tmc2209`](serial-bus-parts.md#stepper-driver-tmc2209). Each step costs the calls and the clock reads (on the Uno some
tens of microseconds), so the slow chips stay at a few thousand steps a second. A struct of 28 bytes. Written for every
chip with two or three pins. Flash (see [What the parts take of the flash](i2c-spi-parts.md#what-the-parts-take-of-the-flash)):

| Program | Uno | Pico | CH32V003 |
|---|---|---|---|
| `Step(steps, speed)`, `Enable`: no ramp | 1,324 | 552 | 420 |
| Every member, a ramped `Step` too | 3,006 | 1,544 | 1,524 |

The ramp's intervals take a division a step, a long division of the driver's own (C#'s `/` by a number worked out
brings the runtime's check of the divisor and its message: about 900 bytes on the Uno); a move without a ramp links
the ramp's code all the same, as `Update` decides at run time.

## GPS receiver (NMEA, u-blox NEO-6M)

The RMC and GGA sentences a GPS module sends on a serial port (9600 baud), parsed char by char with no line buffer:
each field into whole numbers held aside, taken when the checksum is right (as TinyGPS++ does).

```csharp
Uart.Open(1, tx: 4, rx: 5, baud: 9600); var gps = new Gps();   // new Gps() and default are an empty parser
if (gps.Update(1) > 0 && gps.Fix) Console.WriteLine(gps.Latitude);   // degrees x 10^7, negative south
```

| Member | What it gives |
|---|---|
| `Fix`, `Latitude`, `Longitude` | A fix (RMC A, GGA quality above 0); degrees x 10^7, negative south and west (`LatitudeDegrees`, `LongitudeDegrees`: doubles) |
| `Satellites`, `Hdop100`, `AltitudeCentimeters` | From the GGA: 8, 101 for 1.01, 49960 for 499.6 m |
| `SpeedKnots100`, `Course100` | From the RMC: hundredths of a knot, of a degree |
| `Time`, `Date`, `When` | hhmmss and ddmmyy (UTC), and a `DateTime` of both (default until a date) |
| `Sentences`, `BadChecksums`, `Feed(byte)`, `Gps.ChecksumOf(text)`, `Gps.Degrees(ddmm)` | The counts; one byte in; the arithmetic |

A wrong checksum changes nothing (and counts), as does a sentence cut by a `$`, one longer than 82 chars or one with
no checksum; empty fields (before a fix) leave the values as they were; the position counts only with a fix. On the
Uno the module's TX goes to pin 0 and the console shares the port at 9600. A struct of about 100 bytes. Written for every
chip with a UART; its size on each in the table above.
