# ChipSharp's own ESP flasher: `esp-rom`

`chipsharp flash` writes an Espressif board (the ESP32, ESP32-S3, ESP32-C3, ESP32-C5, ESP32-C6 and ESP8266 boards) with
its own client of the chip's ROM loader, the flasher `esp-rom` (src/ChipSharp.Flasher.Esptool/EspRomFlasher.cs and
Loader/): no esptool, and no Python. esptool stays, as the flasher `esptool`: `chipsharp flash --flasher esptool`.

It writes what esptool's `write-flash` writes for the board, from the same target settings (`"esptool"`: the chip, the
ROM's boot offset, the speed), with the same checks of the image: the ROM-direct `Name.rom.bin` at the chip's boot offset
(`0x1000` on the ESP32, `0x2000` on the C5, `0x0` on the others), or a program that uses Wifi as its three files
(ESP-IDF's bootloader, the partition table at `0x8000`, the app at `0x10000`).

## What it does

1. **Download mode.** It resets the chip into its ROM's download mode through the port's DTR and RTS lines: a USB-UART
   bridge's sequence (RTS holds the chip in reset with IO0 high, then DTR takes IO0 low as RTS lets it out of reset), or,
   on a port with the chip's own USB Serial/JTAG (USB 303a:1001), that port's sequence.
2. **Sync.** It talks to the loader over SLIP at 115200 bit/s, as Espressif documents the ROM's serial protocol (the
   esptool documentation's *Serial Protocol* chapter), and checks that the chip is the board's: the chip id the ROM's
   GET_SECURITY_INFO gives, or the ESP32's and the ESP8266's ROM magic word.
3. **Flash.** It attaches the flash with the target's size (`"esp.flashSize"`) and moves to the target's speed
   (`"esptool.baud"`, 460800) where the ROM can.
4. **Write.** It writes each file in 1 KB blocks, compressed (zlib) where the ROM inflates it (every chip but the
   ESP8266), and checks each region's MD5, which the ROM computes (every chip but the ESP8266).
5. **Run.** It resets the chip, which then runs the program.

It uses the ROM's own commands only; esptool's faster flasher stub, which it uploads into RAM, is not used.

## A TCP serial port, and QEMU

`--port socket://host:port` flashes through a TCP connection to a serial port (pyserial's and esptool's spelling), which
has no reset lines: the chip must be in download mode already. Espressif's QEMU starts a chip there with its strapping
pins' value, and serves its UART0 on a TCP port:

```bash
qemu-system-xtensa -machine esp32 -nodefaults -display none -no-reboot -L <qemu>/share/qemu \
  -drive file=flash.bin,if=mtd,format=raw -global driver=esp32.gpio,property=strap_mode,value=15 \
  -serial tcp:127.0.0.1:5555,server=on,wait=on
chipsharp flash Blink.rom.bin -t esp32-devkitc --port socket://127.0.0.1:5555
```

(`value=2` for the ESP32-C3, ESP32-C5 and ESP32-C6, with `qemu-system-riscv32`.) QEMU writes the flash into
`flash.bin`; started again without the `-global` option, it boots what was written.

## What has been tried

| Chip | In Espressif's QEMU | On a board |
|---|---|---|
| ESP32 | written, MD5 verified, booted (the ROM-direct image, and a program that uses Wifi: its three files) | not yet |
| ESP32-C3 | written, MD5 verified, booted | not yet |
| ESP32-C5 | written, MD5 verified, booted | not yet |
| ESP32-C6 | written, MD5 verified, booted | not yet |
| ESP32-S3 | **not tried**: its ROM loader stops in QEMU (a LoadStoreError in the ROM) at its first command | not yet |
| ESP8266 | **not tried**: QEMU has no ESP8266 | not yet |

The reset into download mode (the DTR and RTS sequences) needs a board: QEMU starts in download mode by itself. Until a
board has been flashed, the ESP32-S3 and the ESP8266 are unproven; `--flasher esptool` flashes them with esptool.
