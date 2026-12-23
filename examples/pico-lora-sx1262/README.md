# pico-lora-sx1262

Two Raspberry Pi Picos that talk over LoRa with an SX1262 (`Sx1262`): each press of the button sends a numbered packet, and each packet that comes is printed with its strength. Nothing is sent before the button is pressed. The packets are those of [pico-lora-button](../pico-lora-button/README.md), whose module is an RFM95W: a board with either example hears the other.

**Not yet tried on a real module.** It is built, and run in the simulator, on the PC only.

## Set the frequency first

The program has no frequency. It prints `Set the frequency in Program.cs to one you may use in your country` and stops until you have given it one, because the choice is yours and the law's:

- **Which band** may be used without a licence is different in each country. So are **the power** and the **duty cycle**, how much of the time you may send. Your country's radio authority publishes the rules; look for "short range devices" or "licence-exempt" and LoRa.
- **Your module is made for one band**: it is part of the module's name. It must be one that your country allows.

In `Program.cs`, set `frequency` in hertz, `power` in dBm (-9 to 22) and `quietPerSend` (99 is a duty cycle of 1 percent: after a packet of 41 ms the button waits 4 s, while the LED is lit). Give both boards the same frequency.

Never send without an antenna on the module: it may damage it. The packets have no encryption: anyone near can read them, or send others.

## Wiring

The program has the pins of Waveshare's **Pico-LoRa-SX1262**, a board the Pico plugs into (mind its USB mark), so only the button is left to wire:

| Pico | To |
|---|---|
| GPIO 14 | one leg of a push button, its other leg to GND |
| GPIO 10, 11, 12 | SCK, MOSI and MISO (on that board already) |
| GPIO 3, 2, 15 | NSS (CS), BUSY and RESET (on that board already) |
| GPIO 0 (UART0's TX) | a 3.3 V USB-to-serial adapter's RX, for the console (115200 baud) |

Another module takes the same pins, 3V3 and GND, and what it needs is said in the line `new Sx1262(...)`: the voltage of its TCXO, and how its antenna switch is driven. [What your module needs](../../docs/components/serial-bus-parts.md#what-your-module-needs) has the common ones by name. When the voltage is wrong the program says `The radio's clock does not start`.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the frequency set:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoLoraSx1262.dll -t pico
chipsharp flash bin\Release\net10.0\PicoLoraSx1262.dll -t pico
```

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). Nothing goes on the air there, so any frequency does; give the simulated radio the one you set (here 868.1 MHz), and the button is pressed at 200 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoLoraSx1262.uf2 --ms 700 --spi 1=sx1262@3,2,15,20=868100000,tcxo1700 --input 14=high --input 14=low@200ms --input 14=high@300ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoLoraSx1262.uf2 --ms 700 --spi 1=sx1262@3,2,15,20=868100000,tcxo1700 --input 14=high --input 14=low@200ms --input 14=high@300ms
```

It prints `sent 11 bytes in 41.216 ms`, `UART0: Sent 1`, and, as the simulated radio sends each packet back, `UART0: Packet 1, 11 bytes, -57 dBm, SNR 9 dB`.

More: [Serial and bus parts](../../docs/components/serial-bus-parts.md#lora-radio-sx1262).
