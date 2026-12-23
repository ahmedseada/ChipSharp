# padauk-blink

Blinks an LED on a Padauk chip: on for half a second, off for half a second, forever (`Pin.Toggle` and
`Timing.DelayMilliseconds(500)` in a loop). The same C# runs on each of ChipSharp's nine Padauk chips: the PFS154,
PFS172, PFS122 and PFS173 (flash) and the PMS154C, PMS171B, PMS152, PMS150C and PMS150G (one-time programmable). The
Pico's and the Uno's blink with another pin number.

## Wiring

| Pin | To |
|---|---|
| PA4 (pin 4) | an LED with its resistor, to GND |
| VDD, GND | 5 V and GND (the program's clock is trimmed at 5.0 V when it is written) |

Pins are numbered port * 8 + bit: PA0-PA7 are 0-7, PB0-PB7 are 8-15. Every package of the nine chips has PA4. Where
it is on the package (the chip's datasheet, section 2 or 3):

| Package | PA4 | VDD | GND |
|---|---|---|---|
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP16, DIP16 | 10 | 5 | 12 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP14 | 9 | 4 | 11 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: MSOP10 | 7 | 2 | 9 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP8 (and the PMS171B's S08B); PMS150C: SOP8, DIP8; PMS150G: SOP8, DIP8, SOT23-8 | 6 | 1 | 8 |
| PFS172, PFS122: SOP16 (S16A) | 14 | 1 | 16 |
| PFS172, PFS122: SOP14 | 12 | 1 | 14 |
| PFS172, PFS122: MSOP10, ESSOP10, DFN10 | 8 | 1 | 10 |
| PFS172, PFS122: SOP8 | 7 | 1 | 8 |
| SOT23-6 of the PFS154, PMS154C, PMS171B, PFS172, PFS122, PMS150C, PMS150G, PFS173 | 1 | 5 | 2 |

The PMS152's SOT23-6 is not checked here yet: see its datasheet.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository, for the PFS154 (for another chip, its board from
the table below):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare
chipsharp flash bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare
```

`build` makes `chipsharp-output\pfs154-bare\PadaukBlink.hex` and says how much of the chip it takes (the table below).
`flash` builds it, then writes it through the
[Easy PDK programmer](https://github.com/free-pdk/easy-pdk-programmer-hardware) (or the owner's PdkSharp; the chip in
its socket) with ChipSharp's own client of the programmer's protocol (`easypdk-client`:
[docs/tools/easypdk-client.md](../../docs/tools/easypdk-client.md)), which also trims the chip's oscillator to the
2 MHz the program runs at. `--flasher easypdkprog` writes it with easypdkprog instead, the fallback
(`chipsharp setup -t pfs154-bare --with-fallback` installs it); see [Flashing the PFS154 and the
STM8S103](../../docs/targets/pfs154-stm8s103.md#flashing-the-pfs154-and-the-stm8s103). The
programmer's socket follows the PFS154's pinout, which the PMS154C, PMS171B, PMS152 and PFS173 share (the PMS150C's
SOP8 and DIP8 go in as its middle eight pins, and the PMS150G's); the PFS172 and the PFS122 need a few wires (their
pages say which). easypdkprog cannot write the PMS150G: only ChipSharp's own client does
([PMS150G](../../docs/targets/pms150g.md)).

The PMS154C, PMS171B, PMS152, PMS150C and PMS150G are one-time programmable: a write is for good, and each `flash`
needs a new, blank chip. `flash` checks first: the program must run in chipsim, then the chip is read, and only a blank
one is written.

Without a chip, run it in ChipSharp's simulator (`src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). Its
name for each chip is the board's without `-bare`:

```
chipsim pfs154 chipsharp-output\pfs154-bare\PadaukBlink.hex --ms 2000
chipsim pms171b chipsharp-output\pms171b-bare\PadaukBlink.hex --ms 2000
```

It prints PA4's changes: `PA4 high` within the first half millisecond, then low and high every 500 ms.

## On each chip

Measured with `chipsharp build ... --no-cache` (December 2026). RAM is the program's variables: each board keeps 48
bytes more for the stack (the PMS150C and PMS150G 36). Each runs in chipsim; none has been tried on a real chip yet.

The PFS chips' rows are ChipSharp's own back end's, their default; the PMS chips' are SDCC's, theirs. `--backend sdcc`
or `--backend own` builds the other way ([Two back ends](../../docs/targets/pfs154.md#two-back-ends)); with the own back
end the stack is the build's bound, which the RAM the variables leave must hold, not the 48 or 36 bytes above.

| Chip | Board | Program memory | RAM | Packages | |
|---|---|---|---|---|---|
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | 232 of 2016 words | 9 of 128 bytes | every package | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare` | 234 of 2016 words | 9 of 128 bytes | every package | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare` | 234 of 2016 words | 9 of 128 bytes | every package | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare` | 264 of 2024 words | 9 of 128 bytes | every package | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare` | 266 of 1512 words | 9 of 96 bytes | every package | runs in chipsim |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare` | 266 of 1254 words | 9 of 80 bytes | every package | runs in chipsim |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare` | 247 of 1008 words | 9 of 64 bytes | every package | runs in chipsim |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare` | 247 of 1008 words | 9 of 64 bytes | every package | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare` | 242 of 3008 words | 9 of 256 bytes | every package | runs in chipsim |

At 8 MHz, on each chip's board with `-8mhz` (`pfs154-bare-8mhz`, `pms171b-bare-8mhz`, ...: the chip's page says what the
clock changes), it takes the same and runs the same in chipsim.

The sizes differ by a few words: the flash chips call the factory's trim of the oscillator at start-up (two words),
and the PFS172, PFS122, PMS171B, PMS152 and PFS173 write their code options (ROP) to 0 (two words). The PMS150C takes
19 words fewer than the PFS154: its runtime, on the PDK13 core, has no port B to handle; the PFS173's `Pin.Toggle`, on
the PDK15, reads and writes the port instead of one `xor io, a` (8 words more than the PFS172).
