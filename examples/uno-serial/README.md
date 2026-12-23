# uno-serial

A count on the Arduino Uno's console once a second, and what is typed into it sent straight back:

```
ChipSharp on an Arduino Uno: a count every second; type, and it comes back
count 0
count 1
```

The console is USART0, D1 (TX) and D0 (RX), at 115200 baud, through the board's USB chip. `Uart.Open(0, 1, 0, 115200)` has the chip receive into a buffer of 64 bytes, filled by its interrupt, so nothing typed between two looks is lost; `Uart.Available` and `Uart.ReadByte` take what came, and `Uart.WriteByte` sends it back. Nothing is made on a heap, which the Uno has none of.

**Tried on a real board**: it ran on a real Arduino Uno in December 2026, with the Uno's other first examples (`docs/targets/uno.md`).

## Wiring

| Uno | To |
|---|---|
| the board's USB port | the PC, for the console (USART0 through the USB chip, **115200 baud**) |

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\UnoSerial.dll -t uno
chipsharp flash bin\Release\net10.0\UnoSerial.dll -t uno
```

It takes **5.0 KB** of the Uno's 31.5 KB of flash and **134 bytes** of its 2 KB of RAM, the receive buffer's 64 bytes among them (`build` says `flash 5.0 KB of 31.5 KB (15.8%), RAM 134 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `UnoSerial.hex` through the Uno's USB port to its bootloader with ChipSharp's own flasher (avr-serial), as `examples/uno-blink` says; `--flasher avrdude` uses avrdude instead. Close the serial monitor before flashing: `flash` needs the port.

## On the board

Open the Arduino IDE's serial monitor (or any terminal) at 115200 baud on the Uno's port: opening it resets the Uno, so the first line comes, then a count every second. What you type comes back as it arrives.

## In the simulator

Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a line typed at 1.3 s:

```
chipsim atmega328p chipsharp-output\uno\UnoSerial.hex --ms 2500 --send "hi Uno\r\n@1300ms"
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoSerial.hex --ms 2500 --send "hi Uno\r\n@1300ms"
```

It prints `USART0 baud 117647` (115200 with U2X, 2.1% fast, as the Arduino core's `Serial.begin(115200)`), the first line, `count 0` and `count 1` a second apart, `hi Uno` as it comes back, then `count 2`.

## Wokwi

Wokwi has the board (`wokwi-arduino-uno`), and `diagram.json` here is the Uno on its own: Wokwi's serial monitor, under the circuit, is its USART0, and what is typed there comes in on D0. Start an Arduino Uno project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `UnoSerial.hex`.
