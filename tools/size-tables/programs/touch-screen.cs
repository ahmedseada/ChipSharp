// page: docs/components/i2c-spi-parts.md
// counts: image
// rows: Xpt2046 SpiCalls: uno pico esp32s3-devkitc nrf52840-supermini
// held: Xpt2046 uno: and lights an LED takes # bytes of flash on the Uno
// held: Xpt2046 pico: # on the Pico, 9327 on the ESP32-S3
//
// The touch controller: the screen read, the place turned into pixels, an LED.

Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#if Xpt2046
var screen = new Xpt2046(Board.SpiBus, cs: Board.Cs, irq: Board.Busy);
screen.Open();
var map = new TouchCalibration(300, 3800, 3700, 250, 320, 240);
var ok = screen.IsTouched && screen.Read(out var point) && map.X(point) > map.Y(point);
#else
Pin.Write(Board.Cs, true);
Pin.Output(Board.Cs);
Pin.Input(Board.Busy, Pull.Up);
Pin.Write(Board.Cs, false);
Spi.WriteByte(Board.SpiBus, 1);
var answer = Spi.ReadByte(Board.SpiBus);
Pin.Write(Board.Cs, true);
var ok = answer == 1 && Pin.Read(Board.Busy);
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
