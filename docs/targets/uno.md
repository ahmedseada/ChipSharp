# Arduino Uno

Tested on a real board: all seven examples ran on a real Arduino Uno (December 2026).

Milestone M7: the Arduino Uno's ATmega328P, an 8-bit AVR at 16 MHz with 32 KB of flash and 2 KB of RAM, is the target
`uno`. `chipsharp build -t uno` makes a `.hex` that runs on a real Uno (`chipsharp flash`), in Wokwi and in the
simulators: chipsim (`chipsim atmega328p`) and `tools\avr-sim`. 2 KB of RAM leaves no room for a heap, so the Uno
runs what needs none (see [On every chip, with no heap](../language/what-compiles.md#on-every-chip-with-no-heap)): numbers, floats, structs, enums, arrays and spans, static
tables, generics over values, record structs, tuples, nullables, fixed and printed text, `Math`, `TimeSpan`,
`DateTime` with its text and a clock, interrupts, all of `ChipSharp.Hardware` and the parts of `ChipSharp.Components`.
A program that makes objects is refused, place by place (see [What runs on the Uno](#what-runs-on-the-uno)).

## Setting up for the Uno

From ChipSharp 0.2.0, `chipsharp setup -t uno` installs Zig (and avrdude with `--with-fallback`), and with
`--with-emulators` Arduino's AVR core, whose bootloaders chipsim's bootloader scenarios run:
[Setting up the tools](../tools/setup.md).

| What | Why, and where |
|---|---|
| [Zig](https://ziglang.org/download/) 0.17 or later | LLVM's release builds for Windows have no AVR code generator, so the target's toolchain, `zig`, runs the clang and ld.lld inside Zig (its LLVM 22 has one). Download the Windows zip and unpack it anywhere, e.g. `D:\Tools\zig`. ChipSharp finds `zig.exe` through `CHIPSHARP_ZIG` (the file or its folder), then `D:\Tools\zig\zig.exe`, then the PATH. The tests that need it are skipped, saying why, without it |
| The simulators | chipsim needs nothing more: it is built with ChipSharp (`src\ChipSharp.Simulators`). `tools\avr-sim`, which the tests run for now: Node.js 18 or later, and once `cd tools\avr-sim; npm ci` (avr8js 0.21.1, the simulator Wokwi is built on) |
| avrdude | Only for `chipsharp flash --flasher avrdude`. `chipsharp flash` writes the Uno with ChipSharp's own flasher, [avr-serial](../tools/avr-serial.md), which needs no tool (`chipsharp setup -t uno --check` lists Zig alone, and says `--with-fallback adds avrdude`). avrdude comes with the [Arduino IDE](https://www.arduino.cc/en/software), whose copy ChipSharp finds (`%LOCALAPPDATA%\Arduino15\packages\arduino\tools\avrdude`), or [on its own](https://github.com/avrdudes/avrdude/releases): put its folder on the PATH, or set `CHIPSHARP_AVRDUDE` to `avrdude.exe` |

## Build, simulate and flash

```powershell
cd examples\uno-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoBlink.dll -t uno
```

```
...\chipsharp-output\uno\UnoBlink.hex
flash 1.2 KB of 31.5 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)
```

The program has 31.5 KB of flash: the Uno's bootloader (optiboot), through which a program is uploaded over USB,
keeps the last 512 bytes of the chip's 32 KB. The `.hex` is Intel HEX, what `llvm-objcopy -O ihex` writes: the
flash's contents, the starting values of the variables included.

- **In the simulator**: `chipsim atmega328p chipsharp-output\uno\UnoBlink.hex --ms 3000` (chipsim, in .NET), or
  `node tools\avr-sim\run.mjs chipsharp-output\uno\UnoBlink.hex --ms 3000` (avr8js, in Node.js, which the tests run
  for now), with the same options and the same lines ([The AVR chips in
  chipsim](../hardware/simulator.md#the-avr-chips-in-chipsim)). Each prints every pin change by its Uno name
  (`[   20.822 ms] D13 high`), every line written to USART0 (`USART0: Hello`), and each PWM output as it is measured
  (`D9 PWM 50.00 Hz, duty 7.50% (1500.00 us high)`). It plays
  the rest of the circuit too: `--input D2=low@500ms` drives a pin from outside (a button between D2 and GND pressed at
  0.5 s); `--send "text\n@50ms"` types into USART0 and `--usart0 file.bin` saves what it sent; `--adc A0=2.5V` sets
  an analog input (`A1=512`, a reading; `temp=30C`, the chip's temperature; `@100ms`, from a time on); the Pico
  simulator's devices go on the Uno's buses ([below](../hardware/simulator.md#buses-in-the-simulator)): `--i2c 0:39=lcd1602`,
  `--i2c 0:104=ds1307` (`ds1307@2026-11-27T18:00:00`, `ds1307@halted`), `--spi 0=74hc595@D10` (its latch on D10). A
  run stops when the program has finished (it sleeps with interrupts off) or reaches a `break` (a fatal error, exit
  code 3).
- **In Wokwi** ([wokwi.com](https://wokwi.com), in the browser): start a new Arduino Uno project, replace its
  `diagram.json` with the example's, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and
  choose the `.hex`. Wokwi's serial monitor, under the circuit, is USART0. The examples' circuits name the Uno's pins
  as Wokwi's `wokwi-arduino-uno` does: `uno:13`, `uno:2`, `uno:A0`, `uno:5V`, `uno:GND.1` (the GND beside 13; `GND.2`
  and `GND.3` are beside `5V`).
- **On a real Uno**: plug it in by USB and run `chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno --port COM5`,
  with the `.dll` (it builds the program first) or the `.hex`. It uploads the program through the Uno's USB port to its
  bootloader, as the Arduino IDE does, but with ChipSharp's own STK500 client, [avr-serial](../tools/avr-serial.md),
  not avrdude: it resets the Uno into optiboot, writes the pages, then reads each one back. Here it writes to optiboot
  in chipsim, over a TCP port in place of COM5 (`chipsim atmega328p --boot optiboot_atmega328.hex --serial-tcp 5700
  --ms 10000`, as [avr-serial](../tools/avr-serial.md#in-chipsim-by-hand) shows):

  ```
  > chipsharp flash bin\Release\net10.0\UnoBlink.dll -t uno --port socket://127.0.0.1:5700
  ...\chipsharp-output\uno\UnoBlink.hex
  flash 1.2 KB of 31.5 KB (3.7%), RAM 17 bytes of 2 KB (stack 512 bytes reserved)
  socket://127.0.0.1:5700: connecting to the bootloader (STK500) at 115200 baud (avr-serial: ChipSharp's own; --flasher avrdude runs avrdude)
  socket://127.0.0.1:5700: the bootloader (STK500 4.4), the atmega328p
  socket://127.0.0.1:5700: writing, 10 of 10 pages of 128 bytes
  socket://127.0.0.1:5700: 1194 bytes written and verified (10 pages); the uno runs it
  ```

  On a real Uno each line starts with its port, `COM5:`. avr-serial has not been tried on a real Uno yet (the reset
  through DTR and RTS is not in chipsim); `--flasher avrdude` uploads with avrdude instead
  (`avrdude -c arduino -p atmega328p -P COM5 -b 115200 -D -U flash:w:...\chipsharp-output\uno\UnoBlink.hex:i`).
  Without `--port` it takes the one serial port that looks like an Arduino's (Arduino's USB ids, or a clone's CH340,
  FT232R or CP210x chip), and otherwise lists the ports there are; Windows' Device Manager shows the Uno's under "Ports
  (COM & LPT)". Close the serial monitor first: the flasher needs the port. The flasher is the
  target's (`uno.json`: `"flasher": "avr-serial"`, and `"avrdude"`, which avr-serial reads too: the programmer
  `arduino`, optiboot's STK500 protocol, at 115200 baud; the chip is the `"mmcu"`); a board with another bootloader
  sets its own (the old Nano's, `nano-old-bootloader.json`: `"baud": 57600`). When the flash fails, the error says
  what is likely wrong (the port would not open, the bootloader did not answer, the chip is another;
  AvrSerialFlasher.cs).

## The Uno's pins

`Pin`, `Adc`, `Pwm`, `I2c`, `Spi` and `Uart` take the Uno's (Arduino's) numbers: 0 to 13 are D0 to D13, 14 to 19 are
A0 to A5. `chipsharp check -t uno` names them as the headers do, and refuses a pin, a second port or bus, or a clock
the Uno does not have: `pin 4 (D4) cannot be UART0's TX on the target 'uno' ... UART0's TX can be pin 1 (D1).`

| Pin | Header | Besides `Pin` (input, output, `Watch`) |
|---|---|---|
| 0, 1 | D0, D1 | The serial port, USART0: RX and TX, the console's while the program runs |
| 2, 3 | D2, D3 | Edge interrupts of their own for `Pin.Watch...` (INT0, INT1); D3 is a PWM output (Timer2) |
| 4, 7, 8 | D4, D7, D8 | |
| 5, 6 | D5, D6 | PWM outputs (Timer0) |
| 9 | D9 | A PWM output timed to the half microsecond (Timer1): the pin for a servo |
| 10 | D10 | SPI's usual chip select (an output, high, once `Spi.Open` runs); no PWM output: its timer output is the timer event's |
| 11, 12, 13 | D11, D12, D13 | SPI's TX (MOSI), RX (MISO) and SCK; D11 is a PWM output (Timer2), D13 the LED "L" |
| 14 to 17 | A0 to A3 | Analog inputs (`Adc`) |
| 18, 19 | A4, A5 | Analog inputs; the I2C bus, SDA and SCL (bus 0) |

`Pin.Input(pin)` leaves a pin high impedance, with no pull-up, as on every chip. A button between a pin and GND, the
usual Arduino wiring (`INPUT_PULLUP`), asks for the pull-up: `Pin.Input(pin, Pull.Up)` sets the pin's bit of its port's
PORT register (PORTB for D8 to D13, PORTC for A0 to A5, PORTD for D0 to D7), as `examples/uno-button` does. A button to
5 V needs a resistor to GND instead: the ATmega328P's pins have no pull-down, so `Pull.Down` is refused (`"pullDown":
false`).

```csharp
Pin.Input(2, Pull.Up);     // D2's pull-up on: high until the button takes it to GND
Pin.WatchFalling(2);       // the [Interrupt(Event.Pin)] method runs at each press
```

## The chip's timers, clock and buses

The runtime is two, as the Pico's: `avr` for any AVR chip (start-up, the vector table, the 8-bit math helpers, float in
software, the failure stop) and `atmega328p` for the chip at 16 MHz (pins, the clock, the events, USART0, the TWI,
SPI, the ADC, PWM).

- **Interrupts**: `Pin.Watch...` on D2 and D3 uses INT0 and INT1, whose edges the chip keeps; on every other pin the
  pin change interrupt of its port, whose handler compares the levels and runs the `[Interrupt(Event.Pin)]` method for
  the edges watched (a pulse shorter than a few microseconds may pass unseen). Each event's interrupt comes through the
  runtime, which checks that the event happened and then calls the method, within some 50 microseconds
  (`"interrupts"` in `atmega328p.json`: numbers past the chip's vectors, as the Pico's uart event).
- **Timers and the clock**: Timer1 counts half microseconds (16 MHz / 8) for the clock, the delays and the timer event
  (its compare B), so the three keep the same time: `Timing.EveryMilliseconds(40)` comes every 40 ms to the
  microsecond, and a delay takes what it is given and a few microseconds more for the call. With the count of its
  rounds it makes 48 bits of half microseconds since start-up (they go round after 4.4 years): `Stopwatch` (1 MHz, as
  on the Pico), `Environment.TickCount` and `DateTime.Now` (from 1 January 2000, or the date `Clock.Start` gives) read
  it. Timer0 and Timer2 make the other PWM outputs.
- **The console** is USART0 on D1 (TX) and D0 (RX) at 115200 baud: 117647 really, 2.1% fast, with U2X as the Arduino
  core's `Serial.begin(115200)` has it, which the Arduino IDE's serial monitor and the USB chip take. A byte goes out
  when the one before has (no send buffer, no RAM taken); `Console.Read` and `Uart.Open(0, 1, 0, baud)` (489 to
  2000000 baud) receive into a buffer of 64 bytes, filled by the receive interrupt, as the Arduino core's. A failure
  prints .NET's message there, then stops.
- **I2C** (`I2c`) is the TWI, bus 0, SDA on A4 and SCL on A5, with their pull-ups on: 490 Hz to 400 kHz, the nearest
  at or below the frequency (100 and 400 kHz exactly), the same `true` and `false` as on the Pico (no answer, a refused
  byte, a bus held for longer than a byte's limit), a repeated start for `WriteRead`.
- **SPI** (`Spi`) is bus 0, SCK on D13, TX (MOSI) on D11, RX (MISO) on D12, modes 0 to 3, at 16 MHz / 2, 4, 8, ...,
  128 (8 MHz to 125 kHz), the fastest at or below the frequency. D10 (SS) becomes an output, high, as the Arduino
  core's `SPI.begin` makes it: as an input that goes low it would make the chip a device; it is the usual chip select.
- **As a device on another board's bus**: `I2cTarget` answers at an address on A4 and A5, to 400 kHz
  ([I2C target](../hardware/i2c-target.md)), and `SpiPeripheral` behind D10 on D11 to D13, at 125 kHz, or faster with a
  pause between the bytes ([SPI peripheral](../hardware/spi-peripheral.md)). Both pages have the wiring to a 3.3 V board.
- **Analog inputs** (`Adc`) are A0 to A5, read in the chip's own 10 bits, 0 to 1023 against the 5 V supply (AVcc), as
  Arduino's `analogRead` reads them: `Adc.Read` is the chip's range (the Pico's is 0 to 4095), and `Adc.Volts` the
  volts on both (reading * 5 / 1024 here). A reading takes 104 microseconds, with interrupts on (a handler that reads
  one meanwhile gets its own); `Adc.Temperature` is the chip's sensor against its 1.1 V, by the datasheet's typical
  readings (352 at 25 °C, 1.28 a degree), up to 10 degrees off. A4 and A5 are the I2C bus's while it is open.
- **PWM** (`Pwm`) is on D3, D5, D6, D9 and D11. D5 and D6 are Timer0's, D3 and D11 Timer2's: 8-bit timers, so a few
  frequencies, the nearest to the one asked for, from 30.6 Hz to 62.5 kHz (Timer0: 62500, 31373, 7813, 3922, 977,
  490, 244, 123, 61 and 31 Hz; Timer2 also 1953, 980, 488 and 245), a timer's two pins at its one frequency, the duty
  cycle in 256 steps (255 phase correct). Timer1 is the clock's, counting half microseconds for ever, so D9 is made by
  its compare A, which sets and clears the pin at the very count of each edge while its interrupt sets the next: any
  frequency from 1 Hz to 10 kHz, the duty cycle to the half microsecond, the pin for a servo (`Pwm.Output(9, 50)` and
  `Pwm.PulseMicroseconds(9, 1500)` are 20 ms and 1.5 ms exactly; on Timer0 and Timer2, 50 Hz would be 61 Hz in 64 us
  steps). Each edge's interrupt sets the compare to the next edge first thing, from the edge's own count, some 7 us
  after it, so pulses and gaps of 20 us and more are made at their counts too, to the half microsecond; one shorter
  than 20 us is not made on D9 (the pin stays low, or high). A long interrupt handler of the program's delays the edge
  after it, and so can a new pulse or frequency given just before an edge (the instructions then make that edge, a few
  microseconds late). A new frequency (`Pwm.Output` again while it runs), pulse or duty
  cycle on D9 takes effect when the period that runs ends, so a tune changes note with no short pulse and no stop
  first; `Pwm.Output` again on D3, D5, D6 or D11 waits for the pin's pulse to end. D10, Timer1's compare B, is the
  timer event's, and no PWM output.
- **Bit streams** (`Bitstream`, and so `Ws2812Pin`'s WS2812 LEDs) on any pin, as many as the program likes: the
  runtime sends the bits with a loop counted in the clock's cycles, interrupts off (some 30 µs an LED), one loop for
  every port (ST through a pointer). At 16 MHz a cycle is 62.5 ns: `Ws2812Timing.V5`'s bits are a 0 high 313 ns and a 1
  high 625 ns of 1250, `Classic`'s 375 and 813, inside the datasheets' tables
  ([Bit streams](../hardware/bitstream.md#the-avrs-atmega328p-atmega32u4-attiny85)). `Ws2812` over SPI cannot: the
  SPI clock is 16 MHz / 2, 4, 8, ..., and its 2 MHz draws a 0 high for 500 ns.
- **ChipSharp.Components** runs as it is: `Lcd` on A4 and A5 (a 5 V LCD needs no level shifter on the Uno),
  `SevenSegment` on any pins, `Ds1307`, a 74HC595's patterns over SPI, and `Ws2812Pin`'s LEDs (a 5 V strip needs no
  level shifter either).

## What runs on the Uno

On the simulated Uno, every sample and every program of the test corpora that makes no object prints exactly what
.NET prints (numbers, floats and their text, structs, enums, `ref`, arrays on the stack and in static fields,
constant tables, spans, generics over values, tuples, record structs, nullables, fixed and printed text, `TimeSpan`,
`DateTime`, `Math`), and where .NET throws it says .NET's message. Those that make objects are refused, place by place,
as the Uno has no heap; here the Pico traffic light written with classes (`examples/pico-traffic-light-m3`), first
lines:

```
error: PicoTrafficLightM3.dll uses 9 C# features that ChipSharp does not compile yet (54 places):
  generics over classes (a class, an interface, object or an array as a type argument) need a heap, and the target 'uno' (2 KB RAM) has no heap: 31 places in the top-level statements (IL_0000, IL_0012 and IL_0024), ... Use numbers, bools, enums and structs as type arguments: ChipSharp makes the code once for each.
  creating objects (new ...) needs a heap, and the target 'uno' (2 KB RAM) has no heap: 5 places in the top-level statements (IL_000d, IL_001f, IL_002a and 2 more). Use structs and static methods.
  ...
```

`examples/uno-traffic-light` is the same traffic light written with no heap (record structs in static tables, a
struct, static classes, a method for the event, literals and numbers on the LCD), and prints the same.

What things take of the 31.5 KB of flash and the 2 KB of RAM:

| Program | Flash | RAM |
|---|---|---|
| A blink (`Pin.Output`, `Pin.Toggle`, `Timing.DelayMilliseconds`) | 1.2 KB | 17 bytes |
| A few chars to the console | 1.4 KB | 30 bytes |
| A serial echo (`Uart.Open`, `Console.Read`, `Uart.WriteByte`), the receive buffer's 64 bytes among its RAM | 2.9 KB | 90 bytes |
| A 74HC595 over SPI | 3.8 KB | 20 bytes |
| `Lcd` showing a line and a number | 5.8 KB | 76 bytes |
| A servo sweep on D9; with a potentiometer on A0 and the angle on the console (`examples/uno-servo`) | 7.2 KB; 10.1 KB | 48; 98 bytes |
| The time from a `Ds1307` into `Clock.Start` | 5.5 KB | 42 bytes |
| The traffic light with an LCD, a 7-segment display and a button (`examples/uno-traffic-light`) | 13.0 KB | 136 bytes |
| The date and the time on an LCD, `TryFormat` with names of days and months (`examples/uno-lcd-clock`) | 23.7 KB | 96 bytes |
| One WS2812 LED through `Bitstream` (the [snippet](../hardware/bitstream.md)); a ring of 16 through `Ws2812Pin` (`examples/uno-ws2812-ring`) | 3.4 KB; 5.6 KB | 78; 78 bytes |
| The samples `Square`, `Structs`, `Spans` and `TrafficLights` | 1.3, 2.7, 5.1 and 7.7 KB | 20, 32, 67 and 68 bytes |
| The samples `PrintedText`, `FloatMath` and `TimeSpans` | 13.7, 17.3 and 22.4 KB | 70, 20 and 23 bytes |

## Limits on the Uno

- **No heap**: 2 KB of RAM, 512 bytes of it the stack's. Classes, strings that are kept, boxes, delegates and lambdas,
  collections, `throw` and `Console.ReadLine` (which makes a string; read char by char with `Console.Read`) are
  refused by `chipsharp check -t uno` and `build`, place by place, each with what to write instead.
- **31.5 KB of flash**: doubles are in software, and compiler-rt's add, multiply and divide take 3 to 4 KB each on an
  AVR, so `MathFunctions`, a program of every member of `DateTime`, and `Math.Sin`, `Cos`, `Tan`, `Atan2`, `Asinh`,
  `Acosh`, `Log`, `Log2` and `Pow` with the text of doubles do not fit (each gives the PC's bits all the same, on an AVR
  core of 64 KB); a program too large is refused by the memory report, with both sizes. Floats and doubles cost time
  too: every operation of theirs is a call into that software arithmetic.
- **`nint` and `nuint` are 16 bits**, the AVR's addresses (-123456 does not fit), and **a struct has no padding**:
  nothing is aligned on an AVR, so `struct { byte; ushort; int; }` takes 7 bytes, where the Pico and .NET take 8
  (see [differences](../language/differences-and-gaps.md#where-a-program-behaves-differently)).
- **PWM** on five pins only: D5 and D6 share Timer0's frequency, D3 and D11 Timer2's, both a few frequencies only; D9
  is exact, 1 Hz to 10 kHz; D10 is no PWM output. `Pin 6 shares Timer0 with pin 5, which runs at 1000 Hz, ...`
- **The ADC** reads 0 to 1023 against 5 V (`Adc.Volts` gives the volts as on the Pico).
- **One** serial port, one I2C bus and one SPI bus; the console's port is D0 and D1.
- **The stack check**: a recursion with no end, or an array too big for the stack, stops with `Stack overflow.`, as on the
  Pico. The methods that can call themselves check the stack, and those with 64 bytes of arrays or more (256 on the other
  chips), 128 bytes above the static fields; so do those that copy structs of 32 bytes or more, from 64 bytes of them on,
  and the methods that call them. A program with none of these has no check and is not a byte bigger. The 128
  bytes hold an interrupt and small calls, not the text of a `double`, which takes some 700: a recursion that prints one at
  each level still writes over the static fields before a check finds it out.
  One small gap is left with big structs: a method that copies them checks once its variables have their room on the stack,
  so when that room is not there, an interrupt in the few instructions before the check still writes below the stack, over
  static fields. The program stops with `Stack overflow.` all the same. An array has no such gap: its method asks for the
  room before it takes it.
- **How much stack a program has** before that: the RAM, less its static fields, less the 128 bytes. The line `chipsharp
  build` ends with has the first two. A program that keeps 256 readings in a `static readonly short[]` says

  ```
  flash 5.0 KB of 31.5 KB (16.0%), RAM 580 bytes of 2 KB (stack 512 bytes reserved)
  ```

  so its static fields and the runtime's take 580 of the 2048 bytes, and 2048 - 580 - 128 = 1340 are for the methods that
  run at one time, their arrays, variables and return addresses. In the simulator a `stackalloc` of 1327 bytes in a method
  of that program works, and one of 1328 stops with `Stack overflow.` The 512 bytes in the line are not the stack's size: they
  are what the static fields must leave, or the program does not build.

## How it works on an AVR

- **The code**: the `llvm` code generator writes the AVR's data layout (2-byte pointers, nothing aligned; C#'s `int`
  stays 32 bits, `long` and `double` 64), and keeps every constant in flash, none of it copied to the 2 KB of RAM: the
  literals, tables, spans of constant data, enum and date names. The AVR reads flash only with its own instruction
  (LPM), so an address of flash data has bit 15 set (0x8000 plus its flash address: RAM's addresses never have it); a
  read whose address the compiler cannot place tests the bit, the others read flash or RAM straight away. The runtime
  reads what the program hands it so too. The capability `"separateFlash": false` keeps constants as ordinary data
  instead, which start-up copies to RAM, as avr-gcc does without `PROGMEM`. The runtime's C takes C#'s `int`, `char`
  and `bool` as 32 bits (C's `int` has 16 on an AVR) and keeps its own text and tables in flash, `Math`'s tables
  (22 KB) too.
- **8-bit arithmetic**: an `int` takes four of the AVR's registers and four instructions for every addition, and C#
  makes nearly everything an `int`, loop counters and bytes on IL's stack included; so on the AVR ChipSharp does the
  arithmetic in 8 or 16 bits wherever it proves the values fit and the result is C#'s ([narrowing](../contributing/how-it-works.md#narrowing)). The
  samples' code takes 5% less flash, loops of counters and small numbers up to half less (ForLoops: 310 bytes instead
  of 588).
- **What LLVM 22 gets wrong on an AVR**, and is kept from: a copy of LLVM's own from flash (a loop over a table made
  into `memcpy`, which would read RAM), so `memcpy` and `memmove` are no builtins in the program; and a call that passes
  arguments on the stack from a function without a frame pointer, which sets the stack up through r31:r30 while it may
  hold a value, so such a function gets one (a byte of stack). LLVM itself is not changed. Each of these has a test on the
  Uno.
- **A large method stays a method of its own** when it has a loop (more than 100 of the compiler's instructions). LLVM would
  write the code of one called from one place into its caller, and many such methods would become one with hundreds of
  bytes of variables on the stack. That takes stack: a recursion that goes 59 calls deep in 917 bytes stopped at 24 so. It
  takes flash, up to 17% more in programs of large methods, as what is more than 63 bytes away takes five instructions to
  reach (the examples and samples would be 0.4% smaller). And it brings out the first of the faults below, twice as
  often in generated programs. LLVM's machine-sink pass is off (`-disable-machine-sink` in `targets/arch/avr.json`) for the
  last reason too.
- **Six faults of LLVM 22.1.8 that gave wrong numbers**, with no message, in programs built before ChipSharp 0.3.0 (build
  such a program again):
  - *A lost product.* The AVR leaves the result of a multiplication in the register r0, and LLVM may let it stay there until
    it is needed; but a variable more than 63 bytes into the method's stack is read through r0 too. A method with many
    variables or a struct on the stack, some 64 bytes of them, that multiplies small numbers could then go on with a wrong
    one (in 4 of 36 made-up methods with 20 to 34 `int`s, and in one of seven generated programs of large methods with
    loops). It shows only in the finished assembly, so `chipsharp build` reads the assembly of every file and puts such a
    place right with instructions that keep the product: 4 bytes, or 8 where the product itself is stored that far. A
    program without one, all the examples and samples, is the same to the byte. The first build takes some 1.5 seconds
    longer, one with the build cache 0.15.
    What cannot be put right that way (in 1 of 495 generated programs) is compiled without the part of LLVM that mostly
    does it, its register coalescer, and looked through again. The build says so in a note, as the file is then some 10 to
    20% bigger. `"lostProducts"` in `targets/arch/avr.json` turns this off (`"ignore"`, for the faults below too), to
    see whether a later LLVM still needs it: it does while a program prints right numbers without that and wrong ones with it.
  - *A carry the wrong way round.* The AVR adds numbers of 32 and 64 bits in parts, each with the carry of the one before. It
    has no instruction that adds a constant, so LLVM subtracts the constant's negative, and in the middle of an addition it
    then takes the borrow for the carry. Two forms of C# come to it. One keeps a single byte of a sum's upper part and adds a
    number whose upper bits LLVM knows, a `byte` or a `ushort` for one:

    ```csharp
    high[i] = (byte)((total + more) >> 16);   // more is a ushort: 2 too low whenever the lower half carried
    ```

    The other adds a number whose lower 16 bits are a constant and whose upper ones are not, which was always wrong, by 65536:

    ```csharp
    int mark = (high << 16) | 1488;
    int sum = (x * 31 + mark) * 31 ^ mark;    // mark is used again, or LLVM adds its two parts one after the other
    ```

    `long` and `ulong` have the same two forms further up. Not hit are numbers of 8 and 16 bits, a sum of two variables that
    is kept whole, and a variable with a constant. ChipSharp 0.2.0 has it, and every version before 0.3.0. It shows for
    certain in the finished assembly, so `chipsharp build` follows the carry through the assembly of every file and puts it
    right where it is wrong, for 2 to 8 bytes. A program without such a place is the same to the byte.
  - *A comparison that is always true.* To choose a number of 8 or 16 bits by a comparison of 64, LLVM compares the upper and
    the lower halves, and writes "more than c" as "at least c + 1" for each. For the largest number of 32 bits, c + 1 is the
    smallest, and what is never true becomes always true:

    ```csharp
    kinds[i] = (byte)(v > uint.MaxValue ? 1 : 2);   // v is a long: 1 for 5
    byte room = v > long.MaxValue - 5 ? none : some;
    ```

    It takes a `long` or a `ulong`, and a constant whose lower 32 bits are all ones, or with `>=` and `<` all zeros, or whose
    upper 32 bits are the largest number; LLVM makes such constants of `v + 5 < v` and of `checked` sums as well. An `if` that
    LLVM keeps as a branch is right. So are smaller numbers, but for `x < y ? -1 : x > y ? 1 : 0` with the largest number as
    y, `int.MaxValue` for an `int`, if LLVM learns only late that y is it: in a loop it has unrolled, whose first y is that
    number, it was 0 for -1. ChipSharp 0.2.0 has the fault, and every version before 0.3.0.
    LLVM prints the instructions it chooses, and there it shows for certain. `chipsharp build` asks for that print where the
    assembly may have one, takes the program in the form LLVM has optimized it to, and compiles it with the comparisons of
    that method written with 32-bit ones. A program without one is the same to the byte. Seven of the runtime's own files may
    have such a comparison or the shift below, though none does, so the first build takes some 1.3 seconds longer, and one
    with the build cache no longer.
  - *Twice the lower half of a number.* Where only the lower half of a number counts, LLVM takes the upper one for undefined.
    Shifted left, the lower half still puts its highest bit into the upper one:

    ```csharp
    int sum = x - ((high << 16) + (a & 0xFFFF) * 2);   // 65536 too much or too little, now and then
    ```

    LLVM makes room for that bit by adding a register to itself. An undefined register may be another one each time it is read,
    so it added two different ones, and the bit was lost. It takes a multiplication by 2, 4, 8 and so on, or a shift, of a
    part of an `int`, a `uint`, a `long` or a `ulong`, and what registers LLVM happens to choose. LLVM's print of its code
    marks such registers. `chipsharp build` asks for it where the assembly may have one, and writes the instruction it was to
    be, of the same size. Every version before 0.3.0 has it.
  - *An instruction the chip does not have.* The AVR's instructions with a constant take only the upper half of its 32
    registers. In a method with many variables LLVM may give one a register of the lower half, and then the instruction
    names another register, with no message: r21 for r5. One of 487 generated programs had such a line, where it did no harm;
    one that LLVM was told to compile otherwise printed wrong numbers. `chipsharp build` looks for it in the assembly and does
    the same with a register the instruction takes, for 6 bytes. What it cannot put right so stops the build, with a message
    that names the method.
  - *Big structs and many arguments.* When a call passes more than 63 bytes of arguments on the stack, LLVM puts single bytes
    in the wrong place, so a `Bytes128` or a `Gps` passed by value could arrive with wrong bytes. So on an AVR a struct of 32
    bytes or more is copied with `memcpy` and passed and returned by its address, as a copy of the caller's (a third of the
    flash it took), and a call with more than 63 bytes of arguments all the same passes them in one block of memory. What
    the program sees is C#'s: the method has a copy of its own.
- **Zig**: the clang inside Zig compiles the runtime's C and the program's LLVM IR with `-mcpu=atmega328p
  -mmcu=atmega328p` (both: `-mmcu` alone would be the generic avr2, without `mul`, `jmp` and `movw`), and its ld.lld
  links them with the target's linker script.

## Examples for the Uno

Built with `chipsharp build bin\Release\net10.0\<Name>.dll -t uno` in their folders, or flashed with
`chipsharp flash ... -t uno`; each has a README, the checklist for a real Uno (its wiring, the commands, what the board
does, the simulator's run), and all but `uno-led-keys` and `uno-apa102` a `diagram.json` for Wokwi. The first seven
ran on a real Uno; `uno-pwm-fade` and `uno-storage` have not been tried on one yet.

| Example | What it does | Uno |
|---|---|---|
| `uno-blink` | Blinks the LED "L" (D13) with a delay loop; in Wokwi, an LED on D13 and the GND beside it blinks with it | 1.2 KB, 17 bytes of RAM |
| `uno-timer-blink` | Blinks the LED "L" from the timer event (Timer1), while `Main` does nothing; the same circuit | 1.6 KB, 26 bytes of RAM |
| `uno-button` | A button between D2 and GND toggles the LED "L" through the pin event (INT0, falling edges); `Pin.Input(2, Pull.Up)` turns D2's pull-up on, so the button needs no resistor | 1.6 KB, 26 bytes of RAM |
| `uno-serial` | A count on the console (USART0, 115200 baud) every second, and what is typed into it sent straight back (`Uart.Available`, `ReadByte`, `WriteByte`); in Wokwi, the serial monitor under the Uno | 5.0 KB, 134 bytes of RAM |
| `uno-traffic-light` | The Pico traffic light with an LCD brought to the Uno, with no heap: one signal (A0, A1, A2) for two lanes, the turn's countdown on a 7-segment display (D3, D4, D7 to D11, `SevenSegment`), a 16x2 LCD on I2C (`Road 1   turn 8s`, `green         4s`), a button on D2 that cuts a green short, the LED "L" blinking from the timer event; over the serial port exactly what the Pico's traffic lights print, line for line | 13.0 KB, 136 bytes of RAM |
| `uno-lcd-clock` | The date and the time on a 16x2 LCD, once a second, from a DS1307 read at start-up (`Clock.Start(Ds1307.Read())`) or a date it sets a halted one to; `TryFormat` into a span for `Lcd.Line`; both on I2C (A4, A5) | 23.7 KB, 96 bytes of RAM |
| `uno-servo` | A servo on D9 follows a potentiometer on A0 (`Adc.Read`, then `Pwm.PulseMicroseconds` of 1 to 2 ms at 50 Hz), and each change of 5 degrees goes to the console | 10.1 KB, 98 bytes of RAM |
| `uno-pwm-fade` | An LED on D9 fades up and down, a second each way: `Pwm.Output(9, 1000)`, then `Pwm.PulseMicroseconds` 20 us longer or shorter every 20 ms (`examples/stm8-pwm-fade`'s fade); in Wokwi, an LED on D9 and the GND beside D13 | 6.9 KB, 48 bytes of RAM |
| `uno-storage` | Counts the start-ups in the EEPROM with `Settings.GetInt` and `SetInt` and says `boot 1`, `boot 2`, ... on the console; the Uno resets when the serial monitor opens, so each opening counts one; in the simulators, `--eeprom-file` keeps the EEPROM from one run to the next | 14.8 KB, 578 bytes of RAM |
| `uno-ws2812-ring` | A ring of 16 WS2812B LEDs on D6 (`Ws2812Pin`, the runtime's loop counted in cycles): a dot runs round it over a dim blue, a lap a second, red, then green, then white; in Wokwi, a `wokwi-led-ring` of 16 | 5.6 KB, 78 bytes of RAM |
| `uno-led-keys` | A TM1638 LED and key board (`Tm1638`, D2 to D4) counts its buttons' presses and lights its LEDs, and an HT16K33 4-digit backpack on I2C (`Ht16k33`) shows the time with a blinking colon; no `diagram.json` (Wokwi has neither part) | 11.4 KB, 74 bytes of RAM |
| `uno-apa102` | A rainbow turning round 16 APA102 (or SK9822) LEDs on the SPI bus (`Apa102`, D13 and D11, 4 MHz), dimmed with their own brightness; a button on D2 freezes it in white; no `diagram.json` (Wokwi has no APA102) | 8.7 KB, 68 bytes of RAM |

The circuits are wired directly (Wokwi needs no resistors; a real LED or segment needs one of 220 ohm), with no wire
across a part: the LEDs' and the display's commons on GND, the button between D2 and GND, the LCD in I2C mode and the
DS1307 on 5V, the servo and the knob on 5V. Where two parts' pins come in another order than the Uno's (an LCD's SDA
above its SCL, A4 to the left of A5), two wires cross each other. In the simulator they all run as the tests run them
(`node tools\avr-sim\run.mjs ...`, as each `Program.cs` says; `chipsim atmega328p ...` with the same options prints the
same): the traffic light with
`--input D2=low@2500ms --input D2=high@2700ms --i2c 0:39=lcd1602`, the clock with `--i2c 0:39=lcd1602
--i2c 0:104=ds1307`, the servo with `--adc A0=2.5V`.
