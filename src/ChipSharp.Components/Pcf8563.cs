using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An NXP PCF8563 real-time clock (and its clones, the BM8563 and HYM8563) on an I2C bus, at address 0x51, its only one:
/// a clock chip with a battery or supercapacitor of its own, running on 1.0 to 5.5 V, so the date and time it keeps go on
/// while the board has no power. <see cref="I2c.Open"/> the bus, then <see cref="Open"/> the clock, as
/// <see cref="Ds1307"/> and <see cref="Ds3231"/>:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// if (Pcf8563.Open(0) &amp;&amp; !Pcf8563.LostPower)
/// {
///     Clock.Start(Pcf8563.Read());                // DateTime.Now counts from the PCF8563's time
/// }
/// else
/// {
///     Pcf8563.Write(new DateTime(2026, 12, 22, 18, 0, 0));   // set it; LostPower is false from now on
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it keeps, as NXP's datasheet ("PCF8563, Real-time clock/calendar", Rev. 11.1) lays it out in its "Functional
/// description" and register overview: Control_status_1 at 0x00 (STOP, bit 5: the clock stopped), Control_status_2 at
/// 0x01 (AF, bit 3: the alarm has fired; AIE, bit 1: the alarm drives INT low); seven time registers from 0x02, each in
/// BCD: VL_seconds (bit 7, VL: the supply fell too low, and the time is not to be trusted), minutes, hours (24-hour),
/// days, weekdays (0 to 6), Century_months (bit 7, C: the century after) and years (00 to 99); the alarm at 0x09 to
/// 0x0C (minute, hour, day, weekday, each with AE in bit 7: 0 to compare it); CLKOUT_control at 0x0D (FE, bit 7: the
/// CLKOUT pin's square wave on; FD, bits 1:0: 32768, 1024, 32 or 1 Hz). A read takes the seven time registers in one
/// transfer, which the chip holds still while it lasts (the datasheet's section 8.5, "Setting and reading the time"),
/// so a time read is never half of one second and half of the next.
/// </para>
/// <para>
/// <see cref="Write"/> clears STOP, then sets the seven registers, VL 0, the weekday 0 for Sunday to 6 for Saturday. The
/// years: 2000 to 2099, and 2100 to 2199 with C (as the <see cref="Ds3231"/>'s Century bit; the datasheet leaves C's
/// meaning to the program, and the chip counts 2100 as a leap year, which it is not). <see cref="Alarm"/> sets the alarm
/// once a day at an hour and a minute (the day and the weekday not compared) and turns AIE on, so INT (open drain) goes
/// low when it fires; <see cref="AlarmFired"/> reads and clears AF. <see cref="ClockOut"/> sets CLKOUT, which runs at
/// 32768 Hz from power-on and costs current: <see cref="Pcf8563ClockOut.Off"/> unless it is wanted.
/// </para>
/// <para>
/// Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that said false), or when
/// the clock does not answer, <see cref="Read"/> gives <c>default(DateTime)</c> (1 January 0001), as it does for
/// registers that hold no date, <see cref="Write"/>, <see cref="Alarm"/>, <see cref="AlarmFired"/> and
/// <see cref="ClockOut"/> false, and <see cref="LostPower"/> true. One clock at a time: the last <see cref="Open"/>
/// chooses it. The registers and the date go into each other as the <see cref="Ds3231"/>'s (its date arithmetic, without
/// DateTime's checks of a date and their messages).
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.WriteRead"/> and <see cref="I2c.Write"/>. <see cref="ToRegisters"/> and
/// <see cref="FromRegisters"/> run on .NET too.
/// </para>
/// </remarks>
public static class Pcf8563
{
    /// <summary>The PCF8563's address, which it cannot change.</summary>
    public const int Address = 0x51;

    // the registers (the datasheet's register overview)
    private const int ControlStatus1 = 0x00;
    private const int ControlStatus2 = 0x01;
    private const int Seconds = 0x02;          // the seven time registers from here
    private const int MinuteAlarm = 0x09;      // then hour, day and weekday alarms
    private const int ClockOutControl = 0x0D;

    private const int LowVoltage = 0x80;       // VL_seconds' VL
    private const int Century = 0x80;          // Century_months' C
    private const int AlarmOff = 0x80;         // an alarm register's AE: not compared
    private const int AlarmFlag = 0x08;        // Control_status_2's AF
    private const int TimerFlag = 0x04;        // Control_status_2's TF
    private const int AlarmInterrupt = 0x02;   // Control_status_2's AIE

    private static int _bus = -1;              // -1 until Open
    private static int _address;

