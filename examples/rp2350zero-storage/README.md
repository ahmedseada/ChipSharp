# rp2350zero-storage

Counts the RP2350-Zero's start-ups with `Settings`, which keeps them in the board's own flash, and prints the count on
the console (UART0, 115200 baud) at each one: `boot 1` the first time, `boot 2` after the next start-up, and so on. It
is `pico-storage`, the same C#.

`Settings` (ChipSharp.Components) keeps numbered values in `Storage`'s area, the board's 4 MB of flash after the
program: in its last two 4 KB sectors, which a bigger program never reaches, so a new build of this program, copied
over it, keeps the count. A UF2 copy writes only the program's own blocks. While the flash erases or writes, the RP2350
holds its interrupts off and runs the bootrom's flash functions
([Storage](../../docs/hardware/storage.md#settings-and-storageblocks)). No heap.

## Wiring

A USB-UART adapter (CP2102, CH340G, FT232) for the console: its RX to GPIO 0, GND to GND. Built for `rp2350-zero-usb`
instead, the count goes to the board's own USB-C port; but what the program writes before a terminal has opened that
port is dropped, and the count is written at once, so the adapter on UART0 is the way to see every start-up.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroStorage.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroStorage.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroStorage.uf2` and says where the area is:

```
flash 11.3 KB of 4096 KB (0.3%), RAM 680 bytes of 520 KB (stack 8 KB reserved)
storage 4084 KB: flash 0x10003000-0x103fffff, erased 4096 bytes at a time
```

To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a
drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program.
[The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## On the board

Open the adapter's port in a terminal at 115200 baud, then press the board's RESET button (or unplug it and plug it in
again): the terminal shows `boot 1`, and one more at each start-up after it, `boot 2`, `boot 3`, ... Copying the
program again (BOOT and `flash`) keeps the count.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`;
the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file
`CHIPSHARP_RP2350_BOOTROM` names). `--flash-file` keeps the chip's flash in a file from one run to the next: run it
twice, and it prints `UART0: boot 1`, then `UART0: boot 2` (delete `flash.bin` to start again):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroStorage.uf2 --ms 300 --flash-file flash.bin
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is
ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroStorage.uf2 --ms 300 --flash-file flash.bin
```

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run
in the simulators only, not on an RP2350-Zero yet.
