# esp32s3-serial

A command prompt on the ESP32-S3-DevKitC-1's console, M3 style: type a command and press Enter.

| Command | What it does |
|---|---|
| `on` | switches the LED on |
| `off` | switches it off |
| `blink 200` | blinks it, 200 ms on and 200 ms off, from the timer event, while the prompt waits for the next line |
| `status` | says what the LED does, and how many commands have come: `LED blinking, 3 commands` |
| anything else | is answered with what was typed: `you said: hello` |

The commands are a `Dictionary<string, Action<string>>` (the method each name runs, and the rest of the line as its argument) and the lines are strings: it uses the heap, which the S3 has 256 KB of. `Console.ReadLine` waits for a line ended by Enter and does not echo what is typed, so turn on the terminal's local echo to see it. The console is on both Micro-USB ports at once: what the program writes goes to the chip's own USB Serial/JTAG port (the one marked **USB**, a serial port such as COM6 or `/dev/ttyACM0`; the baud rate does not matter) and to UART0 at **115200 baud** (the one marked **UART**, the board's CP2102N bridge, COM7 or `/dev/ttyUSB0`), and `Console.Read` takes the next byte of whichever has one. Open either in a terminal. (With only the **USB** port plugged in, the **UART** port's bridge has no power, and what its TX pin then does to GPIO 44 is for a board to show: see the ESP32-S3's limits in the [docs](../../docs/targets/esp32-esp32s3.md#the-esp32-and-esp32-s3-limits).)

## Wiring

| Board | To |
|---|---|
| `4` (GPIO 4) | the LED's anode, through a 220 ohm resistor |
| `GND` | the LED's cathode |
| the Micro-USB port marked **USB**, or the one marked **UART** | the PC: the console is on both (USB Serial/JTAG, and UART0 at 115200 baud, 8N1) |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 43 and 44). `chipsharp check` leaves a program GPIO 0-18, 21, 38-42 and 45-48 on the ESP32-S3-DevKitC-1: 19 and 20 are the **USB** port's, 43 and 44 UART0's (the **UART** port's bridge, the console's second port), and 26-37 are never a program's (26-32 the module's flash, 33-37 the octal PSRAM of the R8 modules, this board's N8R8 among them). Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0 (the Boot button), 3, 45 and 46 (read at reset: what is wired to them can pick another boot mode, and GPIO 45 high makes the flash's supply 1.8 V), nor 38 and 48 (the RGB LED, on v1.1 and v1.0 of the board), nor 39-42 (JTAG's, when the eFuses give JTAG to the pads). That leaves 1, 2, 4-18, 21 and 47 (15 and 16 are the 32 kHz crystal's pins, free on this board, which has none). GPIO 4 is the first of them on the header that starts with `3V3`, `3V3`, `RST`. The board's own LED is an addressable RGB LED (a WS2812 on GPIO 38, or on GPIO 48 on v1.0 of the board), which wants timed 24-bit colors, not a high or low, so the LEDs are external ones. A real LED needs a resistor (220 ohm) in series; Wokwi does not.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin numbers and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32s3Serial.dll -t esp32s3-devkitc
chipsharp flash bin\Release\net10.0\Esp32s3Serial.dll -t esp32s3-devkitc
```

It takes **25.5 KB** of code and **32.0 KB** of the 389.8 KB of SRAM1 in all, beside the 256 KB heap (`build` says `iram 25.5 KB of 389.8 KB (6.5%), dram 32.0 KB + heap 256 KB of 389.8 KB (stack 16 KB reserved), heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram when it answers`: the code and the data share SRAM1, seen through two buses, so the second figure counts the code's bytes too); the image is 30.8 KB of the module's 8 MB of flash. `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32s3Serial.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32s3Serial.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x0`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through either Micro-USB port: it takes the one marked **USB** (the chip's own USB Serial/JTAG, `303A:1001`) first, else the one marked **UART** (the CP2102N bridge, which needs Silicon Labs' CP210x driver); `--port COM6` says which when both are plugged in. It puts the chip into the ROM's download mode itself, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **RST**); if it cannot connect, hold **BOOT**, press and release **RST**, release **BOOT**, and flash again. `esp-rom` has not yet written an ESP32-S3 (Espressif's QEMU cannot run the S3's ROM loader): should it fail, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32s3-devkitc --with-fallback` installs it), and say what `esp-rom` printed. Writing at `0x0` replaces the board's ESP-IDF bootloader; to keep it, write `Esp32s3Serial.bin` at `0x10000` instead.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), six commands typed one after the other, on both ports:

