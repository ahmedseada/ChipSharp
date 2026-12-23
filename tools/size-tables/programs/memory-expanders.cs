// page: docs/components/i2c-spi-parts.md
// counts: flash
// rows: At24c At24cAll over ProbeWriteAndRead: uno pico
// rows: Mcp23017 over Registers: uno pico
// rows: Pcf8574 Pcf8574All over WriteAndRead: uno pico stm8s103-board
// held: Mcp23017 uno: every member: # bytes on the Uno,
// held: Mcp23017 pico: bytes on the Uno, # on the Pico. Proven on .NET: each of the 16 pins
//
// The AT24C EEPROM and the I/O expanders on I2C: opened, then the least a program does with one, or every member.

I2c.Open(Board.I2cBus, sda: Board.Sda, scl: Board.Scl, frequency: 100_000);
#if At24c
var memory = new At24c(Board.I2cBus, size: 4096);
var ok = memory.Open() && memory.Write(Values.Number, (byte)Values.Number) && memory.Read(Values.Number) > 5;
#elif At24cAll
var memory = new At24c(Board.I2cBus, size: 4096);
Span<byte> bytes = stackalloc byte[16];
var ok = memory.Open() && memory.Write(Values.Number, (byte)Values.Number) && memory.Read(Values.Number) > 5 &&
    memory.Write(Values.Number, bytes) && memory.Read(Values.Number, bytes) && bytes[0] + memory.Size > 5;
#elif Pcf8574
var port = new Pcf8574(Board.I2cBus);
var ok = port.Open() && port.Write((byte)Values.Number) && port.Read() > 5;
#elif Pcf8574All
var port = new Pcf8574(Board.I2cBus);
var ok = port.Open() && port.Write((byte)Values.Number) && port.Read() > 5 && port.Write(Values.Number & 7, true) &&
    port.Read(Values.Number & 7) && port.Outputs > 5;
#elif Mcp23017
var pins = new Mcp23017(Board.I2cBus);
var ok = pins.Open() && pins.Output(Values.Number & 7) && pins.Input(8 + (Values.Number & 3), pullUp: true) &&
    pins.Write(Values.Number & 7, true) && pins.Read(8 + (Values.Number & 3)) && pins.WritePorts((ushort)Values.Number) &&
    pins.ReadPorts() > 5 && pins.WatchChanges((ushort)Values.Number) && pins.Changed() > 5;
#else
// the bus calls each part makes, by themselves
Span<byte> bytes = stackalloc byte[2];
bytes[0] = (byte)Values.Number;
#if ProbeWriteAndRead
var ok = I2c.Probe(Board.I2cBus, 80) && I2c.Write(Board.I2cBus, 80, bytes) && I2c.WriteRead(Board.I2cBus, 80, bytes, bytes[..1]) && bytes[0] > 5;
Timing.DelayMicroseconds(100);
#elif Registers
var ok = I2c.Write(Board.I2cBus, 32, bytes) && I2c.WriteRead(Board.I2cBus, 32, bytes[..1], bytes) && bytes[0] > 5;
#elif WriteAndRead
var ok = I2c.Write(Board.I2cBus, 32, bytes[..1]) && I2c.Read(Board.I2cBus, 32, bytes[..1]) && bytes[0] > 5;
#endif
#endif
Pin.Output(Board.Led);
Pin.Write(Board.Led, ok);

/// <summary>A number the compiler cannot work out before the program runs.</summary>
static class Values
{
    static volatile int number = 42;
    public static int Number => number;
}
