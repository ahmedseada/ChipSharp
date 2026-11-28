using ChipSharp.Bytecode;
using ChipSharp.Bytecode.Vm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Bytecode;

/// <summary>
/// The emitter's images: what they hold and in which form, read back by <see cref="BytecodeImage"/> and the
/// disassembler; what the helpers of the frontend become (the checked divisions, the array checks, the small methods
/// put in their callers); the handlers the runtime calls; the stable list of externals, which every external the
/// corpora call is in; and the C file the bytecode code generator writes.
/// </summary>
public sealed class BytecodeEmitterTests
{
    private const string Square = """
        using System;

        static class Program
        {
            static int Square(int n) => n * n;

            static void Main()
            {
                Console.WriteLine(Square(12));
            }
        }
        """;

    [Fact]
    public void An_image_reads_back_with_its_tables_its_methods_and_its_names()
    {
        var program = BytecodeRun.Emit(Square, "Square", BytecodeRun.Targets.Load("host"));
        var image = BytecodeImage.Read(program.Image);

        Assert.True(image.Small);
        Assert.Equal(8, image.PointerSize);
        Assert.False(image.UsesHeap);
        Assert.Equal(BytecodeAbi.Version, image.Abi);
        Assert.Equal(program.Methods.Count, image.Methods.Count);
        Assert.Equal("Program.Main", image.MethodName(image.Entry));
        var write = Enumerable.Range(0, image.Externals.Count).Single(i => image.ExternalName(i) == "ChipSharp_Runtime_WriteLineInt32");
        Assert.Equal("vi", ExternalSignatures.Text(image.Externals[write].Signature));
        Assert.Equal(BytecodeAbi.ExternalIndex("ChipSharp_Runtime_WriteLineInt32"), image.Externals[write].AbiIndex);
        Assert.Equal(program.Image.Length, program.Sizes.WithoutNames + program.Sizes.Names);

        var text = Disassembler.Text(image);
        Assert.Contains("method 0 ", text);
        Assert.Contains("ChipSharp_Runtime_WriteLineInt32", text);
        Assert.Equal("144\r\n", ReferenceVm.Run(program.Image).Text);
    }

    [Fact]
    public void A_damaged_or_cut_image_is_refused_saying_why()
    {
        var image = BytecodeRun.Emit(Square, "Square", BytecodeRun.Targets.Load("host")).Image;

        var damaged = (byte[])image.Clone();
        damaged[^1] ^= 0x40;
        Assert.Contains("CRC-32", Assert.Throws<InvalidDataException>(() => BytecodeImage.Read(damaged)).Message);
        Assert.Contains("cut short", Assert.Throws<InvalidDataException>(() => BytecodeImage.Read(image[..^4])).Message);
        Assert.Contains("CSBC", Assert.Throws<InvalidDataException>(() => BytecodeImage.Read("MZ\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0"u8.ToArray())).Message);
    }

    [Fact]
    public void A_method_too_big_for_the_small_form_makes_the_image_wide()
    {
        const string source = """
            using System;

            static class Program
            {
                static void Main()
                {
                    Span<int> numbers = stackalloc int[300];
                    for (var i = 0; i < numbers.Length; i++)
                    {
                        numbers[i] = i * i;
                    }

                    Console.WriteLine(numbers[299]);
                }
            }
            """;
        var program = BytecodeRun.Emit(source, "Wide", BytecodeRun.Targets.Load("host"));

        Assert.False(BytecodeImage.Read(program.Image).Small);
        Assert.Equal("89401\r\n", ReferenceVm.Run(program.Image).Text);
    }

    [Fact]
    public void Objects_name_the_runtimes_descriptors_and_relocate_their_tables()
    {
        const string source = """
            using System;

            abstract class Shape
            {
                public abstract string Name { get; }
            }

            sealed class Circle : Shape
            {
                public override string Name => "circle";
            }

            sealed class Square : Shape
            {
                public override string Name => "square";
            }

            static class Program
            {
                static void Main()
                {
                    Shape[] shapes = [new Circle(), new Square()];
                    foreach (var shape in shapes)
                    {
                        Console.WriteLine(shape.Name);
                    }
                }
            }
            """;
        var program = BytecodeRun.Emit(source, "Shapes", BytecodeRun.Targets.Load("host"));
        var image = BytecodeImage.Read(program.Image);

        Assert.True(image.UsesHeap);
        Assert.Contains("chipsharp_string_type", program.DataSymbols);
        Assert.Contains(image.Relocations, r => r.Kind == RelocationKind.Symbol);
        Assert.Contains(image.Relocations, r => r.Kind == RelocationKind.Const);
        Assert.Contains(image.Relocations, r => r.Kind == RelocationKind.Method);
        Assert.Equal("circle\r\nsquare\r\n", ReferenceVm.Run(program.Image).Text);
    }

    [Fact]
    public void A_division_is_the_checked_opcode_and_stops_as_dotnet_does()
    {
        const string source = """
            using System;

            static class Program
            {
                static int Divide(int a, int b) => a / b;

                static void Main()
                {
                    Console.WriteLine(Divide(7, 2));
                    Console.WriteLine(Divide(1, 0));
                }
            }
            """;
        var program = BytecodeRun.Emit(source, "Divide", BytecodeRun.Targets.Load("host"));
        var run = ReferenceVm.Run(program.Image);

        Assert.Contains(Opcode.DivI32, program.UsedOpcodes);
        Assert.DoesNotContain(program.Methods, m => m.Name.StartsWith("ChipSharp.Division.", StringComparison.Ordinal));
        Assert.Equal("3\r\n", run.Text);
        Assert.Equal(1, run.ExitCode);
        Assert.Contains("System.DivideByZeroException: Attempted to divide by zero.", run.Errors);
    }

