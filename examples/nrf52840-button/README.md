# nrf52840-button

A button toggles the nRF52840 SuperMini's LED: each press turns it on or off through the pin event (`[Interrupt(Event.Pin)]`, a GPIOTE channel's IN event), while `Main` does nothing at all.

## Wiring

| Board | To |
|---|---|
| `P0.22` (the Pro Micro's D4) | one leg of a push button |
| `GND` | its other leg |

The button needs no resistor: `Pin.Input` with `Pull.Up` turns the pin's pull-up on. A real button bounces, so one press may toggle the LED more than once. The LED is the board's own (P0.15, lit while high).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840Button.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840Button.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840Button.uf2` and says what it takes: **4.3 KB** of flash and **108 bytes** of RAM. `flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program from 0x26000 on, after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## In Renode

The tests run it in Renode's nRF52840 (`Nrf52840RenodeTests`; [the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), from the .elf `chipsharp build --keep` writes beside the .uf2: each time the test takes P0.22 low, the LED changes within a few microseconds: the pin event, through a GPIOTE channel.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
