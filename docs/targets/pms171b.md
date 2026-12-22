# PMS171B

> **One-time programmable (OTP).** Each real write burns a chip: its program memory cannot be erased or written
> again. `chipsharp flash -t pms171b-bare` writes a new, blank chip each time; easypdkprog checks that the chip is
> blank first, so writing the same chip a second time fails. Run every program in chipsim first.

**Not yet tried on a real board.** The PMS171B runs in ChipSharp's simulator (chipsim) only. No PMS171B has been
written yet (December 2026).

See also: [PFS154](pfs154.md), the Padauk chip ChipSharp started with, and [PFS154 and STM8S103 (through C and
SDCC)](pfs154-stm8s103.md), what the Padauk chips share: the C code generator, SDCC, floats, limits and flashing.

## What the chip is

The PMS171B is a small one-time programmable Padauk chip with an 8-bit ADC (PMS171B datasheet V1.07, 2025-08-29):

- the PFS154's PDK14 core: 14-bit instruction words, one accumulator, one interrupt vector at word 0x10;
- 1.5K words (1536) of OTP program memory. A program has 1512 of them: word 0 and the last 24 (0x5E8-0x5FF) are the
  system's (datasheet 5.1, Table 1);
- 96 bytes of RAM; the target keeps 48 of them for the stack, as the PFS154's does, so a program's variables have 48;
- the timers T16, TM2 and TM3 (TM2 and TM3 with PWM), a comparator, an 8-bit ADC with up to 11 channels; no PWM
  generators (PWMG) and no UART;
- the internal oscillator (IHRC) at 16 MHz, trimmed by easypdkprog when it writes the program;
- the slow oscillator (ILRC) about 56 kHz at 5 V (datasheet 4.1). Free-PDK's header says 50 kHz; ChipSharp takes the
  datasheet's. Only chipsim and these pages use it.

What differs from the PFS154, for ChipSharp:

