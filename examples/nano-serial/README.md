# nano-serial

A count on the Arduino Nano's console once a second, and what is typed into it sent straight back:

```
ChipSharp on an Arduino Nano: a count every second; type, and it comes back
count 0
count 1
```

The console is USART0, D1 (TX) and D0 (RX), at 115200 baud, through the board's USB serial chip. `Uart.Open(0, 1, 0, 115200)` has the chip receive into a buffer of 64 bytes, filled by its interrupt, so nothing typed between two looks is lost; `Uart.Available` and `Uart.ReadByte` take what came, and `Uart.WriteByte` sends it back. Nothing is made on a heap, which the Nano has none of.

It is `examples/uno-serial`'s program, line for line, but for the board's name in its first line.

## Wiring

| Nano | To |
|---|---|
| the board's USB port | the PC, for the console (USART0 through the USB serial chip, **115200 baud**) |

The Arduino IDE's serial monitor, or any terminal at 115200 baud, shows the count and sends what is typed. The console's speed is the program's: it is 115200 baud whichever bootloader the Nano has (the bootloader's speed is only the upload's).

## Build, flash, simulate

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoSerial.dll -t nano
chipsharp flash bin\Release\net10.0\NanoSerial.dll -t nano
```

It takes **5.0 KB** of the Nano's 30 KB of flash and **134 bytes** of its 2 KB of RAM, the receive buffer's 64 bytes among them (`build` says `flash 5.0 KB of 30 KB (16.6%), RAM 134 bytes of 2 KB (stack 512 bytes reserved)`). `flash` uploads `NanoSerial.hex` through the Nano's USB port to optiboot at 115200 baud, with ChipSharp's own flasher (avr-serial), as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoSerial.dll -t nano-old-bootloader
```

Close the serial monitor before flashing: `flash` needs the port. Without a board, in ChipSharp's simulator (`chipsim` is `src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.exe`), with a line typed at 1.3 s:

```
chipsim atmega328p chipsharp-output\nano\NanoSerial.hex --ms 2500 --send "hi Nano\r\n@1300ms"
```

Or in avr8js (Node.js, and `npm ci` in `tools\avr-sim` once), which prints the same lines:

```
node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoSerial.hex --ms 2500 --send "hi Nano\r\n@1300ms"
```

It prints `USART0 baud 117647` (115200 with U2X, 2.1% fast, as the Arduino core's `Serial.begin(115200)`), the first line, `count 0` and `count 1` a second apart, `hi Nano` as it comes back, then `count 2`.

## Wokwi

Wokwi has the board (`wokwi-arduino-nano`), and `diagram.json` here is the Nano on its own: Wokwi's serial monitor, under the circuit, is its USART0, and what is typed there comes in on D0. The part's own list of pins calls pin 0 TX and pin 1 RX, the other way round from the board (D0 is RX, D1 TX); nothing here is wired to them. It has **not been tried in Wokwi** (Wokwi needs an account, which these examples were written without). Start an Arduino Nano project, replace its `diagram.json` with this one, press F1 in the code editor, pick "Upload Firmware and Start Simulation...", and choose `NanoSerial.hex`.
