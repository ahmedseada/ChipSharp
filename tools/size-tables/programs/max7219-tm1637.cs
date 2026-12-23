// page: docs/components/displays.md
// counts: flash
// rows: Max7219Text Max7219Number Max7219Both over SpiWrite: uno pico stm8s103-board
// rows: Tm1637Number Tm1637Clock Tm1637All over PinCalls: uno pico stm8s103-board
// held: Max7219Number uno: | An 8-digit module: ... | #
// held: Max7219Number pico: | An 8-digit module: ... | ... | #
//
// The MAX7219's 4-in-1 matrix and 8-digit module, and the 4-digit TM1637.

#if Max7219Text || Max7219Number || Max7219Both || SpiWrite
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#endif
#if Max7219Text || Max7219Both
var matrix = new Max7219(Board.SpiBus, cs: Board.Cs, count: 4);
matrix.Open();
matrix.Text("Hi!");
#endif
#if Max7219Number || Max7219Both
var digits = new Max7219(Board.SpiBus, cs: Board.Cs);
digits.Open();
digits.Number(Values.Number);
#endif
#if SpiWrite
Pin.Output(Board.Cs);
Pin.Write(Board.Cs, true);
Span<byte> bytes = stackalloc byte[2];
bytes[0] = (byte)Values.Number;
Pin.Write(Board.Cs, false);
Spi.Write(Board.SpiBus, bytes);
Pin.Write(Board.Cs, true);
#endif
#if Tm1637Number || Tm1637Clock || Tm1637All
var display = new Tm1637(clk: Board.A, dio: Board.B);
var ok = display.Number(Values.Number);
#if Tm1637Clock || Tm1637All
ok &= display.Time(Values.Number, 34);
ok &= display.Brightness(Values.Number);
#endif
#if Tm1637All
ok &= display.Show(1, 2, 4, 8);
ok &= display.Number(Values.Number, leadingZeros: true);
ok &= display.Clear();
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
#elif PinCalls
// CLK and DIO open drain: low, let go and read, with the wait between them
Pin.Low(Board.A);
Pin.Low(Board.B);
Timing.DelayMicroseconds(50);
Pin.Release(Board.B);
Pin.Release(Board.A);
var ok = !Pin.Read(Board.B) && Values.Number > 5;
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);
#endif

/// <summary>A number the compiler cannot work out before the program runs.</summary>
static class Values
{
    static volatile int number = 42;
    public static int Number => number;
}
