# h743-button

The board's key K1 toggles the WeAct H743's LED: each press turns it on or off through the pin event (`[Interrupt(Event.Pin)]`, EXTI line 13), while `Main` does nothing at all.

## Wiring

Nothing: K1 is the board's own key, on PC13, which ties the pin to 3.3 V through 330 ohm while pressed (`Pin.Input` with `Pull.Down` holds it low otherwise), and the LED is the board's, on PE3. A real key bounces, so one press may toggle the LED more than once.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\H743Button.dll -t weact-h743
chipsharp flash bin\Release\net10.0\H743Button.dll -t weact-h743
```

`build` writes `chipsharp-output\weact-h743\H743Button.elf` and says what it takes: **4.9 KB** of the 2 MB of flash and **60 bytes** of the DTCM's 128 KB. `flash` writes the .elf with ChipSharp's own ST-LINK client through an ST-LINK V2 (a clone will do) on the board's SWD header (`3V3`, `SWDIO` to the ST-LINK's SWDIO, `SWCLK` to its SWCLK, `GND`), checks it, and resets the chip, which runs the program; [the WeAct H743's page](../../docs/targets/h743.md) says how to set the ST-LINK up, and how to use the chip's own USB DFU instead (hold BOOT0, plug the USB-C port in).

## In Renode

The tests run it in Renode's STM32H743 (`H743RenodeTests`; [the STM32H743 in Renode](../../docs/targets/h743.md#the-stm32h743-in-renode)): PC13 is an input with its pull-down, and each time the test drives it high (a press of K1), the LED changes within a few microseconds: the pin event, through EXTI line 13.

**Not yet tried on a real board**: the WeAct H743 support is built from ST's manuals and WeAct's sources, and no board has run it yet.
