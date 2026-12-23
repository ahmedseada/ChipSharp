# padauk-timer-blink

Blinks an LED on a Padauk chip from the timer event: `Timing.EveryMilliseconds(500)` starts it, and the chip runs the
`[Interrupt(Event.Timer)]` method every 500 ms while `Main` does nothing at all. The same C# runs on each of ChipSharp's
nine Padauk chips; on each, the timer event is TM2's interrupt, timed by the clock T16 keeps. The Pico's and the Uno's
timer blink with another pin number.

## Wiring

| Pin | To |
|---|---|
| PA4 (pin 4) | an LED with its resistor, to GND |
| VDD, GND | 5 V and GND |

Every package of the nine chips has PA4: `padauk-blink`'s README has where it is on each.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository, for the PFS154 (for another chip, its board from
the table below):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukTimerBlink.dll -t pfs154-bare
chipsharp flash bin\Release\net10.0\PadaukTimerBlink.dll -t pfs154-bare
```

`flash` writes it through the Easy PDK programmer with ChipSharp's own client (`easypdk-client`;
`--flasher easypdkprog` is the fallback), as `padauk-blink`'s README says (a one-time programmable chip, a PMS one, is
written once, for good).

Without a chip (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its name for each chip is the
board's without `-bare`):

```
chipsim pfs154 chipsharp-output\pfs154-bare\PadaukTimerBlink.hex --ms 2000
```

PA4 changes 500 ms after start-up, and every 500 ms after that.

## On each chip

Measured with `chipsharp build ... --no-cache` (December 2026). RAM is the program's variables (the timer event and the
clock it runs on take most of them): each board keeps 48 bytes more for the stack (the PMS150C and PMS150G 36). Each
runs in chipsim; none has been tried on a real chip yet.

The PFS chips' rows are ChipSharp's own back end's, their default; the PMS chips' are SDCC's, theirs. `--backend sdcc`
or `--backend own` builds the other way ([Two back ends](../../docs/targets/pfs154.md#two-back-ends)); with the own back
end the stack is the build's bound, which the RAM the variables leave must hold, not the 48 or 36 bytes above.

| Chip | Board | Program memory | RAM | Packages | |
|---|---|---|---|---|---|
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | 566 of 2016 words | 23 of 128 bytes | every package | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare` | 568 of 2016 words | 23 of 128 bytes | every package | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare` | 568 of 2016 words | 23 of 128 bytes | every package | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare` | 600 of 2024 words | 23 of 128 bytes | every package | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare` | 602 of 1512 words | 23 of 96 bytes | every package | runs in chipsim |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare` | 602 of 1254 words | 23 of 80 bytes | every package | runs in chipsim |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare` | 585 of 1008 words | 23 of 64 bytes | every package | runs in chipsim |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare` | 585 of 1008 words | 23 of 64 bytes | every package | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare` | 576 of 3008 words | 23 of 256 bytes | every package | runs in chipsim |

At 8 MHz, on each chip's board with `-8mhz` (`pfs154-bare-8mhz`, `pms171b-bare-8mhz`, ...: the chip's page says what the
clock changes), it takes the same and runs the same in chipsim.

On the PMS150C, with 64 bytes of RAM, its stack goes 38 bytes deep at worst, the deepest `Main` goes with interrupts on
and the timer event's handler on top of it (`chipsim pms150c ... --stack`): with its 23 bytes of variables, 2 of the 64
are left.