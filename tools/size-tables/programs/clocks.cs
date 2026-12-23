// page: docs/components/ds1302.md, ds1307.md, and i2c-spi-parts.md for the DS3231
// counts: flash
// rows: Ds1302Clock Ds1307Clock: uno
// rows: Ds1307 Ds1307All Ds3231 Ds3231All Ds3231NoDate over I2cCalls: uno pico
// rows: Pcf8563 over PrintingI2cCalls: uno pico
// held: Ds3231All uno: | Every member but `Celsius` ... | #
// held: Ds3231All pico: | Every member but `Celsius` ... | ... | #
//
// The clock chips: opened and read, every member, and a program that starts the chip's own clock from one.

#if Ds1302Clock
if (Ds1302.Open(clk: 14, dat: 15, rst: 16))                    // the Uno's A0, A1, A2
{
    if (!Ds1302.Running) Ds1302.Write(new DateTime(2026, 12, 20, 18, 0, 0));
    Clock.Start(Ds1302.Read());
}
#elif Ds1307Clock
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
if (Ds1307.Open(Board.I2cBus))
{
    if (!Ds1307.Running) Ds1307.Write(new DateTime(2026, 12, 20, 18, 0, 0));
    Clock.Start(Ds1307.Read());
}
#elif Pcf8563
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
Console.WriteLine(Pcf8563.Open(Board.I2cBus) && !Pcf8563.LostPower ? Pcf8563.Read().Second : -1);
Pcf8563.Write(new DateTime(2026, 12, 22, 18, 0, 0));
#elif PrintingI2cCalls
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
Span<byte> bytes = stackalloc byte[2];
bytes[0] = 1;
I2c.Write(Board.I2cBus, 64, bytes);
I2c.WriteRead(Board.I2cBus, 64, bytes[..1], bytes);
I2c.Read(Board.I2cBus, 64, bytes);
Timing.DelayMilliseconds(1);
Console.WriteLine(bytes[0]);
#else
I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#if Ds1307
var ok = Ds1307.Open(Board.I2cBus) && Ds1307.Running && Ds1307.Read().Ticks > Values.Number;
#elif Ds1307All
var ok = Ds1307.Open(Board.I2cBus) && Ds1307.Running && Ds1307.Read().Ticks > Values.Number &&
    Ds1307.Write(Ds1307.Read());
#elif Ds3231
var ok = Ds3231.Open(Board.I2cBus) && !Ds3231.LostPower && Ds3231.Read().Ticks > Values.Number;
#elif Ds3231All
var ok = Ds3231.Open(Board.I2cBus) && !Ds3231.LostPower && Ds3231.Read().Ticks > Values.Number &&
    Ds3231.Write(Ds3231.Read()) && Ds3231.Alarm(Values.Number, 30, 0) &&
    Ds3231.AlarmFired() && Ds3231.CelsiusQuarters > Values.Number;
#elif Ds3231NoDate
var ok = Ds3231.Open(Board.I2cBus) && !Ds3231.LostPower && Ds3231.Alarm(Values.Number, 30, 0) && Ds3231.AlarmFired() &&
    Ds3231.CelsiusQuarters > Values.Number;
#elif I2cCalls
Span<byte> bytes = stackalloc byte[8];
bytes[0] = (byte)Values.Number;
var ok = I2c.Write(Board.I2cBus, 104, bytes) && I2c.WriteRead(Board.I2cBus, 104, bytes[..1], bytes[1..]) && bytes[1] > 5;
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
