# PMS150G

> **One-time programmable (OTP).** Each real write burns a chip: its program memory cannot be erased or written
> again. `chipsharp flash -t pms150g-bare` writes a new, blank chip each time; it runs the program in chipsim first,
> reads the chip and refuses one that is not blank (or holds another program). Run every program in chipsim first.

**Not yet tried on a real board.** The PMS150G runs in ChipSharp's simulator (chipsim), and ChipSharp's own programmer
client has written it only into a simulated PdkSharp programmer's socket. No PMS150G has been written yet (December
2026). Start with [the owner's real-board steps](#the-owners-real-board-steps).

See also: [PMS150C](pms150c.md) (the chip it follows, whose page says what the PDK13 runtime does), [Padauk
cores](padauk-cores.md) and [PFS154](pfs154.md) (the runtime every Padauk chip shares, and the examples).

## What the chip is

The PMS150G is Padauk's successor of the PMS150C: the same PDK13 core, the same 1K words of OTP and 64 bytes of RAM, the
same pins and the same registers at the same addresses, so ChipSharp builds the same image for both. Sources: the
PMS150G datasheet V0.12 (2026-04-24, PDK-DS-PMS150G-EN-V012), free-pdk's `pms150g.h` (pdk-includes) for the registers
the datasheet leaves out, and free-pdk's development table of chips (`fpdkicdata.c` on the `development` branch of
easy-pdk-programmer-software) for how a programmer writes it.

| | PMS150G (`pms150g-bare`) |
|---|---|
| Core | PDK13: 13-bit instruction words, 79 instructions, one interrupt vector (word 0x10); no `cneqsn`, no `swapc` |
| Program memory | 1K words of OTP; a program may use 1008 of them (the last 16, 0x3F0-0x3FF, are the system's: the bandgap's trim, the fuse) |
| RAM | 64 bytes; the target keeps 36 of them for the stack, as on the PMS150C |
| Clock | the internal oscillator (IHRC, 16 MHz) / 8 = 2 MHz, trimmed when the program is written. The slow one (ILRC) about 57 kHz |
| Pins | 6: PA0, PA3-PA7. No port B. Pull-highs and pull-lows on every pin. PA5 is the reset pin too, and an open-drain output with a blank fuse |
| Timers | T16 (16-bit) and TM2 (8-bit, with PWM on PA3 or PA4). No TM3 |
| Also | a comparator. No ADC, no UART, no code options register (ROP), no factory trim of the IHRC |
| Supply | 1.8 V to 5.5 V (the PMS150C: 2.0 V) |
| Packages | SOT23-6 (U06), SOP8 (S08), DIP8 (D08), SOT23-8 (U08) |

What differs from the PMS150C (datasheet 1.5, "Major Differences"), for ChipSharp:

- **Pull-lows** (PAPL, I/O 0x13): in the chip's files (`targets/chip/pms150g.json`, `chips/pms150g.json`), but the
  runtime does not drive them yet, so `chipsharp check` still refuses `Pull.Down`, as on the PFS172.
