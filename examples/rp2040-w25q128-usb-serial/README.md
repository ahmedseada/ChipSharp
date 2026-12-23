# rp2040-w25q128-usb-serial

A command prompt on the USB port of a bare RP2040 board with a 16 MB W25Q128 flash, built on Raspberry Pi's reference
design (the target `rp2040-w25q128-usb`):

```
> 
ChipSharp on an RP2040 board, over USB. Commands: on, off, status
> on
LED on
> status
LED on, 2 commands
```

**Not yet tried on a real board**: it has run in chipsim and rp2040js only.

The console is the USB port the board is powered and flashed through: the program makes it a CDC serial port, and
Windows 10 and 11 give it their own driver (`usbser.sys`: a "USB Serial Device", no driver to install), so no USB-UART
adapter is needed. `on` and `off` light an LED and put it out, `status` says whether it is lit and how many commands
have come, Enter on its own gives the list, anything else comes back. A line is read char by char into a span on the
stack (`stackalloc`): no heap. It is `pico-usb-serial` with the LED's pin as a setting, as `rp2040-w25q128-blink` has
it. Built for `rp2040-w25q128`, the same program runs on UART0 instead (GPIO 0 and 1, 115200 baud).

What the program writes before a terminal has opened the port is dropped: a terminal opens it with DTR on (PuTTY and
the Arduino IDE's serial monitor do; a .NET `SerialPort` needs `DtrEnable = true`). So the prompt waits for a line:
open the port, press Enter, and the list comes. The speed the terminal sets does not matter (USB has none), but for
1200 baud: closing the port at 1200 baud reboots the board into BOOTSEL, its `RPI-RP2` drive, which is how
`chipsharp flash` uploads.

## Set the LED's pin

The board has no LED ChipSharp knows of: its pins are your board's. The pin is a constant at the top of `Program.cs`:

```csharp
const int Led = 25;                 // the GPIO your LED is on, lit while high: set it for your board (25 is the Pico's)
```

GPIO 25 is where the Raspberry Pi Pico has its LED, and many RP2040 boards copy it. Set `Led` to your board's LED's
GPIO (its schematic or silk screen says), or wire an LED of your own there. On a board with nothing on GPIO 25 the
prompt works all the same, and lights nothing.

## Wiring

| Board | To |
|---|---|
| the USB port | the PC: power, the console, and the uploads |
| `Led`'s GPIO (25 as shipped) | a 220 ohm to 1 kohm resistor, then an LED's anode (long leg); its cathode to GND, if the board has no LED there |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2040W25q128UsbSerial.dll -t rp2040-w25q128-usb
chipsharp flash bin\Release\net10.0\Rp2040W25q128UsbSerial.dll -t rp2040-w25q128-usb
```

It takes **8.7 KB** of the board's 16 MB of flash and **608 bytes** of its 264 KB of RAM (`build` says
`flash 8.7 KB of 16384 KB (0.1%), RAM 608 bytes of 264 KB (stack 8 KB reserved)`). `flash` reboots the board into
BOOTSEL through this very port (opened at 1200 baud and closed), waits for the `RPI-RP2` drive and copies the .uf2
there; close the terminal first. For the first upload, or a program that does not answer USB, hold the board's BOOTSEL
button (or close its USB_BOOT jumper) while plugging it in, and `flash` takes the drive as it appears.
[The board's page](../../docs/targets/rp2040-w25q128.md) has the rest.

## On the board

Open the board's serial port ("USB Serial Device (COMn)" in the Device Manager) in a terminal, press Enter, and the
list of commands comes. `on` lights the LED (`LED on`), `off` puts it out, `status` answers `LED on, 2 commands`.

## In the simulator

Without a board, in chipsim (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), whose USB host
enumerates the device, opens the port, then types Enter, `on` and `status`:

```
chipsim rp2040 chipsharp-output\rp2040-w25q128-usb\Rp2040W25q128UsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same
lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\rp2040-w25q128-usb\Rp2040W25q128UsbSerial.uf2 --ms 700 --usb-send "\r@300ms" --usb-send "on\r@400ms" --usb-send "status\r@500ms"
```

It prints the enumeration (`USB device 1209:0001, ...`, `USB strings: manufacturer "ChipSharp", product "ChipSharp
RP2040"`, `USB port opened: 115200 baud, DTR on`), then what the console writes, each line as `USB: ...`: the list
after the first Enter, `> on`, `LED on` (and `GPIO25 high`), `> status`, `LED on, 2 commands`. `--usb-touch 600` does
the 1200-baud touch: the program reboots the chip through the boot ROM's `reset_usb_boot`, and the run stops there.
