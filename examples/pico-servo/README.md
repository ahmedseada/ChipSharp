# pico-servo

A servo sweeps from 0 to 180 degrees and back, over and over. A hobby servo reads the length of a pulse that comes 50 times a second: 1 ms turns it to one end (0 degrees), 2 ms to the other (180 degrees). `Pwm.Output(22, 50)` makes the 50 Hz on GPIO 22, `Pwm.PulseMicroseconds` the length; the chip makes the pulses on its own. Each 45 degrees goes to the console (UART0, GPIO 0, 115200 baud). No heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP22` (pin 29) | the servo's signal (orange or yellow) |
| `VBUS` (pin 40) | the servo's + (red): 5 V from USB |
| `GND` (pin 38) | the servo's - (brown or black) |
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX, for the lines (its GND to GND) |

The Pico's 3.3 V pulse is enough for a servo's signal. A servo that moves under load draws more than a PC's USB port likes: power it from a 5 V supply of its own then, its - to the Pico's GND too.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoServo.dll -t pico
chipsharp flash bin\Release\net10.0\PicoServo.dll -t pico
```

It takes **5.9 KB** of the Pico's 2 MB of flash and **116 bytes** of its 264 KB of RAM (`build` says `flash 5.9 KB of 2048 KB (0.3%), RAM 116 bytes of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoServo.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The servo turns slowly from one end to the other in about 1.5 s, then back, and the terminal shows `servo at 0 degrees`, `servo at 45 degrees`, ... at each 45 degrees.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim rp2040 chipsharp-output\pico\PicoServo.uf2 --ms 1600
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoServo.uf2 --ms 1600
```

It prints GPIO 22's PWM each time the pulse changes, every 40 ms (`GPIO22 PWM 50.00 Hz, duty 5.00% (999.90 us high)` at 40 ms, then `1027.09 us`, `1054.89 us`, ...), and `UART0: servo at 0 degrees` at once, `45 degrees` at 360 ms, ... `180 degrees` at 1440 ms.

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the circuit: a `wokwi-servo` with its `PWM` on `GP22`, `V+` on `VBUS` and `GND` on `GND.8`, UART0 on the serial monitor. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoServo.uf2`.
