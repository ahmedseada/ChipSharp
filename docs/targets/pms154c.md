# PMS154C

> **One-time programmable (OTP).** Each real write burns a chip: its program memory cannot be erased or written
> again. `chipsharp flash -t pms154c-bare` writes a new, blank chip each time; easypdkprog checks that the chip is
> blank first, so writing the same chip a second time fails. Run every program in chipsim first.

**Not yet tried on a real board.** The PMS154C runs in ChipSharp's simulator (chipsim) only. No PMS154C has been
written yet (December 2026).

See also: [PFS154](pfs154.md), the same chip with flash memory, and [PFS154 and STM8S103 (through C and
SDCC)](pfs154-stm8s103.md), what the Padauk chips share: the C code generator, SDCC, floats, limits and flashing.

## What the chip is

The PMS154C is Padauk's one-time programmable twin of the PFS154 (PMS154C datasheet V1.07, 2024-09-10):

- the same PDK14 core: 14-bit instruction words, one accumulator, one interrupt vector at word 0x10;
- the same I/O registers at the same addresses, the same timers (T16, TM2, TM3), the same pins;
- 2K words of OTP program memory. A program has 2024 of them: word 0 and the last 24 (0x7E8-0x7FF) are the
  system's (datasheet 5.1, Table 1);
- 128 bytes of RAM; the target keeps 48 of them for the stack, as the PFS154's does;
- the internal oscillator (IHRC) at 16 MHz, trimmed by easypdkprog when it writes the program;
- the slow oscillator (ILRC) about 63 kHz at 3 V (datasheet 4.1). Free-PDK's header says 70 kHz; ChipSharp takes the
  datasheet's. Only chipsim and these pages use it.

What differs from the PFS154, for ChipSharp:

- **No factory trim of the IHRC.** The PFS154's start-up calls the factory's trim at word 0x7ED first. The PMS154C has
  none, so its start-up skips the call (two words less): easypdkprog's calibration alone trims the IHRC. The chip's
  target file has no `"factoryIhrcTrim"`.
- **Word 0 is the system's.** SDCC's start-up puts a `nop` there and starts at word 1, as on every Padauk chip;
  easypdkprog does not write word 0 of a PMS154C.
- **`"memory": { "program": { "otp": true } }`** in `targets/chip/pms154c.json` says the program memory is one-time
  programmable.

## Packages and pins

Pins are numbered port * 8 + bit: PA0 is 0, PA3-PA7 are 3-7, PB0-PB7 are 8-15. PA1 and PA2 do not exist. PA5 is an
input or an open-drain output (it is also the reset pin).