    [Fact]
    public void An_array_without_a_heap_is_checked_by_CHECK_INDEX_and_its_helpers_are_gone()
    {
        const string source = """
            using System;

            static class Program
            {
                static int Sum(int[] numbers, int count)
                {
                    var sum = 0;
                    for (var i = 0; i < count; i++)
                    {
                        sum += numbers[i];
                    }

                    return sum;
                }

                static void Main()
                {
                    int[] numbers = [3, 4, 5];
                    Console.WriteLine(Sum(numbers, 3));
                    Console.WriteLine(Sum(numbers, 4));
                }
            }
            """;
        var program = BytecodeRun.Emit(source, "Sum", BytecodeRun.Targets.Load("ch32v003-evt"));
        var run = ReferenceVm.Run(program.Image);

        Assert.Equal(4, BytecodeImage.Read(program.Image).PointerSize);
        Assert.Contains(Opcode.CheckIndex, program.UsedOpcodes);
        Assert.DoesNotContain(program.Methods, m => m.Name is "ChipSharp.Array.Data" or "ChipSharp.Array.Length"
            or "ChipSharp.Array.CheckIndex" or "ChipSharp.Array.Make");
        Assert.Equal("12\r\n", run.Text);
        Assert.Contains("System.IndexOutOfRangeException: Index was outside the bounds of the array.", run.Errors);
    }

    [Fact]
    public void An_interrupt_handler_is_a_method_the_runtime_calls_by_its_number()
    {
        const string source = """
            using ChipSharp.Hardware;

            partial class Program
            {
                static volatile int ticks;

                static void Main()
                {
                    Timing.EveryMilliseconds(10);
                    while (ticks < 3)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick() => ticks++;
            }
            """;
        var target = BytecodeRun.Targets.Load("ch32v003-evt");
        var assembly = IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "Ticks"), "Ticks.dll");
        var module = IlToTir.Lower(WholeProgramPass.Check(assembly, target).ToProgram());
        var program = BytecodeEmitter.Emit(module, target.WithoutHeap());
        var image = BytecodeImage.Read(program.Image);

        var (method, number) = Assert.Single(image.Interrupts);
        Assert.Equal(MethodFlags.Exported, image.Methods[method].Flags);
        Assert.Equal($"chipsharp_isr_irq{number}", Assert.Single(program.Interrupts).Symbol);
        Assert.Contains(BytecodeAbi.ExternalIndex("ChipSharp_Runtime_TimerEveryMilliseconds")!.Value,
            image.Externals.Select(e => e.AbiIndex));
    }

    [Fact]
    public void Every_external_the_corpora_call_is_in_the_stable_list()
    {
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var targetName in new[] { "host", "ch32v003-evt" })
        {
            var target = BytecodeRun.Targets.Load(targetName);
            foreach (var (name, source) in ConformancePrograms.All)
            {
                if (BytecodeRun.Lower(source, name, target).Module is not { } module)
                {
                    continue;
                }

                foreach (var external in BytecodeEmitter.Emit(module, module.UsesHeap ? target : target.WithoutHeap()).Externals)
                {
                    if (external.AbiIndex is null)
                    {
                        missing.Add(external.Symbol);
                    }
                }
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void The_bytecode_code_generator_writes_the_image_as_a_C_array()
    {
        var (module, _) = BytecodeRun.Lower(Square, "Square", BytecodeRun.Targets.Load("host"));
        var file = Assert.Single(new BytecodeCodeGenerator().Generate(module!, BytecodeRun.Targets.Load("host").WithoutHeap()).Files);
        var image = BytecodeEmitter.Emit(module!, BytecodeRun.Targets.Load("host").WithoutHeap(),
            new BytecodeOptions { IncludeNames = false }).Image;

        Assert.Equal(BytecodeCodeGenerator.FileName, file.FileName);
        Assert.Contains($"const unsigned char chipsharp_bytecode[{image.Length}] __attribute__((aligned(8))) = {{", file.Content);
        Assert.Contains($"const unsigned long chipsharp_bytecode_size = {image.Length}ul;", file.Content);
        Assert.StartsWith("0x43, 0x53, 0x42, 0x43,", file.Content.Split('\n')[2].Trim());
    }

    [Fact]
    public void A_target_with_no_heap_refuses_a_program_that_makes_objects()
    {
        var (module, _) = BytecodeRun.Lower("""
            using System;

            sealed class Box
            {
                public int Value;
            }

            static class Program
            {
                static void Main() => Console.WriteLine(new Box { Value = 2 }.Value);
            }
            """, "Box", BytecodeRun.Targets.Load("host"));

        var e = Assert.Throws<Abstractions.ChipSharpException>(() =>
            BytecodeEmitter.Emit(module!, BytecodeRun.Targets.Load("host").WithoutHeap()));
        Assert.Contains("needs a heap", e.Message);
    }

    [Fact]
    public void Every_opcode_the_corpora_use_on_the_PC_is_one_the_table_has()
    {
        var used = new HashSet<Opcode>();
        var target = BytecodeRun.Targets.Load("host");
        foreach (var (name, source) in ConformancePrograms.All.Where(p => p.Name.StartsWith("samples/", StringComparison.Ordinal)))
        {
            used.UnionWith(BytecodeRun.Emit(source, name, target).UsedOpcodes);
        }

        Assert.All(used, op => Assert.NotNull(OpcodeTable.Find((byte)op)));
        Assert.True(used.Count > 60, $"the samples use {used.Count} opcodes: {string.Join(", ", used.Order())}");
    }
}
