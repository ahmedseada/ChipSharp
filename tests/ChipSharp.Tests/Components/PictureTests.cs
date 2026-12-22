using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Frontend.Il;
using ChipSharp.Hardware;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The names sweep's pictures drawn as text and bytes given as they are (wave 2), on .NET and in the front end:
/// ChipSharp.Components' Picture.Row (one char a bit, the first the most significant; '.', ' ' and '0' off, any other
/// char on; past 8 chars the first ones drop off; null and "" 0), which the front end folds into one ldc.i4 where the row
/// is a string literal right before the call (src/ChipSharp.Frontend/Pictures.cs) and leaves as a call where it is not;
/// Frame.Picture's pixels; the APIs that take their last span as <c>params</c>, and the bytes their checksums give; the
/// erased byte's names. The programs that run them on the PC and the chips are PictureProgramTests' and the
/// simulators'.
/// </summary>
public sealed class PictureTests
{
    [Theory]
    [InlineData(".##..##.", 102)]
    [InlineData("..#..", 4)]
    [InlineData("X..X", 9)]
    [InlineData("1001", 9)]
    [InlineData(" ## ", 6)]
    [InlineData("##########", 255)]  // the first two drop off
    [InlineData("#........", 0)]     // the first drops off
    [InlineData("", 0)]
    [InlineData(null, 0)]
    [InlineData("#.#.#.#.", 170)]
    [InlineData("#......#", 129)]
    [InlineData(".#....#.", 66)]
    [InlineData("#..#..#.", 146)]
    public void A_row_drawn_as_text_is_its_byte_the_first_char_the_most_significant_bit(string? row, int value)
    {
        Assert.Equal(value, Picture.Row(row!));
        Assert.Equal(8, Picture.Width);
    }

    /// <summary>
    /// A row literal right before Picture.Row's call is one ldc.i4 of its byte over both instructions (ldstr's 5 bytes and
    /// call's 5: Size 10), at the literal's offset; every other instruction keeps its offset.
    /// </summary>
    [Fact]
    public void A_literal_row_folds_into_one_constant_over_both_instructions_and_the_offsets_stay()
    {
        var main = MainOf("""
            using ChipSharp.Components;

            class Program
            {
                static int got;

                static void Main()
                {
                    got = Picture.Row(".##..##.");
                    got += Picture.Row("..#..");
                }
            }
            """);

        var constants = main.Body!.Instructions.Where(i => i.OpCode == IlOpCode.Ldc_I4).ToList();
        Assert.Equal([102, 4], constants.Select(i => ((IlInt32Operand)i.Operand!).Value));
        Assert.All(constants, constant => Assert.Equal(10, constant.Size));
        Assert.DoesNotContain(main.Body.Instructions, i => i.OpCode is IlOpCode.Ldstr or IlOpCode.Call);
        // each instruction starts where the one before ends: none moved
        var instructions = main.Body.Instructions;
        for (var i = 1; i < instructions.Count; i++)
        {
            Assert.Equal(instructions[i - 1].Offset + instructions[i - 1].Size, instructions[i].Offset);
        }
    }

    [Fact]
    public void A_row_a_branch_reaches_a_row_that_is_no_literal_and_another_types_Row_stay_calls()
    {
        var main = MainOf("""
            using ChipSharp.Components;

            class Program
            {
                static int got;
                static string text = "#.#.#.#.";
                static bool flag;

                static void Main()
                {
                    got = Picture.Row(flag ? ".#" : "#.");      // the call is a branch's target: another string reaches it
                    got += Picture.Row(text);                  // no literal
                    got += Mine.Picture.Row("#");              // another type's Row(string)
                }
            }

            namespace Mine
            {
                static class Picture
                {
                    public static byte Row(string row) => (byte)row.Length;
                }
            }
            """);

        var calls = main.Body!.Instructions.Where(i => i.OpCode == IlOpCode.Call)
            .Select(i => ((IlMethodOperand)i.Operand!).Method).ToList();
        Assert.Equal(["ChipSharp.Components.Picture", "ChipSharp.Components.Picture", "Mine.Picture"],
            calls.Select(method => ((IlNamedType)method.DeclaringType).FullName));
        Assert.DoesNotContain(main.Body.Instructions, i => i.OpCode == IlOpCode.Ldc_I4 && i.Size == 10);
    }

