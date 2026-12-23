# pico-usb-drive

The Raspberry Pi Pico as a small USB drive: press a button, and a disk of 32 KB with a `README.TXT` on it appears on the PC. Save a `NOTE.TXT` there and eject the disk: the program reads the file and writes it on the console, the serial port beside the drive.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

The disk is in the Pico's RAM, so what is saved there is gone when the board loses its power. The PC can reach those 32 KB and nothing else of the chip, whatever it sends. Until the button is pressed the PC sees a drive with no disk in it; after an eject the disk is the program's until the next press. The PC and the program never have it at the same time.

## Wiring

| Pico | To |
|---|---|
| the micro-USB port | the PC: power, the drive, the console and the uploads |
| GPIO 15 | one leg of a push button |
| GND | the button's other leg |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoUsbDrive.dll -t pico-usb
chipsharp flash bin\Release\net10.0\PicoUsbDrive.dll -t pico-usb
```

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), the button pressed at 300 ms and the disk read into `disk.img`:

```
chipsim rp2040 chipsharp-output\pico-usb\PicoUsbDrive.uf2 --ms 800 --input 15=high --input 15=low@300ms --input 15=high@400ms --usb-scsi "00 00 00 00 00 00@450ms" --usb-disk-read disk.img@500ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico-usb\PicoUsbDrive.uf2 --ms 800 --input 15=high --input 15=low@300ms --input 15=high@400ms --usb-scsi "00 00 00 00 00 00@450ms" --usb-disk-read disk.img@500ms
```

It prints `USB disk: 64 blocks read`; `disk.img` is a FAT12 volume with `README.TXT` on it.

More: [USB devices](../../docs/hardware/usb-devices.md#a-usb-drive).
