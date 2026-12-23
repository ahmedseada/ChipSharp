# pico-music-box

A music box on the Raspberry Pi Pico: a press of the button plays a tune on a DFPlayer Mini (`DfPlayer`) and turns a figure on a stepper motor behind a TMC2209 driver (`Tmc2209` for its current, `StepDir` for its steps). Both stop when the tune ends, or at the next press. Nothing plays and nothing turns before the button is pressed.

**Not yet tried on real parts.** It is built, and run in the simulator, on the PC only.

## Wiring

| Pico | To |
|---|---|
| the micro-USB port | the PC: power, the console and the uploads |
| GPIO 15 | one leg of a push button, its other leg to GND |
| GPIO 4 (UART1's TX) | the player's RX |
| GPIO 5 (UART1's RX) | the player's TX |
| VBUS (5 V), GND | the player's VCC and GND |
| GPIO 0 (UART0's TX) | through 1 kOhm to the driver's PDN_UART pin (often marked PDN or UART) |
| GPIO 1 (UART0's RX) | straight to the same PDN_UART pin |
| GPIO 2, GPIO 3 | the driver's STEP and DIR |
| GPIO 6 | the driver's EN, with 10 kOhm from it to 3V3, so that the motor has no current until the program runs |
| 3V3, GND | the driver's VIO and GND |

- The speaker (4 or 8 Ohm, 3 W at most) goes to the player's SPK1 and SPK2, never to GND.
- The motor's two coils go to the driver's A1, A2 and B1, B2, and its supply (12 V, say, with 100 uF beside the driver) to VM and GND. Never plug or unplug the motor while the supply is on.
- The card is FAT32 with a folder `MP3` and the tune in it as `0001.mp3`.

**Set the current first**: `MotorCurrent` in `Program.cs` is 400 mA. It must not be more than your motor's plate says, and it is right only when the module's sense resistors are 0.11 Ohm (marked R110), as on most.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoMusicBox.dll -t pico-usb
chipsharp flash bin\Release\net10.0\PicoMusicBox.dll -t pico-usb
```

The target is `pico-usb`, whose console is the USB port, because both UARTs are taken.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 1.2 s:

```
chipsim rp2040 chipsharp-output\pico-usb\PicoMusicBox.uf2 --ms 1700 --serial 1=dfplayer@boot --serial 0=tmc2209 --input 15=high --input 15=low@1200ms --input 15=high@1260ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico-usb\PicoMusicBox.uf2 --ms 1700 --serial 1=dfplayer@boot --serial 0=tmc2209 --input 15=high --input 15=low@1200ms --input 15=high@1260ms
```

It prints the driver's settings (`run 398 mA, hold 184 mA, 16 microsteps`), `USB: Ready: press the button`, then `plays track 1 (folder MP3) at volume 15`, the steps on GPIO 2, and `USB: Done` when the model's short tune ends.

More: [Serial and bus parts](../../docs/components/serial-bus-parts.md).
