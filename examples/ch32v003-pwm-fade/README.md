# ch32v003-pwm-fade

Fades an LED on WCH's CH32V003 evaluation board up and down, forever: `Pwm.Output(28, 1000)` makes PD4 a PWM output,
and `Pwm.PulseMicroseconds` makes its pulse 20 us longer every 20 ms, up to the whole period in a second, then shorter
again. On the CH32V003, PD4, PD3 and PC0 are TIM2's channels 1 to 3, all at one frequency; TIM2 makes 1000 Hz exactly,
a period of 1000 us, each pulse to the microsecond. It is `stm8-pwm-fade`, line for line: the two chips share a
pinout, and PD4 is TIM2's channel 1 on both.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| Board | To |
|---|---|
| `PD4` | an LED with a 220 ohm resistor, to `GND` (lit while PD4 is high) |
| The debug header: SWIO (PD1), GND, VCC | A WCH-LinkE's SWDIO, GND and 3V3, to flash it; it powers the board too |

The board's own LEDs on the header P4 are wired from VCC, lit while their pin is low: a wire from LED1 to PD4 works
too, but fades the other way round (bright when the pulse is short). PWM's other pins are TIM1's PD2, PC3 and PC4 and
TIM2's PD3 and PC0. There is no `diagram.json`: Wokwi has no CH32V003 part.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003PwmFade.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003PwmFade.dll -t ch32v003-evt
```

It takes **4.2 KB** of the 16 KB of flash and **64 bytes** of the 2 KB of SRAM (`build` says `flash 4.2 KB of 16 KB
(26.5%), SRAM 64 bytes of 2 KB (stack 512 bytes reserved)`). `flash` writes it through a WCH-LinkE with ChipSharp's own
client (`wch-link`; `--flasher wlink` runs wlink instead), as the
[CH32V003 page](../../docs/targets/ch32v003.md#flashing-the-ch32v003) says.

## On the board

The LED grows brighter for a second, from dark to fully lit, then dimmer for a second, back to dark, over and over.

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`:

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003PwmFade.bin --ms 2100
```

It prints each new period of PD4: `PD4 PWM 1000.00 Hz, duty 2.00% (20.00 us high)` at 22 ms, 20 us more every 20 ms up
to `PD4 PWM steady high` at 1004.558 ms, then down to `PD4 PWM steady low` at 2005.578 ms, and up again.

## On the CH32V003 core board

It builds for the black CH32V003F4P6 core board with a USB-C port too (`ch32v003-core`), to the same `.bin`:
`-t ch32v003-core` in place of `-t ch32v003-evt` in the commands above. The LED and its resistor go from the pin marked
`PD4` to `G`. The WCH-LinkE goes to the debug header: SWDIO to `SWD`, GND to `G`, 3V3 to `V` (the USB-C
unplugged).
[The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
