using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The DS1302 driver's logic on .NET: <see cref="Ds1302Core{TPins}"/> over fake pins and <see cref="Ds1302Model"/>, a
/// DS1302 that takes and gives each bit on the edges Maxim's datasheet says and holds every time of its "AC Electrical
/// Characteristics" at 2.0 V against the time the driver's waits add up to (no clock of the PC's). Reading and setting
/// the date in one clock burst, both hour forms, the halt, the write protection (cleared for each write and set back),
/// the RAM single and burst, the trickle charger (off at Open, Table 2's values), a clock that is not there; the
/// registers against <c>DateTime</c> for every day of 2000 to 2099; and the members a program shares with
/// <see cref="Ds1307"/>. (<see cref="KitPartsProgramTests"/> checks and lowers it in a program for the Uno.)
/// </summary>
public sealed class Ds1302LogicTests
{
    private const int Clk = 6, Dat = 7, Rst = 8;

    // the command bytes (Table 3): read addresses odd, write even
    private const int ControlRead = 0x8F, ControlWrite = 0x8E, TrickleRead = 0x91, TrickleWrite = 0x90;
    private const int SecondsRead = 0x81, SecondsWrite = 0x80, ClockBurstRead = 0xBF, ClockBurstWrite = 0xBE;
    private const int RamBurstRead = 0xFF, RamBurstWrite = 0xFE;

    /// <summary>20 December 2026, 18:30:45, a Sunday: the clock registers as the DS1302 keeps them (WP clear).</summary>
    private static readonly byte[] Sunday = [0x45, 0x30, 0x18, 0x20, 0x12, 0x01, 0x26, 0x00];

    [Fact]
    public void Ds1302_is_a_static_class_whose_Read_Write_and_Running_are_the_DS1307s_so_a_program_switches_clocks_by_its_Open()
    {
        Assert.True(typeof(Ds1302).IsAbstract && typeof(Ds1302).IsSealed);
        Assert.Equal(
            [
                "Charger(Int32 diodes, Int32 kilohms)", "FromRegisters(ReadOnlySpan`1 registers)",
                "Open(Int32 clk, Int32 dat, Int32 rst)", "Protect(Boolean on)", "Read()",
                "ReadRam(Int32 address, Span`1 data)", "Run(Boolean on)", "ToRegisters(DateTime time, Span`1 registers)",
                "TrickleCharge(Int32 diodes, Int32 kilohms)", "Write(DateTime time)",
                "WriteRam(Int32 address, ReadOnlySpan`1 data)", "get_Running()", "get_WriteProtected()",
            ],
            Members(typeof(Ds1302)));
        foreach (var name in new[] { "Read", "Write", "get_Running" })
        {
            var ds1307 = typeof(Ds1307).GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;
            var ds1302 = typeof(Ds1302).GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;
            Assert.Equal(ds1307.ReturnType, ds1302.ReturnType);
            Assert.Equal(ds1307.GetParameters().Select(p => p.ParameterType), ds1302.GetParameters().Select(p => p.ParameterType));
        }

        Assert.Equal(31, Ds1302.RamSize);

        // the core: the pins and the three pins + 1 and whether Open found the clock (BoardPins: 1 byte)
        Assert.Equal(5, Unsafe.SizeOf<Ds1302Core<BoardPins>>());
        Assert.Equal(1, Unsafe.SizeOf<BoardPins>());
    }

    [Fact]
    public void Open_reads_the_control_register_and_the_charger_and_Read_takes_the_date_in_one_clock_burst()
    {
        var (clock, chip) = Opened(chip => Sunday.CopyTo(chip.Registers, 0));

        Assert.Equal(new DateTime(2026, 12, 20, 18, 30, 45), clock.Read());
        Assert.Equal([ControlRead, TrickleRead, ClockBurstRead], chip.Commands);
        Assert.Empty(chip.Faults);
        Assert.Equal(Sunday, chip.Registers);           // a read writes nothing
    }

