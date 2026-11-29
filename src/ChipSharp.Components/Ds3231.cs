using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DS3231 real-time clock on an I2C bus, at address 0x68: the DS1307's more exact sibling (its crystal inside, which
/// its own thermometer keeps within 2 ppm, about a minute a year, from 0 to 40 C), which runs on 3.3 V as on 5 V and
/// has a battery of its own, so the date and time it keeps go on while the board has no power; with two alarms and that
/// thermometer.
/// <see cref="I2c.Open"/> the bus, then <see cref="Open"/> the clock, as <see cref="Ds1307"/>:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
/// if (Ds3231.Open(1) &amp;&amp; !Ds3231.LostPower)
/// {
///     Clock.Start(Ds3231.Read());             // DateTime.Now counts from the DS3231's time
/// }
/// int quarters = Ds3231.CelsiusQuarters;      // 0x19, 0x40: 101 quarters, 25.25 C
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it keeps, as its datasheet (Maxim, now Analog Devices, DS3231 19-5170) lays it out: the DS1307's seven time
/// registers from 0x00, in BCD (seconds, minutes, hours in 24- or 12-hour form, day of the week 1 to 7, day of the month,
/// month, year 00 to 99), but with no clock-halt bit (it runs whenever it has power) and the Century bit in bit 7 of
/// the month, which it sets when the year goes from 99 to 00; alarm 1 at 0x07 to 0x0A and alarm 2 at 0x0B to 0x0D,
/// the control register (0x0E), the status register (0x0F: OSF, bit 7, says its oscillator has stopped since it was
/// last cleared: the power and the battery were both lost, or the chip is new, and the time is not to be trusted; A1F,
/// bit 0, alarm 1 has fired), the aging offset (0x10) and the temperature (0x11 whole degrees, signed, and 0x12's bits
/// 7 and 6 the quarters: a 10-bit two's complement in quarters of a degree, measured every 64 seconds).
/// </para>
/// <para>
/// A read takes the seven registers in one transfer, which the DS3231 copies at its start, so a time read is never half
/// of one second and half of the next; it counts whole seconds. <see cref="Write"/> sets the time in 24-hour form and
/// then clears OSF, as Adafruit's RTClib does. The years: 2000 to 2099, and 2100 to 2199 with the Century bit (the
/// chip counts 2100 as a leap year, which it is not). <see cref="Alarm"/> sets alarm 1 once a day at a time (A1M4 set,
/// A1M1 to A1M3 clear: the hours, minutes and seconds match), its interrupt on (INTCN and A1IE: the INT/SQW pin goes
/// low when it fires, open drain, for <see cref="Pin.WatchFalling"/>), and <see cref="AlarmFired"/> reads and clears
/// A1F, which lets INT/SQW go high again.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false), or when
/// the clock does not answer, <see cref="Read"/> gives <c>default(DateTime)</c> (1 January 0001), as it does for
/// registers that hold no date, <see cref="Write"/>, <see cref="Alarm"/> and <see cref="AlarmFired"/> false,
/// <see cref="LostPower"/> true and <see cref="CelsiusQuarters"/> <see cref="int.MinValue"/>. One clock at a time: the
/// last <see cref="Open"/> chooses it. A transfer takes about 1 ms at 100 kHz, 0.3 ms at 400 kHz (the DS3231 takes
/// both). It shares 0x68 with the DS1307 and the MPU-6050 (AD0 low): two of them need two buses. The common "ZS-042"
/// module adds an AT24C32 EEPROM at 0x57 (<see cref="At24c"/>) and a resistor and diode that charge the battery,
/// wrong for a CR2032: take the resistor off, or use an LIR2032.
/// </para>
/// <para>
/// How it is proven: on .NET, <see cref="ToRegisters"/>, <see cref="FromRegisters"/>, <see cref="AlarmRegisters"/> and
/// <see cref="Quarters"/> (BCD, the 12-hour form, the Century bit, the alarm's mask bits, the temperature of 0x19, 0x40
/// and 0xF5, 0xC0) against the datasheet; built for the Pico, the Uno, the CH32V003 and the ESP32-C5 within its size;
/// and its time run end to end on the simulators' DS1307 (the same seven registers at 0x00) on the Pico, the Uno and
/// the ESP32-C5: <see cref="Read"/> gives the time the model keeps, <see cref="Write"/> sets it. That model's 0x0E to
/// 0x12 are RAM, so there <see cref="LostPower"/> reads false and the temperature 0: those, the alarm and the status
/// bits are proven on .NET and by the bytes on the bus.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.WriteRead"/> and <see cref="I2c.Write"/>: ChipSharp compiles what a program calls of
/// it with the program. <see cref="ToRegisters"/>, <see cref="FromRegisters"/>, <see cref="AlarmRegisters"/> and
/// <see cref="Quarters"/> run on .NET too; on .NET <see cref="Open"/> reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public static class Ds3231
{
    /// <summary>The DS3231's address, which it cannot change.</summary>
    public const int Address = 0x68;

    private const int Alarm1 = 0x07;           // alarm 1's seconds, minutes, hours, day or date
    private const int Control = 0x0E;
    private const int Status = 0x0F;
    private const int Temperature = 0x11;      // whole degrees, then 0x12's quarters

    private const int TwelveHours = 0x40;      // in the hours register: 12-hour form
    private const int Afternoon = 0x20;        // in 12-hour form: PM
    private const int Century = 0x80;          // in the month register: the years 2100 to 2199
    private const int Mask = 0x80;             // in an alarm register: this one need not match (A1Mn)

    private const int InterruptControl = 0x04; // INTCN: INT/SQW is the alarms' interrupt, not a square wave
    private const int Alarm1Interrupt = 0x01;  // A1IE
    private const int OscillatorStopped = 0x80;  // OSF
    private const int Alarm1Fired = 0x01;      // A1F

    private static int _bus = -1;              // -1 until Open
    private static int _address;

    /// <summary>
    /// Chooses the DS3231 at <paramref name="address"/> (0x68) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// has set up. True when it answers; false when nothing answers, and then the other members do nothing.
    /// </summary>
    public static bool Open(int bus, int address = Address)
    {
        _bus = -1;
        Span<byte> register = stackalloc byte[1];
        if (!I2c.Write(bus, address, register))
        {
            return false;
        }

        _bus = bus;
        _address = address;
        return true;
    }

    /// <summary>
    /// The date and time the clock keeps, Kind Unspecified, to the second; <c>default(DateTime)</c> when it does not
    /// answer, before <see cref="Open"/>, or when its registers hold no date.
    /// </summary>
    public static DateTime Read()
    {
        Span<byte> time = stackalloc byte[7];
        return ReadRegisters(0x00, time) ? FromRegisters(time) : default;
    }

    /// <summary>
    /// Sets the clock to <paramref name="time"/> (its fraction of a second dropped; a year outside 2000 to 2199 kept as
    /// its last two digits) and clears OSF, so that <see cref="LostPower"/> says false. True when the clock took both.
    /// </summary>
    public static bool Write(DateTime time)
    {
        if (_bus < 0)
        {
            return false;
        }

        Span<byte> registers = stackalloc byte[8];
        registers[0] = 0x00;                   // from register 0 on
        ToRegisters(time, registers[1..]);
        if (!I2c.Write(_bus, _address, registers))
        {
            return false;
        }

        // OSF and A1F clear when 0 is written, and stay as they are when 1 is: OSF 0, the alarms' flags as they are
        Span<byte> status = stackalloc byte[2];
        if (!ReadRegisters(Status, status[1..]))
        {
            return false;
        }

        status[0] = Status;
        status[1] &= unchecked((byte)~OscillatorStopped);
        return I2c.Write(_bus, _address, status);
    }

    /// <summary>
    /// True when the clock's oscillator has stopped since its time was last set (OSF): power and battery were both lost,
    /// or the chip is new, and its time is not to be trusted; also when it does not answer. False when it has kept
    /// time.
    /// </summary>
    public static bool LostPower
    {
        get
        {
            Span<byte> status = stackalloc byte[1];
            return !ReadRegisters(Status, status) || (status[0] & OscillatorStopped) != 0;
        }
    }

    /// <summary>
    /// The chip's temperature in quarters of a degree Celsius (101 for 25.25 C, -41 for -10.25 C), measured every 64
    /// seconds; <see cref="int.MinValue"/> when it does not answer.
    /// </summary>
    public static int CelsiusQuarters
    {
        get
        {
            Span<byte> temperature = stackalloc byte[2];
            return ReadRegisters(Temperature, temperature) ? Quarters(temperature[0], temperature[1]) : int.MinValue;
        }
    }

    /// <summary>
    /// The chip's temperature in degrees Celsius, to a quarter of a degree (25.25), measured every 64 seconds;
    /// <see cref="double.NaN"/> when it does not answer.
    /// </summary>
    public static double Celsius
    {
        get
        {
            var quarters = CelsiusQuarters;
            return quarters == int.MinValue ? double.NaN : quarters / 4.0;
        }
    }

    /// <summary>
    /// Sets alarm 1 to fire once a day at <paramref name="hour"/>:<paramref name="minute"/>:<paramref name="second"/>
    /// (24-hour), turns its interrupt on (INT/SQW low when it fires) and clears its flag. True when the clock took it;
    /// false for a time outside a day, before <see cref="Open"/>, or when it does not answer.
    /// </summary>
    public static bool Alarm(int hour, int minute, int second)
    {
        if (_bus < 0 || (uint)hour > 23 || (uint)minute > 59 || (uint)second > 59)
        {
            return false;
        }

        Span<byte> alarm = stackalloc byte[5];
        alarm[0] = Alarm1;
        AlarmRegisters(hour, minute, second, alarm[1..]);
        Span<byte> control = stackalloc byte[2];
        if (!I2c.Write(_bus, _address, alarm) || !ReadRegisters(Control, control[1..]))
        {
            return false;
        }

        control[0] = Control;
        control[1] |= InterruptControl | Alarm1Interrupt;
        return I2c.Write(_bus, _address, control) && ClearAlarm();
    }

    /// <summary>
    /// True once alarm 1 has fired since the last call (A1F), which it clears, so that INT/SQW goes high again; false
    /// when it has not, before <see cref="Open"/>, or when the clock does not answer.
    /// </summary>
    public static bool AlarmFired()
    {
        Span<byte> status = stackalloc byte[1];
        return ReadRegisters(Status, status) && (status[0] & Alarm1Fired) != 0 && ClearAlarm();
    }

    /// <summary>
    /// The seven time registers for <paramref name="time"/>, into <paramref name="registers"/>[0] to [6] as the DS3231
    /// keeps them from 0x00: seconds, minutes, hours (24-hour form), day of the week (1 for Sunday to 7), day of the
    /// month, month (with the Century bit for 2100 to 2199) and year, each in BCD; a year outside 2000 to 2199 as its
    /// last two digits.
    /// </summary>
    public static void ToRegisters(DateTime time, Span<byte> registers)
    {
        registers[0] = ToBcd(time.Second);
        registers[1] = ToBcd(time.Minute);
        registers[2] = ToBcd(time.Hour);
        registers[3] = (byte)((int)time.DayOfWeek + 1);
        registers[4] = ToBcd(time.Day);
        registers[5] = (byte)(ToBcd(time.Month) | (time.Year is >= 2100 and <= 2199 ? Century : 0));
        registers[6] = ToBcd(time.Year % 100);
    }

    /// <summary>
    /// The date and time in the seven time registers <paramref name="registers"/> (as the DS3231 keeps them from 0x00;
    /// the hours in 24- or 12-hour form, the Century bit for 2100 to 2199), Kind Unspecified;
    /// <c>default(DateTime)</c> when they hold no date. The day of the week is not read: the date gives it.
    /// </summary>
    public static DateTime FromRegisters(ReadOnlySpan<byte> registers)
    {
        int second = Bcd(registers[0] & 0x7F);
        int minute = Bcd(registers[1] & 0x7F);
        int hour;
        if ((registers[2] & TwelveHours) != 0)
        {
            // 12-hour form: 12 AM is 0, 12 PM is 12
            hour = Bcd(registers[2] & 0x1F) % 12 + ((registers[2] & Afternoon) != 0 ? 12 : 0);
        }
        else
        {
            hour = Bcd(registers[2] & 0x3F);
        }

        int day = Bcd(registers[4] & 0x3F);
        int month = Bcd(registers[5] & 0x1F);
        int year = ((registers[5] & Century) != 0 ? 2100 : 2000) + Bcd(registers[6]);
        if (second > 59 || minute > 59 || hour > 23 || month < 1 || month > 12 || day < 1
            || day > DateTime.DaysInMonth(year, month))
        {
            return default;
        }

        return new DateTime(year, month, day, hour, minute, second);
    }

    /// <summary>
    /// Alarm 1's four registers (0x07 to 0x0A) for "once a day at <paramref name="hour"/>:<paramref name="minute"/>:
    /// <paramref name="second"/>", into <paramref name="registers"/>[0] to [3]: the seconds, minutes and hours in BCD
    /// with their mask bits (A1M1 to A1M3, bit 7) clear, and the day register 0x80 (A1M4 set: any day).
    /// </summary>
    public static void AlarmRegisters(int hour, int minute, int second, Span<byte> registers)
    {
        registers[0] = ToBcd(second);
        registers[1] = ToBcd(minute);
        registers[2] = ToBcd(hour);
        registers[3] = Mask;
    }

    /// <summary>
    /// The temperature in quarters of a degree from its two registers: <paramref name="whole"/> (0x11, signed degrees)
    /// and <paramref name="fraction"/> (0x12, the quarters in bits 7 and 6): 0x19, 0x40 is 101 (25.25 C), 0xF5, 0xC0 is
    /// -41 (-10.25 C).
    /// </summary>
    public static int Quarters(byte whole, byte fraction) => (sbyte)whole * 4 + (fraction >> 6);

    /// <summary>Writes 0 to A1F, with OSF and A2F as they are; false when the clock does not answer.</summary>
    private static bool ClearAlarm()
    {
        Span<byte> status = stackalloc byte[2];
        if (!ReadRegisters(Status, status[1..]))
        {
            return false;
        }

        status[0] = Status;
        status[1] &= unchecked((byte)~Alarm1Fired);
        return I2c.Write(_bus, _address, status);
    }

    /// <summary>
    /// The registers from <paramref name="first"/> on, as many as <paramref name="registers"/> holds; false before
    /// <see cref="Open"/> or when the clock does not answer.
    /// </summary>
    private static bool ReadRegisters(int first, Span<byte> registers)
    {
        if (_bus < 0)
        {
            return false;
        }

        Span<byte> pointer = stackalloc byte[1];
        pointer[0] = (byte)first;
        return I2c.WriteRead(_bus, _address, pointer, registers);
    }

    private static int Bcd(int value) => (value >> 4) * 10 + (value & 0x0F);

    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));
}
