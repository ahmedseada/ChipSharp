# bluepill-usb-serial

A command prompt on the Blue Pill's own USB port:

```
> 
ChipSharp on a Blue Pill, over USB. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board**: the Blue Pill's USB console is built from ST's manuals, and has not run on a Blue Pill yet (in Renode only a smoke run: see below).

Built for the board `bluepill-usb`, the console is the board's USB port, which is wired to the STM32F103's own USB (the board has no USB-serial chip): the program makes it a CDC serial port, and Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install), so no USB-UART adapter is needed. `on` and `off` light the board's LED (PC13) and put it out, `status` says whether it is lit, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the stack (`stackalloc`): no heap. It is `examples/rp2350zero-usb-serial` with the Blue Pill's LED.

What the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (PuTTY and the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line: open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for 1200: closing the port at 1200 baud restarts the program (the port goes and comes back).

## Check R10 first

The resistor from `A12` (PA12, the USB port's D+) to 3.3 V, R10 on the board, tells the PC a device is there, and it must be about 1.5 kohm. Many Blue Pills carry 10 kohm (marked `103`) or 4.7 kohm (`472`): with those some PCs and hubs enumerate the board and some say "Device descriptor request failed". With the board unpowered, measure between `A12` and `3.3`:

| You measure | What to do |
|---|---|
| about 1.5 kohm | nothing |
| about 10 kohm | replace R10 with 1.5 kohm (0603, `152`), or solder 1.8 kohm from `A12` to `3.3` (10k and 1.8k together: 1.5k) |
| about 4.7 kohm | replace R10 with 1.5 kohm, or solder 2.2 kohm from `A12` to `3.3` (4.7k and 2.2k together: 1.5k) |

A USB-C Blue Pill without the two 5.1 kohm resistors on its CC pins gets no power from a C-to-C cable: use an A-to-C cable.

## Wiring

| Blue Pill | To |
|---|---|
| the USB port | the PC: power and the console |
| the SWD header (`IO`, `CLK`, `GND`) | an ST-LINK V2's SWDIO, SWCLK and GND, for the flash (not its 3.3 V: the USB port powers the board) |

The LED is the board's own (PC13, lit while low). USART1 is free for the program beside the console: `Uart.Open(0, 9, 10, 115200)` opens it on PA9 (TX) and PA10 (RX). PA11 and PA12 are the USB port's: `chipsharp check` refuses them.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\BluePillUsbSerial.dll -t bluepill-usb
chipsharp flash bin\Release\net10.0\BluePillUsbSerial.dll -t bluepill-usb
```

It takes **9.4 KB** of the board's 64 KB of flash and **716 bytes** of its 20 KB of SRAM (`build` says `flash 9.4 KB of 64 KB (14.7%), SRAM 716 bytes of 20 KB (stack 4 KB reserved)`); the USB console is 5.1 KB of the flash and 641 bytes of the SRAM. `flash` writes the .elf with ChipSharp's own ST-LINK client through the ST-LINK on the SWD header (BOOT0 at 0), as for `bluepill`, and resets the chip: the program holds D+ low for 10 ms as it starts, so the PC sees the board go and come back, and Device Manager shows a **USB Serial Device (COMn)**, USB `1209:0001`. [The Blue Pill's page](../../docs/targets/bluepill.md#the-console-on-the-usb-port-bluepill-usb) has the rest.

## In Renode

Renode's STM32F103 has no USB peripheral, so the console itself does not run there: `BluePillUsbRenodeTests` runs `bluepill-blink` built for `bluepill-usb`, which holds PA12 low for 10 ms and then blinks the LED as on the Blue Pill.
