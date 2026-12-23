# rp2040-w25q128-blink

Blinks an LED on a bare RP2040 board with a 16 MB W25Q128 flash, built on Raspberry Pi's reference design (the target
`rp2040-w25q128`): half a second on, half a second off, with a delay loop. It is `pico-blink` with the LED's pin as a
setting.

## Set the LED's pin

The board has no LED ChipSharp knows of: its pins are your board's. The pin is a constant at the top of `Program.cs`:

```csharp
const int Led = 25;     // the GPIO your LED is on: set it for your board (25 is the Pico's LED pin)
```

GPIO 25 is where the Raspberry Pi Pico has its LED, and many RP2040 boards copy it. Set `Led` to your board's LED's
GPIO (its schematic or silk screen says), or wire an LED of your own there: the GPIO to a 220 ohm to 1 kohm resistor,
the resistor to the LED's anode (its long leg), the LED's cathode to GND.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2040W25q128Blink.dll -t rp2040-w25q128
chipsharp flash bin\Release\net10.0\Rp2040W25q128Blink.dll -t rp2040-w25q128
```

`build` writes `chipsharp-output\rp2040-w25q128\Rp2040W25q128Blink.uf2`. To flash, hold the board's BOOTSEL button
while plugging it in: the RP2040's boot ROM shows a drive named `RPI-RP2`, and `flash` copies the .uf2 there; the board
then runs the program. With `-t rp2040-w25q128-usb` the console is the board's USB port instead of UART0, and
`chipsharp flash` reboots the board into BOOTSEL by itself once a program of that board runs. [The board's
page](../../docs/targets/rp2040-w25q128.md) has the rest.

## In the simulator

chipsim runs any RP2040 image (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\rp2040-w25q128\Rp2040W25q128Blink.uf2 --ms 1200
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\rp2040-w25q128\Rp2040W25q128Blink.uf2 --ms 1200
```

GPIO 25 is driven low, then goes high as the loop starts and changes every 500 ms:

```
[     0.021 ms] GPIO25 low
[     0.021 ms] GPIO25 high
[   500.022 ms] GPIO25 low
[  1000.021 ms] GPIO25 high
```

**Not yet tried on a real board**: the target is built from Raspberry Pi's design document and Winbond's datasheet,
and has run in rp2040js only.
