# pico-lin

A LIN bus of two Raspberry Pi Picos: the button on one switches the LED of the other. Both run the same program. The one whose GPIO 14 is wired to GND is the responder, the other the commander.

**Not yet tried on a real board.** It is built, and run in the simulator, on the PC only.

**On the bench only, never on a car's bus.** This program is a commander: on the bus of a real car it would talk over the car's own, and disturb its windows, seats, lamps, wipers or alarm.

## What you need

- two Raspberry Pi Picos
- two LIN transceivers (a TLIN1029-Q1, a TJA1021, an MCP2003B, or modules with one)
- a 12 V supply; one with a current limit, set low, is best
- a resistor of 1 kOhm and a diode (1N4148) for the commander's end, and two of 4.7 kOhm
- a push button and two short wires

## Wiring

On both Picos:

| Pico | To |
|---|---|
| GPIO 4 | the transceiver's TXD |
| GPIO 5 | the transceiver's RXD, and 4.7 kOhm to 3V3 (RXD is an open drain on many of them) |
| 3V3 | the transceiver's EN: awake |
| GND | the transceiver's GND, the other Pico's GND, the 12 V supply's minus |

| Transceiver | To |
|---|---|
| VSUP | 12 V |
| LIN | the other transceiver's LIN: the bus |

On the commander: a push button from GPIO 15 to GND, and 1 kOhm with the diode in series from 12 V to the bus, the diode's band towards the bus. On the responder: a wire from GPIO 14 to GND.

**12 V must reach no pin of a Pico.** Check it with a meter before you plug the Picos in, which take their own power from USB.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, the same on both:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PicoLin.dll -t pico
chipsharp flash bin\Release\net10.0\PicoLin.dll -t pico
```

It takes 9.3 KB of flash and 960 bytes of RAM. The commander's console (UART0 on GPIO 0, 115200 baud) says what it finds:

| What it prints | What to look at |
|---|---|
| `the responder's lamp is on`, `... is off` | It works |
| `no responder answers` | The other Pico's power, its wire from GPIO 14 to GND, its transceiver |
| `the bus is silent: ...` | The commander's own transceiver: 12 V, EN high, RXD's resistor; the bus's 1 kOhm |
| `something else is talking on the bus` | A second commander: is GPIO 14 of the other Pico at GND? |
| `a damaged answer` | A loose wire, a missing common ground |

When no command comes for a second, the responder switches its LED off by itself.

## Simulate

Without boards (Node.js, and `npm ci` in `tools\rp2040-sim` once): both Picos on one wire, the second one's GPIO 14 low, the button pressed at 60 ms:

```
node ..\..\tools\rp2040-sim\two-chips.mjs chipsharp-output\pico\PicoLin.uf2 chipsharp-output\pico\PicoLin.uf2 --lin 1=1 --input A14=high --input B14=low --input A15=high --input A15=low@60ms --show B25 --ms 130
```

```
[    24.422 ms] A: the responder's lamp is off
[    25.737 ms] line: break 678.4 us, mark 107.9 us: 11 bytes, 85 17 0 0 1 0 0 0 0 0 237 (at most 2203.7 us apart)
[   100.051 ms] B: pin 25 high
[   101.909 ms] A: the responder's lamp is on
```

85 is the sync byte, 17 the identifier with its parity bits, the last byte the checksum. The 2.2 ms before the answer are the RP2040's: its port's event, from which this program answers, comes only once the line has been quiet for 32 bits. That is why the answer has eight bytes, though three would do; a program that polls the port answers with any number in time ([Answering in time](../../docs/components/dmx-lin.md#answering-in-time)).

More: [DMX512 and LIN](../../docs/components/dmx-lin.md).
