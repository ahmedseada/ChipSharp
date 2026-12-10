using ChipSharp.Backend.Llvm;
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
/// ChipSharp.Components' external memories in a program, as chipsharp check and build see it, without building: every
/// member of each passes the check for the Uno and lowers with no heap over the runtime's SPI, pin and wait functions only
/// (each core compiled for SpiDevice, called directly), with no floating-point code and no static field; and a program
/// that uses none of them has nothing of them. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class ExternalMemoryProgramTests
{
    /// <summary>Every member of each part: a 23LC1024, an APS6404L, an MB85RS64V and a 25LC256, their chip selects on D10 to D7.</summary>
    private const string EveryPart = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 4_000_000, mode: 0);
                Pin.Output(2);
                Span<byte> bytes = stackalloc byte[16];

                var ram = new Sram23(bus: 0, cs: 10, size: 131_072);
                var good = ram.Open() && ram.Size == Sram23.SizeOf(131_072);
                good &= ram.Write(0x1FF00, bytes) && ram.Read(0x1FF00, bytes);

                var psram = new Aps6404(bus: 0, cs: 9, frequency: 4_000_000);
                good &= psram.Open() && psram.Size == Aps6404.SizeOf(psram.Id) && Aps6404.Burst(4_000_000) == 2;
                good &= psram.Write(0x700000, bytes) && psram.Read(0x700000, bytes);

                var fram = new Mb85rs(bus: 0, cs: 8, size: 8192);
                good &= fram.Open() && fram.Size == Mb85rs.SizeOf(8192);
                good &= fram.Write(0x0100, bytes) && fram.Read(0x0100, bytes);

                var eeprom = new Eeprom25(bus: 0, cs: 7, size: 32768);
                good &= eeprom.Open() && eeprom.Size == 32768 && Eeprom25.PageSize(32768) == 64;
                good &= eeprom.Write(0x0100, bytes) && eeprom.Read(0x0100, bytes);

                Pin.Write(2, good);
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void Every_part_passes_the_check_for_the_Uno_and_lowers_with_no_heap_over_the_runtimes_functions_only()
    {
        var target = Shipped.Load("uno");
        var assembly = Load(EveryPart);

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiTransfer", "ChipSharp.Runtime.PinOutput",
                "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.DelayMicroseconds",
            },
            externals.ToHashSet());
        Assert.DoesNotContain(externals, name => name.Contains("Components", StringComparison.Ordinal));

        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        foreach (var core in new[] { "Sram23Core", "Aps6404Core", "Mb85rsCore", "Eeprom25Core" })
        {
            Assert.Contains(types, name => name.StartsWith("ChipSharp.Components." + core, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(module.Globals, global => global.Name.Contains("ChipSharp.Components", StringComparison.Ordinal)
            && !global.IsConstant);

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
    }

    [Fact]
    public void Fat_over_each_memorys_blocks_formats_and_writes_with_no_heap_for_the_Uno_calling_each_directly()
    {
        var assembly = Load("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 4_000_000, mode: 0);
                    I2c.Open(0, sda: 18, scl: 19, frequency: 400_000);
                    Pin.Output(2);
                    Span<byte> sector = stackalloc byte[512];
                    var fram = new Mb85rs(bus: 0, cs: 10, size: 8192);
                    var eeprom = new Eeprom25(bus: 0, cs: 9, size: 32768);
                    var i2c = new At24c(bus: 0, address: 0x50, size: 4096);
                    var good = fram.Open() && eeprom.Open() && i2c.Open();

                    var one = new Fat<Mb85rsBlocks>(new Mb85rsBlocks(fram), sector);
                    good &= (one.Mount() || one.Format()) && one.Append("LOG.TXT", out var a) && one.Write(ref a, "x"u8) == 1
                        && one.Close(ref a);
                    var two = new Fat<Eeprom25Blocks>(new Eeprom25Blocks(eeprom), sector);
                    good &= (two.Mount() || two.Format()) && two.Append("LOG.TXT", out var b) && two.Write(ref b, "x"u8) == 1
                        && two.Close(ref b);
                    var three = new Fat<At24cBlocks>(new At24cBlocks(i2c), sector);
                    good &= (three.Mount() || three.Format()) && three.Append("LOG.TXT", out var c) && three.Write(ref c, "x"u8) == 1
                        && three.Close(ref c);
                    Pin.Write(2, good);
                }
            }
            """);
        var target = Shipped.Load("uno");

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);
        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        foreach (var part in new[] { "Mb85rsBlocks", "Eeprom25Blocks", "At24cBlocks", "MemoryBlocks", "Mb85rsCore", "Eeprom25Core" })
        {
            Assert.Contains(types, name => name.StartsWith("ChipSharp.Components." + part, StringComparison.Ordinal));
        }

        Assert.Contains(program.Methods, m => m.DeclaringType.FullName.StartsWith("ChipSharp.Components.Fat<", StringComparison.Ordinal)
            && m.Name == "Format");
        Assert.DoesNotContain(module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name),
            name => name.Contains("Components", StringComparison.Ordinal));
        Assert.DoesNotContain(module.Globals, global => global.Name.Contains("ChipSharp.Components", StringComparison.Ordinal)
            && !global.IsConstant);
    }

    [Fact]
    public void A_program_that_uses_none_has_nothing_of_them()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Spi.Open(0, sck: 13, tx: 11, rx: 12, frequency: 1_000_000, mode: 0);
                    Pin.Output(2);
                }
            }
            """), Shipped.Load("uno"));
        Assert.DoesNotContain(program.Methods,
            method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal));
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Memories");
        return IlAssembly.Load(bytes, "Memories.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
