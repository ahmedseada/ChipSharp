# I2C

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);    // bus 0 (I2C0) on GPIO 4 and 5, 400 kHz
const int Mpu6050 = 104, WhoAmI = 117;               // an MPU-6050's address (AD0 low) and its WHO_AM_I register
int id = I2c.ReadByte(0, Mpu6050, WhoAmI);           // the register's number sent, a repeated start, its byte read
Console.WriteLine(id);                               // 104 (-1 when nothing answers)
```

| Method | What it does |
|---|---|
| `I2c.Open(bus, sda, scl, frequency)` | Sets the bus up on its pins, with the chip's pull-ups on, its clock from 2 kHz to 1 MHz (100 kHz standard mode, 400 kHz fast mode, 1 MHz fast mode plus). The Pico's bus 0 (I2C0) has SDA on GPIO 0, 4, 8, ..., 28 and SCL on the pin after each; bus 1 (I2C1) SDA on GPIO 2, 6, 10, ..., 26 and SCL on the pin after. The Uno's one bus 0, and the Nano's, has SDA on A4 (18) and SCL on A5 (19), 490 Hz to 400 kHz; the CH32V003's SDA on PC1 (17) and SCL on PC2 (18), 5861 Hz to 400 kHz, with no pull-ups of the chip's (the bus needs its resistors); the ESP32's two buses on any two pins that can drive, 1221 Hz to 1 MHz (2442 Hz to 1 MHz in a program that uses `Wifi`, built with ESP-IDF, whose APB is 80 MHz: [ESP-IDF builds](../targets/esp-idf.md#on-the-esp32)); the ESP32-S3's two buses (I2C0, I2C1) on any two of the board's pins, 200 Hz to 1 MHz, the same in a program that uses `Wifi`, built with ESP-IDF ([ESP-IDF builds](../targets/esp-idf.md#serial-ports-i2c-and-spi-in-a-wi-fi-program)) |
| `I2c.Write(bus, address, data)` | Sends the bytes of a `ReadOnlySpan<byte>` to the device at a 7-bit address (0 to 127); or the bytes themselves, `I2c.Write(bus, address, register, value)`, which C# keeps on the stack (a `params` span) |
| `I2c.Read(bus, address, data)` | Fills a `Span<byte>` from the device |
| `I2c.WriteRead(bus, address, write, read)` | Both in one transfer, a repeated start between and no stop: how a device's register is read (its number, then its value) |
| `I2c.Probe(bus, address)` | Whether a device answers at the address (it reads one byte) |
| `I2c.Scan(bus, addresses)` | Probes 8 to 119 (the addresses not reserved) and puts each address that answers into the span; returns how many |
| `I2c.ReadByte(bus, address, register)`, `I2c.WriteByte(bus, address, register, value)`, `I2c.ReadRegisters(...)`, `I2c.ReadUInt16BigEndian(...)` and the other 16- and 32-bit forms | One register's value read or written as a value, its byte order named, with no buffer of the program's: -1 (or false) when the device does not answer. [Names, not numbers](names.md#values-from-the-i2c-bus) lists them |

Write, Read and WriteRead say whether it worked: `true` when the device answered its address and took every byte,
`false` when nothing answered, when the device refused a byte, or when the bus did not move for a byte's time limit (1 ms
and 50 clock periods), as when a device holds the clock low: a missing or stuck device never hangs the program.

The chip can be the device on another board's bus too, at an address of its own: [I2C target](i2c-target.md).
