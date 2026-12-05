using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' As5600 on .NET, the proof of its logic so far: the 12-bit value of a register pair, the magnet's
/// state from every STATUS byte (MD bit 5, ML bit 4, MH bit 3) and the angle in hundredths of a degree for every count,
/// against the ams AS5600 datasheet (v1-06, figures 21 and 23); that no method of it loads the constant 0xFF, so none
/// can write the BURN register; and the part's shape: a readonly struct of 2 bytes with these members, made with default
/// it answers nothing and touches no bus, made with <c>new</c> it reaches ChipSharp.Hardware, which runs on a chip only.
/// </summary>
public sealed class As5600LogicTests
{
    [Fact]
    public void FromRegisters_takes_bits_11_to_8_from_the_low_nibble_of_the_first_and_7_to_0_from_the_second()
    {
        Assert.Equal(4095, As5600.FromRegisters(0x0F, 0xFF));
        Assert.Equal(0x123, As5600.FromRegisters(0x01, 0x23));
        Assert.Equal(0x400, As5600.FromRegisters(0xF4, 0x00));       // bits 7:4 of the first are no part of it
        for (var value = 0; value < 4096; value++)
        {
            Assert.Equal(value, As5600.FromRegisters(value >> 8, value & 0xFF));
            Assert.Equal(value, As5600.FromRegisters(value >> 8 | 0xA0, value & 0xFF));
        }
    }

    [Theory]
    [InlineData(-1, As5600Magnet.Unknown)]
    [InlineData(0x00, As5600Magnet.Missing)]
    [InlineData(0x10, As5600Magnet.Missing)]                         // ML alone: no magnet, the gain at its maximum
    [InlineData(0x20, As5600Magnet.Good)]
    [InlineData(0x30, As5600Magnet.TooWeak)]
    [InlineData(0x28, As5600Magnet.TooStrong)]
    [InlineData(0x38, As5600Magnet.TooWeak)]
    [InlineData(0x27, As5600Magnet.Good)]                            // bits other than 5 to 3 say nothing
    public void ToMagnet_reads_MD_ML_and_MH(int status, As5600Magnet magnet)
    {
        Assert.Equal(magnet, As5600.ToMagnet(status));
    }

    [Fact]
    public void ToMagnet_for_every_STATUS_byte_is_missing_without_MD_else_weak_strong_or_good()
    {
        for (var status = 0; status < 256; status++)
        {
            var expected = (status & 0x20) == 0 ? As5600Magnet.Missing
                : (status & 0x10) != 0 ? As5600Magnet.TooWeak
                : (status & 0x08) != 0 ? As5600Magnet.TooStrong
                : As5600Magnet.Good;
            Assert.Equal(expected, As5600.ToMagnet(status));
        }
    }

    [Fact]
    public void ToCentidegrees_is_the_count_times_360_over_4096_in_hundredths_rounded_for_every_count()
    {
        Assert.Equal(0, As5600.ToCentidegrees(0));
        Assert.Equal(9, As5600.ToCentidegrees(1));                    // 8.79
        Assert.Equal(9000, As5600.ToCentidegrees(1024));
        Assert.Equal(18000, As5600.ToCentidegrees(2048));
        Assert.Equal(35991, As5600.ToCentidegrees(4095));             // 359.91 degrees
        Assert.Equal(-1, As5600.ToCentidegrees(-1));
        for (var count = 0; count < 4096; count++)
        {
            Assert.Equal((int)Math.Floor(count * 36000.0 / 4096 + 0.5), As5600.ToCentidegrees(count));
        }
    }

    [Fact]
    public void No_method_loads_0xFF_so_none_can_write_the_BURN_register_and_no_member_names_it()
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.DeclaredOnly;
        var methods = typeof(As5600).GetMethods(All).Cast<MethodBase>().Concat(typeof(As5600).GetConstructors(All)).ToList();
        Assert.NotEmpty(methods);
        foreach (var method in methods)
        {
            var constants = Constants(method).ToList();
            Assert.DoesNotContain(0xFF, constants);
        }