| Package | Pins 1 to n (datasheet 3) |
|---|---|
| SOP16, DIP16 (S16, D16) | PB4, PB5, PB6, PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0, PB1, PB2, PB3 |
| SOP14 (S14) | PB5, PB6, PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0, PB1, PB2 |
| MSOP10 (M10) | PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0 |
| SOP8 (S08) | VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND |
| SOT23-6 (U06) | PA4, GND, PA6, PA5, VDD, PA3 (not the PFS154's U06 order) |

The 16-pin package has all 14 pins. In the Easy PDK programmer's DIP-16 socket, an S16 goes in through an
SOP16-to-DIP16 adapter: its pins 5-12 are the socket's.

## What ChipSharp does on it

The same as on the PFS154, with the same runtime (`padauk`) and the same numbers:

| What | On the PMS154C |
|---|---|
| Pins | `Pin.Output`, `Input`, `Write`, `Read`, `Toggle`, `Low`, `Release`; `Pull.Up` (PAPH, PBPH). No `Pull.Down` |
| Delays, clock | T16 counts microseconds: the delays, `Stopwatch`, `Environment.TickCount64`, `DateTime.UtcNow` |
| Timer event | `Timing.Every...` and `After...` on TM2 |
| Pin event | PA0 and PB0 (`Pin.Watch`, `WatchRising`, `WatchFalling`) |
| PWM | Two outputs at once: TM3 on PB5, PB6 or PB7; TM2 on PA3, PB2 or PB4 while the timer event is off |
| Registers | The I/O space, 0x00 to 0x3f |
| Console | `Console.Write` and `WriteLine` sent bit by bit on PA7 (see [The console](#the-console)) |
| Not there | No UART, no `Console.Read`, no ADC, no heap, no `double`, no `Pin.PulseIn` |

## Build, simulate and flash

The board is `pms154c-bare`: the chip on its own, at 2 MHz (the IHRC / 8), an LED on PA4. The Padauk examples
(`examples/padauk-*`) build for the PMS154C as they are. `pms154c-bare-8mhz` is the same at 8 MHz ([At 8
MHz](#at-8-mhz)).

```powershell
cd examples\padauk-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pms154c-bare      # chipsharp-output\pms154c-bare\PadaukBlink.hex
chipsim pms154c chipsharp-output\pms154c-bare\PadaukBlink.hex --ms 1600  # PA4 changes every 500 ms
chipsharp flash bin\Release\net10.0\PadaukBlink.dll -t pms154c-bare      # BURNS A CHIP: it cannot be written again
```

```
program 264 words of 2024 words (13.0%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved)
```

- **Build.** `chipsharp build -t pms154c-bare` refuses a program of more than 2024 words, and says how many it needs.
- **In the simulator.** `chipsim pms154c` runs the image as the PFS154's chipsim does: the pins, T16, TM2, TM3, the
  interrupts, the watchdog. Its ILRC runs at 63 kHz.
- **On a chip.** `chipsharp flash -t pms154c-bare` runs easypdkprog with `-n PMS154C` (easypdkprog 1.3 has it as a
  name of its PMS154B), then the IHRC calibration. One write a chip.

## The console

`Console.Write` and `Console.WriteLine` work on the PMS154C: text, chars, ints, uints and bools, as .NET writes them
(UTF-8, lines ending with "\r\n"). The chip has no UART, so the runtime sends each byte bit by bit on **PA7**
(`src/ChipSharp.Runtime.Padauk/padauk_console.s`):

- 8N1, at the board's speed: 57600 baud on `pms154c-bare` (2 MHz: 35 cycles a bit, 57143 baud, 0.8% slow) and 115200 on
  `pms154c-bare-8mhz` (8 MHz: 69 cycles, 115942 baud, 0.6% fast). The board's file says which (`"consoleTx"`). 115200 at
  2 MHz would be 17 cycles, 2.1% fast: too far for a USB-UART adapter beside the oscillator's own error.
- Interrupts are off while a byte goes out: a timer or pin event waits for it, at most 174 us at 57600 baud, 87 us at
  115200.
- Before the first byte the console sends a `U` (85, bits 01010101) by itself, the line idle (high) for 16 bits before and after it.
  easypdkprog's run mode times it to find the speed and shows what comes after it. The program does not need to know.
- PA7 is the console's from the first write on: a program that writes to the console uses PA7 for nothing else. The
  PMS154C has PA7 on its SOP16 and DIP16 (pin 6), SOP14 (pin 5), MSOP10 (pin 3) and SOP8 (pin 2); not its SOT23-6
  (PMS154C datasheet V1.07).
- What it costs: about 225 words and 12 bytes of RAM for text (`examples/padauk-hello` takes 419 words, a delay loop
  alone about 170); ints and uints about 100 words and 4 bytes more; bools 25 words and 4 bytes. A program that never
  writes to the console takes none of it.
- Not there: `Console.Read` (no input: `chipsharp check` says so); a `long`, a `ulong`, a `float` and a number's hex
  digits (`$"{x:X}"`), whose C takes more RAM or program memory than the chip has: the build stops at the link and names
  the function it did not find. A failure still says nothing (the failure stop): each message would take a word of
  program memory for each of its characters.
- `ConsolePort` sends raw bytes on PA7, with no `U` first; `Read` finds nothing. Its `WriteByte` fits; its spans of more
  bytes take about 170 bytes of RAM as the `c` code generator writes them.
- Writing from an `[Interrupt]` method while `Main` writes too can mix the two texts: write from one of the two.

To see the text:

- **In the programmer.** In the Easy PDK programmer's socket (an SOP16 through an SOP16-to-DIP16 adapter) PA7 is the
  socket's pin 6, the line to the programmer's UART. After `chipsharp flash`, `easypdkprog -p COM6 -n PMS154C start`
  shows `Connected @115200 baud` (57600 at 2 MHz) and the lines. Esc stops it.
- **With a USB-UART adapter.** Its RX to PA7, its GND to the chip's GND, a terminal at the board's speed.
- **In chipsim.** `chipsim pms154c chipsharp-output\pms154c-bare-8mhz\PadaukHello.hex --console PA7 --ms 1600` prints
  the speed it measured from the `U`, then each line as `CONSOLE: ...`.

## At 8 MHz

`pms154c-bare-8mhz` is `pms154c-bare` with the system clock at 8 MHz: the IHRC / 2 (CLKMD 0x34, datasheet 5.4.3, Table
3). easypdkprog trims the IHRC for it when it writes the program (`* IHRC SYSCLK=8000000Hz @ 5.00V`), as it trims
free-pdk's examples, which run at 8 MHz.

- The PMS154C needs **VDD 3.5 V or more** at 8 MHz (1.8 V at 2 MHz: datasheet 4.1).
- The same at either clock: the delays, the clock, the timer event and the pin event. They count T16 and TM2 on the
  IHRC, whatever the system clock.
- Four times as fast: every instruction, so the program and the runtime, and the time an interrupt waits.
- The console: 115200 baud.
- PWM: a frequency asked for comes out as near or nearer; the timers' settings on the system clock change. 1000 Hz is
  1008 Hz at both clocks, but in 256 steps of 3.9 us at 8 MHz (its longest pulse 255 steps), not 64 of 15.5 us. The
  lowest frequency is about 15 Hz (4 Hz at 2 MHz); less comes out as that. The highest stays 250 kHz.
- The examples take the same words and RAM at 8 MHz (`padauk-hello` 2 words less: its console's wait).
- The calibration stays at 5.0 V. free-pdk's examples calibrate at 4.0 V; PdkSharp's README says 4.0 V is the fix if a
  chip in its socket does not see PA4 high at 5 V.

## Examples on the PMS154C

The Padauk examples (`examples/padauk-*`), one set of C# for every Padauk chip. Measured with `chipsharp build ...
-t pms154c-bare --no-cache` (December 2026). Each is 2 words smaller than on the PFS154 (no trim call); the RAM is the
same.

| Example | Words (of 2024) | RAM (of 128 bytes, 48 kept for the stack) | Needs |
|---|---|---|---|
| `padauk-blink` | 264 | 9 bytes | PA4: every package |
| `padauk-button` | 423 | 12 bytes | PA0 and PA4: S08 or larger |
| `padauk-timer-blink` | 600 | 23 bytes | PA4: every package |
| `padauk-pwm-fade` | 866 | 47 bytes | PA3 (TM2's PWM): every package |
| `padauk-traffic-light` | 1421 | 72 bytes | PA0, PA3, PA4, PA6, PA7, PB1-PB7: S16 or D16 |
| `padauk-hello` (`-t pms154c-bare-8mhz`) | 419 | 21 bytes | PA7: S08 or larger |

All six run in chipsim; none has been tried on a real PMS154C.
