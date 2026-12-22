# Names, not numbers

A ChipSharp program never needs a hex number or bytes packed by hand to talk to the chip or its parts. Each value that
has a meaning has a name: a part's I2C address, a register's 16-bit value in its byte order, a colour, a Bluetooth
company or service, a segment of a digit, a row of a picture. Every name and helper here is heap-free: an enum member
is a constant the compiler puts where it is used, and a helper is a few lines of C# over the bus, with a byte or two
on the stack. They run on every chip, and `chipsharp check` points at the numbers a program could name
([Hints](#hints-chipsharp-check-names-the-numbers)).

```csharp
I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
Lcd.Open(bus: 0);                                                    // the usual backpack, a 16x2
var sensor = new Bme280(bus: 0, Bme280Address.SdoHigh);              // its SDO pin high
var io = new Pcf8574(bus: 0, AddressPins.A0 | AddressPins.A2);       // A0 and A2 high, A1 low
var id = I2c.ReadByte(0, Mpu6050.Address, register: 117);            // one register: its byte, or -1
leds.Set(0, Color.Orange);                                           // a colour by name
leds.Set(1, new Hsv(hue: 200));                                      // or by its place on the colour wheel
Ble.Advertise("ChipSharp", BleCompany.Testing, count);               // the company's identifier put in for you
Uart.Write(0, 13, 10);                                               // the bytes themselves: a params span
matrix.Row(0, Picture.Row(".##..##."));                              // a row of a picture, drawn as text
```

## Values from the I2C bus

`I2c.Write`, `I2c.Read` and `I2c.WriteRead` move spans of bytes. Most of what a program reads or writes is one
register, so `I2c` has the transfers for that, each returning the value itself: no buffer of the program's, no
register number put in a span, no bytes put together by hand. A device that does not answer gives -1 (as
`Uart.ReadByte` says -1), or false for the `Try` and `Write` forms.

| Method | What it does |
|---|---|
| `I2c.ReadByte(bus, address)` | One byte read, with no register first (a PCF8574's pins): 0 to 255, or -1 |
| `I2c.ReadByte(bus, address, register)` | The byte of a register (its number, 0 to 255): the number sent, a repeated start, one byte read. 0 to 255, or -1 |
| `I2c.WriteByte(bus, address, value)` | One byte sent (a command, a port's pins); true when the device took it |
| `I2c.WriteByte(bus, address, register, value)` | A register written: its number, then the byte, in one transfer |
| `I2c.ReadRegisters(bus, address, register, data)` | The registers from `register` on into a span (a sensor's measurements, a clock's time) |
| `I2c.ReadUInt16BigEndian(bus, address, register)` | A 16-bit value, the most significant byte first (INA219, ADS1115, MPU-6050): 0 to 65535, or -1 |
| `I2c.ReadUInt16LittleEndian(bus, address, register)` | The same, the least significant byte first (the BME280's calibration) |
| `I2c.TryReadInt16BigEndian(bus, address, register, out value)` | A signed 16-bit value (-32768 to 32767), the most significant byte first: true and the value, or false and 0 |
| `I2c.TryReadInt16LittleEndian(bus, address, register, out value)` | The same, the least significant byte first |
| `I2c.WriteUInt16BigEndian(bus, address, register, value)` | A 16-bit value written, the most significant byte first: the register's number and two bytes in one transfer |
| `I2c.WriteUInt16LittleEndian(bus, address, register, value)` | The same, the least significant byte first |
| `I2c.TryReadUInt32BigEndian(bus, address, register, out value)` | A 32-bit value from the register on, the most significant byte first |
| `I2c.TryReadUInt32LittleEndian(bus, address, register, out value)` | The same, the least significant byte first |
| `I2c.WriteUInt32BigEndian(bus, address, register, value)` | A 32-bit value written, the most significant byte first: five bytes in one transfer |
| `I2c.WriteUInt32LittleEndian(bus, address, register, value)` | The same, the least significant byte first |

```csharp
const int WhoAmI = 117, PowerManagement = 107, AccelerationX = 59;   // the MPU-6050's registers, from its register map
var mpu = Mpu6050.Address;
if (I2c.ReadByte(0, mpu, WhoAmI) == 104)                           // an MPU-6050's WHO_AM_I reads 104
{
    I2c.WriteByte(0, mpu, PowerManagement, 0);                     // wake it up
    if (I2c.TryReadInt16BigEndian(0, mpu, AccelerationX, out var x)) Console.WriteLine(x);
}
```

The register is a number, 0 to 255 (its low 8 bits are sent); the parts' drivers in `ChipSharp.Components` name their
registers from the datasheets, and a program can give its own a `const` with the datasheet's name, as above. Each
method is plain C# over `I2c.Write` and `I2c.Read` (ChipSharp.Library's `I2c.cs`), so it runs wherever `I2c` does,
and costs only what a program calls of it.

## Bytes on the SPI bus

| Method | What it does |
|---|---|
| `Spi.WriteByte(bus, value)` | One byte sent, what comes back dropped (a command, an address byte, a shift register's byte) |
| `Spi.ReadByte(bus)` | One byte read while the chip sends a zero: 0 to 255 |
| `Spi.TransferByte(bus, value)` | One byte sent and the byte that came back at the same time: 0 to 255 |

## Bits and bytes of a number

`Bits` (in `ChipSharp.Hardware`) names what a register's bits and a packet's bytes are, so that no mask or shift is
written by hand:

| Method | What it gives |
|---|---|
| `Bits.IsSet(value, bit)` | Whether bit `bit` (0, the least significant, to 31) is 1: `Bits.IsSet(status, 7)`, a status byte's top bit |
| `Bits.With(value, bit, on)` | The value with that bit made 1 (or 0) |
| `Bits.Mask(width)` | The number whose lowest `width` bits are 1: 255 for 8 |
| `Bits.Field(value, shift, width)` | The `width` bits from bit `shift` up, as a number from 0 |
| `Bits.WithField(value, shift, width, field)` | The value with those bits replaced, the others kept |
| `Bits.LowByte(value)`, `Bits.HighByte(value)` | Bits 0 to 7, bits 8 to 15: for 1500, 220 and 5 |
| `Bits.ByteAt(value, index)` | Byte 0 (the least significant) to 3 of an `int` or a `uint` |
| `Bits.Word(high, low)` | The 16-bit number of two bytes: 1500 for 5 and 220 |

A span of bytes in a byte order has .NET's own `BinaryPrimitives` (`ReadUInt16BigEndian(span)`, ...), which ChipSharp
compiles too ([What compiles](../language/what-compiles.md)).

## I2C parts by name

Every part in `ChipSharp.Components` that sits on an I2C bus has the address it usually has as a default, so
`new Bme280(bus)` and `Lcd.Open(bus)` find it, and takes its other addresses by what selects them on the board: the
level of an address pin, or the chip on a backpack. Each overload that takes a number stays.

| Part | Default | Its other addresses, by name |
|---|---|---|
| `Lcd.Open(bus, address, columns, rows)` | `LcdAddress.Pcf8574` (the usual backpack), 16x2 | `LcdAddress.Pcf8574A`, a backpack with the PCF8574A |
| `Bme280` (BMP280 too) | SDO low | `Bme280Address.SdoLow`, `Bme280Address.SdoHigh` |
| `Mpu6050` | AD0 low | `Mpu6050Address.Ad0Low`, `Mpu6050Address.Ad0High` |
| `Sht31` | ADDR low | `Sht31Address.AddrLow`, `Sht31Address.AddrHigh` |
| `Bh1750` | ADDR low | `Bh1750Address.AddrLow`, `Bh1750Address.AddrHigh` |
| `Ads1115` | ADDR to GND | `Ads1115Address.Gnd`, `.Vdd`, `.Sda`, `.Scl`: what ADDR is wired to |
| `Ssd1306` (SH1106 too) | SA0 low | `Ssd1306Address.Sa0Low`, `Ssd1306Address.Sa0High` |
| `Ssd1309`, `Ssd1327` | SA0 low | `Ssd1306Address.Sa0Low`, `Ssd1306Address.Sa0High`: the SSD1306's rule, which both have |
| `Ina219` | A0 and A1 to GND | `new Ina219(bus, a0: Ina219Pin.Vs, a1: Ina219Pin.Gnd)`: each pin to `Gnd`, `Vs`, `Sda` or `Scl` |
| `Pcf8574` | A0 to A2 low | `new Pcf8574(bus, AddressPins.A0)`; a PCF8574A with `Pcf8574Chip.Pcf8574A` after the pins |
| `Mcp23017` | A0 to A2 low | `new Mcp23017(bus, AddressPins.A0 \| AddressPins.A1)` |
| `Pca9685` | A0 to A5 low | `new Pca9685(bus, AddressPins.A5)` |
| `At24c` | A0 to A2 low | `new At24c(bus, AddressPins.A0 \| AddressPins.A1 \| AddressPins.A2, size: 4096)` (a DS3231 module's AT24C32) |
| `I2cMux` | A0 to A2 low | `new I2cMux(bus, AddressPins.A1)` |
| `Ht16k33` | A0 to A2 open | `new Ht16k33(bus, AddressPins.A0)`: the backpack's pads A0 to A2 bridged |
| `Adxl345` | ALT ADDRESS (SDO) low | `Adxl345Address.AltLow`, `Adxl345Address.AltHigh` |
| `Sht4x` | the "AD1B" parts | `Sht4xAddress.Ad1b`, `.Bd1b`, `.Cd1b`: the order code printed in its part number |
| `Mpr121` | ADDR to GND | `Mpr121Address.Gnd`, `.Vdd`, `.Sda`, `.Scl`: what ADDR is wired to |
| `Ina226` | A0 and A1 to GND | `new Ina226(bus, a0: Ina219Pin.Vs, a1: Ina219Pin.Gnd)`, as the `Ina219` |
| `Lm75`, `Mcp9808`, `Pcf8575` | A0 to A2 low | `new Lm75(bus, AddressPins.A0)`, and the others the same |
| `Mcp4725` | an MCP4725A0, A0 low | `new Mcp4725(bus, AddressPins.A0)`; the others by `Mcp4725Chip.Mcp4725A1`, `A2`, `A3` after the pins |
| `Qmc5883l`, `Hmc5883l`, `Bmp180`, `Vl53l0x`, `Tcs34725`, `Apds9960`, `Max30102`, `Max17048`, `Pcf8563` | their one address | nothing to choose |
| `Ens160` | ADDR low (most modules have it high) | `Ens160Address.AddrLow`, `Ens160Address.AddrHigh` |
| `Mpu9250` | AD0 low | `Mpu9250Address.Ad0Low`, `Mpu9250Address.Ad0High` |
| `Bno055` | COM3 (ADR) low | `Bno055Address.Com3Low`, `Bno055Address.Com3High` |
| `Mlx90614` | the factory's | a number: the one that was written into it |
| `Scd4x`, `Sgp30`, `Veml7700`, `Ltr390`, `Pn532` | their one address | nothing to choose |
| `Ds1307`, `Ds3231`, `Aht20`, `As5600` | their one address | nothing to choose |

`AddressPins` names the address pins wired high (to VCC), combined with `|`; a pin not named is low (to GND), and
`AddressPins.None` is every pin low. A part adds them to its chip's first address as the datasheet's table does. An
LCD backpack has its three pads open (high) as sold; bridging one makes its bit 0 (`I2c.Scan` lists where it answers).

## Colours

`Color` names colours (CSS's colours by those names, but `Color.Green` is an LED's full green), `Rgb` is a colour as
red, green and blue (0 to 255 each), and `Hsv` as hue (0 to 359 degrees on the colour wheel), saturation and value (0
to 255). A name and an `Hsv` become an `Rgb` wherever a part takes one:

| Part | What takes a colour |
|---|---|
| `Ws2812`, `Ws2812Pin` | `Set(index, color)`, `Fill(color)` |
| `Apa102` (SK9822 too) | `Set(index, color)`, `Fill(color)` |
| `Tft` | `Fill(color)`, `Rect(x, y, w, h, color)`, `Pixel(x, y, color)`, `Line(x0, y0, x1, y1, color)`, `Write(x, y, text, color, background)` |
| `Tft3Wire` | The same as `Tft` |
| `Gc9a01` | The same as `Tft` |
| `Ili9488`, `St7796` | The same as `Tft` |

```csharp
for (var i = 0; i < leds.Count; i++)
{
    leds.Set(i, new Hsv(hue: i * 360 / leds.Count));   // a rainbow round a ring
}

tft.Fill(Color.Navy);
tft.Write(0, 0, "ready", Color.White, Color.Navy);
Rgb dim = ((Rgb)Color.Orange).Scale(64);                 // a quarter of the brightness
```

`Rgb.Scale(brightness)` dims a colour as a WS2812's `Brightness` does, `Rgb.Blend(other, amount)` mixes two (for a
fade), `Rgb.ToRgb565()` gives a TFT's 16 bits, and `Rgb.ToHsv()` and `Hsv.ToRgb()` convert, in whole numbers with no
float, so they cost little on an AVR too. The colours `Tft.Red`, `Tft.Black` and the others stay for the `ushort`
overloads.

## Bluetooth's assigned numbers

The Bluetooth SIG assigns a 16-bit identifier to each company and a 16-bit UUID to each service and characteristic it
defines ([Assigned Numbers](https://www.bluetooth.com/specifications/assigned-numbers/), sections 3.4, 3.8 and 7).
`ChipSharp.Hardware` names them, and `Ble` takes the names:

| Name | What it is |
|---|---|
| `BleCompany` | A company's identifier: `Testing` (the one the SIG keeps for tests, until your company has its own), the chip makers (`NordicSemiconductor`, `Espressif`, `RaspberryPi`, `Wch`, ...), board and phone makers (`Adafruit`, `Arduino`, `Apple`, `Google`, ...). One not named is `(BleCompany)` and its number from the SIG's list |
| `BleService` | A GATT service: `Battery`, `DeviceInformation`, `HeartRate`, `EnvironmentalSensing`, `HealthThermometer`, `CyclingPower`, ... |
| `BleCharacteristic` | A GATT characteristic: `BatteryLevel`, `ManufacturerName`, `ModelNumber`, `HeartRateMeasurement`, `Temperature`, `Humidity`, `Pressure`, ... |

| Method | What it does |
|---|---|
| `Ble.Advertise(name, company, data)` | A beacon whose manufacturer data is the company's identifier (its two bytes, the low one first, put in for you), then the program's bytes |
| `Ble.Characteristic(service, uuid, access, maxLength)` | A characteristic the SIG defines in a service it defines, both by name: a phone's app shows them by name |
| `Ble.Characteristic(serviceText, uuid, access, maxLength)` | A characteristic the SIG defines in a service of your own (a 128-bit UUID as text) |

```csharp
var battery = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read | BleAccess.Notify, 1);
Span<byte> level = stackalloc byte[1];
level[0] = 87;                                           // per cent, as the SIG's Battery Level has it
Ble.Write(battery, level);
Ble.Start("ChipSharp");
```

The value's format is the SIG's (the GATT Specification Supplement; each name's summary gives the common ones:
Battery Level is one byte, 0 to 100; Temperature two signed bytes of hundredths of a degree, the low byte first).
`IBlePeripheral` and `BleRadio` in `ChipSharp.Components` have the same overloads. A service of your own and its
characteristics keep their 128-bit UUIDs as text.

## Named options

Where a part takes a set of options or bits, a `[Flags]` enum names them, combined with `|`:

| Enum | Where | Its members |
|---|---|---|
| `AddressPins` | the I2C parts above | `A0` to `A5`, `None` |
| `Segments` | `SevenSegment.Write(segments)`, `SevenSegmentDigits.Write(position, segments)` | `A` to `G`, `Point`, `None`: `Segments.B \| Segments.C` is a 1 |
| `I2cMuxChannels` | `I2cMux.Connect(channels)` | `Channel0` to `Channel7`, `None` |
| `BleAccess` | `Ble.Characteristic` | `Read`, `Write`, `Notify` |

A digit's whole shape is `SevenSegment.Pattern(digit)`: a table of digits needs no hex either. A byte that erased
flash holds has its name too: `Storage.Erased` and `ExternalFlash.Erased` (255, every bit 1), what a byte reads before
it is written (`if (mark[0] == ExternalFlash.Erased)`).

## The bytes themselves: params

Where a method sends or keeps a few bytes, it takes them one by one as well as in a span: its last parameter is a
`params ReadOnlySpan<byte>`, so `Uart.Write(0, 13, 10)` sends a line end, with no buffer filled by hand. C# keeps the
bytes on the stack ([Stack buffers](../language/what-compiles.md#stack-buffers)), with no heap, and a call that passes
a span is the same call as before.

| Where | Methods that take the bytes themselves |
|---|---|
| `ChipSharp.Hardware` | `I2c.Write(bus, address, ...)`, `Spi.Write(bus, ...)`, `Spi.WriteFrames(bus, bits, ...)` and `SpiFrames.Write(...)` (`ushort`s), `Uart.Write(port, ...)`, `ConsolePort.Write(...)`, `BleSerial.Write(...)`, `Bitstream.Write(pin, ...)`, `Storage.Write(offset, ...)`, `ExternalFlash.Write(offset, ...)`, `Ble.Advertise(name, ...)`, `Ble.Advertise(name, company, ...)`, `Ble.Write(characteristic, ...)` |
| Displays | `LedMatrix.Show(...)`, `Max7219.Show(...)`, `Tm1637.Show(...)`, `Tm1638.Show(...)`, `Tm1638.Write(address, ...)`, `Ht16k33.Show(...)`, `Lcd.Character(code, ...)`, `Frame.Picture(frame, width, x, y, ...)` |
| Memories | `Write(address, ...)` of `At24c`, `Eeprom25`, `Sram23`, `Mb85rs`, `Aps6404` and of `IByteMemory`; `W25q.Program(address, ...)`; `StorageArea.Write(offset, ...)`, `ExternalFlashArea.Write(offset, ...)`, `Ds1302.WriteRam(address, ...)`, `Settings.Set(key, ...)` |
| Other parts | `Hc595.Write(...)`, `I2cDevice.Write(...)` (and `II2cDevice`), `Nrf24.Address(...)`, `Nrf24.Listen(pipe, ...)`, `Nrf24.Send(...)`, `ModuleLink.Write(...)`, `IBlePeripheral` and `BleRadio`'s `Advertise` and `Write` |
| Checks | `Crc8.Sensirion(...)`, `Crc8.Maxim(...)`, `Rc522.CrcA(...)`, `Rc522.Bcc(...)`, `SdCard.Crc7(...)`, `SdCard.Crc16(...)`: `Crc8.Sensirion(190, 239)` is 146, the SHT3x datasheet's example |

```csharp
I2c.Write(0, address, register, value);          // the register's number and its value, in one transfer
Spi.Write(0, command, high, low);
memory.Write(256, 1, 2, 3);                      // three bytes into an AT24C32 from address 256
Bitstream.Write(16, 0, 255, 0);                  // one WS2812's green, red and blue: red
```

The arguments live in an inline array, which the interpreter (`host-vm`, `--engine interpreter`) does not have: there
`chipsharp check` says so, and a span (of `stackalloc` or an array) does the same.

## Pictures drawn as text

A picture for an LED matrix, a character of your own on an LCD or an icon on an OLED is rows of pixels. `Picture.Row`
(in `ChipSharp.Components`) takes a row drawn as text, a `#` for a pixel on and a `.` for one off, and gives its byte,
so a picture is written as it looks:

```csharp
matrix.Show(                                    // an 8x8 matrix: LedMatrix or Max7219
    Picture.Row("........"),
    Picture.Row(".##..##."),
    Picture.Row("########"),
    Picture.Row("########"),
    Picture.Row(".######."),
    Picture.Row("..####.."),
    Picture.Row("...##..."),
    Picture.Row("........"));

Lcd.Character(0,                                // an LCD's character 0, 5 pixels a row
    Picture.Row("..#.."),
    Picture.Row(".###."),
    Picture.Row("#####"),
    Picture.Row("..#.."),
    Picture.Row("..#.."),
    Picture.Row("..#.."),
    Picture.Row("..#.."),
    Picture.Row("....."));
Lcd.WriteCharacter(15, 0, 0);                   // an arrow at the end of row 0

Frame.Picture(frame, 128, 60, 28, Picture.Row("..####.."), Picture.Row(".#....#."), Picture.Row("..####.."));
```

| Part | Takes the rows | A row |
|---|---|---|
| `LedMatrix`, `Max7219` | `Show(rows)`, `Row(row, bits)` | 8 pixels, bit 7 the leftmost |
| `Ht16k33` (an 8x8 matrix backpack) | `Show(rows)` | 8 pixels, bit 7 the leftmost |
| `Lcd` | `Character(code, rows)`, shown with `WriteCharacter(column, row, code)` ([LCD](../components/lcd.md#characters-of-your-own)) | 5 pixels, bit 4 the leftmost |
| `Frame` (`Ssd1306`'s pictures) | `Picture(frame, width, x, y, rows)` | 8 pixels, bit 7 the leftmost |

A row is read as a binary number, its first char the most significant bit: 8 chars give bit 7 for the leftmost pixel,
5 chars bit 4. `.`, a space and `0` are a pixel off and any other char one on, so `"X..X"` and `"1001"` read as well as
`"#..#"`. A row has up to 8 chars (past 8 the first ones drop off the left, as bits shifted out of a byte do); `""` and
null are 0. `Picture.Row(".##..##.")` is 102.

**What it costs: nothing.** When the row is a string literal, ChipSharp works its byte out while it builds the
program: the call becomes the constant (src/ChipSharp.Frontend/Pictures.cs), so the string is not in the image and the
program is the one it would be with the numbers written by hand, byte for byte (checked on the Uno, the Pico, the
STM8S103 and the PC). The rows of a picture passed one by one are on the stack, as any `params` call's are, and a
table of pictures in a static field is constant data in flash, as one of numbers is (on the Uno too):

```csharp
static readonly byte[] Arrows =
{
    Picture.Row("...#...."), Picture.Row("..###..."), Picture.Row(".#####.."), Picture.Row("...#...."),   // up
    Picture.Row("...#...."), Picture.Row(".#####.."), Picture.Row("..###..."), Picture.Row("...#...."),   // down
};
matrix.Show(Arrows.AsSpan(4 * which, 4));                 // 4 rows from the top, the rest blank
```

A row that is not a literal (a string variable) is read char by char when the program runs, with no heap. It works on every chip
and on the interpreter, where a picture's rows go in a span (`stackalloc`) rather than one by one.

## Hints: chipsharp check names the numbers

`chipsharp check` writes a hint on standard error (`hint: ...`, after the notes and the warnings) where a program
passes a number, or a UUID as text, that one of the names above stands for. One line a value, with its places
(`--details`: one line a place), and the name to pass in its place:

```
hint: 0x27 is LcdAddress.Pcf8574: 1 place in the top-level statements (IL_0015). Pass LcdAddress.Pcf8574 in its place, or leave it out: Lcd.Open(bus, columns: 16, rows: 2) takes it.
hint: 0x21 is the PCF8574's address with A0 high: 1 place in Program.Main() (IL_0060). Pass AddressPins.A0 in its place.
hint: 255, 165, 0 is Color.Orange: 1 place in Program.Main() (IL_00ba). Pass Color.Orange in their place: a part that takes a colour takes its name.
hint: "180F" is BleService.Battery: 1 place in Program.Main() (IL_0176). Pass BleService.Battery in its place: Ble.Characteristic takes the Bluetooth SIG's names.
hint: 0xFFFF, the manufacturer data's first two bytes (FF FF), is BleCompany.Testing: 1 place in Program.Main() (IL_00fb). Pass BleCompany.Testing and the rest of the data: Ble.Advertise(name, BleCompany.Testing, data) puts the company's identifier in front.
```

A hint is no problem: the program compiles, `build` does not write hints, and nothing it makes changes.
`--quiet-hints` leaves them out. What it looks at:

- the address a program gives a part's overload that takes a number (`Lcd.Open`, `new Bme280`, `new Pcf8574`, ...),
  when the part has a name for it. A value that overload has by default gets none, as `new Bme280(bus)` and
  `new Bme280(bus, 118)` are the same to the compiler; `Lcd.Open`'s number overload has no default, so 39 there gets
  one;
- red, green and blue given as three numbers to a part (`Set(index, red, green, blue)`, `new Rgb(...)`,
  `Tft.Rgb565(...)`) when `Color` has that colour;
- a UUID as text that the SIG assigns, given to `Ble.Characteristic` where an overload takes its name (a SIG's
  characteristic always; a SIG's service when its characteristic is one too);
- manufacturer data given to `Ble.Advertise(name, data)` whose first two bytes the program sets as constants where the
  call can see them (`stackalloc byte[] { ... }`, an array of constants), when `BleCompany` names them.

A name is a constant too, so the hint goes only where a number's overload is called while a name's exists: a call
of the name's overload gets none, and nor does a number given to `I2c`'s own methods (`Mpu6050.Address` there is a
number as much as 104 is).
