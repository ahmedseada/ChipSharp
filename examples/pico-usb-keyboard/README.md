# pico-usb-keyboard

The Raspberry Pi Pico as a USB keyboard: each press of a button types `Hello from ChipSharp. ` wherever the PC's cursor is.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

It types nothing by itself, not even when it is plugged in: only a press of the button does, one line a press. Keep that in a program of your own: a board that types on its own is hard to stop, and to flash again. The console's serial port stays beside the keyboard on the same cable (`typed 1, Caps Lock off`).

`UsbKeyboard.Type` presses the keys of the **US English layout**. On a PC set to another layout, other letters may come: on a German one Y and Z change places.

## Wiring

| Pico | To |
|---|---|
| the micro-USB port | the PC: power, the keyboard, the console and the uploads |
| GPIO 15 | one leg of a push button |
| GND | the button's other leg |

No resistor: the pad's pull-up holds the pin high until the button takes it low.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoUsbKeyboard.dll -t pico-usb
chipsharp flash bin\Release\net10.0\PicoUsbKeyboard.dll -t pico-usb
```

Open a text editor, click into it, and press the button.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 300 ms:

```
chipsim rp2040 chipsharp-output\pico-usb\PicoUsbKeyboard.uf2 --ms 900 --input 15=high --input 15=low@300ms --input 15=high@700ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico-usb\PicoUsbKeyboard.uf2 --ms 900 --input 15=high --input 15=low@300ms --input 15=high@700ms
```

It prints each report as the keys held (`USB keyboard: e1 0b`, the numbers of the HID usage tables: left Shift and H), and at the end what was typed: `USB keyboard typed "Hello from ChipSharp. "`.

More: [USB devices](../../docs/hardware/usb-devices.md).