```
chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3Serial.rom.bin --ms 1000 --send "USB=on\n@100ms" --send "USB=blink 200\n@200ms" --send "USB=status\n@500ms" --send "UART0=off\n@550ms" --send "UART0=hello world\n@700ms" --send "USB=status\n@800ms"
```

It prints each line the console sends, on both ports (`USB: > LED on`, `UART0: > LED on`, `USB: > LED blinking every 200 ms`, `USB: > LED blinking, 3 commands`, `USB: > LED off`, `USB: > you said: hello world`, `USB: > LED off, 6 commands`, and each again on UART0), whichever port the command came on: `off` and `hello world` come on UART0, the others on USB. GPIO 4 goes high with `on`, toggles 200 ms after `blink 200` (to low, at 400 ms), and stays low with `off`, which stops the timer before its next toggle. After the last answer the run ends by itself (`the program has finished`): the program waits for a line that no `--send` will bring, and chipsim sees that nothing can wake it any more. (`build` also notes that `int.TryParse` reads the number as .NET's invariant culture does.)

## Wokwi

Wokwi has a part for this board (`board-esp32-s3-devkitc-1`), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor (the program prints there as on USB; type the commands there: it sends a line feed after each, `"newline": "lf"`). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:4`, `esp:GND.1`, `esp:TX`: wokwi-boards' `esp32-s3-devkitc-1/board.json`) alone, so a wire may need nudging. Wokwi's part has the board's RGB LED on GPIO 38 too, which the example leaves alone.

To run the program in Wokwi, upload `Esp32s3Serial.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way behind two ESP-IDF bootloaders, and the start-up puts the CPU back on the crystal they leave on the PLL: see [the ESP32-S3's runtime](../../docs/targets/esp32s3.md#the-esp32-s3s-runtime)). `chipsim esp32s3` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the S3).

## On the ESP32-S3 N16R8 board

The USB-C ESP32-S3 N16R8 boards (VCC-GND's YD-ESP32-S3 and its kin: [the N16R8](../../docs/targets/esp32-esp32s3.md#the-esp32-s3-n16r8-esp32s3-n16r8-16-mb-of-flash-and-the-heap-in-the-psram)) have the DevKitC-1's pins on their two headers, so the wiring and the program are the same. Build and flash with the board's own target, which knows its 16 MB of flash and its 8 MB of PSRAM:

```
chipsharp build bin\Release\net10.0\Esp32s3Serial.dll -t esp32s3-n16r8
chipsharp flash bin\Release\net10.0\Esp32s3Serial.dll -t esp32s3-n16r8
```

`build` says `iram 25.2 KB of 389.8 KB (6.5%), dram 32.1 KB of 389.8 KB (stack 16 KB reserved), heap 8192 KB in psram (8192 KB)`: the heap is the board's 8 MB of PSRAM, which the program brings up as it starts (it stops with a fatal error that says so when the PSRAM does not answer), so SRAM1 keeps only the code, the constants, the variables and the stack, without the DevKitC-1's 256 KB heap. chipsim models a module without PSRAM, so it runs the DevKitC-1's image, not this one; the PSRAM's bring-up was checked in Espressif's QEMU with 8 MB of octal PSRAM. The board's two USB-C ports are marked **USB** (the chip's own USB Serial/JTAG, which `flash` takes first) and **COM** (a CH343P bridge on UART0, WCH's driver: `chipsharp setup -t esp32s3-n16r8 --check` says whether it is there); the console is on both. Its RGB LED is on GPIO 48, which the example leaves alone. **Not yet tried on a real board.**