        Assert.DoesNotContain(typeof(As5600).GetMembers(All), member => member.Name.Contains("Burn", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(As5600).GetFields(All), field => field.IsLiteral && Equals(field.GetValue(null), 0xFF));

        // the registers it names: ZPOS, MPOS, STATUS, RAW ANGLE, ANGLE, MAGNITUDE (figure 21)
        Assert.Equal([0x01, 0x03, 0x0B, 0x0C, 0x0E, 0x1B],
            typeof(As5600).GetFields(All).Where(f => f.IsLiteral && f.Name.EndsWith("Register", StringComparison.Ordinal))
                .Select(f => (int)f.GetValue(null)!).Order());
    }

    [Fact]
    public void The_part_is_a_readonly_struct_of_2_bytes_with_these_members()
    {
        Assert.Equal(2, Unsafe.SizeOf<As5600>());
        Assert.NotNull(typeof(As5600).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(0x36, As5600.Address);
        Assert.Equal(
            [
                ".ctor(Int32 bus)", "Angle()", "FromRegisters(Int32 high, Int32 low)", "Magnet()", "Magnitude()",
                "MaxPosition()", "Open()", "RawAngle()", "SetMaxPosition(Int32 position)", "SetZeroPosition(Int32 position)",
                "Status()", "ToCentidegrees(Int32 count)", "ToMagnet(Int32 status)", "ZeroPosition()",
            ],
            RadioMembers.Of(typeof(As5600)));
        Assert.Equal([0, 1, 2, 3, 4], Enum.GetValues<As5600Magnet>().Select(m => (int)m));
    }

    [Fact]
    public void Made_with_default_it_answers_nothing_on_dotnet_and_made_with_new_it_reaches_the_hardware_which_runs_on_a_chip()
    {
        var none = default(As5600);
        Assert.False(none.Open());
        Assert.Equal(-1, none.RawAngle());
        Assert.Equal(-1, none.Angle());
        Assert.Equal(-1, none.Magnitude());
        Assert.Equal(-1, none.Status());
        Assert.Equal(As5600Magnet.Unknown, none.Magnet());
        Assert.Equal(-1, none.ZeroPosition());
        Assert.Equal(-1, none.MaxPosition());
        Assert.False(none.SetZeroPosition(100));
        Assert.False(none.SetMaxPosition(100));

        var sensor = new As5600(bus: 0);
        Assert.False(sensor.SetZeroPosition(4096));                   // out of range: no transfer
        Assert.False(sensor.SetMaxPosition(-1));
        var wait = Assert.Throws<PlatformNotSupportedException>(() => sensor.Open());
        Assert.StartsWith("ChipSharp.Hardware.Timing.DelayMilliseconds runs on a chip, not on .NET", wait.Message);
        var read = Assert.Throws<PlatformNotSupportedException>(() => sensor.RawAngle());
        Assert.StartsWith("ChipSharp.Hardware.I2c.WriteRead runs on a chip, not on .NET", read.Message);
    }

    /// <summary>The whole numbers <paramref name="method"/>'s IL loads as constants (ldc.i4 and its short forms).</summary>
    private static IEnumerable<int> Constants(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var at = 0; at < il.Length;)
        {
            var code = il[at] == 0xFE ? Codes.Two[il[at + 1]] : Codes.One[il[at]];
            at += code.Size;
            var operand = code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
            if (code == OpCodes.Ldc_I4)
            {
                yield return BitConverter.ToInt32(il, at);
            }
            else if (code == OpCodes.Ldc_I4_S)
            {
                yield return (sbyte)il[at];
            }
            else if (code.Value >= OpCodes.Ldc_I4_M1.Value && code.Value <= OpCodes.Ldc_I4_8.Value)
            {
                yield return code.Value - OpCodes.Ldc_I4_0.Value;
            }

            at += operand;
        }
    }

    /// <summary>The IL opcodes by their bytes.</summary>
    private static class Codes
    {
        public static readonly OpCode[] One = new OpCode[256];
        public static readonly OpCode[] Two = new OpCode[256];

        static Codes()
        {
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var code = (OpCode)field.GetValue(null)!;
                if (code.Size == 1)
                {
                    One[code.Value & 0xFF] = code;
                }
                else
                {
                    Two[code.Value & 0xFF] = code;
                }
            }
        }
    }
}
