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
/// ChipSharp.Components' AS5600 angle sensor and W25Q flash in a program, as chipsharp check and build see it, without
/// building: every member of both passes the check for the Uno and lowers with no heap over the runtime's I2C, SPI, pin
/// and wait functions only (W25qCore compiled for SpiDevice, called directly), with no floating-point code and none of
/// W25qBlocks' buffer; W25qBlocks under Fat passes for the Pico and lowers with no heap, its 4 KB buffer a static array
/// of the program; and a program that uses none of them has nothing of them. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class As5600W25qProgramTests
{
    /// <summary>Every member of both parts; the pins are put in for each board.</summary>
    private const string BothParts = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                I2c.Open(0, sda: SDA, scl: SCL, frequency: 400_000);
                Spi.Open(0, sck: SCK, tx: MOSI, rx: MISO, frequency: 4_000_000, mode: 0);
                Pin.Output(LED);

                var knob = new As5600(bus: 0);
                var good = knob.Open() && knob.Magnet() == As5600Magnet.Good && knob.Status() == 0x20;
                var raw = knob.RawAngle();
                good &= knob.SetZeroPosition(raw) && knob.SetMaxPosition((raw + 1024) & 4095);
                var turned = As5600.ToCentidegrees(knob.Angle()) + knob.Magnitude() + knob.ZeroPosition() + knob.MaxPosition()
                    + As5600.FromRegisters(0x01, 0x23) + (int)As5600.ToMagnet(0x28);

                var flash = new W25q(bus: 0, cs: CS);
                Span<byte> bytes = stackalloc byte[16];
                if (flash.Open() && flash.Size == W25q.SizeOf(flash.JedecId))
                {
                    good &= flash.Protect(false) && flash.EraseSector(0x1000) && flash.Program(0x1000, bytes);
                    good &= flash.Read(0x1000, bytes) && flash.FastRead(0x1000, bytes);
                    good &= flash.EraseBlock32(0x8000) && flash.EraseBlock64(0x10000) && !flash.IsBusy();
                    good &= flash.WriteStatus(3, flash.ReadStatus(3)) && flash.EraseChip();
                    flash.Sleep();
                }

                Pin.Write(LED, good || turned > 0);
            }
        }
        """;

    /// <summary>A volume on the flash through W25qBlocks: a log appended and the blocks flushed.</summary>
    private const string Volume = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
                Pin.Output(25);
                var flash = new W25q(bus: 0, cs: 17);
                if (!flash.Open())
                {
                    return;
                }

                var blocks = new W25qBlocks(flash);
                Span<byte> sector = stackalloc byte[512];
                var disk = new Fat<W25qBlocks>(blocks, sector);
                var written = false;
                if (disk.Mount() && disk.Append("LOG.TXT", out var log))
                {
                    written = disk.Write(ref log, "hello\r\n"u8) == 7 && disk.Close(ref log) && blocks.Flush();
                }

                Pin.Write(25, written && blocks.BlockCount > 0);
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void Both_pass_the_check_for_the_Uno_and_lower_with_no_heap_over_the_runtimes_functions_only()
    {
        var target = Shipped.Load("uno");
        var assembly = Load(BothParts.Replace("SDA", "18", StringComparison.Ordinal).Replace("SCL", "19", StringComparison.Ordinal)
            .Replace("SCK", "13", StringComparison.Ordinal).Replace("MOSI", "11", StringComparison.Ordinal)
            .Replace("MISO", "12", StringComparison.Ordinal).Replace("LED", "2", StringComparison.Ordinal)
            .Replace("CS", "10", StringComparison.Ordinal));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToList();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.I2cOpen", "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiTransfer",
                "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinWrite", "ChipSharp.Runtime.DelayMicroseconds",
            },
            externals.ToHashSet());
        Assert.DoesNotContain(externals, name => name.Contains("As5600", StringComparison.Ordinal)
            || name.Contains("W25q", StringComparison.Ordinal));

        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        Assert.Contains("ChipSharp.Components.As5600", types);
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.W25qCore", StringComparison.Ordinal));
        Assert.DoesNotContain(types, name => name.StartsWith("ChipSharp.Components.W25qBlocks", StringComparison.Ordinal));
        Assert.DoesNotContain(module.Globals, global => global.Name.Contains("W25qBlocks", StringComparison.Ordinal));

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
    }

    [Fact]
    public void W25qBlocks_under_Fat_passes_for_the_Pico_with_no_heap_its_buffer_a_static_array_of_4_KB()
    {
        var target = Shipped.Load("pico");
        var assembly = Load(Volume);

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var types = program.Methods.Select(m => m.DeclaringType.FullName).ToHashSet();
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.W25qBlocksCore", StringComparison.Ordinal));
        Assert.Contains(types, name => name.StartsWith("ChipSharp.Components.Fat<", StringComparison.Ordinal));
        var buffer = Assert.Single(module.Globals, global => global.Name.Contains("W25qBlocksCore", StringComparison.Ordinal)
            && global.Name.Contains("_buffer", StringComparison.Ordinal));
        Assert.False(buffer.IsConstant);
        Assert.Contains("4096", buffer.Type.ToString(), StringComparison.Ordinal);

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
    }

    [Fact]
    public void A_program_that_uses_neither_has_nothing_of_them()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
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
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "AngleFlash");
        return IlAssembly.Load(bytes, "AngleFlash.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
