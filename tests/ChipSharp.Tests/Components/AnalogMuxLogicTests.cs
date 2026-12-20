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
/// ChipSharp.Components' AnalogMux on .NET: its logic, AnalogMuxCore, over a model of select-pin analog multiplexers
/// (<see cref="AnalogMuxModel"/>), against TI's function tables: the CD74HC4051's Table 7-1 (8 channels, S0 to S2), its
/// 4052's and 4053's Tables 7-2 and 7-3 (SCHS122O), the CD74HC4067's Table 4-1 (16 channels, S0 to S3; SCHS209D) and the
/// CD4051B's Table 7-1 (SCHS047O): every channel of 2, 4, 8 and 16, the active-low enable (all off while it is high),
/// no other channel connected while the select pins change when an enable pin is wired (the CD4067B's channels overlap
/// as the address changes, SCHS052D 8.1.1), the wait for the switch to settle before a reading, analog and digital
/// readings, a digital level written through to one channel, a 4052 as two muxes on shared select pins and a 4053 as
/// three on one select pin each. The pins are set up once, in the constructor. What it refuses: a channel it does not
/// have, a reading of the wrong kind, select pins with a gap. The part itself: a struct, its members, made with default
/// or without a select pin it touches nothing, made with pins it reaches ChipSharp.Hardware, which runs on a chip only;
/// and in a program for the Uno, <c>chipsharp check</c> clean, no heap, over the runtime's pin, ADC and wait functions
/// only. Builds, sizes and runs in the simulators and on boards come later.
/// </summary>
public sealed class AnalogMuxLogicTests
{
    private const int Common = 14;                       // the Uno's A0
    private const int Enable = 6;
    private static readonly int[] S = [2, 3, 4, 5];      // S0 to S3 on D2 to D5

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    // --- the part -------------------------------------------------------------------------------------------------

    [Fact]
    public void It_is_a_struct_of_a_few_bytes_with_these_members()
    {
        Assert.True(typeof(AnalogMux).IsValueType);
        Assert.Equal("ChipSharp.Components", typeof(AnalogMux).Namespace);
        Assert.InRange(Unsafe.SizeOf<AnalogMux>(), 1, 16);
        Assert.Null(typeof(AnalogMux).GetCustomAttribute<IsReadOnlyAttribute>());     // it keeps the channel and the common's way
        Assert.Equal(
            [
                ".ctor(Int32 common, Int32 s0, Int32 s1 = -1, Int32 s2 = -1, Int32 s3 = -1, Int32 enable = -1, Boolean analog = True, Int32 settleMicroseconds = 5)",
                "Off()", "Read(Int32 channel)", "ReadDigital(Int32 channel)", "Select(Int32 channel)",
                "Write(Int32 channel, Boolean high)", "get_Channel()", "get_Channels()",
            ],
            Members(typeof(AnalogMux)));

        // the core has the same members, over any pins
        Assert.Equal(
            Members(typeof(AnalogMux)).Where(m => !m.StartsWith(".ctor", StringComparison.Ordinal)),
            Members(typeof(AnalogMuxCore<FakeMuxPins>)).Where(m => !m.StartsWith(".ctor", StringComparison.Ordinal)));
        Assert.Equal(
            ["AnalogInput(Int32 pin)", "AnalogRead(Int32 pin)", "Input(Int32 pin)", "Output(Int32 pin)", "Read(Int32 pin)",
                "Wait(Int32 microseconds)", "Write(Int32 pin, Boolean high)"],
            Members(typeof(IMuxPins)));
        Assert.True(typeof(MuxPins).IsValueType);
        Assert.True(typeof(IMuxPins).IsAssignableFrom(typeof(MuxPins)));
    }

    // --- the truth tables -----------------------------------------------------------------------------------------

