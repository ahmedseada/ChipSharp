# pico-uart-echo

A command prompt on the Raspberry Pi Pico's console (UART0, 115200 baud): `led on` and `led off` switch the Pico's LED, `status` says whether it is on and how many commands have come, anything else is answered with what was typed. `Console.ReadLine` waits for each line (Enter as `\r`, `\n` or `\r\n`, as a terminal sends it); the chip receives on its own meanwhile, so nothing typed is lost. What is typed is not sent back: turn your terminal's local echo on to see it. The line is a string, so this program uses the heap.

**Not yet tried on a real board**: it has run in chipsim and rp2040js only, not on a Pico yet.

## Wiring

| Pico | To |
|---|---|
| `GP0` (pin 1, UART0 TX) | a 3.3 V USB-UART adapter's RX (a CP2102, CH340G or FT232) |
| `GP1` (pin 2, UART0 RX) | the adapter's TX |
| `GND` (pin 3) | the adapter's GND |

Open the adapter's port in a terminal (PuTTY, the Arduino IDE's serial monitor, ...) at 115200 baud, 8N1. The LED is the Pico's own, on GPIO 25. Built for `pico-usb` instead, the console is the Pico's own USB port, and no adapter is needed (see `pico-usb-serial`).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoUartEcho.dll -t pico
chipsharp flash bin\Release\net10.0\PicoUartEcho.dll -t pico
```

It takes **16.1 KB** of the Pico's 2 MB of flash and **1.2 KB** of its 264 KB of RAM, and the heap the rest (`build` says `flash 16.1 KB of 2048 KB (0.8%), RAM 1.2 KB + heap 224 KB of 264 KB (stack 8 KB reserved)`). To flash, hold the Pico's BOOTSEL button while plugging it into USB: its boot ROM shows a drive named `RPI-RP2`, and `flash` builds the program and copies `PicoUartEcho.uf2` there (`--port E:\` names the drive); the Pico then runs it. [The Pico's page](../../docs/targets/pico.md) has the rest.

## On the board

The terminal shows `ChipSharp on a Pico. Commands: led on, led off, status`, then `> `. `led on` lights the LED and answers `LED on`; `status` answers `LED on, 2 commands`.

## In the simulator

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). With commands typed at 50, 100 and 200 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoUartEcho.uf2 --ms 400 --send "0=led on\r@50ms" --send "0=status\r\n@100ms" --send "0=led off\r@200ms"
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoUartEcho.uf2 --ms 400 --send "0=led on\r@50ms" --send "0=status\r\n@100ms" --send "0=led off\r@200ms"
```

It prints the greeting, then `UART0: > LED on` with `GPIO25 high` at 50 ms, `UART0: > LED on, 2 commands` at 100 ms, and `UART0: > LED off` with `GPIO25 low` at 200 ms; then the run stops, as the program waits for a line that nothing will send (`the program has finished: the core sleeps and nothing is scheduled to wake it`).

## Wokwi

Wokwi has the Pico (`wokwi-pi-pico`). `diagram.json` here is the Pico alone, its UART0 (`GP0`, `GP1`) on Wokwi's serial monitor, where the commands are typed. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without), so a wire may need nudging. Start a Raspberry Pi Pico project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `PicoUartEcho.uf2`.
