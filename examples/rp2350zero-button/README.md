# rp2350zero-button

A push button on GPIO 14 toggles an LED of your own on GPIO 15 through the pin event (`Pin.WatchFalling` and an `[Interrupt(Event.Pin)]` method), while `Main` does nothing.

## Wiring

An LED of your own on GPIO 15: GPIO 15 to a 220 ohm to 1 kohm resistor, the resistor to the LED's anode (its long leg), the LED's cathode to GND. The board's own LED, a WS2812 RGB LED on GPIO 16, takes timed pulses that a plain pin cannot give; `rp2350zero-rgb-led` lights it through PIO.

A push button between GPIO 14 and GND: the pad's pull-up holds the pin high until it is pressed. (Not to 3.3 V against the pull-down, as the Pico's example: on an RP2350 A2 the pull-down cannot pull the pin back down, erratum RP2350-E9.)

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroButton.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroButton.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroButton.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroButton.uf2 --ms 100 --input 14=low@20ms --input 14=high@30ms --input 14=low@50ms --input 14=high@60ms
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroButton.uf2 --ms 100 --input 14=low@20ms --input 14=high@30ms --input 14=low@50ms --input 14=high@60ms
```

GPIO 15 changes at each press, within a few microseconds of it (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
