# esp32-serial

A command prompt on the ESP32-DevKitC's console, M3 style: type a command and press Enter.

| Command | What it does |
|---|---|
| `on` | switches the LED on |
| `off` | switches it off |
| `blink 200` | blinks it, 200 ms on and 200 ms off, from the timer event, while the prompt waits for the next line |
| `status` | says what the LED does, and how many commands have come: `LED blinking, 3 commands` |
| anything else | is answered with what was typed: `you said: hello` |

The commands are a `Dictionary<string, Action<string>>` (the method each name runs, and the rest of the line as its argument) and the lines are strings: it uses the heap, which the ESP32 has 128 KB of. `Console.ReadLine` waits for a line ended by Enter and does not echo what is typed, so turn on the terminal's local echo to see it.

## Wiring

| Board | To |
|---|---|
| `23` (GPIO 23) | the LED's anode, through a 220 ohm resistor |
| `GND` (the one next to `23`) | the LED's cathode |
| the board's USB port | the PC: the console is UART0 (GPIO 1 TX, GPIO 3 RX) through the board's USB-to-UART bridge, which shows up as a serial port (COM7, `/dev/ttyUSB0`); open it in any terminal at **115200 baud**, 8 data bits, no parity, 1 stop bit |

The board's pins are labelled by their GPIO number (`TX` and `RX` are GPIO 1 and 3, `VP` and `VN` 36 and 39, `CLK`, `D0` to `D3` and `CMD` 6 to 11). `chipsharp check` leaves a program GPIO 0-5, 12-19, 21-23, 25-27, 32-36 and 39 on the ESP32-DevKitC: it refuses 6-11, the module's flash, and 37 and 38, which the board does not bring out. Of those, the examples use only the pins nothing else on the board needs: not the strapping pins 0, 2, 5, 12 and 15 (read at reset: what is wired to them can pick another boot mode, and GPIO 12 high makes the flash's voltage 1.8 V), nor 1 and 3 (UART0, the console, on the USB-to-UART bridge), nor 13 and 14 (JTAG's, with 12 and 15), nor 16 and 17 (the PSRAM's on the WROVER modules some DevKitCs carry), nor 34, 35, 36 and 39 (inputs only, with no pull-up or pull-down). That leaves 4, 18, 19, 21, 22, 23, 25, 26, 27, 32 and 33. GPIO 23 is next to a `GND` pin, at the end of the header with `TX` and `RX`. A real LED needs a resistor (220 ohm) in series; Wokwi does not. The DevKitC has no LED a program can switch (its one LED is the power LED), so the LED is an external one.

The example uses the portable API alone (`Pin`, `Timing`, `[Interrupt]`, `Console`): for a Pico, change the pin number and build with `-t pico`.

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\Esp32Serial.dll -t esp32-devkitc
chipsharp flash bin\Release\net10.0\Esp32Serial.dll -t esp32-devkitc
```

It takes **25.5 KB** of IRAM, where the code runs, and **7.0 KB** of DRAM beside the 256 KB heap (`build` says `iram 25.5 KB of 128 KB (19.9%), dram 7.0 KB + heap 256 KB of 320 KB (stack 16 KB reserved), heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers`); the image is 30.8 KB of the module's 4 MB of flash. (`build` also notes that `int.TryParse` reads the number as .NET's invariant culture does.) `build` writes two ESP images (the program runs from the chip's SRAM): `Esp32Serial.bin`, the **ESP-IDF app** (what you upload to Wokwi, or flash at `0x10000` behind an ESP-IDF bootloader), and `Esp32Serial.rom.bin`, the **ROM-direct image**, which `flash` writes at flash offset `0x1000`, where the chip's ROM loads it with no bootloader. `flash` writes it with ChipSharp's own client of the chip's ROM loader (`esp-rom`: no esptool, no Python), through the board's one USB port, its USB-to-UART bridge (the ESP32 has no USB of its own): a CP2102N on Espressif's board, which needs Silicon Labs' CP210x driver, or a CH340 or CH9102 on others, which need WCH's (`chipsharp setup -t esp32-devkitc --check` says whether it is there); `flash` takes the serial port with a bridge's USB ids, and `--port COM7` says which when there is more than one. It puts the chip into the ROM's download mode through the bridge's DTR and RTS lines, writes the image, checks what was written (the ROM's MD5 of it) and resets the chip, which runs the program then (or press **EN**); if it cannot connect, hold **Boot**, press and release **EN**, release **Boot**, and flash again. Should `esp-rom` fail on your board, `chipsharp flash ... --flasher esptool` writes the same image with Espressif's esptool (`chipsharp setup -t esp32-devkitc --with-fallback` installs it): say what `esp-rom` printed. The same port is the console afterwards: close any terminal on it before flashing, and open it after. The bridge's DTR and RTS lines are wired to EN and Boot (that is how `flash` resets the chip), so a terminal that changes them when it opens the port can reset the chip: the program then starts again, and prints its first line again.

Without a board (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), six commands typed one after the other:

```
chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Serial.rom.bin --ms 1000 --send "on\n@100ms" --send "blink 200\n@200ms" --send "status\n@500ms" --send "off\n@600ms" --send "hello world\n@700ms" --send "status\n@800ms"
```

It prints each line the console sends (`UART0: > LED on`, `UART0: > LED blinking every 200 ms`, `UART0: > LED blinking, 3 commands`, `UART0: > LED off`, `UART0: > you said: hello world`, `UART0: > LED off, 6 commands`) and GPIO 23 going high with `on`, toggling 200 ms after `blink 200` (to low, at 400 ms), and staying low with `off`, which stops the timer before its next toggle. After the last answer the run ends by itself (`the program has finished`): the program waits for a line that no `--send` will bring, and chipsim sees that nothing can wake it any more.

## Wokwi

Wokwi has a part for this board (`board-esp32-devkit-c-v4`, its ESP32-DevKitC V4), and `diagram.json` here is the circuit, wired directly (Wokwi needs no resistors), with UART0 (`esp:TX`, `esp:RX`) on Wokwi's serial monitor, where the commands are typed (it sends a line feed after each: `"newline": "lf"`). It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without): it was written from the part's pin names (`esp:23`, `esp:GND.2`, `esp:TX`: wokwi-boards' `esp32-devkit-c-v4/board.json`) alone, so a wire may need nudging.

To run the program in Wokwi, upload `Esp32Serial.bin` (not the `.rom.bin`; F1, "Upload Firmware and Start Simulation..."; nothing to merge): Wokwi puts a `.bin` that has no bootloader in it at `0x10000`, behind ESP-IDF's own bootloader, which accepts it (Espressif's QEMU boots `Name.bin` that way through two ESP-IDF bootloaders, and the runtime puts the CPU back on the crystal they leave on the PLL: see [the ESP32's runtime](../../docs/targets/esp32.md#the-esp32s-runtime)). `chipsim esp32` starts either image as the ROM's loader leaves the chip (it has no `--idf-bootloader` for the ESP32).
