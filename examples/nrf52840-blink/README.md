# nrf52840-blink

Blinks the nRF52840 SuperMini's own LED, on P0.15: half a second on, half a second off, with a delay loop. The LED is lit while P0.15 is high; toggling it does not care.

## Wiring

Nothing: the LED is the board's (P0.15, lit while high).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840Blink.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840Blink.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840Blink.uf2` and says what it takes: **2.5 KB** of the 784 KB of flash the bootloader leaves and **60 bytes** of the 256 KB of RAM. `flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program from 0x26000 on, after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## In Renode

The tests run it in Renode's nRF52840 (`Nrf52840RenodeTests`; [the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), from the .elf `chipsharp build --keep` writes beside the .uf2: P0.15 goes low as the program starts, then changes every 500 ms (500.0 ms of virtual time apart).

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
