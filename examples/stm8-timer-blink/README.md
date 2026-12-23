# stm8-timer-blink

Blinks the LED of the blue STM8S103F3P6 board from the timer event while `Main` counts the seconds:
`Timing.EveryMilliseconds(500)` runs the `[Interrupt(Event.Timer)]` method every 500 ms, whatever `Main` is doing, and
`Main` waits a second at a time and prints how many times the LED has changed. On the STM8S103 the timer event is
TIM1's compare 1, at the clock's microsecond: the event and the delays share the clock TIM1 counts, so it never
drifts.

**Not yet tried on a real board**: it has run in chipsim only.

## Wiring

| Board | To |
|---|---|
| PD5 (D5, TX) | a 3.3 V USB-to-serial adapter's RX, for the lines (115200 baud, 8N1) |
| GND | the adapter's GND |
| The SWIM header | an ST-LINK V2, to flash it (see `stm8-blink`) |

The LED is the board's own, on PB5, lit while PB5 is low.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Stm8TimerBlink.dll -t stm8s103-board
chipsharp flash bin\Release\net10.0\Stm8TimerBlink.dll -t stm8s103-board
```

It takes **3.3 KB** of the 8 KB of flash and **32 bytes** of the 1 KB of RAM (`build` says `flash 3.3 KB of 8 KB
(41.6%), RAM 32 bytes of 1 KB (stack 256 bytes reserved)`). `flash` writes it through an ST-LINK V2 with ChipSharp's
own client (`stlink-swim`), as `stm8-blink`'s README says.

## On the board

The LED lights as the program starts, then changes every half second. A terminal on the adapter's port shows
`ChipSharp on an STM8S103 board: the LED blinks from the timer event`, then a line a second: `1 s, 2 toggles`,
`2 s, 4 toggles`, ...

## In the simulator

`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`:

```
chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8TimerBlink.hex --ms 2600
```

It prints `PB5 low` (lit) at once, the first line on UART1, then PB5 let go (`PB5 input`: dark) and low again every
500 ms from 500.158 ms on, and `UART1: 1 s, 2 toggles` at 1007.658 ms, `UART1: 2 s, 4 toggles` at 2008.969 ms (each
second's delay starts after the line before it is sent).
