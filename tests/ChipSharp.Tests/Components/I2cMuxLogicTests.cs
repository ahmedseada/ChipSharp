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
/// ChipSharp.Components' I2cMux on .NET: its logic, I2cMuxCore, over a model of the chips (<see cref="I2cMuxModel"/>),
/// against TI's TCA9548A datasheet (SCPS207H: the address, Table 7-1; the control register, 7.5.4 and Table 7-2; RESET,
/// 7.5.5 and 5.7) and NXP's PCA9548A (rev. 5.1), PCA9546A (rev. 6), PCA9545A (rev. 10), PCA9544A (rev. 5), PCA9542A
/// (rev. 5.1) and PCA9547 (rev. 4) datasheets (each one's 6.1, 6.2, Table 4 and, where it has them, Table 5 and 6.3): the
/// one byte each selection sends, with no register number; a bit for each bus on the switches, several at once; a
/// channel number and an enable bit on the multiplexers, one bus at a time; the byte read back, the bits marked X and
/// the interrupt bits masked; the interrupt bits of the chips that have them; RESET held low, then every bus off; the
/// address 0x70 to 0x77 (0x70 to 0x73 on the PCA9545A); a chip that does not answer. The part itself: a readonly struct,
/// its members, a bad address answers nothing and reaches no hardware, a good one reaches ChipSharp.Hardware, which runs
/// on a chip only; and in a program for the Uno with two BME280s at the same address behind it, <c>chipsharp check</c>
/// clean, no heap, over the runtime's bus, pin and wait functions only. Builds, sizes and runs in the simulators and on
/// boards come later.
/// </summary>
public sealed class I2cMuxLogicTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly I2cMuxChip[] Chips =
        [I2cMuxChip.Tca9548a, I2cMuxChip.Pca9546a, I2cMuxChip.Pca9545a, I2cMuxChip.Pca9544a, I2cMuxChip.Pca9542a, I2cMuxChip.Pca9547];

    // --- the part -------------------------------------------------------------------------------------------------

    [Fact]
    public void It_is_a_readonly_struct_of_a_few_bytes_with_these_members()
    {
        Assert.True(typeof(I2cMux).IsValueType);
        Assert.NotNull(typeof(I2cMux).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal("ChipSharp.Components", typeof(I2cMux).Namespace);
        Assert.InRange(Unsafe.SizeOf<I2cMux>(), 1, 8);
        Assert.Equal(
            [
                ".ctor(Int32 bus, AddressPins pins, I2cMuxChip chip = Tca9548a, Int32 reset = -1)",
                ".ctor(Int32 bus, Int32 address = 112, I2cMuxChip chip = Tca9548a, Int32 reset = -1)",
                "Buses(I2cMuxChip chip, Int32 control)", "Command(I2cMuxChip chip, Int32 mask)", "Connect(I2cMuxChannels channels)",
                "Connect(Int32 mask)",
                "Connected()", "Disconnect()", "Interrupts()", "Interrupts(I2cMuxChip chip, Int32 control)", "Reset()",
                "Select(Int32 channel)", "get_Address()", "get_Channels()", "get_Chip()",
            ],
            Members(typeof(I2cMux)));
        Assert.Equal(
            [
                ".ctor(TDevice device, I2cMuxChip chip, Boolean reset = False)", "Connect(Int32 mask)", "Connected()",
                "Disconnect()", "Interrupts()", "Reset()", "Select(Int32 channel)", "get_Channels()", "get_Chip()",
            ],
            Members(typeof(I2cMuxCore<>)));
        Assert.Equal(
            ["Enable(Boolean high)", "Read(Span`1 bytes)", "Wait(Int32 microseconds)", "Write(ReadOnlySpan`1 bytes)"],
            Members(typeof(II2cDevice)));
        Assert.True(typeof(I2cDevice).IsValueType);
        Assert.NotNull(typeof(I2cDevice).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.True(typeof(II2cDevice).IsAssignableFrom(typeof(I2cDevice)));

        Assert.Equal(["Tca9548a", "Pca9546a", "Pca9545a", "Pca9544a", "Pca9542a", "Pca9547"], Enum.GetNames<I2cMuxChip>());
        Assert.Equal(I2cMuxChip.Tca9548a, default(I2cMuxChip));
    }

    [Theory]
    [InlineData(I2cMuxChip.Tca9548a, 8)]                // TCA9548A, PCA9548A: SC0/SD0 to SC7/SD7
    [InlineData(I2cMuxChip.Pca9546a, 4)]
    [InlineData(I2cMuxChip.Pca9545a, 4)]
    [InlineData(I2cMuxChip.Pca9544a, 4)]
    [InlineData(I2cMuxChip.Pca9542a, 2)]
    [InlineData(I2cMuxChip.Pca9547, 8)]
    public void Each_chip_has_its_number_of_buses(I2cMuxChip chip, int channels)
    {
        Assert.Equal(channels, new I2cMux(bus: 0, address: 0x70, chip: chip).Channels);
        Assert.Equal(channels, new I2cMuxCore<FakeI2cDevice>(new FakeI2cDevice(new I2cMuxModel(chip)), chip).Channels);
        Assert.Equal(chip, new I2cMux(bus: 0, chip: chip).Chip);
    }

    // --- the control register -------------------------------------------------------------------------------------

    [Theory]
    [InlineData(I2cMuxChip.Tca9548a, 0, 0x01)]          // TCA9548A Table 7-2, PCA9548A Table 4: B0 for channel 0 ...
    [InlineData(I2cMuxChip.Tca9548a, 1, 0x02)]
    [InlineData(I2cMuxChip.Tca9548a, 2, 0x04)]
    [InlineData(I2cMuxChip.Tca9548a, 3, 0x08)]
    [InlineData(I2cMuxChip.Tca9548a, 4, 0x10)]
    [InlineData(I2cMuxChip.Tca9548a, 5, 0x20)]
    [InlineData(I2cMuxChip.Tca9548a, 6, 0x40)]
    [InlineData(I2cMuxChip.Tca9548a, 7, 0x80)]          // ... B7 for channel 7
    [InlineData(I2cMuxChip.Pca9546a, 0, 0x01)]          // PCA9546A Table 4: B3 to B0
    [InlineData(I2cMuxChip.Pca9546a, 1, 0x02)]
    [InlineData(I2cMuxChip.Pca9546a, 2, 0x04)]
    [InlineData(I2cMuxChip.Pca9546a, 3, 0x08)]
    [InlineData(I2cMuxChip.Pca9545a, 0, 0x01)]          // PCA9545A Table 4: B3 to B0
    [InlineData(I2cMuxChip.Pca9545a, 3, 0x08)]
    [InlineData(I2cMuxChip.Pca9544a, 0, 0x04)]          // PCA9544A Table 4: B2 (enable) 1, B1 B0 the channel
    [InlineData(I2cMuxChip.Pca9544a, 1, 0x05)]
    [InlineData(I2cMuxChip.Pca9544a, 2, 0x06)]
    [InlineData(I2cMuxChip.Pca9544a, 3, 0x07)]
    [InlineData(I2cMuxChip.Pca9542a, 0, 0x04)]          // PCA9542A Table 4: B2 1, B1 0, B0 the channel
    [InlineData(I2cMuxChip.Pca9542a, 1, 0x05)]
    [InlineData(I2cMuxChip.Pca9547, 0, 0x08)]           // PCA9547 Table 4: B3 (enable) 1, B2 to B0 the channel
    [InlineData(I2cMuxChip.Pca9547, 1, 0x09)]
    [InlineData(I2cMuxChip.Pca9547, 5, 0x0D)]
    [InlineData(I2cMuxChip.Pca9547, 7, 0x0F)]
    public void Select_sends_one_byte_the_control_register_with_no_register_number(I2cMuxChip chip, int channel, int control)
    {
        var model = new I2cMuxModel(chip);
        var mux = Make(model, chip);
        Assert.True(mux.Select(channel));
        Assert.Single(model.Writes);
        Assert.Equal([(byte)control], model.Writes[0]);           // the byte after the address is the register (7.5.3)
        Assert.Equal(1 << channel, model.Connected);
        Assert.Equal(control, I2cMux.Command(chip, 1 << channel));
        Assert.DoesNotContain(model.Log, entry => entry.StartsWith("read", StringComparison.Ordinal));
    }

    [Fact]
    public void On_the_switches_any_set_of_buses_is_connected_at_once_and_none_beyond_the_chips()
    {
        foreach (var (chip, all) in new[] { (I2cMuxChip.Tca9548a, 0xFF), (I2cMuxChip.Pca9546a, 0x0F), (I2cMuxChip.Pca9545a, 0x0F) })
        {
            var model = new I2cMuxModel(chip);
            var mux = Make(model, chip);
            for (var mask = 0; mask <= all; mask++)
            {
                Assert.True(mux.Connect(mask));
                Assert.Equal([(byte)mask], model.Writes[^1]);
                Assert.Equal(mask, model.Connected);
                Assert.Equal(mask, I2cMux.Command(chip, mask));
            }

            var writes = model.Writes.Count;
            foreach (var mask in new[] { all + 1, 0x100, 0x1F0, -1, int.MinValue, int.MaxValue })
            {
                Assert.False(mux.Connect(mask));
                Assert.Equal(-1, I2cMux.Command(chip, mask));
            }

            Assert.Equal(writes, model.Writes.Count);
            Assert.Equal(all, model.Connected);
        }
    }

    [Theory]
    [InlineData(I2cMuxChip.Pca9544a, 0x00, 0x00)]       // none: B2 0 (Table 4's first row)
    [InlineData(I2cMuxChip.Pca9544a, 0x01, 0x04)]
    [InlineData(I2cMuxChip.Pca9544a, 0x08, 0x07)]
    [InlineData(I2cMuxChip.Pca9544a, 0x03, -1)]         // two at once: the chip cannot
    [InlineData(I2cMuxChip.Pca9544a, 0x0C, -1)]
    [InlineData(I2cMuxChip.Pca9544a, 0x10, -1)]         // a bus it does not have
    [InlineData(I2cMuxChip.Pca9544a, -1, -1)]
    [InlineData(I2cMuxChip.Pca9542a, 0x00, 0x00)]
    [InlineData(I2cMuxChip.Pca9542a, 0x01, 0x04)]
    [InlineData(I2cMuxChip.Pca9542a, 0x02, 0x05)]
    [InlineData(I2cMuxChip.Pca9542a, 0x03, -1)]
    [InlineData(I2cMuxChip.Pca9542a, 0x04, -1)]
    [InlineData(I2cMuxChip.Pca9547, 0x00, 0x00)]        // none: B3 0
    [InlineData(I2cMuxChip.Pca9547, 0x01, 0x08)]
    [InlineData(I2cMuxChip.Pca9547, 0x40, 0x0E)]
    [InlineData(I2cMuxChip.Pca9547, 0x80, 0x0F)]
    [InlineData(I2cMuxChip.Pca9547, 0x81, -1)]
    [InlineData(I2cMuxChip.Pca9547, 0x100, -1)]
    [InlineData(I2cMuxChip.Tca9548a, 0x00, 0x00)]
    [InlineData(I2cMuxChip.Tca9548a, 0xA5, 0xA5)]
    [InlineData(I2cMuxChip.Tca9548a, 0x100, -1)]
    [InlineData(I2cMuxChip.Pca9546a, 0x0A, 0x0A)]
    [InlineData(I2cMuxChip.Pca9546a, 0x10, -1)]
    [InlineData(I2cMuxChip.Pca9545a, 0x05, 0x05)]
    [InlineData(I2cMuxChip.Pca9545a, 0x30, -1)]
    [InlineData((I2cMuxChip)99, 0x01, -1)]              // no such chip
    public void Command_is_each_datasheets_byte_for_the_buses_or_minus_1_when_the_chip_cannot(I2cMuxChip chip, int mask, int control)
    {
        Assert.Equal(control, I2cMux.Command(chip, mask));

        var model = new I2cMuxModel(chip);
        var mux = Make(model, chip);
        Assert.Equal(control >= 0, mux.Connect(mask));
        if (control >= 0)
        {
            Assert.Equal([(byte)control], model.Writes.Single());
            Assert.Equal(mask, model.Connected);
        }
        else
        {
            Assert.Empty(model.Log);
        }
    }

    [Fact]
    public void Disconnect_writes_0_no_bus_on_every_chip_the_power_up_state_but_the_PCA9547s()
    {
        foreach (var chip in Chips)
        {
            var model = new I2cMuxModel(chip);
            var mux = Make(model, chip);
            Assert.True(mux.Select(1));
            Assert.True(mux.Disconnect());
            Assert.Equal([(byte)0x00], model.Writes[^1]);
            Assert.Equal(0, model.Connected);
            Assert.Equal(0, mux.Connected());
        }
    }

    [Fact]
    public void Select_refuses_a_bus_the_chip_does_not_have_and_sends_nothing()
    {
        foreach (var chip in Chips)
        {
            var model = new I2cMuxModel(chip);
            var mux = Make(model, chip);
            foreach (var channel in new[] { -1, mux.Channels, mux.Channels + 1, 8, 31, 32, 255, int.MinValue, int.MaxValue })
            {
                Assert.False(mux.Select(channel));
            }

            Assert.Empty(model.Log);
        }
    }

    // --- reading back ---------------------------------------------------------------------------------------------

    [Fact]
    public void Connected_reads_the_one_byte_back_and_gives_the_buses_connected_whatever_the_X_and_interrupt_bits_read()
    {
        foreach (var chip in Chips)
        {
            var model = new I2cMuxModel(chip) { InterruptInputs = 0x0F };     // every INT input low: bits 7 to 4 set
            var mux = Make(model, chip);
            for (var channel = 0; channel < mux.Channels; channel++)
            {
                Assert.True(mux.Select(channel));
                var start = model.Log.Count;
                Assert.Equal(1 << channel, mux.Connected());
                Assert.Equal(["read 1"], model.Log.Skip(start));                // one byte, no register number
            }

            Assert.True(mux.Disconnect());
            Assert.Equal(0, mux.Connected());
        }

        // on the switches, any set
        var switchModel = new I2cMuxModel(I2cMuxChip.Pca9545a) { InterruptInputs = 0x05 };
        var pca9545a = Make(switchModel, I2cMuxChip.Pca9545a);
        Assert.True(pca9545a.Connect(0x0B));
        Assert.Equal(0x0B, pca9545a.Connected());
    }

    [Fact]
    public void A_PCA9547_powers_up_with_bus_0_connected_and_the_others_with_none()
    {
        // PCA9547 6.4: "all the channels deselected except channel 0"; the others: all 0 (their Table 4's last row)
        foreach (var chip in Chips)
        {
            var model = new I2cMuxModel(chip);
            var mux = Make(model, chip);
            Assert.Equal(chip == I2cMuxChip.Pca9547 ? 0x01 : 0x00, mux.Connected());
            Assert.Empty(model.Writes);                                       // making one writes nothing
        }
    }

    [Theory]
    [InlineData(I2cMuxChip.Tca9548a, 0xA5, 0xA5)]
    [InlineData(I2cMuxChip.Tca9548a, 0x00, 0x00)]
    [InlineData(I2cMuxChip.Pca9546a, 0xF3, 0x03)]       // D7 to D4: X
    [InlineData(I2cMuxChip.Pca9545a, 0xF3, 0x03)]       // INT3 to INT0
    [InlineData(I2cMuxChip.Pca9544a, 0x00, 0x00)]
    [InlineData(I2cMuxChip.Pca9544a, 0x03, 0x00)]       // B2 0: none, whatever B1 B0 say
    [InlineData(I2cMuxChip.Pca9544a, 0x06, 0x04)]
    [InlineData(I2cMuxChip.Pca9544a, 0xFF, 0x08)]       // INT bits and D3 set: channel 3
    [InlineData(I2cMuxChip.Pca9542a, 0x04, 0x01)]
    [InlineData(I2cMuxChip.Pca9542a, 0x05, 0x02)]
    [InlineData(I2cMuxChip.Pca9542a, 0x06, 0x00)]       // B2 1, B1 1: no channel (Table 4)
    [InlineData(I2cMuxChip.Pca9542a, 0x07, 0x00)]
    [InlineData(I2cMuxChip.Pca9542a, 0x3C, 0x01)]       // INT1, INT0 and D3 set
    [InlineData(I2cMuxChip.Pca9547, 0x08, 0x01)]
    [InlineData(I2cMuxChip.Pca9547, 0x0F, 0x80)]
    [InlineData(I2cMuxChip.Pca9547, 0x07, 0x00)]        // B3 0: none
    [InlineData(I2cMuxChip.Pca9547, 0xF9, 0x02)]
    [InlineData((I2cMuxChip)99, 0xFF, 0x00)]
    public void Buses_reads_each_datasheets_byte(I2cMuxChip chip, int control, int buses)
    {
        Assert.Equal(buses, I2cMux.Buses(chip, control));
    }

    [Fact]
    public void Interrupts_reads_the_INT_bits_on_the_chips_that_have_them_and_0_with_no_transfer_on_the_others()
    {
        // PCA9544A Table 5's remark: INT3 0, INT2 1, INT1 1, INT0 0 is an interrupt on channels 1 and 2
        foreach (var (chip, inputs, expected) in new[]
        {
            (I2cMuxChip.Pca9544a, 0b0110, 0b0110), (I2cMuxChip.Pca9544a, 0b1111, 0b1111), (I2cMuxChip.Pca9544a, 0, 0),
            (I2cMuxChip.Pca9545a, 0b1001, 0b1001), (I2cMuxChip.Pca9542a, 0b11, 0b11), (I2cMuxChip.Pca9542a, 0b10, 0b10),
        })
        {
            var model = new I2cMuxModel(chip) { InterruptInputs = inputs };
            var mux = Make(model, chip);
            Assert.True(mux.Select(1));
            Assert.Equal(expected, mux.Interrupts());
            Assert.Equal("read 1", model.Log[^1]);
            Assert.Equal(2, mux.Connected());                                 // the INT bits do not change the buses
        }

        foreach (var chip in new[] { I2cMuxChip.Tca9548a, I2cMuxChip.Pca9546a, I2cMuxChip.Pca9547 })
        {
            var model = new I2cMuxModel(chip) { InterruptInputs = 0x0F };
            var mux = Make(model, chip);
            Assert.Equal(0, mux.Interrupts());
            Assert.Empty(model.Log);
        }
    }

    [Theory]
    [InlineData(I2cMuxChip.Pca9544a, 0x64, 0x06)]
    [InlineData(I2cMuxChip.Pca9544a, 0x0F, 0x00)]
    [InlineData(I2cMuxChip.Pca9545a, 0xA3, 0x0A)]
    [InlineData(I2cMuxChip.Pca9542a, 0x35, 0x03)]
    [InlineData(I2cMuxChip.Pca9542a, 0xC0, 0x00)]       // D7 and D6 are no interrupt bits (they read 0)
    [InlineData(I2cMuxChip.Tca9548a, 0xFF, 0x00)]
    [InlineData(I2cMuxChip.Pca9546a, 0xF0, 0x00)]
    [InlineData(I2cMuxChip.Pca9547, 0xF0, 0x00)]
    public void Interrupts_of_a_byte_are_its_INT_bits(I2cMuxChip chip, int control, int interrupts)
    {
        Assert.Equal(interrupts, I2cMux.Interrupts(chip, control));
    }

    [Fact]
    public void When_the_chip_does_not_answer_every_transfer_says_so()
    {
        foreach (var chip in Chips)
        {
            var model = new I2cMuxModel(chip) { Answers = false };
            var mux = Make(model, chip);
            Assert.False(mux.Select(0));
            Assert.False(mux.Connect(1));
            Assert.False(mux.Disconnect());
            Assert.Equal(-1, mux.Connected());
            Assert.Equal(chip is I2cMuxChip.Pca9544a or I2cMuxChip.Pca9545a or I2cMuxChip.Pca9542a ? -1 : 0, mux.Interrupts());
        }
    }

    // --- RESET ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Reset_holds_RESET_low_for_1_us_then_releases_it_and_the_chip_starts_again()
    {
        // TCA9548A 5.7 and 5.8: RESET low at least 6 ns (tW(L); NXP's tw(rst)L 4 ns), the reset done within trst, 500 ns;
        // a START may follow at once (tREC(STA) 0 ns)
        foreach (var chip in new[] { I2cMuxChip.Tca9548a, I2cMuxChip.Pca9546a, I2cMuxChip.Pca9545a, I2cMuxChip.Pca9547 })
        {
            var model = new I2cMuxModel(chip);
            var mux = new I2cMuxCore<FakeI2cDevice>(new FakeI2cDevice(model), chip, reset: true);
            Assert.True(mux.Connect(chip == I2cMuxChip.Pca9547 ? 0x80 : 0x03));
            var start = model.Log.Count;
            Assert.True(mux.Reset());
            Assert.Equal(["reset low", "wait 1", "reset high"], model.Log.Skip(start));
            Assert.Equal(1, model.Resets);
            Assert.Equal(chip == I2cMuxChip.Pca9547 ? 0x01 : 0x00, mux.Connected());
            Assert.True(mux.Select(1));                                       // and it answers at once
        }
    }

    [Fact]
    public void Reset_says_false_with_no_RESET_pin_and_on_the_chips_without_one()
    {
        var none = new I2cMuxModel(I2cMuxChip.Tca9548a);
        Assert.False(new I2cMuxCore<FakeI2cDevice>(new FakeI2cDevice(none), I2cMuxChip.Tca9548a).Reset());
        Assert.Empty(none.Log);

        // the PCA9544A and the PCA9542A have no RESET pin (their 5.2 Pin description): power-on reset only
        foreach (var chip in new[] { I2cMuxChip.Pca9544a, I2cMuxChip.Pca9542a })
        {
            var model = new I2cMuxModel(chip);
            Assert.False(new I2cMuxCore<FakeI2cDevice>(new FakeI2cDevice(model), chip, reset: true).Reset());
            Assert.Empty(model.Log);

            // and the part does not touch the pin given: on .NET no ChipSharp.Hardware is reached
            var mux = new I2cMux(bus: 0, address: 0x70, chip: chip, reset: 7);
            Assert.False(mux.Reset());
        }

        // on the others, a RESET pin is made an output, high, at once: on .NET that reaches ChipSharp.Hardware
        Assert.Throws<PlatformNotSupportedException>(() => new I2cMux(bus: 0, address: 0x70, reset: 7));
    }

    // --- the address ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_address_is_0x70_to_0x77_as_A2_A1_A0_set_it_and_any_other_makes_one_that_reaches_no_hardware()
    {
        // TCA9548A Table 7-1 and NXP's Figure 5: 1110 A2 A1 A0; the PCA9545A's: 11100 A1 A0
        foreach (var chip in Chips)
        {
            var highest = chip == I2cMuxChip.Pca9545a ? 0x73 : 0x77;
            foreach (var address in Enumerable.Range(-2, 260).Append(int.MinValue).Append(int.MaxValue))
            {
                var mux = new I2cMux(bus: 0, address: address, chip: chip);
                var fits = address >= 0x70 && address <= highest;
                Assert.Equal(fits ? address : 0, mux.Address);
                if (fits)
                {
                    Assert.Throws<PlatformNotSupportedException>(() => mux.Select(0));   // I2c.Write runs on a chip
                }
                else
                {
                    Assert.False(mux.Select(0));
                    Assert.False(mux.Connect(0x01));
                    Assert.False(mux.Disconnect());
                    Assert.Equal(-1, mux.Connected());
                    Assert.False(mux.Reset());
                }
            }
        }

        Assert.Equal(0x70, new I2cMux(bus: 0).Address);
        var empty = default(I2cMux);
        Assert.Equal(0, empty.Address);
        Assert.False(empty.Select(0));
        Assert.Equal(-1, empty.Connected());
        Assert.False(empty.Reset());
    }

    // --- in a program ---------------------------------------------------------------------------------------------

    [Fact]
    public void On_the_Uno_two_BME280s_at_one_address_behind_it_pass_the_check_with_no_heap_over_the_runtimes_functions_only()
    {
        var uno = Shipped.Load("uno");
        var assembly = Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
                    var mux = new I2cMux(bus: 0, address: 0x70, reset: 7);
                    var left = new Bme280(bus: 0);              // both at 0x76: one on bus 0 of the mux, one on bus 1
                    var right = new Bme280(bus: 0);
                    var ok = mux.Select(0) && left.Open();
                    ok &= mux.Select(1) && right.Open();
                    var hundredths = 0;
                    if (mux.Select(0) && left.Read())
                        hundredths += left.CelsiusHundredths;
                    if (mux.Select(1) && right.Read())
                        hundredths -= right.CelsiusHundredths;
                    ok &= mux.Connected() == 0x02 && mux.Connect(0x03) && mux.Disconnect();

                    var four = new I2cMux(bus: 0, address: 0x71, chip: I2cMuxChip.Pca9544a);
                    ok &= four.Select(2) && four.Interrupts() == 0 && four.Channels == 4;
                    ok &= mux.Reset();
                    Pin.Output(13);
                    Pin.Write(13, ok && hundredths > 0);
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
                "ChipSharp.Runtime.I2cOpen", "ChipSharp.Runtime.I2cWrite", "ChipSharp.Runtime.I2cRead",
                "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.DelayMicroseconds",
            },
            externals);
        Assert.DoesNotContain(externals, name => name.Contains("Mux", StringComparison.Ordinal));
        Assert.Contains(program.Methods, m => m.DeclaringType.FullName == "ChipSharp.Components.I2cMux");
    }

    // --- helpers ---------------------------------------------------------------------------------------------------

    private static I2cMuxCore<FakeI2cDevice> Make(I2cMuxModel model, I2cMuxChip chip) => new(new FakeI2cDevice(model), chip);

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
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "I2cMuxProgram");
        return IlAssembly.Load(bytes, "I2cMuxProgram.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
