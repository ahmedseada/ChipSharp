// page: docs/components/i2c-spi-parts.md
// counts: flash
// rows: Hc595 Hc595All over SpiWrite: uno pico stm8s103-board
// rows: Hc595OnPins over PinCalls: uno pico stm8s103-board
// held: Hc595All uno: | Every member, a chain of 2, over SPI | #
// held: Hc595All pico: | Every member, a chain of 2, over SPI | ... | #
//
// The 74HC595: a byte over SPI; every member with a chain of two; and on three pins.

#if Hc595 || Hc595All || SpiWrite
Spi.Open(Board.SpiBus, sck: Board.Sck, tx: Board.Mosi, rx: Board.Miso, frequency: 1_000_000, mode: 0);
#endif
#if Hc595
var leds = new Hc595(Board.SpiBus, latch: Board.Cs);
leds.Write((byte)Values.Number);
#elif Hc595All
var leds = new Hc595(Board.SpiBus, latch: Board.Cs, count: 2);
leds.Write((byte)Values.Number);
leds.Write(1, (byte)Values.Number);
leds.Write(Values.Number, true);
Pin.Output(Board.Led);
Pin.Write(Board.Led, leds.Outputs > 5);
#elif SpiWrite
Pin.Output(Board.Cs);
Span<byte> bytes = stackalloc byte[1];
bytes[0] = (byte)Values.Number;
Pin.Write(Board.Cs, false);
Spi.Write(Board.SpiBus, bytes);
Pin.Write(Board.Cs, true);
#elif Hc595OnPins
var leds = Hc595.Pins(data: Board.A, clock: Board.B, latch: Board.C);
leds.Write((byte)Values.Number);
leds.Write(Values.Number & 7, true);
Pin.Output(Board.Led);
Pin.Write(Board.Led, leds.Outputs > 5);
#elif PinCalls
Pin.Output(Board.A);
Pin.Output(Board.B);
Pin.Output(Board.C);
Pin.Write(Board.A, Values.Number > 5);
Pin.Write(Board.B, true);
Pin.Write(Board.C, true);
Pin.Output(Board.Led);
Pin.Write(Board.Led, Values.Number > 6);
#endif

/// <summary>A number the compiler cannot work out before the program runs.</summary>
static class Values
{
    static volatile int number = 42;
    public static int Number => number;
}