    [Fact]
    public void Read_takes_the_12_hour_form_too_and_gives_default_for_registers_that_hold_no_date()
    {
        var (clock, chip) = Opened(chip => Sunday.CopyTo(chip.Registers, 0));

        chip.Registers[2] = 0x80 | 0x20 | 0x06;           // 12-hour form, PM, 6
        Assert.Equal(18, clock.Read().Hour);
        chip.Registers[2] = 0x80 | 0x12;                  // 12 AM
        Assert.Equal(0, clock.Read().Hour);
        chip.Registers[2] = 0x80 | 0x20 | 0x12;           // 12 PM
        Assert.Equal(12, clock.Read().Hour);
        chip.Registers[2] = 0x18;
        chip.Registers[3] = 0x31;                         // 31 December
        Assert.Equal(new DateTime(2026, 12, 31, 18, 30, 45), clock.Read());
        chip.Registers[4] = 0x02;                         // 31 February: no date
        Assert.Equal(default, clock.Read());
        chip.Registers[4] = 0x12;
        chip.Registers[0] = 0x60;                         // 60 seconds
        Assert.Equal(default, clock.Read());
        Assert.Empty(chip.Faults);
    }

    [Fact]
    public void Write_clears_WP_then_writes_all_eight_registers_in_one_clock_burst_and_starts_the_clock_with_WP_set_back()
    {
        // a new DS1302 may be halted and write-protected: "The initial power-on state is not defined"
        var (clock, chip) = Opened(chip =>
        {
            chip.Registers[0] = 0x80;
            chip.Registers[7] = 0x80;
        });
        Assert.False(clock.Running);
        chip.Commands.Clear();

        Assert.True(clock.Write(new DateTime(2026, 12, 20, 18, 30, 45, 999)));

        // the seconds' CH clear (running), 24-hour form, the date before the day of the week (1 Sunday), WP set again
        Assert.Equal([0x45, 0x30, 0x18, 0x20, 0x12, 0x01, 0x26, 0x80], chip.Registers);
        Assert.Equal([ControlRead, ControlWrite, ClockBurstWrite], chip.Commands);
        Assert.True(clock.Running);
        Assert.Equal(new DateTime(2026, 12, 20, 18, 30, 45), clock.Read());

        // with WP clear: no write of the control register before the burst, and WP left clear
        chip.Registers[7] = 0x00;
        chip.Commands.Clear();
        Assert.True(clock.Write(new DateTime(2099, 12, 31, 23, 59, 59)));
        Assert.Equal([ControlRead, ClockBurstWrite], chip.Commands);
        Assert.Equal([0x59, 0x59, 0x23, 0x31, 0x12, (byte)(new DateTime(2099, 12, 31).DayOfWeek + 1), 0x99, 0x00], chip.Registers);
        Assert.Empty(chip.Faults);
    }

    [Fact]
    public void The_model_takes_a_clock_burst_only_whole_and_never_while_WP_is_set_as_the_datasheet_says()
    {
        // what the driver's order rests on: a burst while WP is set, or one cut short, writes nothing
        var (clock, chip) = Opened();
        chip.Registers[7] = 0x80;
        var pins = new FakePins(chip);
        Burst(ref pins, ClockBurstWrite, [0x45, 0x30, 0x18, 0x20, 0x12, 0x01, 0x26, 0x00]);
        Assert.Equal([0x00, 0x00, 0x00, 0x01, 0x01, 0x07, 0x00, 0x80], chip.Registers);
        chip.Registers[7] = 0x00;
        Burst(ref pins, ClockBurstWrite, [0x45, 0x30, 0x18, 0x20, 0x12, 0x01, 0x26]);
        Assert.Equal([0x00, 0x00, 0x00, 0x01, 0x01, 0x07, 0x00, 0x00], chip.Registers);
        Burst(ref pins, ClockBurstWrite, [0x45, 0x30, 0x18, 0x20, 0x12, 0x01, 0x26, 0x00]);
        Assert.Equal(Sunday, chip.Registers);
        Assert.True(clock.Running);
    }

