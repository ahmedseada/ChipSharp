# attiny85-serial

A count on an ATtiny85's console, once a second, with the chip's temperature:

```
ChipSharp on an ATtiny85: a count every second
count 0, 25 C
count 1, 25 C
```

**Not yet tried on a real chip.** It is built and checked on the PC only; the chips arrive later.

The ATtiny85 has no UART: ChipSharp sends the console's text bit by bit on a pin, **PB3** (the chip's pin 2) on the target `attiny85` (its `"consoleTx"`), at **115200 baud, 8N1**: each bit 69 cycles of 8 MHz (115942 baud, 0.6% fast), interrupts held off for a byte (87 us). PB3 is free of the ISP wires, so the Uno can stay wired. A USB-UART adapter reads it on the PC. The console has no input on this chip: `chipsharp check` refuses `Console.Read`.

The temperature is the chip's own sensor against its internal 1.1 V reference, by the datasheet's typical line (300 at 25 C, about 1.1 a degree), uncalibrated: some degrees off, more on a chip far from the typical. It prints whole degrees: the double arithmetic that would write tenths (a multiply and an add, 3 to 4 KB each in software) would take half the chip's flash.

## Wiring

The ATtiny85 wired to the Uno as ISP, as `examples/attiny85-blink` says, and:

| ATtiny85 | To |
|---|---|
| pin 2 (`PB3`) | the USB-UART adapter's `RX` (or `RXD`) |
| pin 4 (`GND`) | the adapter's `GND` (the Uno's GND too) |

The adapter (CP2102, CH340G, PL2303) at **5 V logic** (its jumper on 5V, where it has one); leave its `TX` and its power pin unconnected, as the chip has its power from the Uno. Open the adapter's port (not the Uno's) in a terminal at 115200 baud. The chip's internal oscillator is calibrated in the factory to 10% at most (the datasheet; typically much closer at 5 V): a console that shows nothing but garbage has a chip whose clock is off by more than the serial line allows (some 4%).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository, with the Uno's port:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Attiny85Serial.dll -t attiny85
chipsharp flash bin\Release\net10.0\Attiny85Serial.dll -t attiny85 --port COM5
```

It takes **5.2 KB** of the ATtiny85's 8 KB of flash and **70 bytes** of its 512 bytes of RAM (`build` says `flash 5.2 KB of 8 KB (65.3%), RAM 70 bytes of 512 bytes (stack 256 bytes reserved)`). `flash` writes it through the Uno as ISP with ChipSharp's own flasher (avr-serial), as `examples/attiny85-blink` says.

## Simulate

Without a chip, in the ATtiny85's model in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim attiny85 chipsharp-output\attiny85\Attiny85Serial.hex --ms 2100 --adc temp=25C
```

Or in tools/avr-sim's model (attiny85.mjs, through run.mjs; Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Serial.hex --chip attiny85 --ms 2100 --adc temp=25C
```

It prints the console's bits as measured on PB3, `CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69.00 cycles, 0.6% fast)`, then each line it sends as `CONSOLE: ...`: the first, and `count 0, 25 C` to `count 2, 25 C` a second apart (`--adc temp=30C` makes it 30). The model reads PB3 as the adapter would, and a byte whose bits are more than 2% off 115200 baud is an error.

## Wokwi

Wokwi simulates the ATtiny85 (`wokwi-attiny85`), but its part's drawing is not among the [wokwi-elements](https://github.com/wokwi/wokwi-elements) whose pin positions the repository's circuits are checked against, so there is no `diagram.json` here.
