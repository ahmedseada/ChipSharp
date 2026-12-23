# nucleo-h743zi2-blink

Blinks the NUCLEO-H743ZI2's green LED, LD1 (PB0, lit while high): on for half a second, off for half a second, forever (`Pin.Output`, `Pin.Toggle`, `Timing.DelayMilliseconds(500)`). The WeAct board's examples (`h743-*`) blink PE3, which is no LED on the Nucleo: this is `h743-blink` with the Nucleo's LED.

## Wiring

Nothing to wire: LD1 is on the board (ST's UM2407 Rev 6, 7.6.1: PB0 through SB39, on as the board comes). LD2, the yellow one, is PE1 (pin 65) and LD3, the red one, PB14 (pin 30): put either in the program's `Led` to blink it instead. A USB cable to the ST-LINK's Micro-B port (CN1) gives the board its power and flashes it.

## Build and flash

Once: `chipsharp setup -t nucleo-h743zi2` (clang; and lwIP, which only a program that uses Ethernet is built with). Then, in this folder:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NucleoH743zi2Blink.dll -t nucleo-h743zi2
chipsharp flash bin\Release\net10.0\NucleoH743zi2Blink.dll -t nucleo-h743zi2
```

`build` writes `chipsharp-output\nucleo-h743zi2\NucleoH743zi2Blink.elf` and says what it takes:

```
flash 3.3 KB of 2048 KB (0.2%), dtcm 60 bytes of 128 KB (stack 16 KB reserved)
```

`flash` writes the .elf with ChipSharp's own ST-LINK client through the board's own STLINK-V3E (nothing else to plug in; ST's STSW-LINK009 driver, or WinUSB with Zadig), checks it, and resets the chip, which runs the program; [the STM32H743's page](../../docs/targets/h743.md) says more.

## What to expect

1. LD1, the green LED, comes on as soon as the program runs, then goes off and on every half second.
2. LD2 (yellow) and LD3 (red) stay dark.
3. The black reset button (B2) starts it again, LD1 lit first.

## In Renode

The Nucleo runs on Renode's STM32H743 as the WeAct board does, with the RCC's HSE at the ST-LINK's 8 MHz ([the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode); the Nucleo's machine is `Stm32h743EthernetTests.Nucleo`): PB0 goes high at the start, then changes every 500 ms.

**Not yet tried on a real board**: the NUCLEO-H743ZI2 support is built from ST's manuals, and no board has run it yet.