    [Fact]
    public void Run_sets_and_clears_CH_keeping_the_seconds_and_writes_nothing_when_the_clock_already_is_so()
    {
        var (clock, chip) = Opened(chip => Sunday.CopyTo(chip.Registers, 0));
        chip.Commands.Clear();

        Assert.True(clock.Run(true));                     // runs already: the seconds not written
        Assert.Equal([ControlRead, SecondsRead], chip.Commands);
        Assert.True(clock.Run(false));
        Assert.Equal(0x80 | 0x45, chip.Registers[0]);
        Assert.False(clock.Running);
        Assert.Equal(new DateTime(2026, 12, 20, 18, 30, 45), clock.Read());   // CH is not part of the seconds
        chip.Registers[7] = 0x80;                         // write-protected: cleared around the write, set back
        chip.Commands.Clear();
        Assert.True(clock.Run(true));
        Assert.Equal([ControlRead, SecondsRead, ControlWrite, SecondsWrite, ControlWrite], chip.Commands);
        Assert.Equal(0x45, chip.Registers[0]);
        Assert.Equal(0x80, chip.Registers[7]);
        Assert.True(clock.Running);
        Assert.Empty(chip.Faults);
    }

    [Fact]
    public void Protect_sets_and_clears_WP_and_WriteProtected_reads_it()
    {
        var (clock, chip) = Opened();

        Assert.False(clock.WriteProtected);
        Assert.True(clock.Protect(true));
        Assert.Equal(0x80, chip.Registers[7]);
        Assert.True(clock.WriteProtected);
        Assert.True(clock.Protect(false));
        Assert.Equal(0x00, chip.Registers[7]);
        Assert.False(clock.WriteProtected);
        Assert.Empty(chip.Faults);
    }

    [Fact]
    public void The_RAM_is_read_in_one_burst_from_byte_0_and_written_in_one_from_byte_0_or_a_byte_a_transfer_from_another()
    {
        var (clock, chip) = Opened();
        var all = Enumerable.Range(1, 31).Select(i => (byte)(i * 7)).ToArray();

        chip.Commands.Clear();
        Assert.True(clock.WriteRam(0, all));
        Assert.Equal([ControlRead, RamBurstWrite], chip.Commands);
        Assert.Equal(all, chip.Ram);
        var read = new byte[31];
        chip.Commands.Clear();
        Assert.True(clock.ReadRam(0, read));
        Assert.Equal([ControlRead, RamBurstRead], chip.Commands);
        Assert.Equal(all, read);

        // from byte 28: three single writes (0xF8, 0xFA, 0xFC); a burst read that drops bytes 0 to 27
        chip.Commands.Clear();
        Assert.True(clock.WriteRam(28, [0xA1, 0xB2, 0xC3]));
        Assert.Equal([ControlRead, 0xF8, 0xFA, 0xFC], chip.Commands);
        Assert.Equal([0xA1, 0xB2, 0xC3], chip.Ram[28..]);
        Assert.Equal(all[..28], chip.Ram[..28]);
        var three = new byte[3];
        Assert.True(clock.ReadRam(28, three));
        Assert.Equal([0xA1, 0xB2, 0xC3], three);

        // past byte 30: nothing sent
        chip.Commands.Clear();
        Assert.False(clock.ReadRam(29, three));
        Assert.False(clock.WriteRam(29, three));
        Assert.False(clock.WriteRam(31, []));
        Assert.False(clock.ReadRam(-1, three));
        Assert.Empty(chip.Commands);

        // write-protected: WP cleared for the write and set back
        chip.Registers[7] = 0x80;
        chip.Commands.Clear();
        Assert.True(clock.WriteRam(0, [0x11, 0x22]));
        Assert.Equal([ControlRead, ControlWrite, RamBurstWrite, ControlWrite], chip.Commands);
        Assert.Equal([0x11, 0x22], chip.Ram[..2]);
        Assert.Equal(0x80, chip.Registers[7]);
        Assert.Empty(chip.Faults);
    }

