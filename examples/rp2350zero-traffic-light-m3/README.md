# rp2350zero-traffic-light-m3

The traffic light of `rp2350zero-traffic-light` written with classes, a list, an enum, a table of steps and an event; it uses the heap.

## Wiring

The same as `rp2350zero-traffic-light`: lane 1 on GPIO 17-19, lane 2 on GPIO 20-22 (pads under the board), the step display on GPIO 2-8, the turn display on GPIO 9-15, the button from GPIO 26 to GND.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Rp2350ZeroTrafficLightM3.dll -t rp2350-zero
chipsharp flash bin\Release\net10.0\Rp2350ZeroTrafficLightM3.dll -t rp2350-zero
```

`build` writes `chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLightM3.uf2`. To flash, hold the board's BOOT button while plugging it in (or while pressing RESET): the RP2350's bootrom shows a drive named `RP2350`, and `flash` copies the .uf2 there; the board then runs the program. [The RP2350's page](../../docs/targets/rp2350.md) has the rest.

## In the simulator

chipsim runs it through the RP2350's own bootrom (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`; the RP2350's boot ROM comes from `chipsharp setup -t rp2350-zero --with-emulators`, or the file `CHIPSHARP_RP2350_BOOTROM` names):

```
chipsim rp2350 chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLightM3.uf2 --ms 9000 --input 26=low@2500ms --input 26=high@2700ms
```

The same run in rp2350js, the reference (Node.js, and `npm ci` in `tools\rp2350-sim` once), which chipsim's RP2350 is ported from:

```
node ..\..\tools\rp2350-sim\run.mjs chipsharp-output\rp2350-zero\Rp2350ZeroTrafficLightM3.uf2 --ms 9000 --input 26=low@2500ms --input 26=high@2700ms
```

It prints what `rp2350zero-traffic-light` prints, line for line (`Rp2350SimulatorTests`).

**Not yet tried on a real board**: the RP2350 support is built from Raspberry Pi's datasheet and pico-sdk, and has run in the simulators only (chipsim and rp2350js), not on an RP2350-Zero yet.

## On the Pimoroni Pico Plus 2

The same program builds for the Pimoroni Pico Plus 2 (`pico-plus2`), which is not one of the owner's boards: not yet
tried on a real board. The wiring is the same GPIO numbers, all on the board's headers (GP2 to GP15, GP17 to GP22,
GP26). There the heap is the board's 8 MB of PSRAM and then 480 KB of SRAM, which `build` reports:

```
flash 20.4 KB of 16384 KB (0.1%), RAM 2.2 KB of 40 KB (stack 8 KB reserved), heap 8192 KB in psram (8192 KB) + 480 KB in SRAM: 8672 KB in all
```

```
chipsharp build bin\Release\net10.0\Rp2350ZeroTrafficLightM3.dll -t pico-plus2
chipsharp flash bin\Release\net10.0\Rp2350ZeroTrafficLightM3.dll -t pico-plus2
chipsim rp2350 chipsharp-output\pico-plus2\Rp2350ZeroTrafficLightM3.uf2 --ms 9000 --psram --input 26=low@2500ms --input 26=high@2700ms
```

chipsim's `--psram` checks the PSRAM's bring-up and prints its settings at the first access (`PSRAM: QPI, window 1 ...`),
then the same lines as above. [The Pico Plus 2's page](../../docs/targets/pico-plus2.md) has the rest.
