# SPI

```csharp
Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);   // bus 0 (SPI0), 1 MHz, mode 0
Pin.Output(17);                      // the device's chip select, a pin of the program's: high when idle
Pin.Write(17, true);
Pin.Write(17, false);                // select the device, then send a command and read the answer at once
Spi.Transfer(0, command, answer);    // command and answer: spans as long as each other
Pin.Write(17, true);
```

| Method | What it does |
|---|---|
| `Spi.Open(bus, sck, tx, rx, frequency, mode)` | Sets the bus up as its controller: 8 bits, most significant first, the clock the nearest the chip makes at or below `frequency` (2 kHz to 62.5 MHz), SPI `mode` 0 to 3; -1 for no `rx` (a device that only listens) or no `tx`. The Pico's bus 0 (SPI0) has SCK on GPIO 2, 6, 18 or 22, TX on 3, 7, 19 or 23, RX on 0, 4, 16 or 20; bus 1 (SPI1) SCK on 10, 14 or 26, TX on 11, 15 or 27, RX on 8, 12, 24 or 28. The Uno's one bus 0, and the Nano's, has SCK on D13, TX on D11, RX on D12, 125 kHz to 8 MHz (16 MHz / 2 to 128); the CH32V003's SCK on PC5 (21), TX on PC6 (22), RX on PC7 (23), 187.5 kHz to 24 MHz (48 MHz / 2 to 256); the ESP32's bus 0 (SPI2) and bus 1 (SPI3) to 40 MHz on their own pins (SPI2: SCK 14, TX 13, RX 12; SPI3: 18, 23, 19), to 13.3 MHz on any others (20 MHz with no `rx`), from 77 Hz (153 Hz in a program that uses `Wifi`, built with ESP-IDF, whose APB is 80 MHz: [ESP-IDF builds](../targets/esp-idf.md#on-the-esp32)); the ESP32-S3's bus 0 (GP-SPI2) and bus 1 (GP-SPI3) on any of the board's pins, 39063 Hz to 20 MHz (the crystal over 1024 to over 2), the same in a program that uses `Wifi`, built with ESP-IDF ([ESP-IDF builds](../targets/esp-idf.md#serial-ports-i2c-and-spi-in-a-wi-fi-program)) |
| `Spi.Write(bus, data)` | Sends the bytes, and drops what comes back; or the bytes themselves, `Spi.Write(bus, command, value)`, which C# keeps on the stack (a `params` span) |
| `Spi.Read(bus, data)` | Fills the span with what the device sends, sending zeros |
| `Spi.Transfer(bus, write, read)` | Both at once, a byte back for each byte sent (the two spans may be one) |
| `Spi.WriteByte(bus, value)`, `Spi.ReadByte(bus)`, `Spi.TransferByte(bus, value)` | One byte as a value, with no span: sent, read (0 to 255), or both at once ([Names, not numbers](names.md#bytes-on-the-spi-bus)) |

SPI has no answer to wait for, so these return nothing. Chip select is a `Pin` the program drives, so one bus serves
several devices: low before the transfer, high after it; the methods return once the last bit has left. A 74HC595
shift register takes its latch the same way (`examples/pico-spi-shift-register`).

The chip can be the device on another board's bus too, behind a select pin: [SPI peripheral](spi-peripheral.md).
