// page: docs/components/displays.md
// counts: flash
// rows: Text Picture over I2cWrite: pico uno ch32v003-evt esp32c5-devkitc esp32-devkitc esp32s3-devkitc
// held: Text pico: | text (`Open` ... | #
// held: Text uno: | text (`Open` ... | ... | #
//
// The SSD1306 OLED with text, and with a picture. The programs of DisplaySizeTests.

I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#if I2cWrite
Span<byte> bytes = stackalloc byte[33];
var ok = I2c.Write(Board.I2cBus, 60, bytes);
#elif Text
var oled = new Ssd1306(Board.I2cBus);
var ok = oled.Open();
oled.Line(0, "Hello, OLED");
oled.Write(0, 2, "count");
oled.Write(6, 2, 42);
oled.Contrast(128);
oled.Invert(false);
oled.On(true);
oled.Clear();
#elif Picture
var oled = new Ssd1306(Board.I2cBus, height: 32);
var ok = oled.Open();
Span<byte> frame = stackalloc byte[512];
Frame.Clear(frame);
Frame.Line(frame, 128, 0, 0, 127, 31, on: true);
Frame.Rect(frame, 128, 10, 5, 40, 20, fill: false, on: true);
Frame.Pixel(frame, 128, 64, 16, true);
Frame.Text(frame, 128, 10, 12, "Hello");
ok = ok && oled.Show(frame) && Frame.Get(frame, 128, 0, 0);
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
