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
| Not there | No console, no UART, no ADC, no heap, no `double`, no `Pin.PulseIn` |

## Build, simulate and flash

The board is `pms154c-bare`: the chip on its own, at 2 MHz (the IHRC / 8), an LED on PA4. The Padauk examples
(`examples/padauk-*`) build for the PMS154C as they are.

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
| `padauk-traffic-light` | 1420 | 72 bytes | PA0, PA3, PA4, PA6, PA7, PB1-PB7: S16 or D16 |

All five run in chipsim; none has been tried on a real PMS154C.
