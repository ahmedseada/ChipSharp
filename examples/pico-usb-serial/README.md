# pico-usb-serial

A command prompt on the Raspberry Pi Pico's own USB port:

```
> 
ChipSharp on a Pico, over USB. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board.** It is built and checked on the PC only; the board arrives later.

Built for the board `pico-usb`, the console is the micro-USB port the Pico is powered and flashed through: the program makes it a CDC serial port, and Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install), so no USB-UART adapter is needed. `on` and `off` light the Pico's LED (GPIO 25) and put it out, `status` says whether it is lit, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the stack (`stackalloc`), as `Console.ReadLine` would make a string: no heap. It is `examples/promicro-serial` with the Pico's LED. Built for `pico`, the same program runs on UART0 instead (GPIO 0 and 1, 115200 baud).

As with the Pro Micro and Arduino's `Serial`, what the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (PuTTY and the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line: open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for 1200 baud: closing the port at 1200 baud reboots the Pico into BOOTSEL, its `RPI-RP2` drive, which is how `chipsharp flash` uploads.

## Wiring

| Pico | To |
|---|---|
| the micro-USB port | the PC: power, the console, and the uploads |

UART0 is free for the program beside the console: `Uart.Open(0, 0, 1, 115200)` opens it on GPIO 0 (TX) and GPIO 1 (RX), for a USB-UART adapter or another chip (3.3 V levels).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoUsbSerial.dll -t pico-usb
chipsharp flash bin\Release\net10.0\PicoUsbSerial.dll -t pico-usb
```

It takes **8.7 KB** of the Pico's 2 MB of flash and **608 bytes** of its 264 KB of RAM (`build` says `flash 8.7 KB of 2048 KB (0.4%), RAM 608 bytes of 264 KB (stack 8 KB reserved)`). `flash` reboots the Pico into BOOTSEL through this very port (opened at 1200 baud and closed), waits for the `RPI-RP2` drive and copies the .uf2 there; close the terminal first. When no port answers (the first upload, or a program that does not answer USB), hold BOOTSEL while plugging the Pico in, and `flash` takes the drive as it appears.

## Simulate

Without a board, in chipsim (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), whose USB host enumerates the device, opens the port, then types Enter, `on` and `status`:

```
chipsim rp2040 chipsharp-output\pico-usb\PicoUsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico-usb\PicoUsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

It prints the enumeration (`USB device 1209:0001, ...`, `USB SET_CONFIGURATION 1`, `USB port opened: 115200 baud, DTR on`), then what the console writes, each line as `USB: ...`: the list after the first Enter, `> on`, `LED on` (and `GPIO25 high`), `> status`, `LED on, 2 commands`. `--usb-touch 600` does the 1200-baud touch: the program reboots the chip through the boot ROM's `reset_usb_boot`, and the run stops there (`PicoUsbSimulatorTests`).
