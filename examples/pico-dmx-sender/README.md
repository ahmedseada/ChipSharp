# pico-dmx-sender

The Raspberry Pi Pico as a small DMX512 desk: it sends 24 slots, 40 times a second, and a button raises slot 1 in five steps. At power-up every slot is 0, and stays 0 until you press the button.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

DMX512 has no error check and no answer from the lamp. Do not let it control anything where a failure could hurt someone, such as hoists, moving stages or fireworks. Mind what is plugged into a dimmer on slot 1, too: the button switches it on.

## What you need

- a Raspberry Pi Pico
- an RS485 transceiver that runs at 3.3 V (a THVD1410, a MAX3485 or a module with one)
- a resistor of 10 kOhm, and one of 120 ohm for the far end of the cable (some lamps have it on a switch)
- a 5-pin XLR socket, and DMX cable
- two push buttons

## Wiring

| Pico | To |
|---|---|
| GPIO 4 | the transceiver's DI |
| GPIO 6 | the transceiver's DE and /RE, tied together, and 10 kOhm to GND |
| 3V3 | the transceiver's VCC |
| GND | the transceiver's GND, and the XLR's pin 1 |
| GPIO 15 | a push button, its other leg to GND: slot 1 up |
| GPIO 14 | a push button, its other leg to GND: slot 1 off |

| Transceiver | XLR (5 pins) |
|---|---|
| A | pin 3, data + |
| B | pin 2, data - |

GPIO 5 is the port's RX: leave it open. The 10 kOhm keeps the transceiver off the line until the program runs. Set the lamp's address to 1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoDmxSender.dll -t pico
chipsharp flash bin\Release\net10.0\PicoDmxSender.dll -t pico
```

It takes 7.6 KB of flash and 960 bytes of RAM. The console (UART0 on GPIO 0, 115200 baud) says what slot 1 is.

## Simulate

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`). Two Picos, both with this program, on one line; the first one's button is pressed at 40 ms:

```
chipsim two-chips chipsharp-output\pico\PicoDmxSender.uf2 chipsharp-output\pico\PicoDmxSender.uf2 --uart 1=1 --input A15=high --input A15=low@40ms --ms 80
```

The same run in two-chips.mjs, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\two-chips.mjs chipsharp-output\pico\PicoDmxSender.uf2 chipsharp-output\pico\PicoDmxSender.uf2 --uart 1=1 --input A15=high --input A15=low@40ms --ms 80
```

Among its lines are the first one's frames, as they are on the line: a break, a mark, the start code 0 and the 24 slots.

```
[    29.348 ms] line: break 176.5 us, mark 17.3 us: 25 bytes, 0 0 0 0 0 0 0 0 0 0 0 0 ... (at most 46.6 us apart)
[    50.010 ms] A: slot 1: 64
[    54.351 ms] line: break 176.5 us, mark 17.3 us: 25 bytes, 0 64 0 0 0 0 0 0 0 0 0 0 ... (at most 46.2 us apart)
```

More, a receiver too: [DMX512 and LIN](../../docs/components/dmx-lin.md).