- **Three registers moved.** MISC is at 0x17, where the PFS154 has TM2S; TM2S is at 0x1e; TM3B is at 0x3f, and 0x35
  (the PFS154's TM3B) is MISCLVR, the level of the low voltage reset. The runtime takes every address from the chip's
  target file, so its timer event and PWM write TM2S and TM3B where they are, and never MISC or MISCLVR.
- **The code options (ROP, 0x3a).** They choose PB5 or PA0 for the first pin interrupt, PA4 or PB0 for the second, PB0
  or PB2 for TM2's first output, 16 or 32 MHz for TM2's and TM3's IHRC clock, and more. The start-up writes 0 there,
  so the chip works as the PFS154 does: PA0 and PB0 interrupt, TM2 drives PB2, the timers count 16 MHz.
- **No factory trim of the IHRC.** The start-up does not call word 0x7ED as the PFS154's does: easypdkprog's
  calibration alone trims the IHRC. The chip's target file has no `"factoryIhrcTrim"`.
- **PB0 is open drain, with no pull-high** (datasheet 3; 6.17: PBPH's bit 0 is reserved). `Pin.Write(8, true)` lets
  PB0 float instead of driving it high (it needs a resistor to VDD), and `Pin.Input(8, Pull.Up)` gives no pull-up.
  PB0 still works as an input and for the pin event. chipsim models this.
- **Pull-lows on PB3 and PB6** (PBPL, 0x38). ChipSharp does not use them yet: `Pull.Down` is refused.
- **The ADC** is not used by ChipSharp yet: `chipsharp check` refuses `Adc`.
- **`"memory": { "program": { "otp": true } }`** in `targets/chip/pms171b.json` says the program memory is one-time
  programmable.

## Packages and pins

Pins are numbered port * 8 + bit: PA0 is 0, PA3-PA7 are 3-7, PB0-PB7 are 8-15. PA1 and PA2 do not exist. PA5 is an
input or an open-drain output (it is also the reset pin), and so is PB0.

| Package | Pins 1 to n (datasheet 3) |
|---|---|
| SOP16 (S16) | PB4, PB5, PB6, PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0, PB1, PB2, PB3 |
| SOP14 (S14) | PB5, PB6, PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0, PB1, PB2 |
| MSOP10 (M10) | PB7, VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND, PB0 |
| SOP8 (S08) | VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND |
| SOP8 (S08B) | VDD, PB6, PA6, PA5, PA3, PA4, PA0, GND |
| SOT23-6 (U06) | PA4, GND, PA6, PA5, VDD, PA3 |

The 16-pin package has all 14 pins. In the Easy PDK programmer's DIP-16 socket, an S16 goes in through an
SOP16-to-DIP16 adapter: its pins 5-12 are the socket's.

## What ChipSharp does on it

| What | On the PMS171B |
|---|---|
| Pins | `Pin.Output`, `Input`, `Write`, `Read`, `Toggle`, `Low`, `Release`; `Pull.Up` (PAPH, PBPH; not on PB0). No `Pull.Down` |
| Delays, clock | T16 counts microseconds: the delays, `Stopwatch`, `Environment.TickCount64`, `DateTime.UtcNow` |
| Timer event | `Timing.Every...` and `After...` on TM2 |
| Pin event | PA0 and PB0 (`Pin.Watch`, `WatchRising`, `WatchFalling`) |
| PWM | Two outputs at once: TM3 on PB5, PB6 or PB7; TM2 on PA3, PB2 or PB4 while the timer event is off |
| Registers | The I/O space, 0x00 to 0x3f |
| Console | `Console.Write` and `WriteLine` sent bit by bit on PA7 (see [The console](#the-console)) |
| Not there | No UART, no `Console.Read`, no ADC yet, no heap, no `double`, no `Pin.PulseIn` |

## Build, simulate and flash

The board is `pms171b-bare`: the chip on its own, at 2 MHz (the IHRC / 8), an LED on PA4. Five of the Padauk examples
(`examples/padauk-*`) build for the PMS171B; the traffic light does not fit. `pms171b-bare-8mhz` is the same at 8 MHz
([At 8 MHz](#at-8-mhz)).

```powershell
cd examples\padauk-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pms171b-bare      # chipsharp-output\pms171b-bare\PadaukBlink.hex
chipsim pms171b chipsharp-output\pms171b-bare\PadaukBlink.hex --ms 1600  # PA4 changes every 500 ms
chipsharp flash bin\Release\net10.0\PadaukBlink.dll -t pms171b-bare      # BURNS A CHIP: it cannot be written again
```

```
program 266 words of 1512 words (17.6%), RAM 9 bytes of 96 bytes (stack 48 bytes reserved)
```

- **Build.** `chipsharp build -t pms171b-bare` refuses a program of more than 1512 words, or whose variables and the
  48 bytes of stack need more than 96 bytes of RAM, and says how much it needs.
- **In the simulator.** `chipsim pms171b` runs the image with the chip's own addresses: the pins (PB0 open drain),
  T16, TM2, TM3, the interrupts, the watchdog. ROP is simulated at 0 only: a program that writes anything else there
  stops with a message. Its ILRC runs at 56 kHz.
- **On a chip.** `chipsharp flash -t pms171b-bare` runs easypdkprog with `-n PMS171B`, then the IHRC calibration. One
  write a chip.

## The console

`Console.Write` and `Console.WriteLine` work on the PMS171B: text, chars, ints, uints and bools, as .NET writes them
(UTF-8, lines ending with "\r\n"). The chip has no UART, so the runtime sends each byte bit by bit on **PA7**
(`src/ChipSharp.Runtime.Padauk/padauk_console.s`):

- 8N1, at the board's speed: 57600 baud on `pms171b-bare` (2 MHz: 35 cycles a bit, 57143 baud, 0.8% slow) and 115200 on
  `pms171b-bare-8mhz` (8 MHz: 69 cycles, 115942 baud, 0.6% fast). The board's file says which (`"consoleTx"`). 115200 at
  2 MHz would be 17 cycles, 2.1% fast: too far for a USB-UART adapter beside the oscillator's own error.
- Interrupts are off while a byte goes out: a timer or pin event waits for it, at most 174 us at 57600 baud, 87 us at
  115200.
- Before the first byte the console sends a `U` (85, bits 01010101) by itself, the line idle (high) for 16 bits before and after it.
  easypdkprog's run mode times it to find the speed and shows what comes after it. The program does not need to know.
- PA7 is the console's from the first write on: a program that writes to the console uses PA7 for nothing else. The
  PMS171B has PA7 on its SOP16 and DIP16 (pin 6), SOP14 (pin 5), MSOP10 (pin 3) and SOP8 (pin 2); not its S08B or
  SOT23-6 (PMS171B datasheet V1.07).
- What it costs: about 225 words and 12 bytes of RAM for text (`examples/padauk-hello` takes 421 words, a delay loop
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
  socket's pin 6, the line to the programmer's UART. After `chipsharp flash`, `easypdkprog -p COM6 -n PMS171B start`
  shows `Connected @115200 baud` (57600 at 2 MHz) and the lines. Esc stops it.
- **With a USB-UART adapter.** Its RX to PA7, its GND to the chip's GND, a terminal at the board's speed.
- **In chipsim.** `chipsim pms171b chipsharp-output\pms171b-bare-8mhz\PadaukHello.hex --console PA7 --ms 1600` prints
  the speed it measured from the `U`, then each line as `CONSOLE: ...`.

## At 8 MHz

`pms171b-bare-8mhz` is `pms171b-bare` with the system clock at 8 MHz: the IHRC / 2 (CLKMD 0x34, datasheet 5.4.3, Table
3). easypdkprog trims the IHRC for it when it writes the program (`* IHRC SYSCLK=8000000Hz @ 5.00V`), as it trims
free-pdk's examples, which run at 8 MHz.

- The PMS171B needs **VDD 3.0 V or more** at 8 MHz (1.8 V at 2 MHz: datasheet 4.1).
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

## Examples on the PMS171B

The Padauk examples (`examples/padauk-*`), one set of C# for every Padauk chip. Measured with `chipsharp build ...
-t pms171b-bare --no-cache` (December 2026). Each takes as many words as on the PFS154: two less for the trim's call,
two more for the code options' write.

| Example | Words (of 1512) | RAM (of 96 bytes, 48 kept for the stack) | Needs |
|---|---|---|---|
| `padauk-blink` | 266 | 9 bytes | PA4: every package |
| `padauk-button` | 425 | 12 bytes | PA0 and PA4: S08 or larger |
| `padauk-timer-blink` | 602 | 23 bytes | PA4: every package |
| `padauk-pwm-fade` | 868 | 47 bytes | PA3 (TM2's PWM): every package |
| `padauk-traffic-light` | 1423 | does not fit: 72 bytes + 48 = 120, 24 bytes too many | PA0, PA3, PA4, PA6, PA7, PB1-PB7 |
| `padauk-hello` (`-t pms171b-bare-8mhz`) | 421 | 21 bytes | PA7: S08 or larger (not the S08B) |

The fade fits with 1 byte to spare: it keeps one variable for both of its loops, which saves 6 bytes of RAM. The five
that fit run in chipsim; none has been tried on a real PMS171B. None of them uses PB0, the open-drain pin.
