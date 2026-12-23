// page: docs/components/seven-segment.md, and displays.md for the 8x8 matrix
// counts: flash
// rows: Digit DigitAll over PinCalls: pico uno
// rows: FourDigits LedMatrix over PinCalls: uno
// held: DigitAll pico: a program only shows digits, about # with every method
// held: DigitAll uno: with every method (370 and # on the Uno;
//
// LEDs on the chip's own pins: a 7-segment digit, four of them and a bare 8x8 matrix, lit in turn.

#if Digit || DigitAll
var display = new SevenSegment(firstPin: Board.A);
#elif FourDigits
var display = new SevenSegmentDigits(firstSegment: Board.A, firstDigit: 10, digits: 4);   // the segments on D2 to D9
#elif LedMatrix
var matrix = new LedMatrix(firstRow: Board.A, firstColumn: 10);                            // rows on D2 to D9, columns on D10 to A3
matrix.Show(Picture.Row("..####.."), Picture.Row(".#....#."), Picture.Row("#.#..#.#"), Picture.Row("#......#"),
    Picture.Row("#.#..#.#"), Picture.Row("#..##..#"), Picture.Row(".#....#."), Picture.Row("..####.."));
#else
Pin.Output(Board.A);
#endif
var count = 0;
for (var ticks = 1; ; ticks++)
{
#if Digit
    display.Show(count);
#elif DigitAll
    display.Show(count);
    display.Show((char)('A' + count));
    display.Write(Segments.B | Segments.C);
    display.Point(true);
    display.Blank();
#elif FourDigits
    display.Refresh();
#elif LedMatrix
    matrix.Refresh();
#else
    Pin.Write(Board.A, count > 5);
#endif
    Timing.DelayMicroseconds(2000);
    if (ticks % 500 == 0)
    {
        count++;
#if FourDigits
        display.Number(count);
#endif
    }
}