- **VDD from 1.8 V**, and the ILRC at about 57 kHz instead of 59 kHz.
- **Its words are scrambled in the chip, and its write takes a higher VDD.** That is why easypdkprog 1.3 cannot write
  it, and why ChipSharp writes it with its own client ([below](#why-chipsharps-own-client)).

Everything else is the PMS150C's page: the runtime, the console, the stack, the examples' sizes.

## Why ChipSharp's own client

easypdkprog 1.3, the release ChipSharp's other Padauk targets use, does not know the PMS150G. free-pdk's development
branch does, with three facts about it:

1. **Scrambled words.** The chip keeps the first 32 words of every 64 with bits moved: bits 0 and 11, 2 and 6, 4 and 9
   swapped (free-pdk's `scramble_code_block_length 32`, `_repeat 64`, `_shuffle_bits "0123f5b78da6c9e4"`). A programmer
   sends and reads the words as the chip keeps them; the PC moves the bits both ways.
2. **A write at VDD 7.0 V**, which the table itself says the Easy PDK cannot reach, "however maximum VDD voltage (~6.6V)
   works fine". The PMS150G datasheet (9.1.8) says Padauk's own writer may put more than 7.8 V on VDD and 7.5 V on PA5.
3. **Otherwise the PMS150C's protocol**: OTP1_2, 12-bit addresses, 13-bit words, 2 words a write block with 8 pulses of
   30 us, the id read from an aborted write (0x639), its own voltages for reading (2.5/5.5 V, then 2.0/2.0 V) and
   writing (3.5/6.5 V, then the write's VDD with 6.5 V).

The development branch's protocol (1.5) has no release, and the owner's programmer, PdkSharp, speaks 1.3. But nothing
in the list above needs 1.5: the scrambling is the PC's, and 1.3's OTP1_2 frames carry every other fact. So ChipSharp
speaks 1.3 to the programmer itself (`src/ChipSharp.Flasher.EasyPdkProg`, the flasher `easypdk-client`), the frames
easypdkprog sends, with the PMS150G's facts from its target file (`"programming"` in `targets/chip/pms150g.json`). The
other Padauk targets keep easypdkprog.

### The write's VDD: 6.5 V, and 6.6 V at most

- **PdkSharp** refuses VDD above 6.0 V for every request (every chip easypdkprog 1.3 knows needs 5.8 V at most), but
  one: a write whose payload names the PMS150G (its id 0x639, OTP1_2, 13-bit words) may set VDD up to **6.6 V**, and
  only after the chip in the socket has answered with the PMS150G's id at the command's own, low voltages. 6.6 V is also
  its boards' hardware ceiling. Its README, "The PMS150G", has the details.
- **ChipSharp asks 6.5 V** (`"write": { "operation": [6.5, 6.5] }`): within 0.1 V of what free-pdk says works, and
  reached by the ESP32 programmer's stage (its DAC's 3.3 V times 2) below its top step. Padauk's own writer goes higher
  still.
- **The Pico and the RP2350-Zero** programmers' VDD stage tops out at about 6.33 V: a PMS150G's write fails there before
  its first pulse (`chipsharp flash` says so; nothing is written, the chip stays blank). **Use the ESP32 programmer.**
- free-pdk's own **Easy PDK** with its firmware 1.3 also speaks this protocol: it clamps the request to its own top
  (its firmware models 6.26 V), which free-pdk reports works.

## Packages and pins

Pins are numbered port * 8 + bit: PA0 is 0, PA3-PA7 are 3-7. PA1 and PA2 do not exist, nor does port B. The pins are the
PMS150C's in every package.

| Package | Pins 1 to n (datasheet 3, the pin figure) |
|---|---|
| SOP8 (S08), DIP8 (D08), SOT23-8 (U08) | VDD, PA7, PA6, PA5, PA3, PA4, PA0, GND |
| SOT23-6 (U06) | PA4, GND, PA6, PA5, VDD, PA3 |

| Number | Pin | Besides `Pin` (input, output) |
|---|---|---|
| 0 | PA0 | the pin event; not in the SOT23-6 |
| 3 | PA3 | PWM (TM2's output 2); a programming line (the clock) |
| 4 | PA4 | PWM (TM2's output 3); the board's LED (`pms150g-bare`); a programming line (the chip's input) |
| 5 | PA5 | an open-drain output with a blank fuse (a normal pin by the fuse's "PA5 Open-Drain" option, which ChipSharp never writes); the reset pin when CLKMD bit 0 is 1 (the runtime leaves it 0); the programming voltage |
| 6 | PA6 | a programming line (the chip's answers) |
| 7 | PA7 | the console; not in the SOT23-6 |

## Wiring it to the programmer

As the PMS150C ([PMS150C](pms150c.md#wiring-it-to-the-programmer)): PA3, PA4, PA5 (VPP), PA6, VDD and GND (datasheet
9.1.8). In PdkSharp's DIP-16 socket, pins 5 to 12 are 5 VDD, 6 PA7, 7 PA6, 8 PA5, 9 PA3, 10 PA4, 11 PA0, 12 GND.

- **SOP8 or DIP8 (or SOT23-8 on an adapter).** The DIP8 goes straight into the socket with its pin 1 at the socket's
  pin 5, the SOP8 through an SOP8-to-DIP8 clamshell the same way.
- **SOT23-6.** On an adapter, six wires: chip pin 5 (VDD) to the socket's pin 5, 3 (PA6) to 7, 4 (PA5) to 8, 6 (PA3) to
  9, 1 (PA4) to 10, 2 (GND) to 12. No PA0, no PA7: no button, no console.
- The programmer raises VDD to 6.5 V and PA5 to 6.5 V to write it: nothing else on those lines while the chip is in the
  socket.
- Padauk's writing guide for the chip (APN016, "PMS150G Writing Guide", and the datasheet's last page) asks for a 100
  ohm resistor in series with PA5 on Padauk's own writer, against noise from a handler. PdkSharp's PA5 line comes from
  its VPP stage through its own resistor; whether the PMS150G wants more there is a question for the first real chips.

## What ChipSharp does on it

As on the PMS150C ([PMS150C](pms150c.md#what-chipsharp-does-on-it)): `Pin` on PA0 and PA3-PA7 with `Pull.Up`, the
delays, the timer event on TM2, the pin event on PA0, one PWM output (PA3 or PA4), `Registers` in the I/O space
0x00-0x1f, the console on PA7. No UART, no `Console.Read`, no ADC, no heap, no `double`, no `Pin.PulseIn`, no
`Pull.Down` yet.

## Build, simulate and flash

The board is `pms150g-bare`: the chip on its own, at 2 MHz (the IHRC / 8), an LED on PA4. `pms150g-bare-8mhz` is the
same at 8 MHz ([At 8 MHz](#at-8-mhz)).

```powershell
cd examples\padauk-blink
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pms150g-bare               # chipsharp-output\pms150g-bare\PadaukBlink.hex
chipsim pms150g chipsharp-output\pms150g-bare\PadaukBlink.hex --ms 1600           # PA4 changes every 500 ms
chipsharp flash bin\Release\net10.0\PadaukBlink.dll -t pms150g-bare --port COM6   # BURNS A CHIP: it cannot be written again
```

```
program 247 words of 1008 words (24.5%), RAM 9 bytes of 64 bytes (stack 36 bytes reserved)
```

`chipsharp flash -t pms150g-bare` needs no easypdkprog: the client is in chipsharp. Without `--port` it finds the
programmer as for the other Padauk boards (the one USB serial port that answers the programmer's version request). Each
step it takes, and what it prints (here from the simulated programmer, the chip blank):

1. The OTP check: the program runs in chipsim for one second (`chipsim pms150g`).
2. 'I', the programmer's version (protocol 1.3), then 'P', what is in the socket: it must be a PMS150G.
3. 'R', the chip read whole (1024 words at VDD 2.0 V, VPP 2.0 V) and unscrambled: a blank chip is written; one that
   holds this program, calibrated, is left as it is (the flash succeeds); anything else is refused, and nothing is
   written.
4. 'Z', the programmer's own blank check (0x3F5-0x3FF left out: the factory's words and the fuse).
5. The calibration marker replaced by easypdkprog's calibration loop, the words scrambled, put into the programmer's
   buffer ('S'), written ('W', VDD 6.5 V, VPP 6.5 V) and verified ('V').
6. 'C': the programmer runs the chip and trims its IHRC to the program's clock; the loop's words are written again as
   the trim (only its blocks; bits only cleared).
7. 'R' again: the chip must hold this program, calibrated.

```
COM6: PdkSharp programmer (FREE-PDK EASY PROG - HW:9.1 SW:0.7 PROTO:1.3)
COM6: the socket holds a PMS150G (OTP1_2, id 0x639)
COM6: the PMS150G is one-time programmable, so it is read first (1024 words at VDD 2.0 V, VPP 2.0 V)
COM6: the PMS150G is blank: writing it, once and for good
COM6: writing 247 words at VDD 6.5 V, VPP 6.5 V, scrambled as the chip keeps them
COM6: written and verified (247 words)
COM6: calibrating the IHRC for a system clock of 2000000 Hz at 5.0 V
COM6: IHRC calibrated: 2000000 Hz for 2000000 Hz at 5.0 V (IHRCR 0x30)
COM6: written, verified and read back (its clock calibrated: IHRCR 0x30); the pms150g-bare runs it out of the programmer's socket (in it: easypdkprog start)
```

Every failure stops the flash with the programmer's supplies off (PdkSharp switches them off after each command, and
the client sends 'Q' before it reports), and says what the chip holds: still blank (nothing written), or written and
not to be written again. Among them:

- Nothing in the socket, or another chip (`holds an OTP1_2 chip with id 0xa16, a PMS150C, not the PMS150G`): nothing
  written.
- The chip holds another program, or this one without its calibration: refused, nothing written.
- The write's VDD not reached (the Pico's and the RP2350-Zero's stage, or a PdkSharp firmware older than the PMS150G's
  6.6 V): the write stops before its first pulse, the chip still blank.
- The calibration fails or ends more than 10 % off: the chip holds the program with the calibration loop in it, and is
  lost.

Run mode works as on every Padauk chip: `easypdkprog -p COM6 start` (easypdkprog 1.3's `start` needs no IC), or
PdkSharp's own tools.

## The stack

The same 36 bytes as the PMS150C, measured in chipsim on the PMS150G with `--stack`:

| Example | Variables | Stack (deepest, worst with the interrupt) | Left of the 64 bytes |
|---|---|---|---|
| `padauk-blink` | 9 bytes | 18 | 36 |
| `padauk-button` | 12 bytes | 28, 40 at worst | 12 at worst |
| `padauk-timer-blink` | 23 bytes | 30, 38 at worst | 2 at worst |
| `padauk-hello` | 21 bytes | 24 | 18 |

## The console

As on the PMS150C ([PMS150C](pms150c.md#the-console)): 8N1 on **PA7**, 57600 baud on `pms150g-bare` and 115200 on
`pms150g-bare-8mhz`, a `U` first. `chipsim pms150g chipsharp-output\pms150g-bare-8mhz\PadaukHello.hex --console PA7
--ms 1600` prints `CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)`, then `CONSOLE: Hello World!` every half second.

## At 8 MHz

`pms150g-bare-8mhz` is `pms150g-bare` with the system clock at 8 MHz: the IHRC / 2 (CLKMD 0x34, datasheet 5.4.3, Table
2), trimmed to 8 MHz when the program is written.

- The PMS150G needs **VDD 3.0 V or more** at 8 MHz (datasheet 4.1 and 9.1.7, Table 7: 8 MHz, 3.0 V, LVR 3.0 V).
- **Old chips.** The datasheet's last page warns that an old wafer version of the PMS150G (which Padauk's writer names
  "IC Ver Mismatch") may need a system clock of 2 MHz or less when the program uses `stopexe` or `stopsys`. Start with
  `pms150g-bare` (2 MHz).
- Otherwise as on the PMS150C: the delays and the events the same, the instructions four times as fast, the console at
  115200 baud.

## Examples on the PMS150G

Measured with this branch's `chipsharp build ... -t pms150g-bare --no-cache` (December 2026): each image is byte for
byte the PMS150C's.

| Example | Words (of 1008) | RAM (of 64 bytes, 36 kept for the stack) | Needs |
|---|---|---|---|
| `padauk-blink` | 247 | 9 bytes | PA4: every package |
| `padauk-button` | 362 | 12 bytes | PA0 and PA4: the 8-pin packages |
| `padauk-timer-blink` | 585 | 23 bytes | PA4: every package |
| `padauk-pwm-fade` | fits | does not fit: 45 bytes + 36 = 81, 17 bytes too many | PA3 |
| `padauk-traffic-light` | does not fit: 1364 words, 356 too many | does not fit: 72 bytes + 36 = 108, 44 bytes too many | 12 pins, port B for its display |
| `padauk-hello` (`-t pms150g-bare-8mhz`) | 435 (434 at 2 MHz) | 21 bytes | PA7: the 8-pin packages |

## The PMS150G in chipsim

- `chipsim pms150g` is chipsim's Padauk chip with the PMS150G's model (`src/ChipSharp.Simulators/Pdk14/Models/Pms150gModel.cs`):
  the PMS150C's, with the ILRC at about 57 kHz (16 MHz / 281). It runs the program's own words: the scrambling is the
  programmer's business, not the core's. The pull-lows are not modelled.
- `--padauk pms150g,...` puts a PMS150G in a simulated programmer's socket (chipsim's ESP32, and the RP2 simulators'
  `--padauk`): it answers with its id 0x639, keeps the program's words (`file=` holds them, so `chipsim pms150g` can run
  what was written) and sends and takes them scrambled on the lines, as the chip does. Its write must come at VDD within
  5 % of 6.6 V (free-pdk's "~6.6V works") and VPP within 5 % of 6.5 V, or it is not written.

## The owner's real-board steps

No chip in the socket until the meter checks pass, and **a PMS150C first**: the PMS150G's flow is the PMS150C's with two
changes (the scrambling and the write's VDD), so a PMS150C written and running proves everything else.

1. **The PMS150C works** on the ESP32 programmer: PdkSharp's README, its steps 2 to 6 (meter checks, a PFS154, its
   calibration, then a PMS150C with `chipsharp flash -t pms150c-bare`), the PMS150C running `padauk-blink`.
2. **Flash PdkSharp's firmware with the PMS150G's change** (its README, "The PMS150G").
3. **Meter, socket empty:** `tools\meter.ps1 -Port COM6 -Vdd 6.5 -Vpp 6.5 -Pms150g -Once`: VDD (socket pin 5 to pin
   12) 6.4-6.5 V, VPP (pin 8 to pin 12) 6.4-6.5 V, never above 6.6 V. Then `-Vdd 6.5 -Vpp 6.5` without `-Pms150g`:
   refused (both supplies off). If the meter shows less than 6.4 V for 6.5, write down what it shows and stop: the
   chip should not be written at a VDD below what free-pdk reports works (about 6.3 V).
4. **Probe:** a PMS150G in the socket (SOP8 in the clamshell, pin 1 at socket pin 5), every LED dark when it goes in;
   `easypdkprog -p COM6 probe` says `found.`, `TYPE:OTP` and `Unsupported IC` (easypdkprog 1.3 does not know the chip,
   but finds it). Nothing is written by a probe.
5. **One PMS150G**: `chipsharp flash examples\padauk-blink\bin\Release\net10.0\PadaukBlink.dll -t pms150g-bare --port
   COM6`. Expect the lines above, the IHRC calibrated near 2 MHz. Then the chip on a breadboard (VDD 3.3-5 V, an LED
   with its resistor on PA4): it blinks every half second.
6. **The same command again** with the same chip: "already holds this program", nothing written. Then a second blank
   chip with `padauk-hello` on `pms150g-bare-8mhz`, and `easypdkprog -p COM6 start` shows `Hello World!` lines.
7. If step 5 fails at the write's voltages, nothing was written: send the line it printed. If it fails after "written",
   keep the chip apart and send everything it printed.

## The PMS150G limits

| What | Where it stands |
|---|---|
| Program size | 1008 words; 28 bytes of RAM for variables (36 kept for the stack) |
| Pins | PA0, PA3-PA7; `chipsharp check` refuses a constant pin the chip does not have |
| `Pull.Down` | refused by `chipsharp check`: the runtime does not drive the chip's pull-lows yet |
| `Adc` | refused: the chip has no ADC |
| `Stopwatch`, `DateTime`, `Environment.TickCount64` | refused (`"clock": false`) |
| PWM | one output, PA3 or PA4 |
| The fuse | never written: every program runs with the blank fuse (security off, LVR 1.8 V, PA5 open-drain, fast boot-up) |
| Programmer | PdkSharp on the ESP32 (VDD up to 6.6 V for this chip); not the Pico or the RP2350-Zero (6.33 V); free-pdk's Easy PDK with firmware 1.3 should do (it clamps at its top) |
| **Not yet tried on a real board** | everything: it has run in chipsim, and been written into a simulated socket, only |
