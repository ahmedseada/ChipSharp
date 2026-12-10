# esp32s3-timer-blink

Blinks an LED from the timer event while `Main` prints how long the program has run, once a second:

```
ChipSharp on an ESP32-S3: the LED blinks from the timer event
uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles
uptime 2 s (Stopwatch), 2 s (DateTime), 4 toggles
```

`Timing.EveryMilliseconds(500)` starts the timer; the chip runs the `[Interrupt(Event.Timer)]` method every 500 ms whatever `Main` is doing (it counts its toggles in a `volatile` field, which `Main` prints). The uptime is read from a `Stopwatch` and from `DateTime.Now` (which starts on 1 January 2000 unless `Clock.Start` gives a date): both come from SYSTIMER's count, 16 ticks a microsecond from the crystal, the same however the program was started; the timer event is its alarm 1. `Stopwatch` and the printed text make objects, so this example uses the heap. The console is on both Micro-USB ports at once: what the program writes goes to the chip's own USB Serial/JTAG port (the one marked **USB**, a serial port such as COM6 or `/dev/ttyACM0`; the baud rate does not matter) and to UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge, COM7 or `/dev/ttyUSB0`), and `Console.Read` takes the next byte of whichever has one. Open either in a terminal.

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4) | the LED's anode, through a 220 ohm resistor |
| `GND` | the LED's cathode |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC, to read the uptime in a terminal |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 4 is the first of them on the header that starts with `3V3`, `3V3`, `RST`. The board's own LED is an addressable RGB LED (a WS2812 on GPIO 38, or on GPIO 48 on v1.0 of the board), which wants timed 24-bit colors, not a high or low, so the LEDs are external ones. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3TimerBlink.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3TimerBlink.dll -t esp32s3-devkitc
```

It takes **19.2 KB** of code and **20.6 KB** of the 389.8 KB of SRAM1 in all, beside the 256 KB heap (`build` says `iram 19.2 KB of 389.8 KB (4.9%), dram 20.6 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 32768 KB in psram when it answers`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too); the image is 20.4 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3TimerBlink.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3TimerBlink.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader (`esptool --chip esp32s3 -b 460800 write-flash 0x0 Esp32s3TimerBlink.rom.bin`). It goes through either Micro-USB port: `flash` takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. esptool puts the chip into the ROM's download mode itself; if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. The program starts at the next reset (esptool resets the chip when it is done; or press **RST**). Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3TimerBlink.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`):

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3TimerBlink.rom.bin --ms 3500
```

It prints GPIO 4 changing every 500 ms and `USB: uptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles` each second, and the same line on `UART0` a few milliseconds later (UART0 takes 87 us a byte).

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:4`, `esp:GND.1`, `esp:TX`: wokwi-boards' `esp32-s3-devkitc-1/board.json`) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3TimerBlink.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).
