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
/// int quarters = Ds3231.CelsiusQuarters;      // 101 quarters, 25.25 C (its registers read 25 and 64)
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
/// How it is proven, for now: on .NET, <see cref="ToRegisters"/>, <see cref="FromRegisters"/>, <see
/// cref="AlarmRegisters"/> and <see cref="Quarters"/> (BCD, the 12-hour form, the Century bit, the alarm's mask bits,
/// the temperature of 0x19, 0x40 and 0xF5, 0xC0) against the datasheet, and the dates both ways against DateTime's own
/// members and checks for every day of 2000 to 2199; and <c>chipsharp check</c> passes it, with no heap, in a program
/// for the Uno (on the PC too). The registers and the ticks go into each other with the driver's own whole-number date
/// arithmetic (<see cref="FromRegisters"/> makes the DateTime from its ticks, <see cref="ToRegisters"/> takes two 64-bit
/// divisions where DateTime's seven members take one each), so a program has none of DateTime's checks of a date and
/// their messages: some 2 KB of the Arduino Uno's flash. Its flash on each chip: the table in
/// docs/components/i2c-spi-parts.md. Runs on each chip, in the simulators and on boards, come later.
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

    private const long TicksPerSecond = 10_000_000;
    private const long TicksPerDay = 864_000_000_000;
    private const int DaysTo2000 = 730_119;    // DateTime's days from 1 January 0001 to 1 January 2000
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
        // from the ticks: the day and the second of the day, each one division of 64 bits (DateTime's Second, Minute,
        // Hour, Day, Month, Year and DayOfWeek are one each)
        var ticks = (ulong)time.Ticks;
        var days = (uint)(ticks / (ulong)TicksPerDay);
        var seconds = (uint)((ticks - days * (ulong)TicksPerDay) / (ulong)TicksPerSecond);
        Date(days, out var year, out var month, out var day);
        registers[0] = Bcd2((byte)(seconds % 60));
        registers[1] = Bcd2((byte)(seconds / 60 % 60));
        registers[2] = Bcd2((byte)(seconds / 3600));
        registers[3] = (byte)((days + 1) % 7 + 1);
        registers[4] = Bcd2((byte)day);
        registers[5] = (byte)(Bcd2((byte)month) | (year is >= 2100 and <= 2199 ? Century : 0));
        registers[6] = Bcd2((byte)(year % 100));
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
        int years = ((registers[5] & Century) != 0 ? 100 : 0) + Bcd(registers[6]);
        return second > 59 || minute > 59 || hour > 23 ? default : Time(years, month, day, hour * 3600 + minute * 60 + second);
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

    /// <summary>
    /// The DateTime of <paramref name="seconds"/> (0 to 86,399) into the day <paramref name="day"/> of
    /// <paramref name="month"/> of the year 2000 + <paramref name="years"/> (0 to 265: up to 2199 from BCD registers,
    /// 2265 from ones that are no BCD), as a clock's registers give it; <c>default</c> for a month or day that is no
    /// date (29 February 2100 too). It works the ticks out itself, so a
    /// program has DateTime's checks of a date (and their messages) only if it makes a DateTime of its own.
    /// </summary>
    internal static DateTime Time(int years, int month, int day, int seconds)
    {
        // 2000 and every fourth year after it leap years, but 2100 and 2200
        var leap = (years & 3) == 0 && years != 100 && years != 200;
        if (month < 1 || month > 12 || day < 1 || day > (month == 2 ? (leap ? 29 : 28) : 30 + ((month + (month >> 3)) & 1)))
        {
            return default;
        }

        // the days from 1 January 0001: to 1 January of the year, to the month's first, to the day
        var days = DaysTo2000 + 365 * years + (years + 3) / 4 - (years > 100 ? 1 : 0) - (years > 200 ? 1 : 0)
            + DaysToMonth[month - 1] + (leap && month > 2 ? 1 : 0) + day - 1;
        return new DateTime((long)days * TicksPerDay + (long)seconds * TicksPerSecond);
    }

    /// <summary>
    /// The year, month and day of DateTime's day <paramref name="days"/> (0 for 1 January 0001): Howard Hinnant's
    /// civil_from_days, from the 1 March before, in whole numbers of 32 bits.
    /// </summary>
    internal static void Date(uint days, out int year, out int month, out int day)
    {
        var z = days + 306;                                     // from 1 March of the year 0
        var era = z / 146_097;                                  // whole 400 years
        var ofEra = z - era * 146_097;                          // 0 to 146,096
        var ofYears = (ofEra - ofEra / 1460 + ofEra / 36_524 - ofEra / 146_096) / 365;  // 0 to 399
        var ofYear = ofEra - (365 * ofYears + ofYears / 4 - ofYears / 100);             // 0 to 365, from 1 March
        var fromMarch = (5 * ofYear + 2) / 153;                 // 0 for March to 11 for February
        day = (int)(ofYear - (153 * fromMarch + 2) / 5) + 1;
        month = (int)(fromMarch < 10 ? fromMarch + 3 : fromMarch - 9);
        year = (int)(ofYears + era * 400) + (month <= 2 ? 1 : 0);
    }

    private static int Bcd(int value) => (value >> 4) * 10 + (value & 0x0F);

    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

    /// <summary><see cref="ToBcd"/> of 0 to 99, in a byte: no 32-bit division.</summary>
    internal static byte Bcd2(byte value) => (byte)(((value / 10) << 4) | (value % 10));

    /// <summary>The days of a year before each month's first, January's to December's, in a year that is no leap year.</summary>
    private static ReadOnlySpan<ushort> DaysToMonth => new ushort[] { 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334 };
}
