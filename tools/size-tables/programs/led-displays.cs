// page: docs/components/displays.md
// counts: image
// rows: Tm1638Number Tm1638Text over PinCalls: uno pico esp32s3-devkitc nrf52840-supermini
// rows: Ht16k33Digits over I2cWrite: uno pico esp32s3-devkitc nrf52840-supermini
// rows: Ht16k33Matrix over I2cWriteAndRead: uno pico esp32s3-devkitc nrf52840-supermini
// rows: Apa102 over SpiWrite: uno pico esp32s3-devkitc nrf52840-supermini
// held: Tm1638Number uno: | `Clear`, `Number`, `Leds(Buttons())` ... | #
// held: Tm1638Number pico: | `Clear`, `Number`, `Leds(Buttons())` ... | ... | #
//
// The LED boards: the LED&KEY board (TM1638), the HT16K33 backpacks, a strip of 8 APA102 LEDs.

#if Tm1638Number || Tm1638Text
var board = new Tm1638(stb: Board.A, clk: Board.B, dio: Board.C);
board.Clear();
board.Number(Values.Number);
board.Leds(board.Buttons());
#if Tm1638Text
board.Text("HELLO");
board.Led(3, true);
board.Brightness(4);
#endif
#elif PinCalls
// STB and CLK driven, DIO low, let go and read, with the wait between them
Pin.Output(Board.A);
Pin.Write(Board.A, true);
Pin.Output(Board.B);
Pin.Low(Board.C);
Timing.DelayMicroseconds(2);
Pin.Release(Board.C);
Pin.Write(Board.B, Pin.Read(Board.C));
#elif Apa102 || SpiWrite
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: -1, frequency: 4_000_000, mode: 0);
Span<byte> leds = stackalloc byte[8 * 4];
#if Apa102
var strip = new Apa102(Board.SpiBus, leds);
strip.Current = 4;
strip.Set(Values.Number & 7, 255, 128, 0);
strip.Show();
#else
Spi.WriteByte(Board.SpiBus, (byte)Values.Number);
Spi.Write(Board.SpiBus, leds);
#endif
#else
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 400_000);
#if Ht16k33Digits
var digits = new Ht16k33(Board.I2cBus);
var ok = digits.Open() && digits.Number(Values.Number) && digits.Time(12, Values.Number) && digits.Brightness(4);
#elif Ht16k33Matrix
var matrix = new Ht16k33(Board.I2cBus);
Bytes8 keys = default;
var ok = matrix.Open() && matrix.Show(60, 66, 165, 129, 165, 153, 66, 60) && matrix.Keys(keys[..Ht16k33.KeyBytes]) &&
    Ht16k33.Pressed(keys, 0, 1) && matrix.On(true);
#elif I2cWrite
Span<byte> bytes = stackalloc byte[17];
var ok = I2c.Write(Board.I2cBus, 112, bytes);
#elif I2cWriteAndRead
Span<byte> bytes = stackalloc byte[17];
var ok = I2c.Write(Board.I2cBus, 112, bytes) && I2c.ReadRegisters(Board.I2cBus, 112, 64, bytes[..6]);
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
#endif

/// <summary>A number the compiler cannot work out before the program runs.</summary>
static class Values
{
    static volatile int number = 42;
    public static int Number => number;
}
