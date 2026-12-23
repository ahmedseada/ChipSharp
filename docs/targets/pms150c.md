# PMS150C

> **One-time programmable (OTP).** Each real write burns a chip: its program memory cannot be erased or written
> again. `chipsharp flash -t pms150c-bare` writes a new, blank chip each time; it runs the program in chipsim first,
> and easypdkprog checks that the chip is blank, so writing the same chip a second time fails. Run every program in
> chipsim first.

**Not yet tried on a real board.** The PMS150C runs in ChipSharp's simulator (chipsim) only. No PMS150C has been
written yet (December 2026).

See also: [Padauk cores](padauk-cores.md) (what the runtime does on the PDK13), [PFS154](pfs154.md) (the runtime every
Padauk chip shares, and the examples) and [PFS154 and STM8S103 (through C and SDCC)](pfs154-stm8s103.md) (the C code
generator, SDCC, the limits).

## What the chip is

The PMS150C is the smallest Padauk chip ChipSharp builds for, and the cheapest (about 5 cents at LCSC in December
2026). Sources: the
PMS150C datasheet V1.13 (2026-04-24), free-pdk's `pms150c.h` (pdk-includes) for the registers the datasheet leaves out,
and easypdkprog 1.3's chip table (`fpdkicdata.c`).

| | PMS150C (`pms150c-bare`) |
|---|---|
| Core | PDK13: 13-bit instruction words, 79 instructions, one interrupt vector (word 0x10); no `cneqsn`, no `swapc` |
| Program memory | 1K words of OTP; a program may use 1008 of them (the last 16, 0x3F0-0x3FF, are the system's: the bandgap's trim, the fuse) |
| RAM | 64 bytes; the target keeps 36 of them for the stack (the PDK14 chips keep 48) |
| Clock | the internal oscillator (IHRC, 16 MHz) / 8 = 2 MHz; easypdkprog trims it when it writes the chip. The slow one (ILRC) about 59 kHz |
| Pins | 6: PA0, PA3-PA7. No port B. Pull-highs on every pin, no pull-lows. PA5 is an input or an open-drain output (it is also the reset pin) |
| Timers | T16 (16-bit) and TM2 (8-bit, with PWM on PA3 or PA4). No TM3 |
| Also | a comparator. No ADC, no UART, no code options register (ROP), no factory trim of the IHRC |
| Packages | SOT23-6 (U06), SOP8 (S08), DIP8 (D08) |

What differs from the PDK14 chips, for ChipSharp (all of it data in `targets/chip/pms150c.json` and
`chips/pms150c.json`):

- **The PDK13 core.** The runtime's assembly takes the core's form ([Padauk cores](padauk-cores.md)): `ceqsn` and a
  jump for each `cneqsn`, the console's bit put on PA7 by two skips instead of `swapc`. Its 32 I/O registers are at
  0x00-0x1f; `Registers.Read` and `Write` reach those.
- **No port B.** The runtime leaves port B's code out, so the pin functions are smaller (a blink is 247 words, 19
  fewer than on the PFS154). `chipsharp check` refuses a constant pin the chip does not have, 1, 2 or 8 and up: `the
  target 'pms150c-bare' has no pin 8. Its chip has pins 0 (PA0) and 3 to 7 (PA3 to PA7).`
