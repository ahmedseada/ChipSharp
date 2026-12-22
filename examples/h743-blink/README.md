# h743-blink

Blinks the WeAct H743's own LED, the blue one on PE3: half a second on, half a second off, with a delay loop. The LED is driven through a transistor, lit while PE3 is high; toggling it does not care.

## Wiring

Nothing: the LED is the board's.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Blink.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Blink.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Blink.elf` and says what it takes: **3.3 KB** of the 2 MB of flash and **60 bytes** of the DTCM's 128 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): PE3 goes low as the program starts and high at once (the first toggle), then changes every 500 ms (500.0 ms of virtual time apart).

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
