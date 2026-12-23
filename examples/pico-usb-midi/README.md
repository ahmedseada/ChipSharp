# pico-usb-midi

The Raspberry Pi Pico as a USB MIDI instrument: a button plays middle C on the PC for as long as it is held, and the notes the PC plays light the Pico's LED.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

The board makes no sound: a music program on the PC (a DAW, or a synthesizer in the browser) does, with the board as its MIDI input. The board is a MIDI output for it too. The console's serial port stays beside it on the same cable.

## Wiring

| Pico | To |
|---|---|
| the micro-USB port | the PC: power, MIDI, the console and the uploads |
| GPIO 15 | one leg of a push button |
| GND | the button's other leg |

The LED is the Pico's own (GPIO 25).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoUsbMidi.dll -t pico-usb
chipsharp flash bin\Release\net10.0\PicoUsbMidi.dll -t pico-usb
```

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button held from 200 to 400 ms, and a note from the PC at 450 ms, off at 500 ms:

```
chipsim rp2040 chipsharp-output\pico-usb\PicoUsbMidi.uf2 --ms 700 --input 15=high --input 15=low@200ms --input 15=high@400ms --usb-midi "09 90 40 64@450ms" --usb-midi "08 80 40 40@500ms"
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico-usb\PicoUsbMidi.uf2 --ms 700 --input 15=high --input 15=low@200ms --input 15=high@400ms --usb-midi "09 90 40 64@450ms" --usb-midi "08 80 40 40@500ms"
```

It prints `USB MIDI: 90 3c 64 (note on 60, velocity 100, channel 1)` and the note off, then `GPIO25 high` and `low` for the PC's note.

More: [USB devices](../../docs/hardware/usb-devices.md#midi).