    [Fact]
    public void The_trickle_charger_is_Table_2s_values_and_Open_turns_it_off_when_it_finds_it_on()
    {
        Assert.Equal(0xA5, Ds1302.Charger(1, 2));
        Assert.Equal(0xA6, Ds1302.Charger(1, 4));
        Assert.Equal(0xA7, Ds1302.Charger(1, 8));
        Assert.Equal(0xA9, Ds1302.Charger(2, 2));
        Assert.Equal(0xAA, Ds1302.Charger(2, 4));
        Assert.Equal(0xAB, Ds1302.Charger(2, 8));
        foreach (var (diodes, kilohms) in new[] { (0, 2), (3, 2), (1, 0), (1, 3), (2, 16), (-1, -1) })
        {
            Assert.Equal(0x5C, Ds1302.Charger(diodes, kilohms));
        }

        // left on (by another program) and write-protected: Open clears WP, turns it off, sets WP back
        var (clock, chip) = Opened(chip =>
        {
            chip.Trickle = 0xA5;
            chip.Registers[7] = 0x80;
        });
        Assert.Equal([ControlRead, TrickleRead, ControlWrite, TrickleWrite, ControlWrite], chip.Commands);
        Assert.Equal(0x5C, chip.Trickle);
        Assert.Equal(0x80, chip.Registers[7]);

        Assert.True(clock.TrickleCharge(2, 8));
        Assert.Equal(0xAB, chip.Trickle);
        Assert.True(clock.TrickleCharge(0, 0));
        Assert.Equal(0x5C, chip.Trickle);
        Assert.Equal(0x80, chip.Registers[7]);

        // off already (the power-on 0x5C, or a pattern other than 1010): Open writes nothing
        foreach (var trickle in new byte[] { 0x5C, 0x00, 0xB5, 0xA0, 0xAC, 0xA4 })
        {
            var (_, other) = Opened(chip => chip.Trickle = trickle);
            Assert.Equal([ControlRead, TrickleRead], other.Commands);
            Assert.Equal(trickle, other.Trickle);
        }

        Assert.Empty(chip.Faults);
    }

    [Fact]
    public void With_no_DS1302_on_the_pins_Open_says_false_and_every_member_does_nothing()
    {
        var chip = new Ds1302Model(Clk, Dat, Rst) { Present = false };
        var clock = new Ds1302Core<FakePins>(new FakePins(chip), Clk, Dat, Rst);

        Assert.False(clock.Open());                       // the control register reads 0xFF: the pull-up alone
        var calls = chip.Calls.Count;
        Assert.Equal(default, clock.Read());
        Assert.False(clock.Write(new DateTime(2026, 12, 20)));
        Assert.False(clock.Running);
        Assert.False(clock.Run(true));
        Assert.False(clock.WriteProtected);
        Assert.False(clock.Protect(true));
        Assert.False(clock.ReadRam(0, new byte[4]));
        Assert.False(clock.WriteRam(0, [1, 2]));
        Assert.False(clock.TrickleCharge(1, 2));
        Assert.Equal(calls, chip.Calls.Count);            // after an Open that said false: no pin touched

        // a pin missing, or made with default: no pin touched at all
        var none = new Ds1302Model(Clk, Dat, Rst);
        var missing = new Ds1302Core<FakePins>(new FakePins(none), Clk, -1, Rst);
        Assert.False(missing.Open());
        Assert.Equal(default, missing.Read());
        var unset = default(Ds1302Core<FakePins>);
        Assert.Equal(default, unset.Read());
        Assert.False(unset.Running);
        Assert.Empty(none.Calls);
    }

