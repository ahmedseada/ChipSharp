# rp2350zero-uart-echo

A command prompt on the console (UART0, 115200 baud): `led on`, `led off`, `status`; anything else is echoed back. `Console.ReadLine` waits for each line.

## Wiring

An LED of your own on GPIO 15: GPIO 15 to a 220 ohm to 1 kohm resistor, the resistor to the LED's anode (its long leg), the LED's cathode to GND. The board's own LED, a WS2812 RGB LED on GPIO 16, takes timed pulses that a plain pin cannot give; `rp2350zero-rgb-led` lights it through PIO.

A USB-UART adapter (CP2102, CH340G, FT232) for the console: its RX to GPIO 0, its TX to GPIO 1, GND to GND. The board's USB-C port is the RP2350's own USB, which ChipSharp does not use yet.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroUartEcho.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroUartEcho.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroUartEcho.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroUartEcho.uf2 --ms 400 --send "0=led on\r@50ms" --send "0=status\r\n@100ms" --send "0=led off\r@200ms"
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroUartEcho.uf2 --ms 400 --send "0=led on\r@50ms" --send "0=status\r\n@100ms" --send "0=led off\r@200ms"
```

The prompt answers each command typed, and GPIO 15 follows `led on` and `led off` (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.
