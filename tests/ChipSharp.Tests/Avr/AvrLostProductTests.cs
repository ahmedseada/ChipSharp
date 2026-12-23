using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The products LLVM 22.1.8 loses in r0 on an AVR, as the build deals with them (r/avr-r0-product: 9dd15817, c22bf77b,
/// 3c4f2f1c; AvrProducts): the programs that printed wrong numbers on the Uno with no message print what .NET prints; what
/// cannot be put right in place is compiled without LLVM's register coalescer, right, with a note that names the method,
/// from an empty build cache and from a full one; what cannot be put right at all stops the build; and the target's switch,
/// "clang.lostProducts", does what each of its values says.
/// </summary>
public sealed class AvrLostProductTests : IDisposable
{
    /// <summary>
    /// A function that loses a product where it cannot be put right: the stack pointer moves between the access that
    /// takes the flags and the line that puts them back. The same assembly with or without LLVM's coalescer.
    /// </summary>
    private const string Unrepairable = "\"mul r24, r22\\n\\tin r0, 63\\n\\tpush r24\\n\\tpop r24\\n\\tout 63, r0\\n\\t" +
        "mov r24, r0\\n\\tclr r1\\n\\t\"";

    /// <summary>The same with an access beyond Y+63 in between, which a push and a pop of r0 put right.</summary>
    private const string Repairable = "\"mul r24, r22\\n\\tin r0, 63\\n\\tadiw r28, 2\\n\\tldd r25, Y+62\\n\\tsbiw r28, 2\\n\\t" +
        "out 63, r0\\n\\tmov r24, r0\\n\\tclr r1\\n\\t\"";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A recursion that passes a struct on by value, with products by 3 and 40, from 16 bytes to 60 (values of LLVM's below
    /// 32, bytes in memory from there): at 24 bytes it printed 1616315698 for .NET's 1616315266.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(40)]
    [InlineData(48)]
    [InlineData(60)]
    public async Task A_recursion_that_passes_a_struct_on_with_products_prints_what_dotnet_prints(int size)
    {
        var output = await PrintsWhatDotnetPrints("Deep" + size.ToString(CultureInfo.InvariantCulture),
            AvrProductPrograms.Deep(size));

        if (size == 24)
        {
            Assert.Equal("1616315266\r\n", output);
        }
    }

    /// <summary>
    /// A struct on the stack whose fields 64 bytes in get products (the store reads r0 itself), and generated methods of
    /// some 30 ints and products with calls in between.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("Far")]
    [InlineData("K21")]
    [InlineData("K24")]
    [InlineData("K31")]
    [InlineData("K34")]
    public async Task Methods_with_products_far_in_their_frame_print_what_dotnet_prints(string name)
    {
        await PrintsWhatDotnetPrints(name, name switch
        {
            "Far" => AvrProductPrograms.Far,
            "K21" => AvrProductPrograms.K21,
            "K24" => AvrProductPrograms.K24,
            "K31" => AvrProductPrograms.K31,
            _ => AvrProductPrograms.K34,
        });
    }

    /// <summary>
    /// The slower way: a generated program whose product the repair cannot put right in place (shp310) is compiled without
    /// LLVM's register coalescer, and is right. The build says so in a note that names the method and the file, and says it
    /// again when the object comes from the build cache: the object carries its mark.
    /// </summary>
    [AvrSimulatorFact]
    public async Task The_slower_way_is_right_and_its_note_comes_from_an_empty_and_from_a_full_build_cache()
    {
        var assembly = AvrFixRuns.Compile(AvrProductPrograms.Shp310, "Shp310");
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, "Shp310", Path.Combine(_scratch, "dotnet"));
        var cache = Path.Combine(_scratch, "cache");
        const string Note = "Program_F2 (Shp310.ll): LLVM's code for the AVR would lose the result of a multiplication here, " +
            "and ChipSharp cannot put it right in place, so the whole file is compiled without LLVM's register coalescer: the " +
            "program is right, but some 10 to 20% bigger.";

        var (first, firstNotes) = AvrFixRuns.BuildUno(assembly, "Shp310", Path.Combine(_scratch, "first"), cacheFolder: cache);
        var cached = Directory.GetFiles(cache, "*", SearchOption.AllDirectories).Length;
        var (second, secondNotes) = AvrFixRuns.BuildUno(assembly, "Shp310", Path.Combine(_scratch, "second"), cacheFolder: cache);

        Assert.Contains(Note, firstNotes);
        Assert.Contains(Note, secondNotes);
        Assert.True(cached > 0, "the first build put nothing in the build cache");
        Assert.Equal(cached, Directory.GetFiles(cache, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(File.ReadAllBytes(first.Hex), File.ReadAllBytes(second.Hex));
        var run = await AvrSimulator.RunAsync(second.Hex, 120_000);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
    }

    /// <summary>
    /// "clang.lostProducts" in targets/arch/avr.json, each value on the program that printed 1616315698: "repair" (the
    /// target's) puts the product right with no note; "withoutCoalescer" compiles everything without the coalescer, right,
    /// bigger, with the note that says so; "ignore" compiles as LLVM does and does not read its assembly, with no note.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("repair")]
    [InlineData("withoutCoalescer")]
    [InlineData("ignore")]
    public async Task Each_value_of_lostProducts_builds_as_it_says(string value)
    {
        var assembly = AvrFixRuns.Compile(AvrProductPrograms.Deep(24), "Deep24");
        var target = AvrFixRuns.UnoWithLostProducts(Path.Combine(_scratch, "targets"), value);
        var folder = Path.Combine(_scratch, value);

        var (program, notes) = AvrFixRuns.BuildUno(assembly, "Deep24", folder, target, useCache: false);
        var run = await AvrSimulator.RunAsync(program.Hex, 10_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        var products = notes.Where(note => note.Contains("coalescer", StringComparison.Ordinal)).ToList();
        var assemblies = Directory.GetFiles(folder, "*.o.s");
        switch (value)
        {
            case "repair":
                Assert.Empty(products);
                Assert.Equal("1616315266\r\n", AvrFixRuns.Text(run.Usart0));
                Assert.Contains(Path.Combine(folder, "Deep24.ll.o.s"), assemblies);
                break;
            case "withoutCoalescer":
                Assert.Equal(["the program and the runtime are compiled without LLVM's register coalescer, as the target's " +
                    "\"clang.lostProducts\" says: some 10 to 20% more flash."], products);
                Assert.Equal("1616315266\r\n", AvrFixRuns.Text(run.Usart0));
                var (repaired, _) = AvrFixRuns.BuildUno(assembly, "Deep24", Path.Combine(_scratch, "shipped"), useCache: false);
                Assert.True(program.Memory.Code!.Used > repaired.Memory.Code!.Used,
                    $"{program.Memory.Code.Used} bytes of flash without the coalescer, {repaired.Memory.Code.Used} with");
                break;
            default:
                Assert.Empty(products);
                Assert.Empty(assemblies);
                break;
        }
    }

    [AvrFact]
    public void Any_other_value_of_lostProducts_stops_the_build_with_the_values_it_takes()
    {
        var target = AvrFixRuns.UnoWithLostProducts(Path.Combine(_scratch, "targets"), "off");

        var assembly = AvrFixRuns.Compile(AvrProductPrograms.Deep(24), "Deep24");

        var error = Assert.Throws<ChipSharpException>(() =>
            AvrFixRuns.BuildUno(assembly, "Deep24", Path.Combine(_scratch, "out"), target, useCache: false));

        Assert.Equal("Target 'uno': 'clang.lostProducts' is \"off\"; it is \"repair\", \"withoutCoalescer\" or \"ignore\".",
            error.Message);
    }

    /// <summary>
    /// C whose assembly loses a product (inline assembly, so that it is the same whatever LLVM does): the toolchain reads the
    /// assembly of the runtime's C as of the program's .ll, puts it right with a push and a pop of r0, and the product is
    /// right: 7 times 9.
    /// </summary>
    [AvrSimulatorFact]
    public async Task A_product_lost_in_the_assembly_of_C_is_put_right_too()
    {
        var program = UnoProgram.BuildC(_scratch, "Repairable", Multiplies(Repairable));

        var run = await AvrSimulator.RunAsync(program.Hex, 1000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("63\r\n", AvrFixRuns.Text(run.Usart0));
        var assembly = File.ReadAllText(Path.Combine(_scratch, "Repairable", "program.c.o.s")).ReplaceLineEndings("\n");
        Assert.Contains("\tmul\tr24, r22\n\tpush\tr0\n\tin\tr0, 63\n", assembly, StringComparison.Ordinal);
        Assert.Contains("\tout\t63, r0\n\tpop\tr0\n\tmov\tr24, r0\n", assembly, StringComparison.Ordinal);
    }

    /// <summary>
    /// The last resort: a product lost where no push and pop can go round the access (the stack pointer moves in it), with
    /// the coalescer and without, stops the build with what to do.
    /// </summary>
    [AvrFact]
    public void A_product_lost_where_it_cannot_be_put_right_stops_the_build()
    {
        var error = Assert.Throws<ChipSharpException>(() =>
            UnoProgram.BuildC(_scratch, "Unrepairable", Multiplies(Unrepairable)));

        Assert.Equal("LLVM's code for the AVR loses the result of a multiplication in 'program.c', a fault of its AVR code " +
            "generator that ChipSharp cannot put right here. Methods with fewer variables, or smaller structs and arrays on " +
            "the stack, avoid it.", error.Message);
    }

    /// <summary>
    /// A C program that prints what <paramref name="body"/>, inline assembly with 7 in r24 and 9 in r22, leaves in r24.
    /// </summary>
    private static string Multiplies(string body) => $$"""
        static unsigned char multiply(unsigned char a, unsigned char b)
        {
            register unsigned char x __asm__("r24") = a;
            register unsigned char y __asm__("r22") = b;
            __asm__ volatile({{body}} : "+r"(x) : "r"(y) : "r0", "r25", "memory");
            return x;
        }

        int chipsharp_entry(void)
        {
            print_number(multiply(7, 9));
            print("\r\n");
            return 0;
        }
        """;

    /// <summary>
    /// Runs <paramref name="source"/> on .NET and on the simulated Uno: the same bytes over USART0, which it returns.
    /// </summary>
    private async Task<string> PrintsWhatDotnetPrints(string name, string source)
    {
        var assembly = AvrFixRuns.Compile(source, name);
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, name, Path.Combine(_scratch, "dotnet"));
        var program = UnoBuild.Build(assembly, name, Path.Combine(_scratch, "uno"));

        var run = await AvrSimulator.RunAsync(program.Hex, 120_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
        return AvrFixRuns.Text(run.Usart0);
    }
}
