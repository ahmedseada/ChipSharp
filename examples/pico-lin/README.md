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

It takes 9.5 KB of flash and 968 bytes of RAM. The commander's console (UART0 on GPIO 0, 115200 baud) says what it finds:

| What it prints | What to look at |
|---|---|
| `the responder's lamp is on`, `... is off` | It works |
| `no responder answers` | The other Pico's power, its wire from GPIO 14 to GND, its transceiver |
| `the bus is silent: ...` | The commander's own transceiver: 12 V, EN high, RXD's resistor; the bus's 1 kOhm |
| `something else is talking on the bus` | A second commander: is GPIO 14 of the other Pico at GND? |
| `a damaged answer` | A loose wire, a missing common ground |

When no command comes for a second, the responder switches its LED off by itself.

## Why the responder polls

LIN gives a responder little time: an answer of three bytes must begin within 16 bits of the header, 0.8 ms at 19200 baud. The obvious way is to let the serial port call the program when something comes (`Uart.Watch` and `[Interrupt(Event.Uart)]`). But the Pico's port waits before it calls, in case more is coming: a header, which nothing follows, is told 32 bits late. That is too late for every answer shorter than eight bytes.

So the responder does not watch the port. It looks at it in the timer event, every 200 microseconds, about four bits, and finds the header there as soon as it is complete. In the simulator the answer begins 0.4 to 2.5 bits after the header, also while `Main` prints without a pause.

- Looking costs about 1% of the Pico's time.
- The timer event is taken by this. Anything else of yours that comes round regularly belongs in `Main`, whose delays go on working, as switching the lamp off after a second without a command does here.
- `Main` and the poll share two numbers, `Node.Lamp` and `Node.Commands`, which are `volatile`. Where `Main` looks at one and then writes the other, it turns the interrupts off for that moment. The `LinResponder` itself is the poll's alone.

## Simulate

Without boards (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`): both Picos on one wire, the second one's GPIO 14 low, the button pressed at 60 ms:

```
chipsim two-chips chipsharp-output\pico\PicoLin.uf2 chipsharp-output\pico\PicoLin.uf2 --lin 1=1 --input A14=high --input B14=low --input A15=high --input A15=low@60ms --show B25 --ms 130
```

The same run in two-chips.mjs, the reference (Node.js, and `npm ci` in `tools\rp2040-sim` once), which prints the same lines:

```
node ..\..\tools\rp2040-sim\two-chips.mjs chipsharp-output\pico\PicoLin.uf2 chipsharp-output\pico\PicoLin.uf2 --lin 1=1 --input A14=high --input B14=low --input A15=high --input A15=low@60ms --show B25 --ms 130
```

```
[    16.952 ms] A: the responder's lamp is off
[    19.944 ms] line: break 678.6 us, mark 108.8 us: 6 bytes, 85 17 0 0 1 237 (at most 650.9 us apart)
[    87.752 ms] A: the responder's lamp is on
[    90.052 ms] B: pin 25 high
```

(These are four of its lines.) 85 is the sync byte, 17 the identifier with its parity bits, then the three bytes of the answer, and the last byte is the checksum. A byte takes 520.8 us, so the longest wait here, 650.9 us from one byte's start to the next one's, is an answer that began 130 us, 2.5 bits, after the header ([Answering in time](../../docs/components/dmx-lin.md#answering-in-time)).

More: [DMX512 and LIN](../../docs/components/dmx-lin.md).
