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

The Arduino IDE's serial monitor, or any terminal at 115200 baud, shows the count and sends what is typed. The console's speed is the program's: it is 115200 baud whichever bootloader the Nano has (the bootloader's speed is only avrdude's, for the upload).

## Build and flash

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\NanoSerial.dll -t nano
chipsharp flash bin\Release\net10.0\NanoSerial.dll -t nano
```

What it takes of the Nano's 30 KB of flash and 2 KB of RAM is to be measured. `flash` uploads `NanoSerial.hex` through the Nano's USB port with avrdude, to optiboot at 115200 baud, as `examples/nano-blink` says; a Nano whose upload fails there likely has the old bootloader:

```
chipsharp flash bin\Release\net10.0\NanoSerial.dll -t nano-old-bootloader
```

Close the serial monitor before flashing: avrdude needs the port.
