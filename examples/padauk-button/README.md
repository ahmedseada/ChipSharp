# padauk-button

A button toggles an LED on a Padauk chip: each press turns it on or off, through the pin event (`Pin.WatchFalling` and
an `[Interrupt(Event.Pin)]` method), while `Main` does nothing at all. The same C# runs on each of ChipSharp's nine
Padauk chips. Their pin event is on PA0 and PB0 only (PA0 alone on the PMS150C and PMS150G); `chipsharp check` says so
for any other pin.

## Wiring

| Pin | To |
|---|---|
| PA4 (pin 4) | an LED with its resistor, to GND |
| PA0 (pin 0) | a push button, to GND |
| VDD, GND | 5 V and GND |

`Pin.Input(pin, Pull.Up)` turns the chip's own pull-high on (PAPH), which holds PA0 high until the button takes it to
GND: no resistor is needed. `chipsharp check` refuses `Pull.Down` on all nine: the PFS154, PMS154C, PMS152 and PMS150C
have no pull-low, and ChipSharp does not use the PFS172's, the PFS122's, the PMS171B's, the PFS173's and the PMS150G's
yet. (A real button bounces, so one press may toggle the LED more than once.)

**PA0 is not in every package.** No SOT23-6 has it (the PMS152's is not checked here), nor the PFS172's and the
PFS122's SOP8: there the button needs a larger package. Where the two pins are (the chip's datasheet, section 2 or 3):

| Package | PA4 | PA0 | VDD | GND |
|---|---|---|---|---|
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP16, DIP16 | 10 | 11 | 5 | 12 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP14 | 9 | 10 | 4 | 11 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: MSOP10 | 7 | 8 | 2 | 9 |
| PFS154, PMS154C, PMS171B, PMS152, PFS173: SOP8 (and the PMS171B's S08B); PMS150C, PMS150G: SOP8, DIP8 | 6 | 7 | 1 | 8 |
| PFS172, PFS122: SOP16 (S16A) | 14 | 15 | 1 | 16 |
| PFS172, PFS122: SOP14 | 12 | 13 | 1 | 14 |
| PFS172, PFS122: MSOP10, ESSOP10, DFN10 | 8 | 9 | 1 | 10 |
| PFS172, PFS122: SOP8 | 7 | none | 1 | 8 |
| SOT23-6 of the PFS154, PMS154C, PMS171B, PFS172, PFS122, PMS150C, PMS150G, PFS173 | 1 | none | 5 | 2 |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository, for the PFS154 (for another chip, its board from
the table below):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukButton.dll -t pfs154-bare
chipsharp flash bin\Release\net10.0\PadaukButton.dll -t pfs154-bare
```

`flash` writes it through the Easy PDK programmer with ChipSharp's own client (`easypdk-client`;
`--flasher easypdkprog` is the fallback), as `padauk-blink`'s README says (a one-time programmable chip, a PMS one, is
written once, for good).

Without a chip (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its name for each chip is the
board's without `-bare`): the pull-up holds PA0 high, each `--input ...=low` is a press:

```
chipsim pfs154 chipsharp-output\pfs154-bare\PadaukButton.hex --ms 1000 --input PA0=low@200ms --input PA0=high@300ms --input PA0=low@500ms --input PA0=high@600ms
```

PA4 goes high at 200 ms and low at 500 ms, 40 us after each press.

## On each chip

Measured with `chipsharp build ... --no-cache` (December 2026). RAM is the program's variables: each board keeps 48
bytes more for the stack (the PMS150C and PMS150G 36). Each runs in chipsim; none has been tried on a real chip yet.

The PFS chips' rows are ChipSharp's own back end's, their default; the PMS chips' are SDCC's, theirs. `--backend sdcc`
or `--backend own` builds the other way ([Two back ends](../../docs/targets/pfs154.md#two-back-ends)); with the own back
end the stack is the build's bound, which the RAM the variables leave must hold, not the 48 or 36 bytes above.

| Chip | Board | Program memory | RAM | Packages | |
|---|---|---|---|---|---|
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | 387 of 2016 words | 12 of 128 bytes | SOP8 and larger | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare` | 389 of 2016 words | 12 of 128 bytes | MSOP10 and larger | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare` | 389 of 2016 words | 12 of 128 bytes | MSOP10 and larger | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare` | 423 of 2024 words | 12 of 128 bytes | SOP8 and larger | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare` | 425 of 1512 words | 12 of 96 bytes | SOP8 and larger | runs in chipsim |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare` | 425 of 1254 words | 12 of 80 bytes | SOP8 and larger | runs in chipsim |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare` | 362 of 1008 words | 12 of 64 bytes | SOP8, DIP8 | runs in chipsim |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare` | 362 of 1008 words | 12 of 64 bytes | SOP8, DIP8, SOT23-8 | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare` | 397 of 3008 words | 12 of 256 bytes | SOP8 and larger | runs in chipsim |

At 8 MHz, on each chip's board with `-8mhz` (`pfs154-bare-8mhz`, `pms171b-bare-8mhz`, ...: the chip's page says what the
clock changes), it takes the same and runs the same in chipsim.
