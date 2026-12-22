using System.Buffers.Binary;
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
        // (it calls only functions of the first lists: the first version a firmware for live upload had)
        Assert.Equal(BytecodeAbi.FirstLiveVersion, image.Abi);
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
    public void On_a_chip_of_2_byte_pointers_a_relocation_counts_bytes_as_its_fields_start_at_any_byte()
    {
        // the AVR's layout aligns nothing: the strings lie one after another, a header at an odd offset too
        const string source = """
            using System;

            static class Program
            {
                static void Main()
                {
                    Console.Write("road : ");
                    Console.Write(" (");
                    Console.Write("north");
                    Console.WriteLine(")");
                }
            }
            """;
        var program = BytecodeRun.Emit(source, "Strings", BytecodeRun.Targets.Load("uno"));
        var image = BytecodeImage.Read(program.Image);

        Assert.True(image.Small);
        Assert.Equal(2, image.PointerSize);
        var types = image.Relocations.Where(r => r.Kind == RelocationKind.Symbol).ToList();
        Assert.Equal(4, types.Count);
        Assert.Contains(types, r => r.Offset % 2 == 1);
        // each string's header holds the index of its type, chipsharp_string_type's, where the relocation says
        Assert.All(types, r => Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(program.Image.AsSpan(image.ConstOffset + (int)r.Offset))));
    }

    [Fact]
    public void A_branch_on_a_constant_writes_the_way_it_goes_only()
    {
        // a generic method's instance for int: the double way is never written, nor what only it calls
        const string source = """
            using System;

            static class Program
            {
                static double Twice(double value) => value * 2;

                static int Scale<T>(int value) => typeof(T) == typeof(double) ? (int)Twice(value) : value + 1;

                static void Main() => Console.WriteLine(Scale<int>(20));
            }
            """;
        var program = BytecodeRun.Emit(source, "Constant", BytecodeRun.Targets.Load("host"));

        Assert.DoesNotContain(program.UsedOpcodes, op => OpcodeTable.Of(op).Name.Contains("F64", StringComparison.Ordinal)
            || OpcodeTable.Of(op).Name is "I2D" or "D2I");
        Assert.DoesNotContain(program.Methods, m => m.Name == "Program.Twice");
        Assert.Equal("21\r\n", ReferenceVm.Run(program.Image).Text);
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
    public void A_handler_whose_event_is_cleared_first_calls_the_clear_function_of_ABI_3()
    {
        const string source = """
            using ChipSharp.Hardware;

            partial class Program
            {
                static volatile int presses;

                static void Main()
                {
                    Pin.Input(14, Pull.Up);
                    Pin.WatchFalling(14);
                    while (presses < 3)
                    {
                    }
                }

                [Interrupt(Event.Pin)]
                static void Pressed() => presses++;
            }
            """;
        var target = BytecodeRun.Targets.Load("pico");
        var assembly = IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], "Presses"), "Presses.dll");
        var module = IlToTir.Lower(WholeProgramPass.Check(assembly, target).ToProgram());
        var image = BytecodeImage.Read(BytecodeEmitter.Emit(module, target.WithoutHeap()).Image);

        Assert.Contains(BytecodeAbi.ExternalIndex("chipsharp_clear_pin_event")!.Value, image.Externals.Select(e => e.AbiIndex));
        Assert.Equal(3, image.Abi);
    }

    [Fact]
    public void Every_external_the_corpora_and_the_examples_call_is_in_the_stable_list_with_its_signature()
    {
        // the corpora on the PC and on a chip without a heap; the examples on their chips, with the events (their
        // interrupt entries call the target's clear functions), the buses and the parts' drivers, which the corpora have
        // not. A firmware for live upload makes a thunk with each signature, for any program uploaded later. The functions
        // the contract added since the stable list (Interpreter = false: the serial line control, device mode, the USB
        // classes, CAN, ...) are the native code's only, never in it: an example's calls of them are left out
        var calls = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        void Take(BytecodeProgram program, string where)
        {
            foreach (var external in program.Externals)
            {
                if (ChipSharp.Abstractions.HardwareContract.Find(external.Symbol) is { Interpreter: false })
                {
                    continue;
                }

                if (external.AbiIndex is null)
                {
                    missing.Add($"{external.Symbol} ({where})");
                    continue;
                }

                if (!calls.TryGetValue(external.Symbol, out var signatures))
                {
                    calls[external.Symbol] = signatures = new SortedSet<string>(StringComparer.Ordinal);
                }

                signatures.Add(BytecodeAbi.SignatureText(external.ReturnType, external.ParameterTypes));
            }
        }

        foreach (var targetName in new[] { "host", "ch32v003-evt" })
        {
            var target = BytecodeRun.Targets.Load(targetName);
            foreach (var (name, source) in ConformancePrograms.All)
            {
                if (BytecodeRun.Lower(source, name, target).Module is { } module)
                {
                    Take(BytecodeEmitter.Emit(module, module.UsesHeap ? target : target.WithoutHeap()), name);
                }
            }
        }

        var scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var (prefix, board) in new[]
            {
                ("pico-", "pico"), ("esp32c5-", "esp32c5-devkitc"), ("ch32v003-", "ch32v003-evt"),
                ("stm8-", "stm8s103-board"), ("uno-", "uno"),
            })
            {
                foreach (var folder in Directory.GetDirectories(Repository.Examples, prefix + "*"))
                {
                    var example = Path.GetFileName(folder);
                    // on the board the example's project names (pico-usb for the USB classes' and some parts'), else the
                    // chip's first
                    var named = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(ExampleProjects.Project(example)),
                        @"for the target\s+""(?<board>[\w-]+)""");
                    var target = BytecodeRun.Targets.Load(named.Success ? named.Groups["board"].Value : board);
                    if (Live.LiveExamples.NativeOnly.Contains(example))
                    {
                        continue; // the native code's alone (Bitstream): never the interpreter's
                    }

                    var assembly = IlAssembly.Load(Live.LiveExamples.Compile(example, Path.Combine(scratch, example)));
                    var module = IlToTir.Lower(WholeProgramPass.Check(assembly, target).ToProgram());
                    Take(BytecodeEmitter.Emit(module, module.UsesHeap ? target : target.WithoutHeap()), example);
                }
            }
        }
        finally
        {
            Scratch.Delete(scratch);
        }

        Assert.True(missing.Count == 0, $"not in the stable list: {string.Join(", ", missing)}");
        Assert.All(calls, call => Assert.True(call.Value.Count == 1, $"{call.Key} is called as {string.Join(" and ", call.Value)}"));
        var text = SignaturesFile(calls.ToDictionary(call => call.Key, call => call.Value.Single(), StringComparer.Ordinal));
        if (Environment.GetEnvironmentVariable(Chips.ChipFiles.RegenerateVariable) == "1")
        {
            File.WriteAllText(SignaturesPath, text);
        }

        Assert.Equal(text.ReplaceLineEndings("\n"), File.ReadAllText(SignaturesPath).ReplaceLineEndings("\n"));
    }

    private static string SignaturesPath => Path.Combine(Repository.Root, "src", "ChipSharp.Bytecode", "BytecodeAbiSignatures.cs");

    /// <summary>src/ChipSharp.Bytecode/BytecodeAbiSignatures.cs with <paramref name="signatures"/>, in the stable list's order.</summary>
    private static string SignaturesFile(IReadOnlyDictionary<string, string> signatures)
    {
        var text = new System.Text.StringBuilder();
        text.Append("""
            namespace ChipSharp.Bytecode;

            /// <summary>
            /// The TIR signature of each function of <see cref="BytecodeAbi.Externals"/> that a program calls: the result's letter,
            /// a colon, a letter for each parameter (v void, b bool, c i8, s i16, i i32, l i64, f f32, d f64, n nint, p ptr, r ref).
            /// Written by a test (BytecodeEmitterTests, with CHIPSHARP_REGENERATE=1) from the calls of every program of the corpora
            /// and of every example on its chip, which it checks against it.
            /// </summary>
            internal static class BytecodeAbiSignatures
            {
                public static IReadOnlyDictionary<string, string> Table { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
                {

            """);
        foreach (var symbol in BytecodeAbi.Externals.Where(signatures.ContainsKey))
        {
            text.Append($"        [\"{symbol}\"] = \"{signatures[symbol]}\",\n");
        }

        text.Append("    };\n}\n");
        return text.ToString();
    }

    [Fact]
    public void Every_function_an_interrupts_entry_calls_first_is_in_the_stable_list()
    {
        var clears = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in BytecodeRun.Targets.Names)
        {
            var target = BytecodeRun.Targets.Load(name);
            foreach (var interrupt in Frontend.Interrupts.ForTarget(target).Values.Where(i => i.Clear is not null))
            {
                clears.Add(interrupt.Clear!);
            }
        }

        Assert.Contains("chipsharp_clear_pin_event", clears);
        Assert.All(clears, clear => Assert.True(BytecodeAbi.ExternalIndex(clear) is not null, $"{clear} is not in the stable list"));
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