    /// <summary>
    /// Frame.Picture: bit 7 of each row lands at x, a row a pixel lower each, the bits that are off clear the pixels under
    /// them, and what runs past the right edge is cut (at x = 125 of a 128-wide frame, 3 columns).
    /// </summary>
    [Fact]
    public void Frame_Picture_puts_bit_7_at_x_clears_the_bits_that_are_off_and_stops_at_the_right_edge()
    {
        Span<byte> frame = stackalloc byte[128 * 2];
        frame.Fill(255);

        Frame.Picture(frame, 128, 10, 3, Picture.Row("#......#"), Picture.Row(".##..##."));

        bool On(Span<byte> f, int x, int y) => (f[(y / 8 * 128) + x] >> (y % 8) & 1) != 0;
        Assert.True(On(frame, 10, 3));
        Assert.False(On(frame, 11, 3));
        Assert.True(On(frame, 17, 3));
        Assert.False(On(frame, 10, 4));
        Assert.True(On(frame, 11, 4));
        Assert.True(On(frame, 12, 4));
        Assert.False(On(frame, 13, 4));
        Assert.True(On(frame, 9, 3));   // outside the picture: left as it was
        Assert.True(On(frame, 18, 3));
        Assert.True(On(frame, 10, 5));

        Span<byte> edge = stackalloc byte[128];
        Frame.Picture(edge, 128, 125, 0, Picture.Row("########"));
        Assert.Equal(3, edge.ToArray().Count(column => column != 0));
        Assert.Equal([1, 1, 1], edge[125..].ToArray());
    }

    /// <summary>
    /// The bytes themselves (params) on the last span parameter of the APIs the sweep named, so a call gives them one by
    /// one; and the checksums give what they gave for a span.
    /// </summary>
    [Fact]
    public void The_APIs_take_their_bytes_as_they_are_and_the_checksums_are_the_same()
    {
        (Type Type, string Method)[] taking =
        [
            (typeof(Uart), "Write"), (typeof(ConsolePort), "Write"), (typeof(BleSerial), "Write"), (typeof(Bitstream), "Write"),
            (typeof(Storage), "Write"), (typeof(ExternalFlash), "Write"), (typeof(Ble), "Write"), (typeof(I2c), "Write"),
            (typeof(Spi), "Write"), (typeof(Lcd), "Character"), (typeof(Frame), "Picture"), (typeof(Hc595), "Write"),
            (typeof(Crc8), "Sensirion"), (typeof(Crc8), "Maxim"), (typeof(Rc522), "CrcA"), (typeof(Rc522), "Bcc"),
            (typeof(SdCard), "Crc7"), (typeof(SdCard), "Crc16"), (typeof(W25q), "Program"), (typeof(Ds1302), "WriteRam"),
        ];
        Assert.All(taking, item =>
        {
            var methods = item.Type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == item.Method).ToList();
            Assert.NotEmpty(methods);
            Assert.Contains(methods, method => method.GetParameters() is { Length: > 0 } parameters
                && parameters[^1].IsDefined(typeof(ParamCollectionAttribute), false)
                && parameters[^1].ParameterType == typeof(ReadOnlySpan<byte>));
        });
        Assert.All(typeof(Ble).GetMethods().Where(method => method.Name == "Advertise" && method.GetParameters().Length > 1),
            method => Assert.True(method.GetParameters()[^1].IsDefined(typeof(ParamCollectionAttribute), false)));

        Assert.Equal(146, Crc8.Sensirion(190, 239));
        Assert.Equal(Crc8.Sensirion([190, 239]), Crc8.Sensirion(190, 239));
        Assert.Equal(216, Crc8.Maxim(1, 2, 3));
        Assert.Equal(7, Rc522.Bcc(1, 2, 4));
        Assert.Equal(74, SdCard.Crc7(64, 0, 0, 0, 0));
    }

    [Fact]
    public void The_erased_bytes_have_names()
    {
        Assert.Equal(255, Storage.Erased);
        Assert.Equal(255, ExternalFlash.Erased);
    }

    /// <summary>The program's Main, its IL as the front end reads it (Picture.Row folded where it folds).</summary>
    private static IlMethod MainOf(string source)
    {
        var assembly = IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly],
            "Pictures"), "Pictures.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
        return Assert.Single(assembly.FindType("Program")!.Methods, method => method.Name == "Main");
    }
}
