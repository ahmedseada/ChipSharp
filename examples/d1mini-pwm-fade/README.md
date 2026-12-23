# d1mini-pwm-fade

Fades the WEMOS D1 Mini's own LED out and back in, forever: a PWM output at 1 kHz whose pulse grows by 20 us every 20 ms, from 0 to the whole period in a second, then shrinks back in another.

`Pwm.Output(2, 1000)` makes GPIO2 (the pin marked `D4`) a PWM output at 1000 Hz, a period of 1000 us, and `Pwm.PulseMicroseconds` sets how long the pin is high in each period. The ESP8266 has no PWM hardware a program can use, so the runtime makes it in software: FRC1's interrupt switches the pin at each edge, at exact times of its count (up to 8 outputs, 1 to 1000 Hz). The board's blue LED is lit when its pin is low, so a longer pulse makes it darker: it starts fully lit, fades out in a second and comes back in the next. Nothing to wire.

It is the fade of `examples/stm8-pwm-fade` with the D1 Mini's pin: the portable API alone (`Pwm`, `Timing`), so for a Pico change the pin number and build with `-t pico`.

## Wiring

| Board | To |
|---|---|
| (nothing) | the LED is the board's own, on `D4` (GPIO2), lit when the pin is low |
| the USB-C port | the PC, to flash |

GPIO2 is a strapping pin that must be high when the chip starts, which the board's 10k pull-up sees to; the program drives it only once it runs, and `chipsharp check` does not warn of the board's own LED driven by PWM. For an LED of your own, change `Led` to another pin (D1, D2, D5, D6 or D7: GPIO 5, 4, 14, 12 or 13), the LED's anode through a 220 ohm resistor to it and its cathode to `G`: it then fades in first, as it is lit when the pin is high.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\D1MiniPwmFade.dll -t d1-mini
chipsharp flash bin\Release\net10.0\D1MiniPwmFade.dll -t d1-mini
```

It takes **6.8 KB** of the flash, where the code runs (through the chip's flash cache), and **1.4 KB** of DRAM (`build` says `irom 6.8 KB of 960 KB (0.7%), dram 1.4 KB of 96 KB (stack 8 KB reserved)`); the reset handler and the vectors take about half a KB of IRAM besides. `build` writes one file, `D1MiniPwmFade.bin`: the flash from offset `0`, the image the chip's ROM loads (its IRAM and DRAM) at `0x0` and the code that runs from the flash at `0x10000`. `flash` writes it at `0x0` with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's USB port, its CH340 bridge (WCH's CH340 driver, which Windows 10 and 11 install by themselves; `chipsharp setup -t d1-mini --check` says whether it is there); `flash` takes the serial port with the CH340's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines (the D1 Mini's auto-reset circuit), writes the image and resets the chip: the program starts then (or press **RST**). If it cannot connect, hold `D3` (GPIO0) to `G`, press and release **RST**, let go of `D3`, and flash again. `esp-rom` has not yet written an ESP8266 (Espressif's QEMU has no ESP8266, and its ROM computes no MD5 to check a write by): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t d1-mini --with-fallback` installs it), and say what `esp-rom` printed.

The chip runs at the 52 MHz its ROM leaves it at (twice the module's 26 MHz crystal).

On the board the blue LED is fully lit at the start, fades out within a second, comes back within the next, and goes on so; a fade that stutters or flickers is worth a note (the software PWM's edges come from an interrupt).

**Not yet tried on a real board**: the program is built and checked on the PC only, in ChipSharp's simulator (`chipsim esp8266`), which models the ESP8266 from Espressif's documents and SDK headers, not from a board.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp8266 chipsharp-output\d1-mini\D1MiniPwmFade.bin --ms 2100
```

It prints each high and low of GPIO2, 1000 periods a second (about 4,000 lines). The pin stays low (the pulse 0) until the first step at 20 ms, then each period's high grows by 20 us every 20 ms, to 980 us at 1 s, and shrinks again:

```
[    21.179 ms] GPIO2 high
[    21.200 ms] GPIO2 low
[    22.180 ms] GPIO2 high
[    22.200 ms] GPIO2 low
...
[  2099.180 ms] GPIO2 high
[  2099.260 ms] GPIO2 low
```

(20 us high at 21 ms; 80 us at 2.1 s, early in the second fade out.)

Wokwi has no ESP8266, so there is no `diagram.json` here.
