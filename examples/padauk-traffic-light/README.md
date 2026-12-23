# padauk-traffic-light

The Uno's traffic light on a Padauk chip, with what the chip has: red, yellow and green lights, a 7-segment display
that counts the turn down (8 7 6 5 4 3 2 1), a pedestrian button that ends a green at once (the pin event) and a
heartbeat LED that blinks once a second (the timer event). A turn: green 4 s, yellow 1 s, red 2 s while the pedestrians
cross, then 1 s more before green again; a press during green goes to yellow, and the turn goes on with what is left
of it (the display jumps to 4). No heap: an enum and static classes, the steps a method's parameters.

It runs on the five Padauk chips with 128 bytes of RAM or more, the PFS154, PFS172, PFS122, PMS154C and PFS173, in their
16-pin packages (it uses 12 pins). The PMS171B, the PMS152, the PMS150C and the PMS150G have too little room for it
(below).

The chips have no serial port and no I2C bus, so nothing is printed and there is no LCD; and with one set of lights
there are no lanes to tell apart. 128 bytes of RAM hold the variables and the stack together; the stack takes about 48
bytes when the timer event comes while a pin is written, so a table of record structs, as the Uno's steps are, does
not fit beside it (as C for SDCC, indexing it takes over 50 bytes).

## Wiring

| Pin | To |
|---|---|
| PA3 (pin 3) | the red LED, to GND |
| PA6 (pin 6) | the yellow LED, to GND |
| PA7 (pin 7) | the green LED, to GND |
| PB1-PB7 (pins 9-15) | a common-cathode 7-segment display's segments A-G, its COM to GND |
| PA4 (pin 4) | the heartbeat LED, to GND |
| PA0 (pin 0) | a push button, to GND |
| VDD, GND | 5 V and GND |

Each LED and segment with its resistor. PA0 needs none: `Pin.Input(pin, Pull.Up)` turns the chip's own pull-high on,
which holds it high until the button is pressed (`padauk-button`'s README says more). PA5 (the reset pin) and PB0 are
free.

Where the pins are on the 16-pin packages (the chip's datasheet, section 2 or 3):

| Pin | PFS154, PMS154C, PFS173: SOP16, DIP16 | PFS172, PFS122: SOP16 (S16A) |
|---|---|---|
| PA3 (red) | 9 | 13 |
| PA6 (yellow) | 7 | 3 |
| PA7 (green) | 6 | 2 |
| PB1 (A) | 14 | 11 |
| PB2 (B) | 15 | 9 |
| PB3 (C) | 16 | 12 |
| PB4 (D) | 1 | 6 |
| PB5 (E) | 2 | 7 |
| PB6 (F) | 3 | 8 |
| PB7 (G) | 4 | 5 |
| PA4 (heartbeat) | 10 | 14 |
| PA0 (button) | 11 | 15 |
| VDD | 5 | 1 |
| GND | 12 | 16 |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository, for the PFS154 (for another chip, its board from
the table below):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukTrafficLight.dll -t pfs154-bare
chipsharp flash bin\Release\net10.0\PadaukTrafficLight.dll -t pfs154-bare
```

`flash` writes it through the Easy PDK programmer with ChipSharp's own client (`easypdk-client`;
`--flasher easypdkprog` is the fallback), as `padauk-blink`'s README says (the PMS154C is one-time programmable: it is
written once, for good).

Without a chip (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its name for each chip is the
board's without `-bare`), the button pressed at 2.5 s, during the first green:

```
chipsim pfs154 chipsharp-output\pfs154-bare\PadaukTrafficLight.hex --ms 16000 --input PA0=low@2500ms --input PA0=high@2700ms
```

PA7 (green) goes low 6 ms after the press and PA6 (yellow) high; then PA3 (red) at 3.5 s, green again at 6.5 s, and so
on, each second a few milliseconds long (100 waits of 10 ms and the checks between them); PB1-PB7 change once a
second, PA4 every 500 ms.

## On each chip

Measured with `chipsharp build ... --no-cache` (December 2026). RAM is the program's variables: each board keeps 48
bytes more for the stack (on the PFS154, 72 of 128 leave 56 for it; the PMS150C and PMS150G keep 36). The five that fit
run in chipsim; none has been tried on a real chip yet.

The PFS chips' rows are ChipSharp's own back end's, their default; the PMS chips' are SDCC's, theirs. `--backend sdcc`
or `--backend own` builds the other way ([Two back ends](../../docs/targets/pfs154.md#two-back-ends)); with the own back
end the stack is the build's bound, which the RAM the variables leave must hold, not the 48 or 36 bytes above. With
`--backend own` it still needs 1223 words on the PMS150C and PMS150G, 215 more than they have.

| Chip | Board | Program memory | RAM | Packages | |
|---|---|---|---|---|---|
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | 1285 of 2016 words | 51 of 128 bytes | SOP16, DIP16 | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare` | 1287 of 2016 words | 51 of 128 bytes | SOP16 (S16A) | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare` | 1287 of 2016 words | 51 of 128 bytes | SOP16 (S16A) | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare` | 1421 of 2024 words | 72 of 128 bytes | SOP16, DIP16 | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare` | 1295 of 3008 words | 51 of 256 bytes | SOP16, DIP16, SOP20 | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare` | fits | 72 + 48 = 120 of 96 bytes, 24 too many | | **does not fit** |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare` | 1423 of 1254 words, 169 too many | 72 + 48 = 120 of 80 bytes, 40 too many | | **does not fit** |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare` | 1364 of 1008 words, 356 too many | 72 + 36 = 108 of 64 bytes, 44 too many | | **does not fit** |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare` | 1364 of 1008 words, 356 too many | 72 + 36 = 108 of 64 bytes, 44 too many | | **does not fit** |

At 8 MHz, on each chip's board with `-8mhz` (`pfs154-bare-8mhz`, ...: the chip's page says what the clock changes), it
takes the same, fits the same five chips and runs the same in chipsim.

`chipsharp build` refuses it for the PMS171B, the PMS152, the PMS150C and the PMS150G and says by how much. Its
program memory fits the PMS171B's 1512 words; its RAM does not fit any of the four. The PMS150C and PMS150G have no
port B for the display
either (its six pins are PA0 and PA3-PA7). The target's 48 bytes for the stack stay as they are: this
program needs them, with the timer event coming while a pin is written.
