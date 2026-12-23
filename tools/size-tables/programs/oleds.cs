// page: docs/components/displays.md
// counts: image
// rows: Ssd1309 Ssd1327 over I2cWrite: uno pico esp32s3-devkitc nrf52840-supermini
// held: Ssd1309 uno: | `Open`, `Line`, `Write` of a number ... | #
// held: Ssd1309 pico: | `Open`, `Line`, `Write` of a number ... | ... | #
//
// The 2.42-inch and the greyscale OLED: opened, a line, a number.

I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 400_000);
#if I2cWrite
Span<byte> bytes = stackalloc byte[33];
var ok = I2c.Write(Board.I2cBus, 60, bytes);
#elif Ssd1309
var oled = new Ssd1309(Board.I2cBus, reset: Board.D);
var ok = oled.Open();
oled.Line(0, "Hello, SSD1309");
oled.Write(0, 2, 42);
oled.Contrast(128);
#elif Ssd1327
var oled = new Ssd1327(Board.I2cBus, reset: Board.D);
var ok = oled.Open();
oled.Line(0, "Hello, SSD1327", level: 8);
oled.Write(0, 2, 42, level: 15);
oled.Rect(0, 32, 64, 8, level: 4);
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
