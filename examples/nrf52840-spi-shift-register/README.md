# nrf52840-spi-shift-register

Counts from 0 to 9 on a 7-segment digit, one number every half second, through a 74HC595 shift register on SPIM2: three pins side by side on the board's edge (P1.15, P1.13, P1.11) for the eight segments (`Spi.WriteByte`, then a pulse on the latch). Each number goes to the console too: `digit 0`, `digit 1`, ... No heap.

## Wiring

| Board | 74HC595 |
|---|---|
| `P1.15` (D18, A0; SPIM2's MOSI) | DS (pin 14), the serial data |
| `P1.13` (D15; SPIM2's SCK) | SHCP (pin 11), the shift clock |
| `P1.11` (D14; a plain pin here) | STCP (pin 12), the latch |
| `GND` | OE (pin 13) and GND (pin 8) |
| `VCC` (3.3 V) | MR (pin 10) and VCC (pin 16) |

The 74HC595's Q0 to Q6 (pins 15 and 1 to 6) go to the display's segments A to G, and Q7 (pin 7) to its decimal point, each through a 220 ohm resistor; the display's COM to `GND` (a common-cathode display). The nRF52840's SPI goes to any pin, and nothing is read back, so P1.11, the usual MISO, is the latch here.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB (the bootloader's drive, and the console of `-t nrf52840-supermini-usb`), so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840SpiShiftRegister.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840SpiShiftRegister.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840SpiShiftRegister.uf2` and says what it takes:

```
flash 6.6 KB of 784 KB (0.8%), RAM 132 bytes of 256.0 KB (stack 8 KB reserved)
```

`flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## What to expect

1. The digit shows 0, then 1, 2, ... 9 and 0 again, one number every half second, with no flicker between them.
2. The console says `digit 0`, `digit 1`, ... in step with it.
3. A segment that never lights, or a digit drawn wrong, is a swapped wire between Q0-Q6 and the segments: Q0 is A (the top), then clockwise, G the middle.

## In Renode

Not run there: Renode's nRF52840 has an SPI model at SPIM2's address with nothing on its bus ([the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), but the runtime's SPIM transfer never ends on it, so the program waits for ever in its first `Spi.WriteByte`. It is built only; `blackpill-spi-shift-register`, the same program on the Black Pill, runs in Renode.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
