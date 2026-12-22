# blackpill-usb-serial

A command prompt on the Black Pill's own USB-C port:

```
> 
ChipSharp on a Black Pill, over USB. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board**: the Black Pill's USB console is built from ST's manuals (RM0383's OTG_FS) and has run in Renode only.

Built for the board `blackpill-f411-usb`, the console is the board's USB-C port, which is wired to the STM32F411's own USB (OTG_FS, PA11 and PA12): the program makes it a CDC serial port, and Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install), so no USB-UART adapter is needed. `on` and `off` light the board's blue LED (PC13) and put it out, `status` says whether it is lit, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the stack (`stackalloc`): no heap. It is `examples/rp2350zero-usb-serial` on the Black Pill.

What the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (PuTTY and the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line: open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for 1200 baud: closing the port at 1200 baud restarts the program (the port goes and comes back).

## Wiring

Nothing but the board: its LED is its own (PC13, lit while low).

| Black Pill | To |
|---|---|
| the USB-C port | the PC: power and the console |
| the SWD header (3V3, SWDIO, SWCLK, GND) | an ST-LINK V2, for the uploads: SWDIO, SWCLK and GND (not its 3.3 V while the USB-C cable powers the board) |

USART1 is free for the program beside the console: `Uart.Open(0, 9, 10, 115200)` opens it on PA9 (TX) and PA10 (RX). PA11 and PA12 are the USB port's: no pin of the program's.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BlackPillUsbSerial.dll -t blackpill-f411-usb
chipsharp flash bin\Release\net10.0\BlackPillUsbSerial.dll -t blackpill-f411-usb
```

`build` writes `chipsharp-output\blackpill-f411-usb\BlackPillUsbSerial.elf` and says what it takes: **9.9 KB** of the chip's 512 KB of flash and **808 bytes** of its 128 KB of SRAM (`flash 9.9 KB of 512 KB (1.9%), SRAM 808 bytes of 128 KB (stack 8 KB reserved)`); the USB console is 5.2 KB and 734 bytes of it. `flash` writes the .elf with ChipSharp's own ST-LINK client through the ST-LINK on the board's SWD header, as for `blackpill-f411`, and resets the chip; the PC then finds a "USB Serial Device (COMn)", USB 1209:0001. [The Black Pill's page](../../docs/targets/blackpill.md#the-console-on-the-usb-port-blackpill-f411-usb) has the rest.

## In Renode

Renode's model of the DWC2 core with its USB host terminal runs it on the STM32F411's OTG_FS, which ChipSharp's machine adds over the STM32F412 platform (`BlackPillUsbRenodeTests`): the terminal enumerates the device, opens the port, types Enter, `on` and `status`, and the console answers each as above.
