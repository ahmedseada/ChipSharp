# nrf52840-storage

Counts the board's starts in its own flash: each start reads the count, adds one, keeps it with `Settings.SetInt` (ChipSharp.Components) and prints `boot 1`, `boot 2`, ... on the console, then ends. Settings keeps it in the last two 4 KB pages of Storage's area, the end of the data area the bootloader leaves an application ([Storage](../../docs/hardware/storage.md)), written through the NVMC: the program does not use Bluetooth LE, so no SoftDevice runs beside it (`nrf52840-ble-serial` keeps its count through the SoftDevice instead). The count stays while the board has no power, and when the program is flashed again. No heap.

## Wiring

Only the console. It is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB (the bootloader's drive, and the console of `-t nrf52840-supermini-usb`), so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840Storage.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840Storage.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840Storage.uf2` and says what it takes, and where Storage's area is (the flash after the program, to the bootloader):

```
flash 10.5 KB of 784 KB (1.3%), RAM 64 bytes of 256.0 KB (stack 8 KB reserved)
storage 812 KB: flash 0x29000-0xf3fff, erased 4096 bytes at a time
```

`flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program after the SoftDevice, restarts and runs it. The bootloader writes only the program's blocks, never Settings' two pages. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## What to expect

1. Open the terminal before the copy: the board runs the program as soon as the bootloader has written it, and says `boot 1` on a board that never kept the count (a 4 KB page is erased first, 85 ms at most).
2. Each reset after that (`RST` to `GND` once; twice within half a second starts the bootloader instead): `boot 2`, `boot 3`, ...
3. Unplug the board and plug it in again, or flash the program again: the count goes on from where it was.

## In Renode

Renode's nRF52840 has no NVMC; the tests' overlay puts a small model of it there ([the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), which erases the pages and writes the words. Run from the .elf `chipsharp build --keep` writes beside the .uf2, with two resets of the core in between (`Nrf52840RenodeTests`), the program says `boot 1`, then `boot 2`, then `boot 3`.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
