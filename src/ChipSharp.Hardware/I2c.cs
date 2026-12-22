namespace ChipSharp.Hardware;

/// <summary>
/// The chip's I2C buses: two wires, SDA (data) and SCL (clock), that the chip shares with sensors, clocks, memories and
/// port expanders, each at its own 7-bit address. The chip leads every transfer and the device at the address answers.
/// <see cref="Open"/> a bus before using it. On the Raspberry Pi Pico there are two, bus 0 and bus 1 (I2C0 and I2C1),
/// each on pins of its own: SDA on GPIO 0, 4, 8, 12, 16, 20, 24 or 28 and SCL on GPIO 1, 5, 9, ..., 29 for bus 0;
/// SDA on GPIO 2, 6, 10, ..., 26 and SCL on GPIO 3, 7, 11, ..., 27 for bus 1. On the Arduino Uno there is one, bus 0 (the
/// ATmega328P's TWI), with SDA on A4 (pin 18) and SCL on A5 (pin 19).
/// </summary>
/// <remarks>
/// <para>
/// A transfer says whether it worked: true when the device answered its address and took every byte, false when no
/// device answered (nothing at that address, or it is not wired), when the device refused a byte, or when the bus did
/// not move for a while (a device holding the clock low): a transfer never waits for ever. Nothing allocates; the
/// bytes come from and go to spans, e.g. of <c>stackalloc</c>.
/// </para>
/// <para>
/// A bus, a pin, a frequency or an address the chip does not have is a mistake in the program: <c>chipsharp check</c>
/// names it when the value is a constant, and on the chip the program stops with a message that says what is wrong.
/// </para>
/// <para>
/// These methods run on a chip whose target has I2C (<c>"i2c": true</c> among its capabilities), in a program built
/// with ChipSharp. On .NET itself they throw <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class I2c
{
    /// <summary>
    /// Sets up <paramref name="bus"/> on the pins <paramref name="sda"/> and <paramref name="scl"/> (with the chip's
    /// pull-ups on; a long bus or a fast one needs resistors of its own, e.g. 4.7 kΩ to 3.3 V), with its clock at
    /// <paramref name="frequency"/> hertz: 100_000 (standard mode), 400_000 (fast mode) or up to 1_000_000 (fast mode
    /// plus); from 2_000. The Uno makes 490 to 400_000, the nearest it can at or below the frequency (100_000 and 400_000
    /// exactly). Call it again to change the frequency.
    /// </summary>
    public static void Open(int bus, int sda, int scl, int frequency) => throw ChipOnly.Method("I2c.Open");

    /// <summary>
    /// Sends <paramref name="data"/> to the device at <paramref name="address"/> (0 to 127), from a start to a stop.
    /// True when the device answered and took every byte. An empty span sends nothing, and says false. The bytes may
    /// be given one by one, <c>I2c.Write(bus, address, register, value)</c>: C# keeps them on the stack, with no heap.
    /// </summary>
    public static bool Write(int bus, int address, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("I2c.Write");

    /// <summary>
    /// Reads as many bytes as <paramref name="data"/> holds from the device at <paramref name="address"/> (0 to 127).
    /// True when the device answered; then every byte of <paramref name="data"/> is the device's. An empty span reads
    /// nothing, and says false.
    /// </summary>
    public static bool Read(int bus, int address, Span<byte> data) => throw ChipOnly.Method("I2c.Read");

    /// <summary>
    /// Sends <paramref name="write"/> to the device at <paramref name="address"/>, then, with a repeated start and no
    /// stop in between, reads <paramref name="read"/> from it: how most devices give the value of a register (write
    /// the register's number, read its value). True when the device answered both and took every byte.
    /// </summary>
    public static bool WriteRead(int bus, int address, ReadOnlySpan<byte> write, Span<byte> read) =>
        throw ChipOnly.Method("I2c.WriteRead");

    /// <summary>
    /// True when a device answers at <paramref name="address"/>: it reads one byte from it, which most devices allow at
    /// any time.
    /// </summary>
    public static bool Probe(int bus, int address) => throw ChipOnly.Method("I2c.Probe");

    /// <summary>
    /// Looks for devices: <see cref="Probe"/>s every address from 0x08 to 0x77 (the others are reserved), puts each
    /// that answers into <paramref name="addresses"/>, in order, and returns how many it found. It stops when
    /// <paramref name="addresses"/> is full.
    /// </summary>
    public static int Scan(int bus, Span<byte> addresses) => throw ChipOnly.Method("I2c.Scan");

    // ---- values in, values out: no buffer of your own, nothing packed by hand ------------------------------------

    /// <summary>
    /// Reads one byte from the device at <paramref name="address"/>, with no register first (a PCF8574's pins, a
    /// sensor's status): the byte, 0 to 255, or -1 when the device did not answer, as <c>Uart.ReadByte</c> says -1.
    /// </summary>
    public static int ReadByte(int bus, int address) => throw ChipOnly.Method("I2c.ReadByte");

    /// <summary>
    /// Reads the byte of <paramref name="register"/> (its number, 0 to 255) from the device at
    /// <paramref name="address"/>: the register's number, a repeated start, then one byte read. The byte, 0 to 255, or -1
    /// when the device did not answer.
    /// <code>
    /// var id = I2c.ReadByte(0, Mpu6050.Address, register: 117);   // WHO_AM_I: 104, or -1
    /// </code>
    /// </summary>
    public static int ReadByte(int bus, int address, int register) => throw ChipOnly.Method("I2c.ReadByte");

    /// <summary>
    /// Sends the one byte <paramref name="value"/> to the device at <paramref name="address"/>, from a start to a stop
    /// (a PCF8574's pins, a command byte). True when the device answered and took it.
    /// </summary>
    public static bool WriteByte(int bus, int address, byte value) => throw ChipOnly.Method("I2c.WriteByte");

    /// <summary>
    /// Writes <paramref name="value"/> into <paramref name="register"/> (its number, 0 to 255) of the device at
    /// <paramref name="address"/>: one transfer of the register's number, then the byte. True when the device answered
    /// and took both.
    /// <code>
    /// I2c.WriteByte(0, Mpu6050.Address, register: 107, value: 0);   // PWR_MGMT_1: wake it up
    /// </code>
    /// </summary>
    public static bool WriteByte(int bus, int address, int register, byte value) => throw ChipOnly.Method("I2c.WriteByte");

    /// <summary>
    /// Reads as many bytes as <paramref name="data"/> holds from <paramref name="register"/> on, the registers after it
    /// next (a sensor's measurements, a clock's time): the register's number, a repeated start, then the read, as
    /// <see cref="WriteRead"/> does with a one-byte write you need not make. True when the device answered; an empty span
    /// reads nothing, and says false.
    /// </summary>
    public static bool ReadRegisters(int bus, int address, int register, Span<byte> data) =>
        throw ChipOnly.Method("I2c.ReadRegisters");

    /// <summary>
    /// Reads the 16-bit value of <paramref name="register"/>, the most significant byte first (the INA219's, the
    /// ADS1115's, the MPU-6050's): 0 to 65535, or -1 when the device did not answer.
    /// </summary>
    public static int ReadUInt16BigEndian(int bus, int address, int register) =>
        throw ChipOnly.Method("I2c.ReadUInt16BigEndian");

    /// <summary>
    /// Reads the 16-bit value of <paramref name="register"/>, the least significant byte first (the BME280's
    /// calibration words): 0 to 65535, or -1 when the device did not answer.
    /// </summary>
    public static int ReadUInt16LittleEndian(int bus, int address, int register) =>
        throw ChipOnly.Method("I2c.ReadUInt16LittleEndian");

    /// <summary>
    /// Reads the signed 16-bit value of <paramref name="register"/>, the most significant byte first (an MPU-6050's
    /// acceleration): true and the value (-32768 to 32767) when the device answered, else false and 0.
    /// </summary>
    public static bool TryReadInt16BigEndian(int bus, int address, int register, out short value) =>
        throw ChipOnly.Method("I2c.TryReadInt16BigEndian");

    /// <summary>
    /// Reads the signed 16-bit value of <paramref name="register"/>, the least significant byte first: true and the
    /// value (-32768 to 32767) when the device answered, else false and 0.
    /// </summary>
    public static bool TryReadInt16LittleEndian(int bus, int address, int register, out short value) =>
        throw ChipOnly.Method("I2c.TryReadInt16LittleEndian");

    /// <summary>
    /// Writes the low 16 bits of <paramref name="value"/> into <paramref name="register"/>, the most significant byte
    /// first: one transfer of the register's number and two bytes. True when the device answered and took them.
    /// </summary>
    public static bool WriteUInt16BigEndian(int bus, int address, int register, int value) =>
        throw ChipOnly.Method("I2c.WriteUInt16BigEndian");

    /// <summary>
    /// Writes the low 16 bits of <paramref name="value"/> into <paramref name="register"/>, the least significant byte
    /// first: one transfer of the register's number and two bytes. True when the device answered and took them.
    /// </summary>
    public static bool WriteUInt16LittleEndian(int bus, int address, int register, int value) =>
        throw ChipOnly.Method("I2c.WriteUInt16LittleEndian");

    /// <summary>
    /// Reads the 32-bit value of <paramref name="register"/> on, the most significant byte first: true and the value
    /// when the device answered, else false and 0.
    /// </summary>
    public static bool TryReadUInt32BigEndian(int bus, int address, int register, out uint value) =>
        throw ChipOnly.Method("I2c.TryReadUInt32BigEndian");

    /// <summary>
    /// Reads the 32-bit value of <paramref name="register"/> on, the least significant byte first: true and the value
    /// when the device answered, else false and 0.
    /// </summary>
    public static bool TryReadUInt32LittleEndian(int bus, int address, int register, out uint value) =>
        throw ChipOnly.Method("I2c.TryReadUInt32LittleEndian");

    /// <summary>
    /// Writes <paramref name="value"/> into <paramref name="register"/> on, the most significant byte first: one transfer
    /// of the register's number and four bytes. True when the device answered and took them.
    /// </summary>
    public static bool WriteUInt32BigEndian(int bus, int address, int register, uint value) =>
        throw ChipOnly.Method("I2c.WriteUInt32BigEndian");

    /// <summary>
    /// Writes <paramref name="value"/> into <paramref name="register"/> on, the least significant byte first: one
    /// transfer of the register's number and four bytes. True when the device answered and took them.
    /// </summary>
    public static bool WriteUInt32LittleEndian(int bus, int address, int register, uint value) =>
        throw ChipOnly.Method("I2c.WriteUInt32LittleEndian");
}
