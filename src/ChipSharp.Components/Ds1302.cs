using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DS1302 real-time clock on three pins of the chip (the module's CLK, DAT and RST): a clock chip with a battery of
/// its own (a CR2032 on the common modules), so the date and time it keeps go on while the board has no power, and 31
/// bytes of RAM the battery keeps too. Its 3-wire bus is neither SPI nor I2C: the driver makes it with
/// <see cref="Pin"/>. <see cref="Open"/> the clock, then use it as <see cref="Ds1307"/>: read it once at start-up and
/// give the time to the chip's clock, which keeps it from then on:
/// <code>
/// if (Ds1302.Open(clk: 6, dat: 7, rst: 8))
/// {
///     if (!Ds1302.Running)
///     {
///         Ds1302.Write(new DateTime(2026, 12, 20, 18, 0, 0));   // a new DS1302: set it, and start it
///     }
///
///     Clock.Start(Ds1302.Read());              // DateTime.Now counts from the DS1302's time
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The bus, as Maxim's datasheet (DS1302, REV 120208: "Command Byte", "CE and Clock Control", "Data Input", "Data
/// Output") has it: CE (the module's RST) high starts a transfer, and SCLK must be low when it rises; a command byte
/// goes first, least significant bit first, each bit taken on SCLK's rising edge (bit 7 always 1; bit 6 RAM or clock;
/// bits 5 to 1 the register; bit 0 read or write), then the data, bit 0 first: written bits are taken on the rising
/// edges, read bits come out on the falling edges, the first one on the falling edge right after the command's last
/// bit, so the driver lets go of DAT between that bit's rising and falling edges. CE low ends the transfer. The I/O
/// pin is push-pull with a 40 kOhm pull-down inside; the driver reads it with the chip's pull-up on, so a clock that is
/// not there reads all ones.
/// </para>
/// <para>
/// The times are the "AC Electrical Characteristics" at 2.0 V, the slowest the datasheet gives, so they hold at 3.3 V
/// and 5 V too: SCLK high and low at least 1 us each (tCH, tCL 1000 ns; at most 0.5 MHz), data set 1 us before a rising
/// edge (tDC 200 ns) and held through the high time (tCDH 280 ns), a read bit read 1 us after its falling edge (tCDD
/// 800 ns at most), 4 us from CE's rise to the first rising edge (tCC) and 4 us of CE low between transfers (tCWH).
/// Each wait is <see cref="Timing.DelayMicroseconds"/>, which waits at least that long on every chip; the DS1302 has no
/// shortest clock rate (DC at 5 V), so a slow chip (an 8 MHz AVR, where a pin change takes a few microseconds) only
/// makes the transfer longer and a fast one (a 240 MHz ESP32) waits the whole microsecond. The waits add up to some
/// 50 us for a register, 140 us for reading the date and time and 0.3 ms for setting it; nothing turns interrupts off,
/// and a handler that runs in the middle only stretches a clock phase.
/// </para>
/// <para>
/// The registers (Table 3): seconds (CH, clock halt, in bit 7), minutes, hours (bit 7 high for the 12-hour form, bit 5
/// then PM), the date, the month, the day of the week (1 to 7) and the year (00 to 99), each in BCD, from 0x80 (write)
/// and 0x81 (read) on, two apart; the control register (0x8E: WP, write protect, in bit 7, bits 0 to 6 always 0), the
/// trickle-charge register (0x90) and RAM bytes 0 to 30 (0xC0 to 0xFC). Burst mode ("Burst Mode", "Clock/Calendar Burst
/// Mode") reads or writes the eight clock registers (0xBE, 0xBF) or the RAM (0xFE, 0xFF) in one transfer from the
/// first: a clock burst read takes the time from a second set of registers copied at its start, so <see cref="Read"/>
/// never mixes two seconds, and a clock burst write must write all eight registers (the control register last), or
/// nothing is written. The order differs from the DS1307's: the date and the month come before the day of the week.
/// </para>
/// <para>
/// The power-on states (Clock Halt Flag, Write-Protect Bit) of CH and WP are "not defined": a new DS1302 may be halted
/// (<see cref="Running"/>) and write-protected (<see cref="WriteProtected"/>). Each write of the driver (<see
/// cref="Write"/>, <see cref="Run"/>, <see cref="WriteRam"/>, <see cref="TrickleCharge"/>) clears WP for itself, as the
/// datasheet asks, and sets it back as it found it; <see cref="Protect"/> sets it. The trickle charger (Table 2) charges
/// a rechargeable cell on VCC1 from VCC2: only 1010 in bits 7 to 4 turns it on, with one or two diodes (bits 3, 2) and
/// 2, 4 or 8 kOhm (bits 1, 0); it powers up off (0x5C). A CR2032 is not rechargeable, so the charger stays off: <see
/// cref="Open"/> turns it off when it finds it on, and only <see cref="TrickleCharge"/> turns it on.
/// </para>
/// <para>
/// <see cref="Write"/> sets the clock in 24-hour form and starts it (CH 0); the years it keeps are 2000 to 2099. The
/// registers and the date go into each other with the <see cref="Ds3231"/>'s date arithmetic. Nothing allocates and
/// nothing stops the program: before <see cref="Open"/> (or after one that said false), or when the clock does not
/// answer, <see cref="Read"/> gives <c>default(DateTime)</c> (1 January 0001), as for registers that hold no date, and
/// the other members false. One clock at a time: the last <see cref="Open"/> chooses it. The logic is
/// <see cref="Ds1302Core{TPins}"/>, over any <see cref="IPins"/>.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="Ds1302Core{TPins}"/> over fake pins and a model of the DS1302 that
/// takes and gives each bit on the edges the datasheet says, holds every time above against the time the waits add up
/// to (no clock of the PC's), and keeps the registers, WP and the clock burst's all-or-nothing as Table 3 and "Burst
/// Mode" say: reading and setting the date, both hour forms, the halt, the write protection, the RAM single and burst,
/// the charger, a clock that is not there; <see cref="ToRegisters"/> and <see cref="FromRegisters"/> against
/// <c>DateTime</c>'s own members; and <c>chipsharp check</c> passes it, with no heap, in a program for the Uno. Runs in
/// the simulators and on boards come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin"/> and <see cref="Timing.DelayMicroseconds"/> (through <see cref="BoardPins"/>):
/// ChipSharp compiles what a program calls of it with the program. <see cref="ToRegisters"/>,
/// <see cref="FromRegisters"/> and <see cref="Charger"/> run on .NET too; on .NET <see cref="Open"/> reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public static class Ds1302
{
    /// <summary>The bytes of RAM the DS1302 keeps, 0 to 30.</summary>
    public const int RamSize = 31;

    /// <summary>The trickle-charge register at power-on (Table 2): off.</summary>
    internal const byte ChargerOff = 0x5C;

    private static Ds1302Core<BoardPins> _clock;

    /// <summary>
    /// Chooses the DS1302 whose SCLK (the module's CLK) is on <paramref name="clk"/>, whose I/O (DAT) is on
    /// <paramref name="dat"/> and whose CE (RST) is on <paramref name="rst"/>: makes the pins outputs, low, and reads its
    /// control register. True when it answers (bits 0 to 6 read 0, as only a DS1302 has them), and then its trickle
    /// charger is off; false when nothing answers, and then the other members do nothing.
    /// </summary>
    public static bool Open(int clk, int dat, int rst)
    {
        _clock = new Ds1302Core<BoardPins>(default, clk, dat, rst);
        return _clock.Open();
    }

    /// <summary>
    /// The date and time the clock keeps, Kind Unspecified, to the second, in one clock burst;
    /// <c>default(DateTime)</c> when it does not answer, before <see cref="Open"/>, or when its registers hold no date.
    /// </summary>
    public static DateTime Read() => _clock.Read();

    /// <summary>
    /// Sets the clock to <paramref name="time"/> (its fraction of a second dropped; a year outside 2000 to 2099 kept as
    /// its last two digits) and starts it, in one clock burst. True when the clock answered.
    /// </summary>
    public static bool Write(DateTime time) => _clock.Write(time);

    /// <summary>True when the clock runs; false when it is halted (CH set) or does not answer.</summary>
    public static bool Running => _clock.Running;

    /// <summary>
    /// Starts the clock (true) or halts it (false: CH set, the time kept and standing still), its time as it is. True when
    /// the clock answered.
    /// </summary>
    public static bool Run(bool on) => _clock.Run(on);

    /// <summary>True when WP is set: the DS1302 takes no write but the control register's. False when it does not answer.</summary>
    public static bool WriteProtected => _clock.WriteProtected;

    /// <summary>Sets WP (true) or clears it. True when the clock answered.</summary>
    public static bool Protect(bool on) => _clock.Protect(on);

    /// <summary>
    /// Reads <paramref name="data"/>.Length bytes of the RAM from byte <paramref name="address"/> (0 to 30) on, in one RAM
    /// burst. False, and nothing read, when the clock does not answer or the bytes go past byte 30.
    /// </summary>
    public static bool ReadRam(int address, Span<byte> data) => _clock.ReadRam(address, data);

    /// <summary>
    /// Writes <paramref name="data"/> into the RAM from byte <paramref name="address"/> (0 to 30) on: in one RAM burst
    /// from byte 0, a byte a transfer from another. False, and nothing written, when the clock does not answer or the bytes
    /// go past byte 30.
    /// </summary>
    public static bool WriteRam(int address, params ReadOnlySpan<byte> data) => _clock.WriteRam(address, data);

    /// <summary>
    /// Turns the trickle charger on with <paramref name="diodes"/> (1 or 2) and a resistor of <paramref name="kilohms"/>
    /// (2, 4 or 8), for a rechargeable cell or a supercapacitor on VCC1, never a CR2032; any other numbers turn it off.
    /// True when the clock answered.
    /// </summary>
    public static bool TrickleCharge(int diodes, int kilohms) => _clock.TrickleCharge(diodes, kilohms);

    /// <summary>
    /// The seven clock registers for <paramref name="time"/>, into <paramref name="registers"/>[0] to [6] as the DS1302
    /// keeps them from 0x80: seconds (CH 0), minutes, hours (24-hour form), the date, the month, the day of the week
    /// (1 for Sunday to 7) and the year, each in BCD; a year outside 2000 to 2099 as its last two digits.
    /// </summary>
    public static void ToRegisters(DateTime time, Span<byte> registers)
    {
        // the DS3231's seven (seconds, minutes, hours, day of the week, date, month with its Century bit, year), the day
        // of the week moved behind the month
        Ds3231.ToRegisters(time, registers);
        var day = registers[3];
        registers[3] = registers[4];
        registers[4] = (byte)(registers[5] & 0x1F);
        registers[5] = day;
    }

    /// <summary>
    /// The date and time in the seven clock registers <paramref name="registers"/> (as the DS1302 keeps them from 0x80;
    /// the hours in 24- or 12-hour form), Kind Unspecified; <c>default(DateTime)</c> when they hold no date. The day of
    /// the week is not read: the date gives it.
    /// </summary>
    public static DateTime FromRegisters(ReadOnlySpan<byte> registers)
    {
        int second = Bcd(registers[0] & 0x7F);
        int minute = Bcd(registers[1] & 0x7F);
        int hour;
        if ((registers[2] & 0x80) != 0)
        {
            // 12-hour form: 12 AM is 0, 12 PM is 12
            hour = Bcd(registers[2] & 0x1F) % 12 + ((registers[2] & 0x20) != 0 ? 12 : 0);
        }
        else
        {
            hour = Bcd(registers[2] & 0x3F);
        }

        int date = Bcd(registers[3] & 0x3F);
        int month = Bcd(registers[4] & 0x1F);
        return second > 59 || minute > 59 || hour > 23
            ? default
            : Ds3231.Time(Bcd(registers[6]), month, date, hour * 3600 + minute * 60 + second);
    }

    /// <summary>
    /// The trickle-charge register for <paramref name="diodes"/> (1 or 2) and <paramref name="kilohms"/> (2, 4 or 8), as
    /// Table 2 has it: 1010 in bits 7 to 4, the diodes in bits 3 and 2 (01 one, 10 two), the resistor in bits 1 and 0 (01
    /// 2 kOhm, 10 4 kOhm, 11 8 kOhm), e.g. 0xA5 for one diode and 2 kOhm; 0x5C, the power-on state (off), for any other
    /// numbers.
    /// </summary>
    public static byte Charger(int diodes, int kilohms)
    {
        var resistor = kilohms switch { 2 => 1, 4 => 2, 8 => 3, _ => 0 };
        return diodes is 1 or 2 && resistor != 0 ? (byte)(0xA0 | (diodes << 2) | resistor) : ChargerOff;
    }

    private static int Bcd(int value) => (value >> 4) * 10 + (value & 0x0F);
}

/// <summary>
/// The logic of <see cref="Ds1302"/> over any <see cref="IPins"/>: the transfers, bit by bit with their waits, and the
/// registers. <see cref="Ds1302"/> runs one over <see cref="BoardPins"/>; a test on .NET runs one over fake pins and a
/// model of the DS1302. Its members do what <see cref="Ds1302"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the pins and 4 bytes; ChipSharp compiles it for each pins type as a template, with no heap and no boxing
/// (<c>where TPins : struct</c>).
/// </remarks>
public struct Ds1302Core<TPins> where TPins : struct, IPins
{
    // the registers (Table 3): the write address; the read address is one more
    private const int Seconds = 0x80;
    private const int Control = 0x8E;
    private const int Trickle = 0x90;
    private const int ClockBurst = 0xBE;
    private const int Ram = 0xC0;              // RAM byte n at 0xC0 + 2 n
    private const int RamBurst = 0xFE;
    private const int ReadBit = 1;             // bit 0 of a command: read

    private const int Halt = 0x80;             // CH, in the seconds register
    private const int Protected = 0x80;        // WP, in the control register

    // the waits (AC Electrical Characteristics, VCC = 2.0 V), in microseconds
    private const int Phase = 1;               // SCLK high or low (tCH, tCL), data setup (tDC), read delay (tCDD)
    private const int Select = 4;              // CE high to the first rising edge (tCC), CE low between transfers (tCWH)

    private TPins _pins;
    private readonly byte _clk;                // the pins + 1: 0 (default) is no pin
    private readonly byte _dat;
    private readonly byte _rst;
    private bool _open;                        // Open found a DS1302

    /// <summary>The DS1302 on <paramref name="clk"/> (SCLK), <paramref name="dat"/> (I/O) and <paramref name="rst"/> (CE), through <paramref name="pins"/>. Touches no pin.</summary>
    public Ds1302Core(TPins pins, int clk, int dat, int rst)
    {
        _pins = pins;
        _clk = Stored(clk);
        _dat = Stored(dat);
        _rst = Stored(rst);
        _open = false;
    }

    /// <summary>
    /// Makes the pins outputs, low, and reads the control register: true when bits 0 to 6 read 0 (a DS1302 answers), and
    /// then a trickle charger found on is turned off; false when any pin is missing or nothing answers.
    /// </summary>
    public bool Open()
    {
        _open = false;
        if (_clk == 0 || _dat == 0 || _rst == 0)
        {
            return false;
        }

        Output(_rst);
        Output(_clk);
        Output(_dat);
        _pins.Wait(Select);
        var control = ReadRegister(Control);
        if ((control & 0x7F) != 0)
        {
            return false;
        }

        _open = true;
        if (Charging(ReadRegister(Trickle)))
        {
            WriteUnprotected(control, Trickle, Ds1302.ChargerOff);
        }

        return true;
    }

    /// <summary>The date and time, in one clock burst (<see cref="Ds1302.Read"/>).</summary>
    public DateTime Read()
    {
        if (!_open)
        {
            return default;
        }

        Span<byte> registers = stackalloc byte[7];
        Begin();
        Command(ClockBurst | ReadBit);
        Receive(registers);
        End();
        return Ds1302.FromRegisters(registers);
    }

    /// <summary>Sets and starts the clock, in one clock burst (<see cref="Ds1302.Write"/>).</summary>
    public bool Write(DateTime time)
    {
        if (!Answers(out var control))
        {
            return false;
        }

        // WP cleared first: a clock burst while it is set writes nothing; the burst's eighth byte, the control register,
        // sets it back as it was
        if ((control & Protected) != 0)
        {
            WriteRegister(Control, 0);
        }

        Span<byte> registers = stackalloc byte[8];
        Ds1302.ToRegisters(time, registers);
        registers[7] = (byte)control;
        Begin();
        Send(ClockBurst);
        for (var i = 0; i < registers.Length; i++)
        {
            Send(registers[i]);
        }

        End();
        return true;
    }

    /// <summary>Whether the clock runs (<see cref="Ds1302.Running"/>).</summary>
    public bool Running => _open && (ReadRegister(Seconds) & Halt) == 0;

    /// <summary>Starts or halts the clock (<see cref="Ds1302.Run"/>); writes nothing when it already is so.</summary>
    public bool Run(bool on)
    {
        if (!Answers(out var control))
        {
            return false;
        }

        var seconds = ReadRegister(Seconds);
        var halted = (seconds & Halt) != 0;
        if (halted == on)
        {
            // writing the seconds restarts the second under way ("Clock/Calendar"): only when CH changes
            WriteUnprotected(control, Seconds, on ? seconds & ~Halt : seconds | Halt);
        }

        return true;
    }

    /// <summary>Whether WP is set (<see cref="Ds1302.WriteProtected"/>).</summary>
    public bool WriteProtected => Answers(out var control) && (control & Protected) != 0;

    /// <summary>Sets or clears WP (<see cref="Ds1302.Protect"/>).</summary>
    public bool Protect(bool on)
    {
        if (!Answers(out _))
        {
            return false;
        }

        WriteRegister(Control, on ? Protected : 0);
        return true;
    }

    /// <summary>Reads RAM bytes, in one RAM burst (<see cref="Ds1302.ReadRam"/>).</summary>
    public bool ReadRam(int address, Span<byte> data)
    {
        if ((uint)address >= Ds1302.RamSize || data.Length > Ds1302.RamSize - address || !Answers(out _))
        {
            return false;
        }

        // a burst starts at byte 0: the bytes before the address are read and dropped
        Begin();
        Command(RamBurst | ReadBit);
        for (var i = 0; i < address + data.Length; i++)
        {
            var value = ReceiveByte(first: i == 0);
            if (i >= address)
            {
                data[i - address] = value;
            }
        }

        End();
        return true;
    }

    /// <summary>Writes RAM bytes (<see cref="Ds1302.WriteRam"/>).</summary>
    public bool WriteRam(int address, params ReadOnlySpan<byte> data)
    {
        if ((uint)address >= Ds1302.RamSize || data.Length > Ds1302.RamSize - address || !Answers(out var control))
        {
            return false;
        }

        if ((control & Protected) != 0)
        {
            WriteRegister(Control, 0);
        }

        if (address == 0)
        {
            // a RAM burst need not write all 31 bytes ("Burst Mode"): each byte sent is kept
            Begin();
            Send(RamBurst);
            for (var i = 0; i < data.Length; i++)
            {
                Send(data[i]);
            }

            End();
        }
        else
        {
            for (var i = 0; i < data.Length; i++)
            {
                WriteRegister(Ram + 2 * (address + i), data[i]);
            }
        }

        if ((control & Protected) != 0)
        {
            WriteRegister(Control, Protected);
        }

        return true;
    }

    /// <summary>Turns the trickle charger on or off (<see cref="Ds1302.TrickleCharge"/>).</summary>
    public bool TrickleCharge(int diodes, int kilohms)
    {
        if (!Answers(out var control))
        {
            return false;
        }

        WriteUnprotected(control, Trickle, Ds1302.Charger(diodes, kilohms));
        return true;
    }

    /// <summary>
    /// True when <paramref name="trickle"/> charges (Table 2): 1010 in bits 7 to 4, one or two diodes, a resistor.
    /// </summary>
    private static bool Charging(int trickle) =>
        (trickle & 0xF0) == 0xA0 && (trickle & 0x0C) is 0x04 or 0x08 && (trickle & 0x03) != 0;

    /// <summary>
    /// After <see cref="Open"/> found the clock: its control register into <paramref name="control"/>, true when it still
    /// answers (bits 0 to 6 read 0).
    /// </summary>
    private bool Answers(out int control)
    {
        control = _open ? ReadRegister(Control) : 0xFF;
        return (control & 0x7F) == 0;
    }

    /// <summary>
    /// Writes <paramref name="value"/> to <paramref name="register"/> with WP cleared around it when
    /// <paramref name="control"/> has it set.
    /// </summary>
    private void WriteUnprotected(int control, int register, int value)
    {
        var protectedNow = (control & Protected) != 0;
        if (protectedNow)
        {
            WriteRegister(Control, 0);
        }

        WriteRegister(register, value);
        if (protectedNow)
        {
            WriteRegister(Control, Protected);
        }
    }

    /// <summary>One byte read from the register whose write address is <paramref name="register"/>.</summary>
    private int ReadRegister(int register)
    {
        Span<byte> value = stackalloc byte[1];
        Begin();
        Command(register | ReadBit);
        Receive(value);
        End();
        return value[0];
    }

    /// <summary>One byte written to <paramref name="register"/>; the DS1302 takes it when CE falls.</summary>
    private void WriteRegister(int register, int value)
    {
        Begin();
        Send(register);
        Send(value);
        End();
    }

    /// <summary>A transfer's start: DAT driven (low), then CE high with SCLK low, and 4 us before the first rising edge (tCC).</summary>
    private void Begin()
    {
        _pins.Write(_dat - 1, false);
        _pins.Output(_dat - 1);
        _pins.Write(_rst - 1, true);
        _pins.Wait(Select);
    }

    /// <summary>A transfer's end: CE low, and 4 us before the next one may start (tCWH).</summary>
    private void End()
    {
        _pins.Write(_rst - 1, false);
        _pins.Wait(Select);
    }

    /// <summary>
    /// Sends <paramref name="value"/>, bit 0 first: each bit on DAT 1 us before SCLK rises (tDC), SCLK high 1 us (tCH,
    /// and the hold, tCDH), then low 1 us (tCL).
    /// </summary>
    private void Send(int value)
    {
        int dat = _dat - 1, clk = _clk - 1;
        for (var bits = value | 0x100; bits != 1; bits >>= 1)
        {
            _pins.Write(dat, (bits & 1) != 0);
            _pins.Wait(Phase);
            _pins.Write(clk, true);
            _pins.Wait(Phase);
            _pins.Write(clk, false);
            _pins.Wait(Phase);
        }
    }

    /// <summary>
    /// Sends a read command, <paramref name="command"/>: as <see cref="Send"/>, but DAT let go (an input with the
    /// pull-up) while SCLK is high for the last bit, so the DS1302 can drive it from that bit's falling edge on, when it
    /// sends the first bit of its answer.
    /// </summary>
    private void Command(int command)
    {
        int dat = _dat - 1, clk = _clk - 1;
        for (var bits = command | 0x100; bits != 1; bits >>= 1)
        {
            _pins.Write(dat, (bits & 1) != 0);
            _pins.Wait(Phase);
            _pins.Write(clk, true);
            _pins.Wait(Phase);
            if (bits < 4)
            {
                _pins.Release(dat);
            }

            _pins.Write(clk, false);
            _pins.Wait(Phase);
        }
    }

    /// <summary>The answer to a read command, into <paramref name="data"/>: each byte bit 0 first.</summary>
    private void Receive(Span<byte> data)
    {
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = ReceiveByte(first: i == 0);
        }
    }

    /// <summary>
    /// A byte of the answer, bit 0 first: each bit read 1 us after the falling edge that brought it (tCDD); a clock
    /// cycle (SCLK high 1 us, low 1 us) before each bit but the answer's very first, which the command's last falling
    /// edge brought.
    /// </summary>
    private byte ReceiveByte(bool first)
    {
        int dat = _dat - 1, clk = _clk - 1;
        var value = 0;
        for (var bit = 1; bit < 0x100; bit <<= 1)
        {
            if (!first || bit != 1)
            {
                _pins.Write(clk, true);
                _pins.Wait(Phase);
                _pins.Write(clk, false);
                _pins.Wait(Phase);
            }

            if (_pins.Read(dat))
            {
                value |= bit;
            }
        }

        return (byte)value;
    }

    /// <summary>The pin kept as <paramref name="stored"/> (its number + 1) low, then an output.</summary>
    private void Output(byte stored)
    {
        _pins.Write(stored - 1, false);
        _pins.Output(stored - 1);
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
