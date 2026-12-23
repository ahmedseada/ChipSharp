# pico-hc12-radio

Two Raspberry Pi Picos that talk through HC-12 433 MHz radio modules (`Hc12`): each press of the button sends a numbered line, and each line that comes is printed. Nothing is sent before the button is pressed. No heap.

**Not yet tried on real modules.** It is built, and run in the simulator, on the PC only.

## Set the channel first

The program has no channel. It prints `Set the channel in Program.cs to one you may use in your country` and stops until you have given it one, because the choice is yours and the law's:

- **Which frequencies** may be used without a licence, and **at what power**, is different in each country. The HC-12's channels run from 433.4 MHz (channel 1) to 473.0 MHz (channel 100), 400 kHz apart, and most of them are outside the bands such modules may use. Your country's radio authority publishes the rules; look for "short range devices" or "licence-exempt" and 433 MHz.
- In `Program.cs`, set `channel` (1 to 127: 433.4 MHz + 400 kHz for each above 1) and `power` (`Hc12Power.Minus1Dbm`, the least, unless more is allowed there). Give both boards the same channel.

Never send without the antenna on the module. The lines have no encryption: anyone near can read them, or send others.

## Wiring

The same on both boards:

| Pico | To |
|---|---|
| `GP4` (pin 6), UART1's TX | the module's RXD |
| `GP5` (pin 7), UART1's RX | the module's TXD |
| `GP6` (pin 9) | the module's SET |
| `GP15` (pin 20) | one leg of a push button, its other leg to GND |
| `VBUS` (5 V) or `3V3`, `GND` | the module's VCC and GND: 3.2 to 5.5 V, at least 200 mA while it sends |
| `GP0` (UART0's TX) | a 3.3 V USB-to-serial adapter's RX, for the console (115200 baud) |

The module must be at its factory speed, 9600 baud; one set to another speed answers nothing (`The HC-12 does not answer`) until the UART in `Program.cs` is opened at its speed.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the channel set:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoHc12Radio.dll -t pico
chipsharp flash bin\Release\net10.0\PicoHc12Radio.dll -t pico
```

With a channel set it takes 8.7 KB of the Pico's flash (2.0 KB as it is, stopping at once).

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). Nothing goes on the air there, so any channel does; with the channel set to 1, the simulated module's partner is on channel 1 too, and the button is pressed at 1.3 s:

```
chipsim rp2040 chipsharp-output\pico\PicoHc12Radio.uf2 --ms 1800 --serial 1=hc12@6 --input 15=high --input 15=low@1300ms --input 15=high@1400ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoHc12Radio.uf2 --ms 1800 --serial 1=hc12@6 --input 15=high --input 15=low@1300ms --input 15=high@1400ms
```

It prints each command and the module's answer (`UART1 HC-12 AT: OK`, `AT+C001: OK+C001`, `AT+P1: OK+P1`), the module's settings, `UART0: Listening on 433400 kHz: press the button to send`, `UART0: Sent 1`, `UART1 HC-12 sent "ChipSharp 1\n"`, and, as the other module sends it back, `UART0: Heard 11 bytes, number 1`. For another channel, give the partner the same one: `--serial 1=hc12@6c3`.

More: [433 MHz serial radio (HC-12)](../../docs/components/radio-parts.md#433-mhz-serial-radio-hc-12).
