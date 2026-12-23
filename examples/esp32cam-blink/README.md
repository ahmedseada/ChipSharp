# esp32cam-blink

Blinks the AI-Thinker ESP32-CAM's own red LED: half a second on, half a second off, with a delay loop.

The LED is the board's small red one on GPIO 33, lit when the pin is low; `Pin.Toggle` flips it either way, so the blinking is the same. GPIO 33 is on no header and nothing else on the board uses it.

## Wiring

Nothing to wire: the LED is on the board.

| Board | To |
|---|---|
| `33` (GPIO 33, on no header) | the board's red LED, from 3V3 through 1 kOhm: lit when the pin is low |

The bright white flash LED is on GPIO 4, lit when the pin is high (through a transistor). GPIO 4 is the microSD slot's D1 too, so this example leaves it alone. `chipsharp check` leaves a program the headers' GPIO 0-4 and 12-15, and GPIO 33: it refuses the module's flash (6-11), the PSRAM's GPIO 16 and 17 (GPIO 16 is on a header, but it is the PSRAM's chip select), and the camera's pins, which are on no header (see [the ESP32-CAM's pins](../../docs/targets/esp32-cam.md#the-esp32-cams-pins)).

The example uses the portable API alone (`Pin`, `Timing`): for a Pico, change the pin number (to 25 for its own LED) and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32CamBlink.dll -t esp32-cam
chipsharp flash bin\Release\net10.0\Esp32CamBlink.dll -t esp32-cam
```

It takes **3.8 KB** of IRAM, where the code runs, and **568 bytes** of DRAM (`build` says `iram 3.8 KB of 128 KB (2.9%), dram 568 bytes of 192 KB (stack 16 KB reserved)`); the image is 4.4 KB of the module's 4 MB of flash. It makes no object, so it does not use the board's PSRAM, where the heap is. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32CamBlink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32CamBlink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python).

To flash, plug the ESP32-CAM into its ESP32-CAM-MB board and the MB into the PC by USB:

- The MB's USB-serial chip is a CH340 (`1A86:7523`, WCH's driver, which Windows Update installs). `flash` takes the serial port with its USB ids; `--port COM7` says which when there is more than one.
- `flash` puts the chip into the ROM's download mode through the MB's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip: the program starts then.
- If `flash` cannot connect: hold the MB's **IO0** button, press and release the reset button (**RST**), release **IO0**, and flash again.
- Without the MB (a 3.3 V USB-serial adapter on `U0R` and `U0T`, the board powered from `5V`): wire `IO0` to `GND`, press **RST**, flash, then take the wire off and press **RST** again.
- Should `esp-rom` fail on the board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-cam --with-fallback` installs it): say what `esp-rom` printed.

The console is UART0 at 115200 baud, through the same CH340 (this example prints nothing).

**Not yet tried on a real board**: it is to be tried on the owner's ESP32-CAM, which has arrived. So far the program is built and checked on the PC only: in ChipSharp's simulator (`chipsim esp32`) and in Espressif's QEMU, which boots it with the chip's own ROM (QEMU models no GPIO: its test checks the program's writes to GPIO 33's registers instead).

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp32 chipsharp-output\esp32-cam\Esp32CamBlink.rom.bin --ms 1600
```

It prints `GPIO33 low` as the program starts (the LED on), then `GPIO33 high` at once (off), and a change every 500 ms.

## Wokwi

Wokwi has a part for this board (`board-esp32-cam`, wokwi-boards' `esp32-cam`, with its red LED on GPIO 33), and `diagram.json` here is the board alone: the LED is on it. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without).

To run the program in Wokwi, upload `Esp32CamBlink.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it. `chipsim esp32` starts either image as the ROM's loader leaves the chip.
