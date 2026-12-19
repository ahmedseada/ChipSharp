# nrf52840-usb-serial

A command prompt on the nRF52840 SuperMini's own USB port, its USB-C port:

```
> 
ChipSharp on an nRF52840 SuperMini, over USB. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board**: the nRF52840's USB console is built from Nordic's Product Specification, checked against nrfx's and TinyUSB's drivers, and has not run on a SuperMini yet.

Built for the board `nrf52840-supermini-usb`, the console is the board's USB-C port, which is the nRF52840's own USB (the board has no USB-serial chip): the program makes it a CDC serial port, and Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install), so no USB-UART adapter is needed. `on` and `off` light the board's LED (P0.15) and put it out, `status` says whether it is lit, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the stack (`stackalloc`): no heap. It is `examples/rp2350zero-usb-serial` with the SuperMini's LED.

What the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (PuTTY and the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line: open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for 1200 baud: closing the port at 1200 baud restarts the board into its bootloader, the `NICENANO` drive, which is how `chipsharp flash` uploads.

## Wiring

Nothing: the LED is the board's (P0.15, lit while high), and the USB-C port goes to the PC.

| nRF52840 SuperMini | To |
|---|---|
| the USB-C port | the PC: power, the console, and the uploads |

UARTE0 is free for the program beside the console: `Uart.Open(0, 6, 8, 115200)` opens it on P0.06 (TX) and P0.08 (RX), the header's TX and RX.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840UsbSerial.dll -t nrf52840-supermini-usb
chipsharp flash bin\Release\net10.0\Nrf52840UsbSerial.dll -t nrf52840-supermini-usb
```

It takes **9.8 KB** of the 784 KB of flash the bootloader leaves and **720 bytes** of the 256 KB of RAM (`build` says `flash 9.8 KB of 784 KB (1.3%), RAM 720 bytes of 256.0 KB (stack 8 KB reserved)`). The first time, double-tap the board's reset button (`RST` to `GND` twice within half a second) so that Adafruit's bootloader shows its `NICENANO` drive, and `flash` copies the .uf2 there. From then on `flash` restarts the board into the bootloader through this very port (opened at 1200 baud and closed), waits for the `NICENANO` drive and copies the .uf2 there, no button needed; close the terminal first. When no port answers (a program that does not answer USB), double-tap reset again, and `flash` takes the drive as it appears. [The nRF52840's page](../../docs/targets/nrf52840.md#the-console-on-usb) has the rest.

## In Renode

Renode's nRF52840 has no USB, so this program does not run there; the tests run `nrf52840-blink` built for `nrf52840-supermini-usb` instead, which blinks as on `nrf52840-supermini` (no VBUS, so the USB port never starts) (`Nrf52840UsbRenodeTests`).