    [Fact]
    public void Every_transfer_keeps_the_datasheets_times_at_2_V_and_lets_go_of_IO_between_a_reads_last_rising_and_falling_edge()
    {
        var (clock, chip) = Opened(chip => Sunday.CopyTo(chip.Registers, 0));
        chip.Clear();

        // one register: DAT driven low, CE high, 4 us, then the command bit 0 first
        Assert.False(clock.WriteProtected);
        Assert.Equal(["7-", "out 7", "8+"], chip.Calls[..3]);
        var rising = chip.Calls.Select((call, i) => (call, i)).Where(c => c.call == "6+").Select(c => c.i).ToList();
        var falling = chip.Calls.Select((call, i) => (call, i)).Where(c => c.call == "6-").Select(c => c.i).ToList();
        var released = chip.Calls.IndexOf("rel 7");
        Assert.InRange(released, rising[7], falling[7]);  // after the command's 8th rising edge, before its falling edge
        Assert.Equal(15, rising.Count);                   // 8 for the command, 7 more for the answer's bits 1 to 7
        Assert.Equal(8, chip.Calls.Count(call => call == "read 7"));
        Assert.Equal("8-", chip.Calls[^1]);

        // every member, then the shortest times seen against the table
        clock.Write(new DateTime(2026, 12, 20, 18, 30, 45));
        clock.Read();
        clock.Run(false);
        clock.Run(true);
        clock.Protect(true);
        clock.WriteRam(0, [1, 2, 3]);
        clock.WriteRam(5, [4]);
        clock.ReadRam(3, new byte[4]);
        clock.TrickleCharge(1, 8);
        Assert.Empty(chip.Faults);
        Assert.InRange(chip.ShortestHigh, 1000, 1000);    // tCH 1000 ns at 2.0 V
        Assert.InRange(chip.ShortestLow, 1000, 1000);     // tCL
        Assert.Equal(5000, chip.ShortestSetup);           // tCC 4 us, then the first bit's 1 us of setup (tDC)
    }

    [Fact]
    public void The_registers_and_the_date_go_into_each_other_for_every_day_of_2000_to_2099()
    {
        Span<byte> registers = stackalloc byte[7];
        for (var day = new DateTime(2000, 1, 1, 13, 59, 7); day.Year < 2100; day = day.AddDays(1))
        {
            Ds1302.ToRegisters(day, registers);
            Assert.Equal((byte)((day.Day / 10) << 4 | day.Day % 10), registers[3]);
            Assert.Equal((byte)((day.Month / 10) << 4 | day.Month % 10), registers[4]);
            Assert.Equal((int)day.DayOfWeek + 1, registers[5]);
            Assert.Equal((byte)((day.Year % 100 / 10) << 4 | day.Year % 10), registers[6]);
            Assert.Equal(day, Ds1302.FromRegisters(registers));
        }

        Ds1302.ToRegisters(new DateTime(2026, 12, 20, 18, 30, 45), registers);
        Assert.Equal(Sunday[..7], registers.ToArray());
        Ds1302.ToRegisters(new DateTime(2126, 1, 2), registers);   // past 2099: the last two digits, no century bit
        Assert.Equal(0x01, registers[4]);
        Assert.Equal(0x26, registers[6]);
        Assert.Equal(DateTimeKind.Unspecified, Ds1302.FromRegisters(Sunday).Kind);
    }

    // --- helpers ---------------------------------------------------------------------------------------------------

    /// <summary>A model DS1302 (set up by <paramref name="setUp"/>) and a core that opened it.</summary>
    private static (Ds1302Core<FakePins> Clock, Ds1302Model Chip) Opened(Action<Ds1302Model>? setUp = null)
    {
        var chip = new Ds1302Model(Clk, Dat, Rst);
        setUp?.Invoke(chip);
        var clock = new Ds1302Core<FakePins>(new FakePins(chip), Clk, Dat, Rst);
        Assert.True(clock.Open());
        return (clock, chip);
    }

    /// <summary>A write of <paramref name="command"/> and <paramref name="data"/> made by hand, at the datasheet's times.</summary>
    private static void Burst(ref FakePins pins, int command, byte[] data)
    {
        pins.Write(Dat, false);
        pins.Output(Dat);
        pins.Write(Rst, true);
        pins.Wait(4);
        foreach (var value in new[] { (byte)command }.Concat(data))
        {
            for (var bit = 0; bit < 8; bit++)
            {
                pins.Write(Dat, ((value >> bit) & 1) != 0);
                pins.Wait(1);
                pins.Write(Clk, true);
                pins.Wait(1);
                pins.Write(Clk, false);
                pins.Wait(1);
            }
        }

        pins.Write(Rst, false);
        pins.Wait(4);
    }

    /// <summary>The public members a type declares, as "Name(Type name = default, ...)", in order.</summary>
    private static IEnumerable<string> Members(Type type)
    {
        static string Signature(MethodBase method) =>
            $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}" +
                (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})";
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetConstructors().Cast<MethodBase>().Concat(type.GetMethods(Declared)).Select(Signature)
            .Order(StringComparer.Ordinal);
    }
}
