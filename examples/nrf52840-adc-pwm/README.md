# nrf52840-adc-pwm

A potentiometer sets the brightness of the board's own LED: the program reads the knob's voltage on P0.02 (AIN0 of the SAADC, `Adc.Read`, 0 to 4095) every 20 ms and drives the LED on P0.15 with PWM at 1 kHz (PWM0, `Pwm.Duty`), high for as much of each millisecond as the knob is turned up. Each change of 0.1 V or more goes to the console: `knob 1.650 V, LED 50%`. No heap.

## Wiring

| Board | To |
|---|---|
| `P0.02` (D19, A1) | the potentiometer's wiper (its middle pin) |
| `VCC` (3.3 V) | one end of the potentiometer |
| `GND` | its other end |

Any potentiometer from 1 to 100 kohm will do. The LED is the board's own, on P0.15: the nRF52840's PWM reaches any pin, so there is no LED to wire. The `VCC` pin's 3.3 V is on while P0.13 is high, as the bootloader leaves it; the SAADC measures against the chip's own supply, the same 3.3 V.

The console is UARTE0 at **115200 baud** on P0.06 (TX) and P0.08 (RX), the header's `TX` and `RX`. The board's USB port is the chip's own USB (the bootloader's drive, and the console of `-t nrf52840-supermini-usb`), so a USB-UART adapter at 3.3 V (CP2102, CH340G, PL2303) brings the console to the PC: the adapter's `RXD` to `P0.06`, its `TXD` to `P0.08`, `GND` to `GND` (and nothing on its 5V or 3V3 when the board has power from its own USB port). Open the adapter's serial port in a terminal at 115200 baud, 8N1.

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Nrf52840AdcPwm.dll -t nrf52840-supermini
chipsharp flash bin\Release\net10.0\Nrf52840AdcPwm.dll -t nrf52840-supermini
```

`build` writes `chipsharp-output\nrf52840-supermini\Nrf52840AdcPwm.uf2` and says what it takes:

```
flash 10.3 KB of 784 KB (1.3%), RAM 216 bytes of 256.0 KB (stack 8 KB reserved)
```

`flash` builds it and copies the .uf2 onto the board's `NICENANO` drive: double-tap the board's reset button (`RST` to `GND` twice within half a second) and Adafruit's bootloader shows it; the board writes the program after the SoftDevice, restarts and runs it. [The nRF52840's page](../../docs/targets/nrf52840.md) says more.

## What to expect

1. The console says the knob's voltage at once: `knob 0.000 V, LED 0%` with the knob turned to `GND`, and the LED is dark.
2. Turn the knob: the LED grows brighter, and a line comes for each 0.1 V, up to `knob 3.299 V, LED 100%` (3.3 V reads 4095, which the program counts as 3299 mV).
3. Halfway, about `knob 1.650 V, LED 50%`: the LED at half brightness.

## In Renode

Not run there: Renode's nRF52840 has no SAADC and no PWM ([the nRF52840 in Renode](../../docs/targets/nrf52840.md#the-nrf52840-in-renode)), so the program waits for ever in its first `Adc.Input`. It is built only.

**Not yet tried on a real board**: the nRF52840 support is built from Nordic's manuals, and no SuperMini has run it yet.
