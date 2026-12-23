# pico-storage

Counts the Raspberry Pi Pico's start-ups with `Settings`, which keeps them in the board's own flash, and prints the
count over the console (UART0, GPIO 0, 115200 baud) at each one: `boot 1` the first time, `boot 2` after the next
start-up, and so on.

`Settings` (ChipSharp.Components) keeps numbered values in `Storage`'s area, the Pico's 2 MB of flash after the
program: in its last two 4 KB sectors, which a bigger program never reaches, so a new build of this program, copied
over it, keeps the count. A UF2 copy writes only the program's own blocks, never the rest of the flash. Each `SetInt`
adds a record after the last one, so the same sector is not erased again and again; `GetInt` finds the key's last one,
or 0 when there is none ([Storage](../../docs/hardware/storage.md#settings-and-storageblocks)). While the flash erases
or writes, the RP2040 holds its interrupts off: 45 ms typical for a sector's erase, 0.4 ms for a page's write. No heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX (a CP2102, CH340G or FT232) |
| `GND` (pin 3) | the adapter's GND |

Built for `pico-usb` instead (`-t pico-usb` in the commands below), the count goes to the Pico's own USB port and no
adapter is needed; but what the program writes before a terminal has opened that port is dropped, and the count is
written at once, so with `pico-usb` the line is seldom seen. The adapter on UART0 shows every start-up.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoStorage.dll -t pico
chipsharp flash bin\Release\net10.0\PicoStorage.dll -t pico
```

It takes **10.1 KB** of the Pico's 2 MB of flash and **640 bytes** of its 264 KB of RAM; `build` says where the area
is:

```
flash 10.1 KB of 2048 KB (0.5%), RAM 640 bytes of 264 KB (stack 8 KB reserved)
storage 2036 KB: flash 0x10003000-0x101fffff, erased 4096 bytes at a time
```

To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and
`flash` builds the program and copies `PicoStorage.uf2` there (`--port E:\` names the drive); the Pico then runs it.
[The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

Open the adapter's port in a terminal at 115200 baud, then unplug the Pico's USB cable and plug it in again (or take
the RUN pin, pin 30, to GND for a moment): the terminal shows `boot 1`, and one more at each start-up after it,
`boot 2`, `boot 3`, ... Copying the program again (BOOTSEL and `flash`) keeps the count: the next start-up says one
more.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). `--flash-file` keeps the
chip's flash in a file from one run to the next: run it twice, and it prints `UART0: boot 1`, then `UART0: boot 2`
(delete `flash.bin` to start again):

```
chipsim rp2040 chipsharp-output\pico\PicoStorage.uf2 --ms 300 --flash-file flash.bin
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same
lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoStorage.uf2 --ms 300 --flash-file flash.bin
```

The first run erases Settings' sector (`flash: erased 4096 bytes at 0x101fe000`), then writes the sector's header and
the record (`flash: programmed 256 bytes at 0x101fe000`, twice) before it prints `boot 1`; the second writes one record
more, and prints `boot 2`.
