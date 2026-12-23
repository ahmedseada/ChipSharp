# rp2350zero-usb-serial

A command prompt on the Waveshare RP2350-Zero's own USB port, the USB-C port:

```
> 
ChipSharp on an RP2350-Zero, over USB. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has not run on an RP2350-Zero yet.

Built for the board `rp2350-zero-usb`, the console is the board's USB-C port, which is wired to the RP2350's own USB (the board has no USB-serial chip): the program makes it a CDC serial port, and Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install), so no USB-UART adapter is needed. `on` and `off` light your LED (GPIO 15) and put it out, `status` says whether it is lit, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the stack (`stackalloc`): no heap. It is `examples/pico-usb-serial` on the RP2350-Zero's pins.

What the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (PuTTY and the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line: open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for 1200 baud: closing the port at 1200 baud reboots the board into BOOTSEL, its `RP2350` drive, which is how `chipsharp flash` uploads.

## Wiring

An LED of your own on GPIO 15: GPIO 15 to a 220 ohm to 1 kohm resistor, the resistor to the LED's anode (its long leg), the LED's cathode to GND. The board's own LED, a WS2812 RGB LED on GPIO 16, takes timed pulses that a plain pin cannot give.

| RP2350-Zero | To |
|---|---|
| the USB-C port | the PC: power, the console, and the uploads |
| GPIO 15 | the LED, through its resistor |

UART0 is free for the program beside the console: `Uart.Open(0, 0, 1, 115200)` opens it on GPIO 0 (TX) and GPIO 1 (RX).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroUsbSerial.dll -t rp2350-zero-usb
chipsharp flash bin\Release\net10.0\Rp2350ZeroUsbSerial.dll -t rp2350-zero-usb
```

It takes **10.1 KB** of the board's 4 MB of flash and **640 bytes** of its 520 KB of SRAM (`build` says `flash 10.1 KB of 4096 KB (0.2%), RAM 640 bytes of 520 KB (stack 8 KB reserved)`). `flash` reboots the board into BOOTSEL through this very port (opened at 1200 baud and closed), waits for the `RP2350` drive and copies the .uf2 there; close the terminal first. When no port answers (the first upload, or a program that does not answer USB), hold BOOT while plugging the board in (or while pressing RESET), and `flash` takes the drive as it appears. [The RP2350's page](../../docs/targets/rp2350.md#the-console-on-usb) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names), with the Pico simulator's USB host on its USB controller, which enumerates the device, opens the port, then types Enter, `on` and `status`:

```
chipsim rp2350 chipsharp-output\rp2350-zero-usb\Rp2350ZeroUsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero-usb\Rp2350ZeroUsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

It prints the enumeration (`USB device 1209:0001, ...`, `USB port opened: 115200 baud, DTR on`), then each line the console writes as `USB: ...`, and GPIO 15 follows `on`. `--usb-touch 600` does the 1200-baud touch: the program reboots the chip through the bootrom's `reboot` into BOOTSEL, and the run stops there (`Rp2350UsbSimulatorTests`).
