using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' bus parts on .NET, with nothing installed: the 74HC595 (Hc595), the 74HC165 (Hc165), the
/// MCP3008 (Mcp3008), the DS3231 (Ds3231), the AT24C EEPROMs (At24c), the PCF8574 (Pcf8574), the MCP23017 (Mcp23017)
/// and the PCA9685 (Pca9685). Their shapes (structs of a few bytes, the members); their logic, public and static so
/// that it runs here, against the datasheets: the shift registers' order across a chain, checked against a model of
/// the chips bit by bit; the MCP3008's and MCP3208's frames, against a model of figure 6-1; the DS3231's registers
/// both ways (BCD, the 12-hour form, the Century bit), its alarm and its temperature; the EEPROMs' pages, device
/// addresses and address bytes; the expanders' pins and registers (table 3-3); the PCA9685's prescale, ticks and
/// counts. What they do before they are set up, or made with default, which reaches no hardware; what reaches
/// ChipSharp.Hardware, which throws here. And in a program for the Uno (no heap): <c>chipsharp check</c> clean, no
/// heap, only what the program calls compiled, over the bus and pin functions of the runtime only.
/// These are the parts' only tests for now: builds, sizes and runs on each chip, in the simulators and on boards, come
/// later.
/// </summary>
public sealed class BusPartsLogicTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly string[] Parts =
        ["Hc595", "Hc165", "Mcp3008", "Ds3231", "At24c", "Pcf8574", "Mcp23017", "Pca9685"];

    [Fact]
    public void Each_part_is_a_struct_of_a_few_bytes_but_the_DS3231_a_static_class_as_the_DS1307()
    {
        Assert.Equal(8, Unsafe.SizeOf<Hc595>());
        Assert.Equal(4, Unsafe.SizeOf<Hc165>());
        Assert.Equal(3, Unsafe.SizeOf<Mcp3008>());
        Assert.Equal(4, Unsafe.SizeOf<At24c>());
        Assert.Equal(3, Unsafe.SizeOf<Pcf8574>());
        Assert.Equal(8, Unsafe.SizeOf<Mcp23017>());
        Assert.Equal(6, Unsafe.SizeOf<Pca9685>());
        foreach (var type in new[] { typeof(Hc165), typeof(Mcp3008), typeof(At24c) })
        {
            Assert.NotNull(type.GetCustomAttribute<IsReadOnlyAttribute>());
        }

        // the ones that keep what they wrote (a shadow) or what Open set are not readonly
        foreach (var type in new[] { typeof(Hc595), typeof(Pcf8574), typeof(Mcp23017), typeof(Pca9685) })
        {
            Assert.Null(type.GetCustomAttribute<IsReadOnlyAttribute>());
        }

        Assert.True(typeof(Ds3231).IsAbstract && typeof(Ds3231).IsSealed);
        Assert.All(Parts, name => Assert.Equal("ChipSharp.Components", typeof(Lcd).Assembly.GetType("ChipSharp.Components." + name)!.Namespace));
    }

    [Fact]
    public void Their_members_are_these_with_short_names()
    {
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 latch, Int32 count = 1)", "Byte(UInt32 outputs, Int32 chip)",
                "Pins(Int32 data, Int32 clock, Int32 latch, Int32 count = 1)", "Set(UInt32 outputs, Int32 output, Boolean high)",
                "Shift(UInt32 outputs, Byte value, Int32 count)", "Write(Byte value)", "Write(Int32 output, Boolean high)",
                "Write(ReadOnlySpan`1 values)", "get_Outputs()",
            ],
            Members(typeof(Hc595)));
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 load, Int32 count = 1)", "Bit(UInt32 inputs, Int32 input)", "Inputs(ReadOnlySpan`1 values)",
                "Pins(Int32 data, Int32 clock, Int32 load, Int32 count = 1)", "Read()", "Read(Span`1 values)", "ReadAll()",
            ],
            Members(typeof(Hc165)));
        Assert.Equal(
            [
                ".ctor(Int32 bus, Int32 cs, Boolean twelveBits = False)",
                "Command(Int32 channel, Boolean single, Boolean twelveBits, Span`1 frame)",
                "Decode(ReadOnlySpan`1 answer, Boolean twelveBits)", "Millivolts(Int32 channel, Int32 referenceMillivolts)",
                "Read(Int32 channel)", "ReadDifferential(Int32 pair)",
            ],
            Members(typeof(Mcp3008)));
        Assert.Equal(
            [
                "Alarm(Int32 hour, Int32 minute, Int32 second)", "AlarmFired()",
                "AlarmRegisters(Int32 hour, Int32 minute, Int32 second, Span`1 registers)", "FromRegisters(ReadOnlySpan`1 registers)",
                "Open(Int32 bus, Int32 address = 104)", "Quarters(Byte whole, Byte fraction)", "Read()",
                "ToRegisters(DateTime time, Span`1 registers)", "Write(DateTime time)", "get_Celsius()", "get_CelsiusQuarters()",
                "get_LostPower()",
            ],
            Members(typeof(Ds3231)));
        Assert.Equal(
            [
                // the no-hex wave's constructors by address pins (AddressPins) beside the ones by number
                ".ctor(Int32 bus, AddressPins pins, Int32 size = 4096)", ".ctor(Int32 bus, Int32 address = 80, Int32 size = 4096)",
                "Chunk(Int32 address, Int32 remaining, Int32 pageSize)",
                "DeviceAddress(Int32 baseAddress, Int32 memoryAddress, Int32 size)", "Header(Int32 memoryAddress, Int32 size, Span`1 header)",
                "Open()", "PageSize(Int32 size)", "Read(Int32 address)", "Read(Int32 address, Span`1 data)",
                "Write(Int32 address, Byte value)", "Write(Int32 address, ReadOnlySpan`1 data)", "get_Size()",
            ],
            Members(typeof(At24c)));
        Assert.Equal(
            [
                ".ctor(Int32 bus, AddressPins pins, Pcf8574Chip chip = Pcf8574)", ".ctor(Int32 bus, Int32 address = 32)",
                "Bit(Int32 levels, Int32 pin)", "Open()", "Read()", "Read(Int32 pin)",
                "With(Byte value, Int32 pin, Boolean high)", "Write(Byte value)", "Write(Int32 pin, Boolean high)", "get_Outputs()",
            ],
            Members(typeof(Pcf8574)));
        Assert.Equal(
            [
                ".ctor(Int32 bus, AddressPins pins)", ".ctor(Int32 bus, Int32 address = 32)", "Bit(Int32 pin)", "Changed()",
                "Input(Int32 pin, Boolean pullUp = False)",
                "Open()", "Output(Int32 pin)", "Read(Int32 pin)", "ReadPorts()", "Register(Int32 portA, Int32 pin)",
                "WatchChanges(UInt16 pins)", "With(UInt16 value, Int32 pin, Boolean set)", "Write(Int32 pin, Boolean high)",
                "WritePorts(UInt16 value)",
            ],
            Members(typeof(Mcp23017)));
        Assert.Equal(
            [
                ".ctor(Int32 bus, AddressPins pins)", ".ctor(Int32 bus, Int32 address = 64)", "Counts(Int32 counts, Span`1 registers)",
                "Duty(Int32 channel, Int32 counts)",
                "Off(Int32 channel)", "Open(Int32 frequency = 50, Int32 oscillator = 25000000)", "Prescale(Int32 frequency, Int32 oscillatorHz = 25000000)",
                "Pulse(Int32 channel, Int32 microseconds)", "Ticks(Int32 microseconds, Int32 prescale, Int32 oscillatorHz)",
            ],
            Members(typeof(Pca9685)));
    }

    // --- 74HC595 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Hc595_a_byte_shows_bit_n_at_Qn_and_in_a_chain_each_chip_takes_the_byte_of_the_one_before()
    {
        Assert.Equal(0x81u, Hc595.Shift(0, 0x81, 1));
        Assert.Equal(0x42u, Hc595.Shift(0x81, 0x42, 1));             // one chip: the old byte leaves the chain
        Assert.Equal(0x8142u, Hc595.Shift(0x81, 0x42, 2));           // two: the nearest takes the new one
        Assert.Equal(0x8142u, Hc595.Shift(0xAA81, 0x42, 2));         // the farthest one's 0xAA leaves
        Assert.Equal(0x22334455u, Hc595.Shift(0x11223344, 0x55, 4));
        Assert.Equal(0x334455u, Hc595.Shift(0x11223344, 0x55, 3));
        Assert.Equal(0x55u, Hc595.Shift(0x11223344, 0x55, 0));       // none: as one

        // SevenSegment's patterns as they are: 7 is A, B and C at Q0, Q1 and Q2
        Assert.Equal(0x07, Hc595.Byte(Hc595.Shift(0, SevenSegment.Pattern(7), 1), 0));
        Assert.Equal(0x44, Hc595.Byte(0x11223344, 0));
        Assert.Equal(0x11, Hc595.Byte(0x11223344, 3));
    }

    [Fact]
    public void Hc595_the_bytes_sent_farthest_chip_first_and_MSB_first_land_as_a_chain_of_74HC595s_shows_them()
    {
        // the bytes as Write(values) sends them (values[0] the nearest chip, sent last), each MSB first, into a chain
        // modelled bit by bit as the datasheet's function table has it; then what Shift kept as Outputs
        byte[][] cases = [[0x81], [0x81, 0x00], [0x01, 0x02, 0x03], [0xDE, 0xAD, 0xBE, 0xEF], [0x5A, 0xA5, 0x0F]];
        foreach (var values in cases)
        {
            var chain = new byte[values.Length];
            uint outputs = 0;
            for (var chip = values.Length - 1; chip >= 0; chip--)
            {
                ShiftIn(chain, values[chip]);
                outputs = Hc595.Shift(outputs, values[chip], Math.Min(values.Length, 4));
            }

            Assert.Equal(values, chain);
            for (var chip = 0; chip < Math.Min(values.Length, 4); chip++)
            {
                Assert.Equal(values[chip], Hc595.Byte(outputs, chip));
            }
        }

        // Write(output, high) sends the shadow's bytes the same way round
        var shadow = Hc595.Set(Hc595.Set(0, 3, true), 12, true);
        var model = new byte[2];
        ShiftIn(model, Hc595.Byte(shadow, 1));
        ShiftIn(model, Hc595.Byte(shadow, 0));
        Assert.Equal([0x08, 0x10], model);
    }

    [Fact]
    public void Hc595_Shift_keeps_the_chains_bytes_as_a_mask_of_its_length_would()
    {
        var random = new Random(595);
        foreach (var count in new[] { int.MinValue, -1, 0, 1, 2, 3, 4, 5, 9, int.MaxValue })
        {
            var chain = count <= 1 ? 0xFFu : count == 2 ? 0xFFFFu : count == 3 ? 0xFF_FFFFu : 0xFFFF_FFFFu;
            for (var i = 0; i < 200; i++)
            {
                var outputs = (uint)random.NextInt64(0, 1L << 32);
                var value = (byte)random.Next(256);
                Assert.Equal(((outputs << 8) | value) & chain, Hc595.Shift(outputs, value, count));
            }
        }
    }

    [Fact]
    public void Hc595_Set_changes_one_output_of_up_to_four_chips_and_ignores_the_others()
    {
        Assert.Equal(0x08u, Hc595.Set(0, 3, true));
        Assert.Equal(0x00u, Hc595.Set(0x08, 3, false));
        Assert.Equal(0x8000_0089u, Hc595.Set(0x89, 31, true));
        Assert.Equal(0x0000_0100u, Hc595.Set(0, 8, true));          // the next chip's Q0
        Assert.All(new[] { -1, 32, 100, int.MinValue }, output => Assert.Equal(0x89u, Hc595.Set(0x89, output, true)));
    }

    [Fact]
    public void Hc595_on_dotnet_its_logic_runs_and_a_register_reaches_Pin_which_runs_on_a_chip()
    {
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Hc595(bus: 0, latch: 17)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => Hc595.Pins(data: 2, clock: 3, latch: 4)).Message);

        // made with default: no pins, so it sends nothing, but its latch is still a Pin.Write (of pin -1, ignored)
        Assert.Equal(0u, default(Hc595).Outputs);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => default(Hc595).Write(0x81)).Message);
    }

    // --- 74HC165 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Hc165_read_H_first_before_each_clock_a_chain_gives_the_nearest_chip_first()
    {
        // each chip's inputs (bit 0 for A to bit 7 for H), the first the nearest one; read as the driver reads it from
        // a chain modelled bit by bit (load, then QH before each rising clock)
        byte[][] cases = [[0x80], [0x01], [0x12, 0x34], [0xA5, 0x0F, 0xF0], [0x01, 0x02, 0x04, 0x08]];
        foreach (var inputs in cases)
        {
            var read = ReadChain(inputs);
            Assert.Equal(inputs, read);
            Assert.Equal(inputs.Select((b, i) => (uint)b << (8 * i)).Aggregate(0u, (a, b) => a | b), Hc165.Inputs(read));
        }

        Assert.Equal(0x3412u, Hc165.Inputs([0x12, 0x34]));
        Assert.Equal(0x04030201u, Hc165.Inputs([1, 2, 3, 4, 5]));   // the fifth is left out
        Assert.Equal(0u, Hc165.Inputs([]));
        Assert.True(Hc165.Bit(0x3412, 1));                           // the nearest chip's B
        Assert.True(Hc165.Bit(0x3412, 10));                          // the next one's C
        Assert.False(Hc165.Bit(0x3412, 0));
        Assert.True(Hc165.Bit(0x8000_0000, 31));
        Assert.All(new[] { -1, 32, 64 }, input => Assert.False(Hc165.Bit(uint.MaxValue, input)));
    }

    [Fact]
    public void Hc165_on_dotnet_a_register_reaches_Pin_which_runs_on_a_chip()
    {
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Hc165(bus: 0, load: 17)).Message);
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => Hc165.Pins(data: 2, clock: 3, load: 4)).Message);

        // made with default: no pins, it reads 0 and reaches nothing
        Assert.Equal(0, default(Hc165).Read());
        Assert.Equal(0u, default(Hc165).ReadAll());
    }

    // --- MCP3008 / MCP3208 -----------------------------------------------------------------------------------------

    [Fact]
    public void Mcp3008_the_frames_ask_for_each_input_as_figure_6_1_has_them()
    {
        Assert.Equal([0x01, 0x80, 0x00], Frame(0, single: true, twelveBits: false));
        Assert.Equal([0x01, 0x90, 0x00], Frame(1, single: true, twelveBits: false));
        Assert.Equal([0x01, 0xF0, 0x00], Frame(7, single: true, twelveBits: false));
        Assert.Equal([0x01, 0x00, 0x00], Frame(0, single: false, twelveBits: false));
        Assert.Equal([0x01, 0x70, 0x00], Frame(7, single: false, twelveBits: false));

        Assert.Equal([0x06, 0x00, 0x00], Frame(0, single: true, twelveBits: true));
        Assert.Equal([0x06, 0xC0, 0x00], Frame(3, single: true, twelveBits: true));
        Assert.Equal([0x07, 0x40, 0x00], Frame(5, single: true, twelveBits: true));
        Assert.Equal([0x07, 0xC0, 0x00], Frame(7, single: true, twelveBits: true));
        Assert.Equal([0x04, 0x40, 0x00], Frame(1, single: false, twelveBits: true));
        Assert.Equal([0x01, 0x80, 0x00], Frame(8, single: true, twelveBits: false));   // only bits 0 to 2

        Assert.Equal(1023, Mcp3008.Decode([0xFF, 0xFF, 0xFF], twelveBits: false));
        Assert.Equal(0x234, Mcp3008.Decode([0x00, 0xFE, 0x34], twelveBits: false));
        Assert.Equal(0xBCD, Mcp3008.Decode([0xFF, 0xFB, 0xCD], twelveBits: true));
        Assert.Equal(0, Mcp3008.Decode([0xFF, 0xF0, 0x00], twelveBits: true));
    }

    [Fact]
    public void Mcp3008_a_converter_modelled_bit_by_bit_takes_the_frame_and_its_answer_decodes_to_the_reading()
    {
        // the start bit, SGL/DIFF, D2 to D0, a clock and a half of sampling, the null bit, then the reading MSB first
        // (MCP3008 DS21295 and MCP3208 DS21298, figure 6-1), for every input, both kinds, both chips, three readings
        foreach (var twelveBits in new[] { false, true })
        {
            foreach (var single in new[] { true, false })
            {
                for (var channel = 0; channel < 8; channel++)
                {
                    foreach (var reading in new[] { 0, 1, 0x155, twelveBits ? 4095 : 1023 })
                    {
                        var frame = new byte[3];
                        Mcp3008.Command(channel, single, twelveBits, frame);
                        var (asked, answer) = Convert(frame, reading, twelveBits ? 12 : 10);
                        Assert.Equal((single, channel), asked);
                        Assert.Equal(reading, Mcp3008.Decode(answer, twelveBits));
                    }
                }
            }
        }
    }

    [Fact]
    public void Mcp3008_on_dotnet_a_converter_reaches_Pin_and_one_made_with_default_or_asked_for_no_input_reads_minus_1()
    {
        Assert.StartsWith("ChipSharp.Hardware.Pin.Output runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Mcp3008(bus: 0, cs: 17)).Message);
        Assert.Equal(-1, default(Mcp3008).Read(0));
        Assert.Equal(-1, default(Mcp3008).ReadDifferential(0));
        Assert.Equal(-1, default(Mcp3008).Millivolts(0, 3300));
        Assert.Equal(-1, default(Mcp3008).Read(8));
    }

    // --- DS3231 ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Ds3231_a_time_is_its_seven_BCD_registers_with_the_Century_bit_for_2100_on()
    {
        Assert.Equal([0x00, 0x00, 0x18, 0x06, 0x27, 0x11, 0x26], Registers(new DateTime(2026, 11, 27, 18, 0, 0)));
        Assert.Equal([0x59, 0x59, 0x23, 0x05, 0x31, 0x12, 0x99], Registers(new DateTime(2099, 12, 31, 23, 59, 59)));
        Assert.Equal([0x00, 0x00, 0x00, 0x06, 0x01, 0x81, 0x00], Registers(new DateTime(2100, 1, 1)));
        Assert.Equal([0x07, 0x08, 0x09, 0x03, 0x29, 0x02, 0x00], Registers(new DateTime(2000, 2, 29, 9, 8, 7, 999)));

        Assert.Equal(new DateTime(2026, 11, 27, 18, 0, 0), Ds3231.FromRegisters([0x00, 0x00, 0x18, 0x06, 0x27, 0x11, 0x26]));
        Assert.Equal(new DateTime(2100, 1, 1), Ds3231.FromRegisters([0x00, 0x00, 0x00, 0x06, 0x01, 0x81, 0x00]));
        Assert.Equal(DateTimeKind.Unspecified, Ds3231.FromRegisters([0, 0, 0, 1, 1, 1, 0]).Kind);

        // the 12-hour form, as another program may have set it: 11 PM, 12 AM, 12 PM, 1 AM
        Assert.Equal(23, Ds3231.FromRegisters([0, 0, 0x40 | 0x20 | 0x11, 1, 1, 1, 0x26]).Hour);
        Assert.Equal(0, Ds3231.FromRegisters([0, 0, 0x40 | 0x12, 1, 1, 1, 0x26]).Hour);
        Assert.Equal(12, Ds3231.FromRegisters([0, 0, 0x40 | 0x20 | 0x12, 1, 1, 1, 0x26]).Hour);
        Assert.Equal(1, Ds3231.FromRegisters([0, 0, 0x40 | 0x01, 1, 1, 1, 0x26]).Hour);

        // registers that hold no date: default
        Assert.Equal(default, Ds3231.FromRegisters([0x60, 0, 0, 1, 1, 1, 0]));
        Assert.Equal(default, Ds3231.FromRegisters([0, 0, 0x24, 1, 1, 1, 0]));
        Assert.Equal(default, Ds3231.FromRegisters([0, 0, 0, 1, 0x30, 0x02, 0x26]));
        Assert.Equal(default, Ds3231.FromRegisters([0, 0, 0, 1, 0x01, 0x13, 0x26]));
        Assert.Equal(default, Ds3231.FromRegisters([0, 0, 0, 1, 0x00, 0x01, 0x26]));
        Assert.Equal(default, Ds3231.FromRegisters([0, 0, 0, 1, 0x29, 0x82, 0x00]));   // 29 February 2100: no such day

        // every hour of a few years both ways, to the second
        for (var time = new DateTime(2023, 12, 31, 0, 0, 1); time < new DateTime(2025, 1, 2); time = time.AddMinutes(61.5))
        {
            Assert.Equal(time, Ds3231.FromRegisters(Registers(time)));
        }

        Assert.Equal(new DateTime(2199, 12, 31, 23, 59, 59), Ds3231.FromRegisters(Registers(new DateTime(2199, 12, 31, 23, 59, 59))));
    }

    [Fact]
    public void Ds3231_works_the_date_out_of_the_ticks_as_DateTime_does_for_every_day_and_any_year()
    {
        // ToRegisters takes the day and the second from the ticks itself, FromRegisters makes the ticks itself: both as
        // DateTime's own members and checks have them, for every day of 2000 to 2199 at a time that moves through the
        // day, and from ToRegisters for days of any year
        var registers = new byte[7];
        var second = 0;
        for (var date = new DateTime(2000, 1, 1); date.Year < 2200; date = date.AddDays(1))
        {
            var time = date.AddSeconds(second);
            second = (second + 4_637) % 86_400;
            Ds3231.ToRegisters(time, registers);
            Assert.Equal(DateTimeRegisters(time), registers);
            Assert.Equal(time, Ds3231.FromRegisters(registers));
        }

        foreach (var time in new[]
        {
            DateTime.MinValue, DateTime.MaxValue, new DateTime(1, 3, 1), new DateTime(1600, 2, 29, 12, 0, 0),
            new DateTime(1900, 2, 28, 23, 59, 59), new DateTime(1999, 12, 31, 23, 59, 59), new DateTime(2200, 3, 1),
            new DateTime(2400, 2, 29), new DateTime(9999, 12, 31), new DateTime(2026, 11, 29, 13, 14, 15, 999),
        })
        {
            Ds3231.ToRegisters(time, registers);
            Assert.Equal(DateTimeRegisters(time), registers);
        }

        for (var days = 0; days < 3_652_059; days += 997)
        {
            Ds3231.ToRegisters(new DateTime(days * TimeSpan.TicksPerDay), registers);
            Assert.Equal(DateTimeRegisters(new DateTime(days * TimeSpan.TicksPerDay)), registers);
        }
    }

    [Fact]
    public void Ds3231_FromRegisters_reads_registers_that_are_no_BCD_as_DateTimes_checks_did()
    {
        // a register that is no BCD (0xA5 is "105") gives a year up to 2265, and a day or month DaysInMonth refuses
        // gives default, as when the driver made the DateTime from its year, month and day
        foreach (var year in new byte[] { 0x00, 0x04, 0x99, 0x9A, 0xA0, 0xA4, 0xAF, 0xFF })
        {
            foreach (var century in new[] { 0, 0x80 })
            {
                for (var month = 0; month <= 0x1F; month++)
                {
                    foreach (var day in new byte[] { 0x00, 0x01, 0x28, 0x29, 0x2A, 0x30, 0x31, 0x32, 0x3F })
                    {
                        byte[] read = [0x59, 0x07, 0x23, 0x01, day, (byte)(century | month), year];
                        Assert.Equal(CheckedTime(read), Ds3231.FromRegisters(read));
                    }
                }
            }
        }
    }

    [Fact]
    public void Ds3231_the_daily_alarm_sets_A1M4_only_and_the_temperature_is_quarters_of_a_degree()
    {
        var alarm = new byte[4];
        Ds3231.AlarmRegisters(6, 30, 0, alarm);
        Assert.Equal([0x00, 0x30, 0x06, 0x80], alarm);
        Ds3231.AlarmRegisters(23, 59, 59, alarm);
        Assert.Equal([0x59, 0x59, 0x23, 0x80], alarm);

        Assert.Equal(101, Ds3231.Quarters(0x19, 0x40));              // 25.25 C
        Assert.Equal(-41, Ds3231.Quarters(0xF5, 0xC0));              // -11 + 0.75: -10.25 C
        Assert.Equal(0, Ds3231.Quarters(0x00, 0x00));
        Assert.Equal(-1, Ds3231.Quarters(0xFF, 0xC0));               // -0.25 C
        Assert.Equal(511, Ds3231.Quarters(0x7F, 0xC0));
        Assert.Equal(-512, Ds3231.Quarters(0x80, 0x00));
        Assert.Equal(101, Ds3231.Quarters(0x19, 0x7F));              // bits 5 to 0 of 0x12 are not the temperature's
    }

    [Fact]
    public void Ds3231_before_Open_it_does_nothing_on_dotnet_and_Open_reaches_I2c_which_runs_on_a_chip()
    {
        Assert.Equal(default, Ds3231.Read());
        Assert.False(Ds3231.Write(new DateTime(2026, 1, 1)));
        Assert.True(Ds3231.LostPower);
        Assert.Equal(int.MinValue, Ds3231.CelsiusQuarters);
        Assert.True(double.IsNaN(Ds3231.Celsius));
        Assert.False(Ds3231.Alarm(6, 30, 0));
        Assert.False(Ds3231.AlarmFired());
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => Ds3231.Open(0)).Message);
        Assert.Equal(default, Ds3231.Read());
    }

    // --- AT24C -----------------------------------------------------------------------------------------------------

    [Fact]
    public void At24c_the_page_of_each_size_and_a_write_split_at_every_page_end()
    {
        Assert.Equal([8, 8, 16, 16, 16, 32, 32, 64, 64, 128],
            new[] { 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536 }.Select(At24c.PageSize));
        Assert.All(new[] { 0, 1, 100, 3000, 4095, 131072, -256 }, size => Assert.Equal(0, At24c.PageSize(size)));

        // 20 bytes at 0x10 of a 24C02: 8, 8 and 4
        Assert.Equal([(0x10, 8), (0x18, 8), (0x20, 4)], Chunks(0x10, 20, 8));
        Assert.Equal([(0x1E, 2), (0x20, 32), (0x40, 1)], Chunks(0x1E, 35, 32));
        Assert.Equal([(0x7F, 1)], Chunks(0x7F, 1, 128));
        Assert.Equal([(0, 128), (128, 128)], Chunks(0, 256, 128));

        // every start and length of up to three pages, for every page size: no chunk crosses a page end, each after the
        // first starts at a page's start, and together they are the bytes asked for
        foreach (var page in new[] { 8, 16, 32, 64, 128 })
        {
            for (var address = 0; address < 2 * page; address++)
            {
                for (var length = 1; length <= 3 * page; length++)
                {
                    var chunks = Chunks(address, length, page);
                    Assert.Equal(length, chunks.Sum(chunk => chunk.Length));
                    Assert.All(chunks, chunk => Assert.Equal(chunk.Address / page, (chunk.Address + chunk.Length - 1) / page));
                    Assert.All(chunks.Skip(1), chunk => Assert.Equal(0, chunk.Address % page));
                }
            }
        }
    }

    [Fact]
    public void At24c_the_small_parts_take_bits_8_to_10_in_the_device_address_and_the_large_ones_two_address_bytes()
    {
        Assert.Equal(0x55, At24c.DeviceAddress(0x50, 0x5AB, 2048));   // a 24C16: block 5
        Assert.Equal(0x57, At24c.DeviceAddress(0x50, 0x7FF, 2048));
        Assert.Equal(0x51, At24c.DeviceAddress(0x50, 0x1FF, 512));    // a 24C04: block 1
        Assert.Equal(0x53, At24c.DeviceAddress(0x50, 0x3FF, 1024));
        Assert.Equal(0x50, At24c.DeviceAddress(0x50, 0xFF, 256));
        Assert.Equal(0x57, At24c.DeviceAddress(0x57, 0xFFF, 4096));   // the AT24C32 of a ZS-042 module
        Assert.Equal(0x50, At24c.DeviceAddress(0x50, 0xFFFF, 65536));

        var header = new byte[2];
        Assert.Equal(2, At24c.Header(0x1234, 4096, header));
        Assert.Equal([0x12, 0x34], header);
        Assert.Equal(2, At24c.Header(0xFFFF, 65536, header));
        Assert.Equal([0xFF, 0xFF], header);
        Assert.Equal(1, At24c.Header(0x5AB, 2048, header));
        Assert.Equal(0xAB, header[0]);
        Assert.Equal(1, At24c.Header(0x10, 256, header));
        Assert.Equal(0x10, header[0]);
    }

    [Fact]
    public void At24c_a_size_that_is_no_AT24Cs_or_default_says_false_on_dotnet_and_Open_reaches_I2c()
    {
        Assert.Equal(4096, new At24c(0, 0x57, 4096).Size);
        Assert.Equal(256, new At24c(0, size: 256).Size);
        Assert.Equal(0, new At24c(0, 0x50, 3000).Size);
        Assert.Equal(0, default(At24c).Size);

        var none = new At24c(0, 0x50, 3000);
        Assert.False(none.Open());
        Assert.False(none.Write(0, 42));
        Assert.Equal(-1, none.Read(0));
        Assert.False(default(At24c).Write(0, [1, 2, 3]));
        Assert.False(default(At24c).Read(0, new byte[4]));

        // outside the memory, or empty: false before the bus
        var memory = new At24c(0, 0x50, 256);
        Assert.False(memory.Write(250, [1, 2, 3, 4, 5, 6, 7]));
        Assert.False(memory.Write(-1, 42));
        Assert.False(memory.Read(0, []));
        Assert.Equal(-1, memory.Read(256));
        Assert.StartsWith("ChipSharp.Hardware.I2c.Probe runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => memory.Open()).Message);
        Assert.StartsWith("ChipSharp.Hardware.I2c.WriteRead runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => memory.Read(255)).Message);
    }

    // --- PCF8574 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Pcf8574_a_pin_is_its_bit_in_the_byte_and_the_others_stay()
    {
        Assert.Equal(0xF7, Pcf8574.With(0xFF, 3, false));
        Assert.Equal(0xFF, Pcf8574.With(0xF7, 3, true));
        Assert.Equal(0x80, Pcf8574.With(0x00, 7, true));
        Assert.Equal(0x01, Pcf8574.With(0x00, 0, true));
        Assert.All(new[] { -1, 8, 100 }, pin => Assert.Equal(0x5A, Pcf8574.With(0x5A, pin, true)));
        Assert.True(Pcf8574.Bit(0x80, 7));
        Assert.False(Pcf8574.Bit(0x7F, 7));
        Assert.All(new[] { -1, 8, 31 }, pin => Assert.False(Pcf8574.Bit(-1, pin)));
    }

    [Fact]
    public void Pcf8574_it_keeps_what_it_wrote_and_one_made_with_default_answers_nothing_on_dotnet()
    {
        Assert.Equal(0xFF, new Pcf8574(0, 0x27).Outputs);           // as at power-on

        var none = default(Pcf8574);
        Assert.False(none.Open());
        Assert.False(none.Write(0xF0));
        Assert.Equal(0xF0, none.Outputs);
        Assert.False(none.Write(0, true));
        Assert.Equal(0xF1, none.Outputs);
        Assert.False(none.Write(8, true));                           // no pin 8: nothing changes
        Assert.Equal(0xF1, none.Outputs);
        Assert.Equal(-1, none.Read());
        Assert.False(none.Read(0));

        var port = new Pcf8574(0, 0x20);
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => port.Open()).Message);
        Assert.StartsWith("ChipSharp.Hardware.I2c.Read runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => port.Read()).Message);
    }

    // --- MCP23017 --------------------------------------------------------------------------------------------------

    [Fact]
    public void Mcp23017_each_pins_register_and_bit_are_table_3_3s_in_BANK_0()
    {
        // table 3-3 (IOCON.BANK = 0): each port A register, then its port B one
        (string Name, int A)[] registers =
        [
            ("IODIR", 0x00), ("IPOL", 0x02), ("GPINTEN", 0x04), ("DEFVAL", 0x06), ("INTCON", 0x08), ("IOCON", 0x0A),
            ("GPPU", 0x0C), ("INTF", 0x0E), ("INTCAP", 0x10), ("GPIO", 0x12), ("OLAT", 0x14),
        ];
        foreach (var (name, a) in registers)
        {
            for (var pin = 0; pin < 16; pin++)
            {
                Assert.True(Mcp23017.Register(a, pin) == (pin < 8 ? a : a + 1), $"{name} of pin {pin}");
            }
        }

        Assert.Equal(Enumerable.Range(0, 16).Select(pin => 1 << (pin % 8)), Enumerable.Range(0, 16).Select(Mcp23017.Bit));
        Assert.Equal(0xFFFE, Mcp23017.With(0xFFFF, 0, false));
        Assert.Equal(0x8000, Mcp23017.With(0, 15, true));
        Assert.Equal(0x0100, Mcp23017.With(0, 8, true));
        Assert.All(new[] { -1, 16, 100 }, pin => Assert.Equal(0x1234, Mcp23017.With(0x1234, pin, true)));
    }

    [Fact]
    public void Mcp23017_refuses_GPA7_and_GPB7_as_inputs_and_one_made_with_default_answers_nothing_on_dotnet()
    {
        var pins = new Mcp23017(0, 0x20);
        Assert.False(pins.Input(7));
        Assert.False(pins.Input(15, pullUp: true));
        Assert.False(pins.Input(16));
        Assert.False(pins.Output(-1));
        Assert.False(pins.Write(16, true));
        Assert.False(pins.Read(16));
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => pins.Open()).Message);
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => pins.Input(6)).Message);

        var none = default(Mcp23017);
        Assert.False(none.Open());
        Assert.False(none.Output(0));
        Assert.False(none.Input(0, pullUp: true));
        Assert.False(none.Write(0, true));
        Assert.False(none.Read(0));
        Assert.False(none.WritePorts(0xFFFF));
        Assert.Equal(-1, none.ReadPorts());
        Assert.False(none.WatchChanges(0x00FF));
        Assert.Equal(-1, none.Changed());
    }

    // --- PCA9685 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Pca9685_the_prescale_is_equation_1s_and_a_pulse_is_ticks_of_the_oscillator()
    {
        Assert.Equal(121, Pca9685.Prescale(50));
        Assert.Equal(5, Pca9685.Prescale(1000));
        Assert.Equal(30, Pca9685.Prescale(200));                     // 0x1E, the power-on value
        Assert.Equal(3, Pca9685.Prescale(1526));
        Assert.Equal(3, Pca9685.Prescale(1600));                     // kept within 3 to 255
        Assert.Equal(253, Pca9685.Prescale(24));
        Assert.Equal(255, Pca9685.Prescale(23));
        Assert.Equal(255, Pca9685.Prescale(0));
        Assert.Equal(255, Pca9685.Prescale(-50));
        Assert.Equal(131, Pca9685.Prescale(50, 27_000_000));         // a board's oscillator measured at 27 MHz

        // equation 1 itself, rounded, for every frequency it makes
        for (var frequency = 24; frequency <= 1526; frequency++)
        {
            var exact = (int)Math.Round(25_000_000.0 / (4096.0 * frequency), MidpointRounding.AwayFromZero) - 1;
            Assert.Equal(Math.Clamp(exact, 3, 255), Pca9685.Prescale(frequency));
        }

        Assert.Equal(307, Pca9685.Ticks(1500, 121, 25_000_000));     // 0x133
        Assert.Equal(205, Pca9685.Ticks(1000, 121, 25_000_000));
        Assert.Equal(410, Pca9685.Ticks(2000, 121, 25_000_000));
        Assert.Equal(0, Pca9685.Ticks(0, 121, 25_000_000));
        Assert.Equal(0, Pca9685.Ticks(-5, 121, 25_000_000));
        Assert.Equal(4096, Pca9685.Ticks(30_000, 121, 25_000_000));  // longer than a period: always on
        Assert.Equal(4096, Pca9685.Ticks(int.MaxValue, 255, 27_000_000));
        for (var microseconds = 1; microseconds <= 20_000; microseconds += 7)
        {
            var exact = (int)Math.Round(microseconds * 25.0 / 122, MidpointRounding.AwayFromZero);
            Assert.Equal(Math.Min(exact, 4096), Pca9685.Ticks(microseconds, 121, 25_000_000));
        }
    }

    [Fact]
    public void Pca9685_counts_are_on_at_0_and_off_at_the_counts_with_the_always_bits_at_the_ends()
    {
        Assert.Equal([0x00, 0x00, 0x33, 0x01], Counts(307));
        Assert.Equal([0x00, 0x00, 0xFF, 0x0F], Counts(4095));
        Assert.Equal([0x00, 0x00, 0x01, 0x00], Counts(1));
        Assert.Equal([0x00, 0x00, 0x00, 0x10], Counts(0));           // OFF_H bit 4: always off
        Assert.Equal([0x00, 0x00, 0x00, 0x10], Counts(-1));
        Assert.Equal([0x00, 0x10, 0x00, 0x00], Counts(4096));        // ON_H bit 4: always on
        Assert.Equal([0x00, 0x10, 0x00, 0x00], Counts(10_000));
    }

    [Fact]
    public void Pca9685_on_dotnet_a_channel_outside_0_to_15_or_a_board_made_with_default_says_false()
    {
        var servos = new Pca9685(0);
        Assert.False(servos.Duty(16, 100));
        Assert.False(servos.Pulse(-1, 1500));
        Assert.False(default(Pca9685).Duty(0, 100));
        Assert.False(default(Pca9685).Open());
        Assert.False(default(Pca9685).Off(0));
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => servos.Open(50)).Message);
    }

    // --- in a program ----------------------------------------------------------------------------------------------

    [Fact]
    public void On_the_Uno_every_part_passes_the_check_with_no_heap_over_the_runtimes_bus_and_pin_functions_only()
    {
        var uno = Shipped.Load("uno");
        var assembly = Load("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static Hc595 leds;
                static Pcf8574 port;

                static void Main()
                {
                    Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 1_000_000, mode: 0);
                    I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);

                    leds = new Hc595(bus: 0, latch: 10, count: 2);
                    leds.Write(0x81);
                    leds.Write(9, true);
                    Span<byte> pair = stackalloc byte[2];
                    leds.Write(pair);
                    var slow = Hc595.Pins(data: 2, clock: 3, latch: 4);
                    slow.Write(0x42);

                    var keys = new Hc165(bus: 0, load: 9);
                    var panel = Hc165.Pins(data: 5, clock: 6, load: 7, count: 2);
                    var pressed = keys.Read() + (int)panel.ReadAll();
                    panel.Read(pair);

                    var adc = new Mcp3008(bus: 0, cs: 8);
                    var level = adc.Read(0) + adc.ReadDifferential(1) + adc.Millivolts(2, 5000);

                    if (Ds3231.Open(0) && !Ds3231.LostPower)
                    {
                        Clock.Start(Ds3231.Read());
                    }

                    Ds3231.Write(new DateTime(2026, 11, 29, 12, 0, 0));
                    Ds3231.Alarm(6, 30, 0);
                    var fired = Ds3231.AlarmFired();
                    var quarters = Ds3231.CelsiusQuarters;

                    var memory = new At24c(bus: 0, address: 0x57, size: 4096);
                    if (memory.Open())
                    {
                        memory.Write(0x10, pair);
                        memory.Write(0x20, 42);
                        memory.Read(0x10, pair);
                        level += memory.Read(0x20);
                    }

                    port = new Pcf8574(bus: 0, address: 0x20);
                    port.Open();
                    port.Write(3, false);
                    var button = port.Read(7) || port.Read() > 0;

                    var pins = new Mcp23017(bus: 0, address: 0x21);
                    pins.Open();
                    pins.Output(0);
                    pins.Write(0, true);
                    pins.Input(8, pullUp: true);
                    pins.WatchChanges(0x0100);
                    var changed = pins.Changed() + pins.ReadPorts();
                    pins.WritePorts(0x00FF);
                    button |= pins.Read(8);

                    var servos = new Pca9685(bus: 0);
                    servos.Open(50);
                    servos.Pulse(0, 1500);
                    servos.Duty(15, 1024);
                    servos.Off(1);

                    Pin.Output(13);
                    Pin.Write(13, button || fired || pressed + level + changed + quarters > 0);
                }
            }
            """);

        var check = WholeProgramPass.Check(assembly, uno);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, uno);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        // the runtime's bus, pin and wait functions (I2c.WriteRead and Probe are made of I2cWrite and I2cRead), and the
        // date's: none of a part's own
        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiWrite", "ChipSharp.Runtime.SpiRead", "ChipSharp.Runtime.SpiTransfer",
                "ChipSharp.Runtime.I2cOpen", "ChipSharp.Runtime.I2cWrite", "ChipSharp.Runtime.I2cRead",
                "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinInput", "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.PinRead",
                "ChipSharp.Runtime.DelayMicroseconds",
            },
            externals.ToHashSet());
        Assert.DoesNotContain(externals, name => Parts.Any(part => name.Contains(part, StringComparison.Ordinal)));
        Assert.All(Parts, part => Assert.Contains(program.Methods, m => m.DeclaringType.FullName == "ChipSharp.Components." + part));
    }

    [Fact]
    public void A_program_is_compiled_with_only_what_it_calls_of_the_parts_and_one_that_calls_none_has_none()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: 1_000_000, mode: 0);
                    var leds = new Hc595(bus: 0, latch: 10);
                    leds.Write(0x81);
                }
            }
            """), Shipped.Load("uno"));

        var methods = program.Methods.Where(m => m.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal))
            .Select(m => $"{m.DeclaringType.Name}.{m.Name}").ToHashSet();
        Assert.Superset(new HashSet<string> { "Hc595..ctor", "Hc595.Write", "Hc595.Send", "Hc595.Latch", "Hc595.Shifted", "Hc595.Stored" },
            methods);
        Assert.DoesNotContain("Hc595.Set", methods);
        Assert.DoesNotContain("Hc595.Pins", methods);
        Assert.All(methods, name => Assert.StartsWith("Hc595.", name));

        var none = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
                    Pin.Output(13);
                }
            }
            """), Shipped.Load("uno"));
        Assert.DoesNotContain(none.Methods, m => m.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal));
    }

    // --- helpers ---------------------------------------------------------------------------------------------------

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

    /// <summary>
    /// A byte into a chain of 74HC595s, MSB first, as the datasheet's function table moves it: at each SRCLK rise SER
    /// goes into QA and every stage one further on, QH into the next chip's SER; chain[0] the nearest chip, its Q0 in
    /// bit 0.
    /// </summary>
    private static void ShiftIn(byte[] chain, byte value)
    {
        for (var bit = 7; bit >= 0; bit--)
        {
            var serial = (value >> bit) & 1;
            for (var chip = 0; chip < chain.Length; chip++)
            {
                var carry = chain[chip] >> 7;
                chain[chip] = (byte)((chain[chip] << 1) | serial);
                serial = carry;
            }
        }
    }

    /// <summary>
    /// A chain of 74HC165s with <paramref name="inputs"/> (the nearest chip first, bit 0 for A), read as the driver
    /// does: SH/LD low loads A to H (QH shows H), then for each bit QH is read and CLK rises, moving each chip's stages
    /// on (G into H) and the next chip's QH into its SER (the last one's SER tied low); the bytes read, nearest first.
    /// </summary>
    private static byte[] ReadChain(byte[] inputs)
    {
        var stages = (byte[])inputs.Clone();
        var read = new byte[inputs.Length];
        for (var chip = 0; chip < read.Length; chip++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value << 1) | (stages[0] >> 7);
                for (var at = 0; at < stages.Length; at++)
                {
                    var serial = at + 1 < stages.Length ? stages[at + 1] >> 7 : 0;
                    stages[at] = (byte)((stages[at] << 1) | serial);
                }
            }

            read[chip] = (byte)value;
        }

        return read;
    }

    private static byte[] Frame(int channel, bool single, bool twelveBits)
    {
        var frame = new byte[3];
        Mcp3008.Command(channel, single, twelveBits, frame);
        return frame;
    }

    /// <summary>
    /// An MCP3008 (10 bits) or MCP3208 (12) taking <paramref name="frame"/> bit by bit, MSB first, as figure 6-1 has it:
    /// it waits for the first 1 (the start bit), takes SGL/DIFF and D2 to D0 on the next four clocks, samples during
    /// the next one, answers the null bit (0) on the one after and then <paramref name="reading"/> MSB first; what it
    /// was asked for and the bytes it answered.
    /// </summary>
    private static ((bool Single, int Channel) Asked, byte[] Answer) Convert(byte[] frame, int reading, int bits)
    {
        var answer = new byte[frame.Length];
        var start = -1;
        var single = false;
        var channel = 0;
        for (var clock = 0; clock < 8 * frame.Length; clock++)
        {
            var sent = (frame[clock / 8] >> (7 - clock % 8)) & 1;
            var answered = 0;
            if (start < 0)
            {
                start = sent == 1 ? clock : -1;
            }
            else if (clock == start + 1)
            {
                single = sent == 1;
            }
            else if (clock <= start + 4)
            {
                channel = (channel << 1) | sent;
            }
            else if (clock >= start + 7 && clock < start + 7 + bits)
            {
                answered = (reading >> (bits - 1 - (clock - start - 7))) & 1;
            }

            answer[clock / 8] |= (byte)(answered << (7 - clock % 8));
        }

        return ((single, channel), answer);
    }

    /// <summary>The seven registers of <paramref name="time"/> from DateTime's own members, as ToRegisters worked them out before.</summary>
    private static byte[] DateTimeRegisters(DateTime time)
    {
        static byte Bcd(int value) => (byte)(((value / 10) << 4) | (value % 10));
        return
        [
            Bcd(time.Second), Bcd(time.Minute), Bcd(time.Hour), (byte)((int)time.DayOfWeek + 1), Bcd(time.Day),
            (byte)(Bcd(time.Month) | (time.Year is >= 2100 and <= 2199 ? 0x80 : 0)), Bcd(time.Year % 100),
        ];
    }

    /// <summary>The DateTime of the seven registers as FromRegisters worked it out before: with DateTime's checks.</summary>
    private static DateTime CheckedTime(byte[] registers)
    {
        static int Bcd(int value) => (value >> 4) * 10 + (value & 0x0F);
        int second = Bcd(registers[0] & 0x7F), minute = Bcd(registers[1] & 0x7F);
        var hour = (registers[2] & 0x40) != 0
            ? Bcd(registers[2] & 0x1F) % 12 + ((registers[2] & 0x20) != 0 ? 12 : 0)
            : Bcd(registers[2] & 0x3F);
        int day = Bcd(registers[4] & 0x3F), month = Bcd(registers[5] & 0x1F);
        var year = ((registers[5] & 0x80) != 0 ? 2100 : 2000) + Bcd(registers[6]);
        return second > 59 || minute > 59 || hour > 23 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            ? default
            : new DateTime(year, month, day, hour, minute, second);
    }

    private static byte[] Registers(DateTime time)
    {
        var registers = new byte[7];
        Ds3231.ToRegisters(time, registers);
        return registers;
    }

    private static List<(int Address, int Length)> Chunks(int address, int length, int page)
    {
        var chunks = new List<(int, int)>();
        for (var done = 0; done < length;)
        {
            var chunk = At24c.Chunk(address + done, length - done, page);
            chunks.Add((address + done, chunk));
            done += chunk;
        }

        return chunks;
    }

    private static byte[] Counts(int counts)
    {
        var registers = new byte[4];
        Pca9685.Counts(counts, registers);
        return registers;
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "BusParts");
        return IlAssembly.Load(bytes, "BusParts.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