- **One pin with an interrupt** (PA0) and **one PWM output** (TM2's, on PA3 or PA4). `chipsharp check` refuses
  `Pin.Watch` on another pin and PWM on another pin, as their messages say.
- **No clock for `DateTime` and `Stopwatch`** (`"clock": false`): their code and the date's tables do not fit 1K words,
  so `chipsharp check` refuses them. The delays and the timer event work as on the other chips.
- **36 bytes for the stack, not 48.** With 48 a program would have 16 bytes for its variables, too few for the timer
  event. The examples that fit were measured in chipsim with `--stack` (below): the deepest is the timer blink, 38 bytes
  at worst, which leaves 2 of the 64.
- **PADIER's bits 2-1 stay 0** (datasheet 6.9: "keep 00"): the start-up writes 0xf9, not 0xff (`"padauk": { "padier"
  }`).
- **No factory trim, no code options.** The start-up sets the clock and has easypdkprog's calibration marker, nothing
  more: easypdkprog's calibration alone trims the IHRC.
- **`"memory": { "program": { "otp": true } }`** says the program memory is one-time programmable.

## Packages and pins

Pins are numbered port * 8 + bit: PA0 is 0, PA3-PA7 are 3-7. PA1 and PA2 do not exist, nor does port B.

| Package | Pins 1 to n (datasheet 3, the pin figure) |
|---|---|
| SOP8 (S08), DIP8 (D08) | VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND |
| SOT23-6 (U06) | PA4, GND, PA6, PA5, VDD, PA3 |

| Number | Pin | Besides `Pin` (input, output) |
|---|---|---|
| 0 | PA0 | the pin event; not in the SOT23-6 |
| 3 | PA3 | PWM (TM2's output 2); a programming line (the clock) |
| 4 | PA4 | PWM (TM2's output 3); the board's LED (`pms150c-bare`) |
| 5 | PA5 | an input or an open-drain output; the reset pin when CLKMD bit 0 is 1 (the runtime leaves it 0); the programming voltage |
| 6 | PA6 | a programming line (the data) |
| 7 | PA7 | the console; not in the SOT23-6 |

## Wiring it to the programmer

easypdkprog writes the chip through five lines: PA3 (the clock), PA6 (the data), PA5 (the programming voltage), VDD and
GND (datasheet 9.1.8), and PA4 for the chip's answers and the calibration. The Easy PDK programmer's socket, and
the owner's PdkSharp's DIP-16 socket, has them on its pins 5 to 12 as the PFS154's 16-pin package has them: 5 VDD,
6 PA7, 7 PA6, 8 PA5, 9 PA3, 10 PA4, 11 PA0, 12 GND.

- **SOP8 or DIP8.** Their eight pins are those eight, in that order: the DIP8 goes straight into the socket with its pin
  1 at the socket's pin 5, the SOP8 through an SOP8-to-DIP8 clamshell the same way. Nothing else to wire.
- **SOT23-6.** On a SOT23-6-to-DIP adapter, six wires: chip pin 5 (VDD) to the socket's pin 5, 3 (PA6) to 7, 4 (PA5) to
  8, 6 (PA3) to 9, 1 (PA4) to 10, 2 (GND) to 12. It has no PA0 and no PA7: no button, no console.

The programmer raises VDD to 5.8 V and PA5 to 10.5 V to write it (easypdkprog 1.3, `fpdkicdata.c`): nothing else on
those lines while the chip is in the socket.

## What ChipSharp does on it

| What | On the PMS150C |
|---|---|
| Pins | `Pin.Output`, `Input`, `Write`, `Read`, `Toggle`, `Low`, `Release` on PA0 and PA3-PA7; `Pull.Up` (PAPH). No `Pull.Down` |
| Delays | T16 counts microseconds: `Timing.DelayMilliseconds`, `DelayMicroseconds`. No `Stopwatch`, `Environment.TickCount64` or `DateTime` (`"clock": false`) |
| Timer event | `Timing.Every...` and `After...` on TM2 |
| Pin event | PA0 (`Pin.Watch`, `WatchRising`, `WatchFalling`) |
| PWM | One output: TM2 on PA3 or PA4, while the timer event is off |
| Registers | The I/O space, 0x00 to 0x1f |
| Console | `Console.Write` and `WriteLine` sent bit by bit on PA7 (see [The console](#the-console)) |
| Not there | No UART, no `Console.Read`, no ADC, no heap, no `double`, no `Pin.PulseIn` |

## Two back ends

A Padauk program is built one of two ways ([the contracts](../contributing/padauk-backend.md)):

- **own**: ChipSharp's own code generator, assembler and linker. No SDCC.
- **sdcc**: through ChipSharp's C code generator and SDCC, as before.

The PMS150C is one-time programmable, so it keeps **SDCC** as its default: a part written once cannot be written again,
and the own back end has not yet run on a real chip. Build with the own back end by asking for it, `chipsharp build ...
-t pms150c-bare --backend own`, or in a board file of your own (`"padauk": { "backend": "own" }`). `chipsharp flash`
runs either image in chipsim for a second before it writes the chip, as before.

```
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pms150c-bare
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pms150c-bare --backend own
```

What each takes. In each cell, the program memory, then the variables' RAM. The stack comes on top of the variables:
with own, the build's bound (24 to 46 bytes for these examples); with SDCC, the room `link.stack` keeps (36 bytes on
the PDK13, 48 on the PDK14 and PDK15). The table was measured on 2026-12-23; the bold column is the PFS154's and the
PFS173's default.

| Example | PMS150C own | PMS150C SDCC | PFS154 own | PFS154 SDCC | PFS173 own | PFS173 SDCC |
|---|---|---|---|---|---|---|
| `padauk-blink` | 212 words, 9 B | 247 words, 9 B | **232 words, 9 B** | 266 words, 9 B | **242 words, 9 B** | 276 words, 9 B |
| `padauk-button` | 323 words, 12 B | 362 words, 12 B | **387 words, 12 B** | 425 words, 12 B | **397 words, 12 B** | 435 words, 12 B |
| `padauk-hello` (2 MHz) | 401 words, 21 B | 434 words, 21 B | **391 words, 21 B** | 423 words, 21 B | **393 words, 21 B** | 425 words, 21 B |
| `padauk-pwm-fade` | 701 words, 29 B | does not fit (RAM) | **786 words, 31 B** | 868 words, 47 B | **788 words, 31 B** | 870 words, 47 B |
| `padauk-timer-blink` | does not fit (RAM, 2 B over) | 585 words, 23 B | **566 words, 23 B** | 602 words, 23 B | **576 words, 23 B** | 612 words, 23 B |
| `padauk-traffic-light` | does not fit (1223 words) | does not fit (1364 words) | **1285 words, 51 B** | 1423 words, 72 B | **1295 words, 51 B** | 1433 words, 72 B |

**Where own does better:**

- **RAM:** its functions share their cells when they can never run at the same time. With SDCC, each function keeps
  its own cells.
- **Program memory:** values are only as wide as they need to be (a pin is 1 byte, not 4), and the arithmetic helpers
  are its own. The program memory is 8 to 13% smaller.
- **Fit:** `padauk-pwm-fade` fits the PMS150C with own, and not with SDCC.
- **The shared samples** (`samples/*.cs`):
  - on the PFS154, own builds 10 and SDCC 6;
  - on the PFS173, own builds 13 and SDCC 11;
  - every one own builds prints exactly what .NET prints, in chipsim (`PadaukBackendParityTests`).

**What own does not build yet:**

- **Recursion and floats.** `chipsharp check` says so, naming `--backend sdcc`, which builds both. Fibonacci and
  FactorialLong are recursive, so only SDCC builds them.
- **`padauk-timer-blink` on the PMS150C.** It needs its 23 bytes of variables and its stack's bound of 42 bytes:
  66 bytes, 2 more than the chip has. SDCC's build fits there only because it keeps 36 bytes for the stack. chipsim saw
  this program go 36 bytes deep at worst, so that leaves no margin, and SDCC's build relies on its stack check that
  runs.

**The stack: proven with own, checked as it runs with SDCC.**

- **With own,** no program recurses, so the stack holds only return addresses and what the interrupt saves. The build
  finds its deepest point from the program's words and checks that the variables leave room for it: a program that
  could overflow does not build.
- **In chipsim,** every example's worst case stays within that bound, and equals it where an interrupt came
  (`padauk-button` 38 of 38, `padauk-traffic-light` 46 of 46).
- **The SDCC route keeps its run-time check** of a recursive function's stack, as before.

## Build, simulate and flash

The board is `pms150c-bare`: the chip on its own, at 2 MHz (the IHRC / 8), an LED on PA4. `pms150c-bare-8mhz` is the
same at 8 MHz ([At 8 MHz](#at-8-mhz)).

```powershell
cd examples\padauk-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pms150c-bare      # chipsharp-output\pms150c-bare\PadaukBlink.hex
chipsim pms150c chipsharp-output\pms150c-bare\PadaukBlink.hex --ms 1600  # PA4 changes every 500 ms
chipsharp flash bin\Release\net10.0\PadaukBlink.dll -t pms150c-bare      # BURNS A CHIP: it cannot be written again
```

```
program 247 words of 1008 words (24.5%), RAM 9 bytes of 64 bytes (stack 36 bytes reserved)
```

- **Build.** `chipsharp build -t pms150c-bare` refuses a program of more than 1008 words, or whose variables and the
  36 bytes of stack need more than 64 bytes of RAM, and says how much it needs.
- **In the simulator.** `chipsim pms150c` runs the image with the chip's own addresses and its PDK13 core: the pins (PA5
  open drain, no port B), T16, TM2, the interrupts, the watchdog. Its ILRC runs at 59 kHz. `--stack` says how deep the
  stack went ([The stack](#the-stack)).
- **On a chip.** `chipsharp flash -t pms150c-bare` first runs the program in chipsim for one second (it must not stop
  with a failure, a stack past the end of RAM or anything the simulator refuses), then easypdkprog with `-n PMS150C`
  reads the chip: a blank one is written and its IHRC calibrated; one that holds this program, calibrated, is left as it
  is; any other is refused. One write a chip ([the chipsharp command](../tools/chipsharp-command.md), "One-time
  programmable chips").

## The stack

64 bytes hold the variables and the stack together, and the stack grows up from the end of the variables. The target
keeps 36 bytes for it, a measured figure: in chipsim with `--stack`, each example that fits, with its deepest paths
driven (the button pressed, the timer event coming while a pin is written):

| Example | Variables | Stack (deepest, worst with the interrupt) | Left of the 64 bytes |
|---|---|---|---|
| `padauk-blink` | 9 bytes | 18 | 36 |
| `padauk-button` | 12 bytes | 28, 40 at worst | 12 at worst |
| `padauk-timer-blink` | 23 bytes | 30, 38 at worst | 2 at worst |
| `padauk-hello` | 21 bytes | 24 | 18 |

```
chipsim pms150c chipsharp-output\pms150c-bare\PadaukTimerBlink.hex --ms 3000 --stack
[  3000.001 ms] stack: 30 bytes at its deepest (SP 0x18 to 0x36), 38 at worst (20 for the interrupt on 0x2a, the deepest
with interrupts on), 2 of 64 bytes of RAM left at worst; 145 interrupts
```

36 is a heuristic for a new program: a program whose stack goes deeper than its variables leave runs on with its stack
in thin air on the chip, and chipsim stops it ("the stack has grown past the end of RAM"), which is why `chipsharp
flash`
runs it there first. Keep the timer event's handler and the calls under it short, and measure with `--stack`.

## The console

`Console.Write` and `Console.WriteLine` work on the PMS150C as on the other Padauk chips
([PMS171B](pms171b.md#the-console)
says more): text, chars, ints, uints and bools, 8N1 on **PA7**, 57600 baud on `pms150c-bare` and 115200 on
`pms150c-bare-8mhz`, a `U` first for easypdkprog's run mode.

- Without `swapc`, the PDK13's runtime puts each bit on PA7 with two skips, 6 cycles whichever the bit is: a bit is
  still 35 cycles at 2 MHz (57143 baud) and 69 at 8 MHz (115942 baud), the wait 5 cycles shorter than on the PDK14.
- PA7 is in the SOP8 and DIP8 (pin 2), not the SOT23-6. In the programmer's socket it is the socket's pin 6, the line
  to its UART: after `chipsharp flash`, `easypdkprog -p COM6 -n PMS150C start` shows the lines.
- `examples/padauk-hello` takes 435 words and 21 bytes of RAM at 8 MHz (434 at 2 MHz).
- In chipsim: `chipsim pms150c chipsharp-output\pms150c-bare-8mhz\PadaukHello.hex --console PA7 --ms 1600` prints
  `CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)`, then `CONSOLE: Hello World!` every half second.

## At 8 MHz

`pms150c-bare-8mhz` is `pms150c-bare` with the system clock at 8 MHz: the IHRC / 2 (CLKMD 0x34, datasheet 5.4.3,
Table 2), which easypdkprog trims when it writes the program.

- The PMS150C needs **VDD 3.0 V or more** at 8 MHz (2.0 V at 2 MHz: datasheet 4.1 and 9.1.7).
- The same at either clock: the delays, the timer event and the pin event, which count T16 and TM2 on the IHRC.
- Four times as fast: every instruction. The console at 115200 baud. PWM's steps finer, as on the PFS154 ([At 8
  MHz](pfs154.md#at-8-mhz)).
- The examples take the same words and RAM at 8 MHz, but `padauk-hello`, 1 word more (its console's wait).

## Examples on the PMS150C

The Padauk examples (`examples/padauk-*`), one set of C# for every Padauk chip. Measured with `chipsharp build ...
-t pms150c-bare --no-cache` (December 2026).

| Example | Words (of 1008) | RAM (of 64 bytes, 36 kept for the stack) | Needs |
|---|---|---|---|
| `padauk-blink` | 247 | 9 bytes | PA4: every package |
| `padauk-button` | 362 | 12 bytes | PA0 and PA4: SOP8, DIP8 |
| `padauk-timer-blink` | 585 | 23 bytes | PA4: every package |
| `padauk-pwm-fade` | fits | does not fit: 45 bytes + 36 = 81, 17 bytes too many | PA3 |
| `padauk-traffic-light` | does not fit: 1364 words, 356 too many | does not fit: 72 bytes + 36 = 108, 44 bytes too many | 12 pins, port B for its display |
| `padauk-hello` (`-t pms150c-bare-8mhz`) | 435 | 21 bytes | PA7: SOP8, DIP8 |

The four that fit run in chipsim; none has been tried on a real PMS150C. The fade's 45 bytes are mostly SDCC's: the
values passed to `Pwm.Output` and `Pwm.PulseMicroseconds` and the PWM's own; a fade by hand (a pin written high and low
with `Timing.DelayMicroseconds`) takes about 19 bytes and fits.

## The PMS150C in chipsim

`chipsim pms150c` is chipsim's Padauk chip with the PMS150C's model
(`src/ChipSharp.Simulators/Pdk14/Models/Pms150cModel.cs`):
the PDK13 core, 1K words, 64 bytes, the registers at the PMS150C's addresses (held to `targets/chip/pms150c.json` by the
tests), PA5 open drain, no port B (`--input PB0=high` is an error that lists the pins), TM2's outputs on PA3 and PA4,
the ILRC at about 59 kHz (16 MHz / 271). The comparator is registers only.

## The PMS150C limits

| What | Where it stands |
|---|---|
| Program size | 1008 words; 28 bytes of RAM for variables (36 kept for the stack) |
| Pins | PA0, PA3-PA7; `chipsharp check` refuses a constant pin the chip does not have |
| `Pull.Down` | refused by `chipsharp check`: the chip has no pull-lows |
| `Adc` | refused by `chipsharp check`: the chip has no ADC |
| `Stopwatch`, `DateTime`, `Environment.TickCount64` | refused by `chipsharp check` (`"clock": false`) |
| PWM | one output, PA3 or PA4 |
| `float`, `long` | compile, but their routines take hundreds of words: the build says what does not fit |
| **Not yet tried on a real board** | everything: it has run in chipsim only |
