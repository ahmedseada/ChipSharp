# ch32v003-servo

A servo sweeps from 0 to 180 degrees and back, over and over: `pico-servo` on WCH's CH32V003 evaluation board.

A hobby servo reads the length of a pulse that comes 50 times a second: 1 ms turns it to one end (0 degrees), 2 ms to
the other (180 degrees), 1.5 ms to the middle. `Pwm.Output(20, 50)` makes PC4 a PWM output at 50 Hz (TIM1's channel
4) and `Pwm.PulseMicroseconds` sets the pulse, 5 degrees further every 40 ms; the chip makes the pulses on its own.
At 50 Hz TIM1 counts in 0.3125 us, so 1, 1.5 and 2 ms are exact and the others the nearest count (1027 us is
1026.875, 1083 us 1083.125).
Each 45 degrees goes to the console (USART1, PD5, 115200 baud):

```
servo at 0 degrees
servo at 45 degrees
servo at 90 degrees
servo at 135 degrees
servo at 180 degrees
servo at 135 degrees
...
```

## Wiring

| Board | To |
|---|---|
| `PC4` | the servo's signal (orange or yellow) |
| 5 V | the servo's + (red) |
| `GND` | the servo's - (brown or black) |
| `PD5` (TX) | a WCH-LinkE's RX (or a 3.3 V USB-to-serial adapter's), and `GND`: the console, 115200 baud |

The chip's 3.3 V pulse is enough for a servo's signal. A servo that moves draws more current than a WCH-LinkE gives:
power it from a 5 V supply of its own then, its - to the board's GND too. PWM's other pins are TIM1's PD2 and PC3 and
TIM2's PD4, PD3 and PC0 (PA1, TIM1's channel 2, is the board's crystal); each timer runs at one frequency, its
channels'.

The example uses the portable API alone (`Pwm`, `Timing`, `Console`): for a Pico, change the pin to 22 and build with
`-t pico` (that is `pico-servo`).

There is no `diagram.json`: Wokwi has no CH32V003 part.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Ch32v003Servo.dll -t ch32v003-evt
chipsharp flash bin\Release\net10.0\Ch32v003Servo.dll -t ch32v003-evt
```

It takes **5.4 KB** of the 16 KB of flash and **68 bytes** of the 2 KB of SRAM; `flash` writes it through a WCH-LinkE
(its SWDIO to the board's SWIO, PD1, GND to GND, 3V3 to VCC), as the
[CH32V003 page](../../docs/targets/ch32v003.md#flashing-the-ch32v003) says.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Servo.bin --ms 3000
```

It prints PC4's PWM each time the pulse changes, every 40 ms (`PC4 PWM 50.00 Hz, duty 5.00% (1000.00 us high)`, then
`1026.88 us`, `1055.00 us`, ... up to `2000.00 us` at 1.48 s and back), and the console's lines above.

## On the CH32V003 core board

It builds for the black CH32V003F4P6 core board with a USB-C port too (`ch32v003-core`), to the same `.bin`:
`-t ch32v003-core` in place of `-t ch32v003-evt` in the commands above. The WCH-LinkE goes to the debug header: SWDIO to
`SWD`, GND to `G`, 3V3 to `V` (the USB-C unplugged). Its RX goes to the pin marked `TX` (PD5), for the console. PA1 is a
PWM output there too (TIM1's channel 2): that board has no crystal.
[The CH32V003 core board](../../docs/targets/ch32v003.md#the-ch32v003-core-board-ch32v003-core).
