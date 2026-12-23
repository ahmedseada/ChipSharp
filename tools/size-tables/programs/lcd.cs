// page: docs/components/lcd.md
// counts: flash
// rows: Lcd over I2cWrite: pico uno
// rows: LcdPins: uno pico nrf52840-supermini ch32v003-evt stm8s103-board esp32s3-devkitc
// rows: Blink: uno pico
// held: Lcd pico: It costs about # KB of flash and 8 bytes of RAM on the Pico
// held: Lcd uno: of RAM on the Pico, # KB and 50 bytes on the Uno
//
// The HD44780 display: on an I2C backpack; on six pins, a 20x4 with two lines, a text and a number; and a blink beside it.

#if Lcd
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
Lcd.Open(Board.I2cBus);
Lcd.Line(0, "Hello, ChipSharp");
Lcd.Write(0, 1, "count");
for (var count = 0; ; count++)
{
    Lcd.Write(6, 1, count);
    Timing.DelayMilliseconds(1000);
}
#elif I2cWrite
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
Span<byte> bytes = stackalloc byte[5];
for (var count = 0; ; count++)
{
    bytes[0] = (byte)count;
    I2c.Write(Board.I2cBus, 39, bytes);
    Timing.DelayMicroseconds(50);
    Timing.DelayMilliseconds(1000);
}
#elif LcdPins
var lcd = new LcdPins(rs: Board.A, enable: Board.B, d4: Board.C, d5: Board.D, d6: Board.E, d7: Board.F);
lcd.Open(columns: 20, rows: 4);
lcd.Line(0, "Hello, ChipSharp");
lcd.Write(0, 1, "count");
lcd.Line(3, "row three");
for (var count = 0; ; count++)
{
    lcd.Write(6, 1, count);
    Timing.DelayMilliseconds(1000);
}
#elif Blink
Pin.Output(Board.A);
for (var count = 0; ; count++)
{
    Pin.Write(Board.A, (count & 1) != 0);
    Timing.DelayMilliseconds(1000);
}
#endif
