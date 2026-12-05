# nrf52840-traffic-light

A traffic light with a pedestrian button and a heartbeat, with no heap: two lanes take turns on one set of lights (green 4 s, yellow 1 s, red 2 s, then 1 s more), a press of the button cuts a green short, and the board's LED blinks once a second from the timer event. The console says each second what the light shows, line for line what the Blue Pill's, the Pico's and the Uno's traffic lights say.

## Wiring

| Board | To |
|---|---|
| `P0.24` (D5) | the red LED, through 220 ohm |
| `P1.00` (D6) | the yellow LED, through 220 ohm |
| `P0.11` (D7) | the green LED, through 220 ohm |
| `P0.22` (D4) | one leg of a push button, its other leg to `GND` |
| `GND` | the LEDs' cathodes |

The heartbeat is the board's LED (P0.15).

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB, which the bootloader uses for its drive and ChipSharp does not use yet, so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840TrafficLight.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840TrafficLight.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840TrafficLight.uf2` and says what it takes: **7.0 KB** of flash and **120 bytes** of RAM. `flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program from 0x26000 on, after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## In Renode

The tests run it in Renode's nRF52840 (`Nrf52840RenodeTests`; [the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), from the .elf `chipsharp build --keep` writes beside the .uf2: the console counts the turns down, the test's press at 2.5 s cuts lane 1's green short, and the board's LED beats every 500 ms.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