    [Theory]                                            // CD74HC4051 Table 7-1: ENABLE L, S2 S1 S0 -> A0 to A7
    [InlineData(0, false, false, false)]
    [InlineData(1, false, false, true)]
    [InlineData(2, false, true, false)]
    [InlineData(3, false, true, true)]
    [InlineData(4, true, false, false)]
    [InlineData(5, true, false, true)]
    [InlineData(6, true, true, false)]
    [InlineData(7, true, true, true)]
    public void Eight_channels_S2_S1_S0_spell_the_channel_with_the_enable_low_as_Table_7_1_has_it(int channel, bool s2, bool s1, bool s0)
    {
        var model = AnalogMuxModel.Of8(Common, [2, 3, 4], Enable);
        var mux = Make(model, s: 3, enable: Enable);
        Assert.Equal(8, mux.Channels);

        Assert.True(mux.Select(channel));
        Assert.Equal([s0, s1, s2], new[] { model.Level(2), model.Level(3), model.Level(4) });
        Assert.False(model.Level(Enable));
        Assert.Equal([channel], model.Connected);
        Assert.Equal(channel, mux.Channel);
        Assert.Equal(0, model.Faults);
    }

    [Theory]                                            // CD74HC4067 Table 4-1: S0 S1 S2 S3, E 0 -> channels 0 to 15
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(1, 1, 0, 0, 0)]
    [InlineData(2, 0, 1, 0, 0)]
    [InlineData(3, 1, 1, 0, 0)]
    [InlineData(4, 0, 0, 1, 0)]
    [InlineData(5, 1, 0, 1, 0)]
    [InlineData(6, 0, 1, 1, 0)]
    [InlineData(7, 1, 1, 1, 0)]
    [InlineData(8, 0, 0, 0, 1)]
    [InlineData(9, 1, 0, 0, 1)]
    [InlineData(10, 0, 1, 0, 1)]
    [InlineData(11, 1, 1, 0, 1)]
    [InlineData(12, 0, 0, 1, 1)]
    [InlineData(13, 1, 0, 1, 1)]
    [InlineData(14, 0, 1, 1, 1)]
    [InlineData(15, 1, 1, 1, 1)]
    public void Sixteen_channels_S0_to_S3_as_the_CD74HC4067s_Table_4_1_has_them(int channel, int s0, int s1, int s2, int s3)
    {
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var mux = Make(model, s: 4, enable: Enable);
        Assert.Equal(16, mux.Channels);

        Assert.True(mux.Select(channel));
        Assert.Equal([s0 == 1, s1 == 1, s2 == 1, s3 == 1], S.Select(model.Level));
        Assert.False(model.Level(Enable));
        Assert.Equal([channel], model.Connected);
        Assert.Equal(channel, mux.Channel);
    }

    [Fact]
    public void One_to_four_select_pins_reach_2_4_8_and_16_channels_every_one_from_every_other_and_nothing_beyond()
    {
        foreach (var count in new[] { 1, 2, 3, 4 })
        {
            foreach (var enable in new[] { -1, Enable })
            {
                var channels = 1 << count;
                var model = new AnalogMuxModel(enable, new MuxSection(Common, S[..count], channels));
                var mux = Make(model, s: count, enable: enable);
                Assert.Equal(channels, mux.Channels);
                for (var from = 0; from < channels; from++)
                {
                    for (var to = 0; to < channels; to++)
                    {
                        Assert.True(mux.Select(from));
                        Assert.True(mux.Select(to));
                        Assert.Equal([to], model.Connected);
                        Assert.Equal(to, mux.Channel);
                    }
                }

                // a channel it does not have: refused, no pin touched, the channel as it was
                var before = model.Log.Count;
                foreach (var channel in new[] { -1, channels, channels + 1, 16, 255, int.MinValue, int.MaxValue })
                {
                    Assert.False(mux.Select(channel));
                    Assert.Equal(-1, mux.Read(channel));
                }

                Assert.Equal(before, model.Log.Count);
                Assert.Equal([channels - 1], model.Connected);
                Assert.Equal(channels - 1, mux.Channel);
                Assert.Equal(0, model.Faults);
            }
        }
    }

    // --- the enable pin -------------------------------------------------------------------------------------------

    [Fact]
    public void The_constructor_sets_every_pin_up_once_the_enable_high_first_and_no_channel_on_until_one_is_picked()
    {
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var mux = Make(model, s: 4, enable: Enable);

        // E is written high before it becomes an output, so it never drives low for a moment (Pin.Output keeps the level
        // written before it); the select pins are outputs, low; the common an analog input
        var log = model.Log;
        Assert.True(log.IndexOf("write 6 1") >= 0 && log.IndexOf("write 6 1") < log.IndexOf("out 6"), string.Join(", ", log));
        Assert.All(S, pin => Assert.Contains($"out {pin}", log));
        Assert.All(S, pin => Assert.False(model.Level(pin)));
        Assert.Contains("analog 14", log);
        Assert.Equal(PinMode.Analog, model.Mode(Common));
        Assert.Equal([-1], model.Connected);           // E high: none (Table 4-1's first row)
        Assert.Equal(-1, mux.Channel);
        Assert.DoesNotContain(model.History, h => h[0] >= 0);
        Assert.DoesNotContain(log, entry => entry.StartsWith("adc", StringComparison.Ordinal) || entry.StartsWith("wait", StringComparison.Ordinal));

        // after it, no pin is set up again, however many channels are read
        var setUp = model.Log.Count;
        for (var channel = 0; channel < 16; channel++)
        {
            mux.Read(channel);
        }

        Assert.DoesNotContain(model.Since(setUp), entry => entry.StartsWith("out", StringComparison.Ordinal)
            || entry.StartsWith("in ", StringComparison.Ordinal) || entry.StartsWith("analog", StringComparison.Ordinal));
        Assert.Equal(0, model.Faults);
    }

    [Fact]
    public void Without_an_enable_pin_channel_0_is_on_from_the_start_and_Off_cannot_turn_it_off()
    {
        var model = AnalogMuxModel.Of8(Common, [2, 3, 4]);
        var mux = Make(model, s: 3, enable: -1);
        Assert.Equal([0], model.Connected);            // E tied low, S0 to S2 low: channel 0
        Assert.Equal(0, mux.Channel);

        Assert.True(mux.Select(6));
        Assert.False(mux.Off());
        Assert.Equal([6], model.Connected);
        Assert.Equal(6, mux.Channel);
    }

    [Fact]
    public void Off_raises_the_enable_and_connects_no_channel_and_the_next_Select_turns_it_on_again()
    {
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var mux = Make(model, s: 4, enable: Enable);
        Assert.True(mux.Select(5));
        Assert.True(mux.Off());
        Assert.True(model.Level(Enable));
        Assert.Equal([-1], model.Connected);
        Assert.Equal(-1, mux.Channel);
        Assert.True(mux.Off());                          // again: still off
        Assert.Equal([-1], model.Connected);

        Assert.Equal(507, mux.Read(5));
        Assert.Equal([5], model.Connected);
        Assert.Equal(5, mux.Channel);
        Assert.Equal(0, model.Faults);
    }

    [Fact]
    public void With_an_enable_pin_no_other_channel_is_connected_while_the_select_pins_change()
    {
        // the CD4067B's channels overlap for a moment as the address changes (SCHS052D 8.1.1); with E high meanwhile,
        // only the channel asked for is ever connected
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var mux = Make(model, s: 4, enable: Enable);
        int[][] moves = [[3, 12], [12, 3], [0, 15], [15, 0], [7, 8], [8, 7], [5, 10], [10, 5], [1, 14]];
        foreach (var move in moves)
        {
            Assert.True(mux.Select(move[0]));
            var start = model.History.Count;
            Assert.True(mux.Select(move[1]));
            var seen = model.History.Skip(start).Select(h => h[0]).ToArray();
            Assert.All(seen, channel => Assert.True(channel == -1 || channel == move[1], $"{move[0]} to {move[1]}: {string.Join(", ", seen)}"));
            Assert.Equal(move[1], seen[^1]);
        }

        // the same channel again: it may switch off and on, but never to another
        Assert.True(mux.Select(14));
        var again = model.History.Count;
        Assert.True(mux.Select(14));
        Assert.All(model.History.Skip(again), h => Assert.True(h[0] is -1 or 14));
        Assert.Equal([14], model.Connected);
    }

    // --- settling -------------------------------------------------------------------------------------------------

    [Fact]
    public void After_each_switch_it_waits_5_microseconds_by_default_before_it_reads()
    {
        // the slowest switch of the family at the supplies its tables give: 720 ns (CD4051B at 5 V, SCHS047O 5.5), plus
        // the common's 50 pF (CD74HC4067, SCHS209D section 13) charged through a 10 kOhm source (the ATmega328P's
        // recommended most, 7810D 23.6.1) to within a 10-bit step: about 4.2 us; so 5
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        model.Settle = 5;
        var mux = Make(model, s: 4, enable: Enable);
        for (var channel = 15; channel >= 0; channel--)
        {
            var start = model.Log.Count;
            Assert.Equal(100 * channel + 7, mux.Read(channel));
            var calls = model.Since(start);
            Assert.Equal("adc 14", calls[^1]);
            Assert.Equal("wait 5", calls[^2]);
        }

        Assert.Equal(0, model.Unsettled);
        Assert.Equal(0, model.Faults);

        // Select waits too, so a reading of the program's own right after it is settled
        var select = model.Log.Count;
        Assert.True(mux.Select(9));
        Assert.Equal("wait 5", model.Log[^1]);
        Assert.True(model.SinceSwitch >= 5);
        Assert.Contains("write 6 0", model.Since(select));
    }

    [Theory]
    [InlineData(0, 0)]                                  // none asked for: no wait at all
    [InlineData(1, 1)]                                  // enough for the HC parts (CD74HC4051: at most 490 ns at 2 V)
    [InlineData(20, 20)]                                // a slow, high-impedance source
    [InlineData(-3, 0)]                                 // below 0: none
    [InlineData(65535, 65535)]
    [InlineData(70000, 65535)]                          // the most it keeps
    public void The_wait_after_a_switch_is_the_one_asked_for(int asked, int waited)
    {
        var model = AnalogMuxModel.Of8(Common, [2, 3, 4], Enable);
        var mux = Make(model, s: 3, enable: Enable, settle: asked);
        var start = model.Log.Count;
        mux.Read(3);
        var waits = model.Since(start).Where(entry => entry.StartsWith("wait", StringComparison.Ordinal)).ToArray();
        string[] expected = waited == 0 ? [] : [$"wait {waited}"];
        Assert.Equal(expected, waits);
    }

    [Fact]
    public void A_reading_with_no_wait_is_taken_too_soon_for_a_switch_that_needs_time()
    {
        // the model's check itself: with no settling time it sees the reading come before the switch settled
        var model = AnalogMuxModel.Of8(Common, [2, 3, 4], Enable);
        model.Settle = 1;
        var mux = Make(model, s: 3, enable: Enable, settle: 0);
        Assert.Equal(-100, mux.Read(2));
        Assert.Equal(1, model.Unsettled);
    }

    // --- readings and writes --------------------------------------------------------------------------------------

    [Fact]
    public void Read_gives_the_adc_reading_of_the_channel_asked_for_in_any_order()
    {
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var readings = model.Section(0).Readings;
        for (var channel = 0; channel < 16; channel++)
        {
            readings[channel] = (channel * 389 + 11) % 1024;
        }

        var mux = Make(model, s: 4, enable: Enable);
        foreach (var channel in new[] { 9, 0, 15, 1, 14, 2, 13, 3, 12, 4, 11, 5, 10, 6, 8, 7, 7, 0, 0 })
        {
            Assert.Equal(readings[channel], mux.Read(channel));
            Assert.Equal(channel, mux.Channel);
        }

        Assert.Equal(0, model.Unsettled);
        Assert.Equal(0, model.Faults);
    }

    [Fact]
    public void Digital_a_channel_reads_its_level_and_a_write_drives_one_channel_turning_the_common_round_only_when_needed()
    {
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var mux = Make(model, s: 4, enable: Enable, analog: false);
        Assert.Equal(PinMode.Input, model.Mode(Common));   // set up as a digital input, once
        Assert.Contains("in 14", model.Log);
        Assert.DoesNotContain("analog 14", model.Log);

        for (var channel = 0; channel < 16; channel++)
        {
            Assert.Equal(channel % 2 == 1, mux.ReadDigital(channel));
        }

        Assert.Equal(0, model.Unsettled);

        // a write makes the common an output (its level written before, so it never drives the other level), drives
        // the channel asked for, and stays an output for the next write
        var start = model.Log.Count;
        Assert.True(mux.Write(3, true));
        var first = model.Since(start);
        Assert.Contains("write 14 1", first);
        Assert.True(Array.IndexOf(first, "write 14 1") < Array.IndexOf(first, "out 14"), string.Join(", ", first));
        Assert.Equal(PinMode.Output, model.Mode(Common));
        Assert.True(model.Section(0).Driven[3]);
        Assert.Equal(3, mux.Channel);

        start = model.Log.Count;
        Assert.True(mux.Write(9, false));
        Assert.DoesNotContain("out 14", model.Since(start));
        Assert.False(model.Section(0).Driven[9]);

        // a read turns it back into an input, once
        start = model.Log.Count;
        Assert.True(mux.ReadDigital(5));
        Assert.True(mux.ReadDigital(7));
        Assert.Single(model.Since(start), "in 14");
        Assert.Equal(PinMode.Input, model.Mode(Common));
        Assert.Equal(0, model.Faults);
    }

    [Fact]
    public void With_an_enable_pin_a_write_drives_only_the_channel_written()
    {
        var model = AnalogMuxModel.Of16(Common, S, Enable);
        var mux = Make(model, s: 4, enable: Enable, analog: false);
        Assert.True(mux.Write(3, true));
        Assert.True(mux.Write(12, false));
        Assert.True(mux.Write(0, true));
        Assert.True(mux.Write(15, true));
        Assert.True(mux.Write(15, false));
        Assert.Equal([(0, 3, true), (0, 12, false), (0, 0, true), (0, 15, true), (0, 15, false)], model.Driven);
    }

    [Fact]
    public void A_reading_of_the_wrong_kind_or_with_no_common_is_refused_and_switches_nothing()
    {
        // analog: no digital reading or writing
        var analogModel = AnalogMuxModel.Of8(Common, [2, 3, 4], Enable);
        var analog = Make(analogModel, s: 3, enable: Enable);
        var start = analogModel.Log.Count;
        Assert.False(analog.ReadDigital(2));
        Assert.False(analog.Write(2, true));
        Assert.Equal(start, analogModel.Log.Count);
        Assert.Equal(-1, analog.Channel);

        // digital: no analog reading
        var digitalModel = AnalogMuxModel.Of8(Common, [2, 3, 4], Enable);
        var digital = Make(digitalModel, s: 3, enable: Enable, analog: false);
        start = digitalModel.Log.Count;
        Assert.Equal(-1, digital.Read(2));
        Assert.Equal(start, digitalModel.Log.Count);

        // no common on this chip (common: -1): it only switches; nothing is read or written
        var switchModel = AnalogMuxModel.Of8(Common, [2, 3, 4], Enable);
        var onlySwitch = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(switchModel), -1, 2, 3, 4, -1, Enable, true, 5);
        Assert.Equal(8, onlySwitch.Channels);
        Assert.DoesNotContain(switchModel.Log, entry => entry.Contains("14", StringComparison.Ordinal));
        Assert.True(onlySwitch.Select(4));
        Assert.Equal([4], switchModel.Connected);
        start = switchModel.Log.Count;
        Assert.Equal(-1, onlySwitch.Read(4));
        Assert.False(onlySwitch.ReadDigital(4));
        Assert.False(onlySwitch.Write(4, true));
        Assert.Equal(start, switchModel.Log.Count);
        Assert.Equal(0, analogModel.Faults + digitalModel.Faults + switchModel.Faults);
    }

    [Fact]
    public void No_S0_or_select_pins_with_a_gap_make_no_mux_which_touches_no_pin()
    {
        int[][] cases =
        [
            [-1, -1, -1, -1],                           // no S0
            [-1, 3, 4, 5],                              // S1 to S3 but no S0
            [2, -1, 4, -1],                             // S2 without S1
            [2, 3, -1, 5],                              // S3 without S2
            [255, -1, -1, -1],                          // a pin no chip has
            [-7, -1, -1, -1],
        ];
        foreach (var pins in cases)
        {
            var model = AnalogMuxModel.Of16(Common, S, Enable);
            var mux = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(model), Common, pins[0], pins[1], pins[2], pins[3], Enable, true, 5);
            Assert.Equal(0, mux.Channels);
            Assert.Equal(-1, mux.Channel);
            Assert.False(mux.Select(0));
            Assert.Equal(-1, mux.Read(0));
            Assert.False(mux.ReadDigital(0));
            Assert.False(mux.Write(0, true));
            Assert.False(mux.Off());
            Assert.Empty(model.Log);
        }

        // made with default: the same
        var none = default(AnalogMuxCore<FakeMuxPins>);
        Assert.Equal(0, none.Channels);
        Assert.Equal(-1, none.Channel);
        Assert.False(none.Select(0));
        Assert.Equal(-1, none.Read(0));
        Assert.False(none.Off());
    }

    // --- the dual and triple parts --------------------------------------------------------------------------------

    [Fact]
    public void A_4052_is_two_muxes_on_the_same_select_pins_and_enable_one_on_each_common()
    {
        // CD74HC4052 Table 7-2: S1 S0 pick A0..A3 and B0..B3 together; 1Z/2Z (X and Y on the CD4052B) the commons
        var model = new AnalogMuxModel(Enable, new MuxSection(14, [2, 3], 4), new MuxSection(15, [2, 3], 4));
        for (var channel = 0; channel < 4; channel++)
        {
            model.Section(1).Readings[channel] = 1000 + channel;
        }

        var x = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(model), 14, 2, 3, -1, -1, Enable, true, 5);
        var y = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(model), 15, 2, 3, -1, -1, Enable, true, 5);
        Assert.Equal(4, x.Channels);
        Assert.Equal(4, y.Channels);
        for (var channel = 0; channel < 4; channel++)
        {
            Assert.Equal(100 * channel + 7, x.Read(channel));
            Assert.Equal([channel, channel], model.Connected);   // both sections follow the shared select pins
            Assert.Equal(1000 + channel, y.Read(channel));
        }

        Assert.True(x.Off());                            // the shared enable: both off
        Assert.Equal([-1, -1], model.Connected);
        Assert.Equal(0, model.Unsettled + model.Faults);
    }

    [Fact]
    public void A_4053_is_three_two_channel_muxes_each_on_its_own_select_pin_sharing_the_enable()
    {
        // CD74HC4053 Table 7-3: S0 switches A, S1 switches B, S2 switches C, each between its 0 and 1
        var model = new AnalogMuxModel(Enable, new MuxSection(14, [2], 2), new MuxSection(15, [3], 2), new MuxSection(16, [4], 2));
        var a = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(model), 14, 2, -1, -1, -1, Enable, true, 5);
        var b = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(model), 15, 3, -1, -1, -1, Enable, true, 5);
        var c = new AnalogMuxCore<FakeMuxPins>(new FakeMuxPins(model), 16, 4, -1, -1, -1, Enable, true, 5);
        Assert.Equal([2, 2, 2], new[] { a.Channels, b.Channels, c.Channels });

        Assert.True(a.Select(1));
        Assert.Equal([1, 0, 0], model.Connected);
        Assert.True(b.Select(1));
        Assert.Equal([1, 1, 0], model.Connected);
        Assert.Equal(107, c.Read(1));
        Assert.Equal([1, 1, 1], model.Connected);
        Assert.Equal(7, a.Read(0));
        Assert.Equal([0, 1, 1], model.Connected);

        Assert.True(b.Off());                            // the shared enable: all three off
        Assert.Equal([-1, -1, -1], model.Connected);
        Assert.Equal(0, model.Unsettled + model.Faults);
    }

    // --- on .NET and in a program ---------------------------------------------------------------------------------

    [Fact]
    public void On_dotnet_one_with_pins_reaches_ChipSharp_Hardware_and_one_without_touches_nothing()
    {
        Assert.Throws<PlatformNotSupportedException>(() => new AnalogMux(common: 14, s0: 2, s1: 3, s2: 4));
        Assert.Throws<PlatformNotSupportedException>(() => new AnalogMux(common: 14, s0: 2, enable: 6, analog: false));

        var none = new AnalogMux(common: 14, s0: -1);
        Assert.Equal(0, none.Channels);
        Assert.False(none.Select(0));
        Assert.Equal(-1, none.Read(0));

        var empty = default(AnalogMux);
        Assert.Equal(0, empty.Channels);
        Assert.Equal(-1, empty.Channel);
        Assert.False(empty.Select(0));
        Assert.Equal(-1, empty.Read(0));
        Assert.False(empty.ReadDigital(0));
        Assert.False(empty.Write(0, true));
        Assert.False(empty.Off());
    }

    [Fact]
    public void On_the_Uno_it_passes_the_check_with_no_heap_over_the_runtimes_pin_adc_and_wait_functions_only()
    {
        var uno = Shipped.Load("uno");
        var assembly = Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static AnalogMux sensors;

                static void Main()
                {
                    // a CD74HC4067 on A0, S0 to S3 on D2 to D5, E on D6; a 74HC4051 of buttons on D7, S0 to S2 on D8 to D10
                    sensors = new AnalogMux(common: 14, s0: 2, s1: 3, s2: 4, s3: 5, enable: 6);
                    var buttons = new AnalogMux(common: 7, s0: 8, s1: 9, s2: 10, analog: false, settleMicroseconds: 1);
                    var total = 0;
                    for (var channel = 0; channel < sensors.Channels; channel++)
                    {
                        total += sensors.Read(channel);
                    }

                    sensors.Select(3);
                    sensors.Off();
                    var pressed = buttons.ReadDigital(2) || buttons.Channel == 2;
                    buttons.Write(5, true);
                    Pin.Output(13);
                    Pin.Write(13, pressed || total > 512 || sensors.Channel < 0);
                }
            }
            """);

        var check = WholeProgramPass.Check(assembly, uno);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, uno);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinInput", "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.PinRead",
                "ChipSharp.Runtime.AdcInput", "ChipSharp.Runtime.AdcRead", "ChipSharp.Runtime.DelayMicroseconds",
            },
            externals);
        Assert.DoesNotContain(externals, name => name.Contains("Mux", StringComparison.Ordinal));
        Assert.Contains(program.Methods, m => m.DeclaringType.FullName == "ChipSharp.Components.AnalogMux");
    }

    // --- helpers ---------------------------------------------------------------------------------------------------

    /// <summary>A core over the model with S0 to S(count-1) on <see cref="S"/>, the common on <see cref="Common"/>.</summary>
    private static AnalogMuxCore<FakeMuxPins> Make(AnalogMuxModel model, int s, int enable, bool analog = true, int settle = 5) =>
        new(new FakeMuxPins(model), Common, S[0], s > 1 ? S[1] : -1, s > 2 ? S[2] : -1, s > 3 ? S[3] : -1, enable, analog, settle);

    /// <summary>The public members a type declares, as "Name(Type name = default, ...)", in order.</summary>
    private static IEnumerable<string> Members(Type type)
    {
        static string Signature(MethodBase method) =>
            $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}" +
                (p.HasDefaultValue ? $" = {p.DefaultValue}" : "")))})";
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetConstructors().Cast<MethodBase>().Concat(type.GetMethods(Declared)).Select(Signature)
            .Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "AnalogMuxProgram");
        return IlAssembly.Load(bytes, "AnalogMuxProgram.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