    /// <summary>
    /// Chooses the PCF8563 at <paramref name="address"/> (0x51) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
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
        return ReadRegisters(Seconds, time) ? FromRegisters(time) : default;
    }

    /// <summary>
    /// Starts the clock (STOP 0) and sets it to <paramref name="time"/> (its fraction of a second dropped; a year outside
    /// 2000 to 2199 kept as its last two digits), VL 0, so that <see cref="LostPower"/> says false. True when the clock
    /// took both.
    /// </summary>
    public static bool Write(DateTime time)
    {
        if (_bus < 0)
        {
            return false;
        }

        Span<byte> registers = stackalloc byte[8];
        registers[0] = ControlStatus1;
        registers[1] = 0;                      // STOP 0, TEST1 0, TESTC 0
        if (!I2c.Write(_bus, _address, registers[..2]))
        {
            return false;
        }

        registers[0] = Seconds;
        ToRegisters(time, registers[1..]);
        return I2c.Write(_bus, _address, registers);
    }

    /// <summary>
    /// True when the clock's supply fell too low since its time was last set (VL): the battery ran out or the chip is
    /// new, and its time is not to be trusted; also when it does not answer. False when it has kept time.
    /// </summary>
    public static bool LostPower
    {
        get
        {
            Span<byte> seconds = stackalloc byte[1];
            return !ReadRegisters(Seconds, seconds) || (seconds[0] & LowVoltage) != 0;
        }
    }

    /// <summary>
    /// Sets the alarm to fire once a day at <paramref name="hour"/>:<paramref name="minute"/> (24-hour; the PCF8563's
    /// alarm has no seconds), turns its interrupt on (INT low when it fires) and clears its flag. True when the clock took
    /// it; false for a time outside a day, before <see cref="Open"/>, or when it does not answer.
    /// </summary>
    public static bool Alarm(int hour, int minute)
    {
        if (_bus < 0 || (uint)hour > 23 || (uint)minute > 59)
        {
            return false;
        }

        Span<byte> alarm = stackalloc byte[5];
        alarm[0] = MinuteAlarm;
        AlarmRegisters(hour, minute, alarm[1..]);
        Span<byte> status = stackalloc byte[2];
        if (!I2c.Write(_bus, _address, alarm) || !ReadRegisters(ControlStatus2, status[1..]))
        {
            return false;
        }

        // AF 0 clears it; TF written 1 stays as it is (the datasheet: a flag is only cleared by a 0)
        status[0] = ControlStatus2;
        status[1] = (byte)((status[1] & 0x1F & ~AlarmFlag) | AlarmInterrupt | TimerFlag);
        return I2c.Write(_bus, _address, status);
    }

    /// <summary>
    /// True once the alarm has fired since the last call (AF), which it clears, so that INT goes high again; false when
    /// it has not, before <see cref="Open"/>, or when the clock does not answer.
    /// </summary>
    public static bool AlarmFired()
    {
        Span<byte> status = stackalloc byte[2];
        if (!ReadRegisters(ControlStatus2, status[1..]) || (status[1] & AlarmFlag) == 0)
        {
            return false;
        }

        status[0] = ControlStatus2;
        status[1] = (byte)((status[1] & 0x1F & ~AlarmFlag) | TimerFlag);
        return I2c.Write(_bus, _address, status);
    }

    /// <summary>
    /// Sets the CLKOUT pin's square wave to <paramref name="frequency"/>, or off. True when the clock took it; false before
    /// <see cref="Open"/> or when it does not answer.
    /// </summary>
    public static bool ClockOut(Pcf8563ClockOut frequency)
    {
        if (_bus < 0)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = ClockOutControl;
        bytes[1] = (byte)frequency;
        return I2c.Write(_bus, _address, bytes);
    }

    /// <summary>
    /// The seven time registers for <paramref name="time"/>, into <paramref name="registers"/>[0] to [6] as the PCF8563
    /// keeps them from 0x02: seconds (VL 0), minutes, hours (24-hour), day of the month, weekday (0 for Sunday to 6),
    /// month (with C for 2100 to 2199) and year, each in BCD; a year outside 2000 to 2199 as its last two digits.
    /// </summary>
    public static void ToRegisters(DateTime time, Span<byte> registers)
    {
        // the DS3231's layout: seconds, minutes, hours, weekday 1 to 7, day, month with the century, year
        Ds3231.ToRegisters(time, registers);
        var weekday = registers[3];
        registers[3] = registers[4];
        registers[4] = (byte)(weekday - 1);
    }

    /// <summary>
    /// The date and time in the seven time registers <paramref name="registers"/> (as the PCF8563 keeps them from 0x02;
    /// C for 2100 to 2199; VL ignored), Kind Unspecified; <c>default(DateTime)</c> when they hold no date. The weekday is
    /// not read: the date gives it.
    /// </summary>
    public static DateTime FromRegisters(ReadOnlySpan<byte> registers)
    {
        int second = Bcd(registers[0] & 0x7F);
        int minute = Bcd(registers[1] & 0x7F);
        int hour = Bcd(registers[2] & 0x3F);
        int day = Bcd(registers[3] & 0x3F);
        int month = Bcd(registers[5] & 0x1F);
        int years = ((registers[5] & Century) != 0 ? 100 : 0) + Bcd(registers[6]);
        return second > 59 || minute > 59 || hour > 23 ? default : Ds3231.Time(years, month, day, hour * 3600 + minute * 60 + second);
    }

    /// <summary>
    /// The alarm's four registers (0x09 to 0x0C) for "once a day at <paramref name="hour"/>:<paramref name="minute"/>",
    /// into <paramref name="registers"/>[0] to [3]: the minute and the hour in BCD with AE clear (compared), the day and
    /// the weekday 0x80 (AE set: not compared).
    /// </summary>
    public static void AlarmRegisters(int hour, int minute, Span<byte> registers)
    {
        registers[0] = Ds3231.Bcd2((byte)minute);
        registers[1] = Ds3231.Bcd2((byte)hour);
        registers[2] = AlarmOff;
        registers[3] = AlarmOff;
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
}

/// <summary>
/// What the PCF8563's CLKOUT pin gives (NXP's datasheet, CLKOUT_control: FE and FD); each value is the register's byte.
/// </summary>
public enum Pcf8563ClockOut
{
    /// <summary>Nothing: the pin is high impedance (the least current).</summary>
    Off = 0x00,

    /// <summary>32768 Hz, as at power-on.</summary>
    Hz32768 = 0x80,

    /// <summary>1024 Hz.</summary>
    Hz1024 = 0x81,

    /// <summary>32 Hz.</summary>
    Hz32 = 0x82,

    /// <summary>1 Hz.</summary>
    Hz1 = 0x83,
}
