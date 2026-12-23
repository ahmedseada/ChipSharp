# padauk-pwm-fade

Fades an LED on a Padauk chip up and down, forever: `Pwm.Output(3, 1000)` makes PA3 a PWM output, and
`Pwm.PulseMicroseconds` makes its pulse 20 us longer every 20 ms, up to the whole period in a second, then shorter
again. PA3 is TM2's PWM pin: the one PWM pin that each of ChipSharp's nine Padauk chips has, in every package (the
PMS152 and the PMS150C have no TM3, whose pins are PB5, PB6 and PB7). TM2 makes 1008 Hz for 1000, a period of 992 us in
64 steps of 15.5 us. TM2 also runs the timer event, so a program has one or the other: the fade waits with delays.
`Pwm.Duty` takes a `double`, which SDCC has not, so the fade gives the pulse in microseconds.

It runs on six of the nine chips. The PMS152, the PMS150C and the PMS150G have too little RAM for it (below).

## Wiring

| Pin | To |
|---|---|
| PA3 (pin 3) | an LED with its resistor, to GND |
| VDD, GND | 5 V and GND |

Every package has PA3. Where it is (the chip's datasheet, section 2 or 3):

| Package | PA3 | VDD | GND |
|---|---|---|---|
| PFS154, PMS154C, PMS171B, PFS173: SOP16, DIP16 | 9 | 5 | 12 |
| PFS154, PMS154C, PMS171B, PFS173: SOP14 | 8 | 4 | 11 |
| PFS154, PMS154C, PMS171B, PFS173: MSOP10 | 6 | 2 | 9 |
| PFS154, PMS154C, PMS171B, PFS173: SOP8 (and the PMS171B's S08B) | 5 | 1 | 8 |
| PFS172, PFS122: SOP16 (S16A) | 13 | 1 | 16 |
| PFS172, PFS122: SOP14 | 11 | 1 | 14 |
| PFS172, PFS122: MSOP10, ESSOP10, DFN10 | 7 | 1 | 10 |
| PFS172, PFS122: SOP8 | 6 | 1 | 8 |
| SOT23-6 of the PFS154, PMS154C, PMS171B, PFS172, PFS122, PFS173 | 6 | 5 | 2 |

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository, for the PFS154 (for another chip, its board from
the table below):

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PadaukPwmFade.dll -t pfs154-bare
chipsharp flash bin\Release\net10.0\PadaukPwmFade.dll -t pfs154-bare
```

`flash` writes it through the Easy PDK programmer with ChipSharp's own client (`easypdk-client`;
`--flasher easypdkprog` is the fallback), as `padauk-blink`'s README says (a one-time programmable chip, a PMS one, is
written once, for good).

Without a chip (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; its name for each chip is the
board's without `-bare`):

```
chipsim pfs154 chipsharp-output\pfs154-bare\PadaukPwmFade.hex --ms 2100
```

It prints each new period of PA3: `PA3 PWM 1008.06 Hz, duty 1.56% (15.50 us high)` at 24 ms, longer pulses to
`PWM steady high` at about 1 s, shorter ones to `PWM steady low` at about 2 s.

## On each chip

Measured with `chipsharp build ... --no-cache` (December 2026). RAM is the program's variables: each board keeps 48
bytes more for the stack (the PMS150C and PMS150G 36). The six that fit run in chipsim; none has been tried on a real
chip yet.

The PFS chips' rows are ChipSharp's own back end's, their default; the PMS chips' are SDCC's, theirs. `--backend sdcc`
or `--backend own` builds the other way ([Two back ends](../../docs/targets/pfs154.md#two-back-ends)); with the own back
end the stack is the build's bound, which the RAM the variables leave must hold, not the 48 or 36 bytes above. With
`--backend own` it fits the PMS150C and PMS150G too: 701 words, 29 bytes of RAM, and a 34-byte stack.

| Chip | Board | Program memory | RAM | Packages | |
|---|---|---|---|---|---|
| [PFS154](../../docs/targets/pfs154.md) | `pfs154-bare` | 786 of 2016 words | 31 of 128 bytes | every package | runs in chipsim |
| [PFS172](../../docs/targets/pfs172.md) | `pfs172-bare` | 788 of 2016 words | 31 of 128 bytes | every package | runs in chipsim |
| [PFS122](../../docs/targets/pfs122.md) | `pfs122-bare` | 788 of 2016 words | 31 of 128 bytes | every package | runs in chipsim |
| [PMS154C](../../docs/targets/pms154c.md) | `pms154c-bare` | 866 of 2024 words | 47 of 128 bytes | every package | runs in chipsim |
| [PMS171B](../../docs/targets/pms171b.md) | `pms171b-bare` | 868 of 1512 words | 47 of 96 bytes | every package | runs in chipsim |
| [PFS173](../../docs/targets/pfs173.md) | `pfs173-bare` | 788 of 3008 words | 31 of 256 bytes | every package | runs in chipsim |
| [PMS152](../../docs/targets/pms152.md) | `pms152-bare` | fits | 45 + 48 = 93 of 80 bytes, 13 too many | | **does not fit** |
| [PMS150C](../../docs/targets/pms150c.md) | `pms150c-bare` | fits | 45 + 36 = 81 of 64 bytes, 17 too many | | **does not fit** |
| [PMS150G](../../docs/targets/pms150g.md) | `pms150g-bare` | fits | 45 + 36 = 81 of 64 bytes, 17 too many | | **does not fit** |

At 8 MHz, on each chip's board with `-8mhz` (`pfs154-bare-8mhz`, ...: the chip's page says what the clock changes), it
takes the same and fits the same six chips. TM2 then makes the 1008 Hz from the system clock / 4 / 31 in 256 steps of
3.9 us instead of 64 of 15.5 us: finer pulses, whose longest is 255 steps, 988 us, so PA3 never stays high at the top of
the fade. chipsim shows it.

**The PMS171B** has 96 bytes of RAM: 48 for the variables beside the stack's 48. The fade's variables take 47. That is
why it has one variable and two do-while loops, not two for loops with a variable each: in the C that SDCC compiles,
the two for loops took 6 bytes more, 53, which did not fit.

**The PMS152** has 80 bytes: 32 for the variables. The fade's take 45 there. 25 are the runtime's: the PWM, the
delay and the arguments passed to them. 20 are the program's: the pulse, and the values passed to `Pwm.Output` and
`Pwm.PulseMicroseconds`, which SDCC keeps at addresses of their own (4 bytes for each `int`). `chipsharp build -t
pms152-bare` refuses it, 13 bytes short. The target's 48 bytes for the stack stay as they are: the traffic light, with
the timer event coming while a pin is written, needs them.

**The PMS150C** and **the PMS150G** have 64 bytes: 28 for the variables beside their 36 for the stack. The fade's take
the 45 they take on the PMS152, 17 too many, and `chipsharp build -t pms150c-bare` refuses it. A fade by hand, a pin
written high and low with `Timing.DelayMicroseconds`, takes about 19 bytes there.
