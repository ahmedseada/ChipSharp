# pico-lora-button

Two Raspberry Pi Picos that talk over LoRa: each press of the button sends a numbered packet with an RFM95W module (`Sx1276`), and each packet that comes is printed with its strength. Nothing is sent before the button is pressed.

**Not yet tried on a real module.** It is built, and run in the simulator, on the PC only.

## Set the frequency first

The program has no frequency. It prints `Set the frequency in Program.cs to one you may use in your country` and stops until you have given it one, because the choice is yours and the law's:

- **Which band** may be used without a licence is different in each country. So are **the power** and the **duty cycle**, how much of the time you may send. Your country's radio authority publishes the rules; look for "short range devices" or "licence-exempt" and LoRa.
- **Your module is made for one band**: an RFM95W for 868 and 915 MHz, others for 433 MHz. It must be one that your country allows.

In `Program.cs`, set `frequency` in hertz, `power` in dBm (2 is the least the module has) and `quietPerSend` (99 is a duty cycle of 1 percent: after a packet of 41 ms the button waits 4 s, while the LED is lit). Give both boards the same frequency.

Never send without an antenna on the module: it may damage it. The packets have no encryption: anyone near can read them, or send others.

## Wiring

The same on both boards:

| Pico | To |
|---|---|
| GPIO 15 | one leg of a push button, its other leg to GND |
| GPIO 18, 19, 16 | the module's SCK, MOSI and MISO |
| GPIO 17 | the module's NSS (CS) |
| GPIO 20 | the module's RESET |
| 3V3, GND | the module's VCC and GND: 3.3 V only |
| GPIO 0 (UART0's TX) | a 3.3 V USB-to-serial adapter's RX, for the console (115200 baud) |

The module's DIO pins stay free. The antenna goes on its ANT pin.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the frequency set:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoLoraButton.dll -t pico
chipsharp flash bin\Release\net10.0\PicoLoraButton.dll -t pico
```

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). Nothing goes on the air there, so any frequency does; give the simulated radio the one you set (here 868.1 MHz), and the button is pressed at 200 ms:

```
chipsim rp2040 chipsharp-output\pico\PicoLoraButton.uf2 --ms 700 --spi 0=sx1276@17=868100000 --input 15=high --input 15=low@200ms --input 15=high@300ms
```

The same run in rp2040js, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\pico\PicoLoraButton.uf2 --ms 700 --spi 0=sx1276@17=868100000 --input 15=high --input 15=low@200ms --input 15=high@300ms
```

It prints `sent 11 bytes in 41.216 ms`, `UART0: Sent 1`, and, as the simulated radio sends each packet back, `UART0: Packet 1, 11 bytes, -57 dBm, SNR 9 dB`.

More: [Serial and bus parts](../../docs/components/serial-bus-parts.md#lora-radio-sx1276-rfm95w).
