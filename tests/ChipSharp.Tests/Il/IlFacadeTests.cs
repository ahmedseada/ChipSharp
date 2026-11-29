using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ChipSharp.Tests.Il;

/// <summary>
/// A .NET type is one type whichever of .NET's assemblies the IL names it in: <c>dotnet build</c> compiles against the
/// reference assemblies (<c>[System.Runtime]System.Span`1</c>), the tests' <see cref="CSharpCompiler"/> against the
/// runtime's own (<c>[System.Private.CoreLib]System.Span`1</c>), a library built for .NET Standard against netstandard
/// (<c>[netstandard]System.Span`1</c>). The runtime's System.Runtime and netstandard forward the type to the assembly
/// that defines it, and ChipSharp follows those forwarders as the CLR does, so the signatures of a program and of a
/// library built against another of them match: an interface's method and the struct's that implements it, in a
/// constrained call through generic code on a chip without a heap.
/// </summary>
public sealed class IlFacadeTests : IDisposable
{
    /// <summary>The device interface and generic code over it of the library built for .NET Standard.</summary>
    private const string DevicesSource = """
        namespace Devices
        {
            public interface IDevice
            {
                bool Read(uint block, System.Span<byte> data);

                bool Write(uint block, System.ReadOnlySpan<byte> data);
            }

            public static class Copier
            {
                public static bool Copy<TDevice>(ref TDevice device, System.Span<byte> into, System.ReadOnlySpan<byte> from)
                    where TDevice : struct, IDevice => device.Read(0, into) && device.Write(1, from);
            }
        }
        """;

    /// <summary>A program's device over the library's interface, which it calls through the library's generic code.</summary>
    private const string DiskProgram = """
        using System;
        using Devices;

        struct Disk : IDevice
        {
            public uint Reads;

            public bool Read(uint block, Span<byte> data)
            {
                Reads++;
                data.Fill((byte)block);
                return data.Length == 512;
            }

            public bool Write(uint block, ReadOnlySpan<byte> data) => data.Length == 512 && data[0] == 0;
        }

        class Program
        {
            static void Main()
            {
                var disk = new Disk();
                Span<byte> data = stackalloc byte[512];
                Copier.Copy(ref disk, data, data);
            }
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// ChipSharp.Components, built with dotnet build, names System.Runtime's Span; a library compiled here names
    /// System.Private.CoreLib's: both are the type System.Runtime forwards to System.Private.CoreLib.
    /// </summary>
    [Fact]
    public void Span_is_one_type_whether_the_IL_names_it_in_System_Runtime_or_in_System_Private_CoreLib()
    {
        var components = IlAssembly.Load(PicoBuild.ComponentsAssembly);
        var program = IlAssembly.Load(CSharpCompiler.Compile("""
            public static class Blocks
            {
                public static bool Read(uint block, System.Span<byte> data) => false;

                public static bool Write(uint block, System.ReadOnlySpan<byte> data) => false;
            }
            """), "Blocks.dll");

        var device = components.FindType("ChipSharp.Components.IBlockDevice")!;
        var blocks = program.FindType("Blocks")!;
        Assert.Equal(Parameter(blocks, "Read"), Parameter(device, "ReadBlock"));
        Assert.Equal(Parameter(blocks, "Write"), Parameter(device, "WriteBlock"));
        Assert.Equal("[System.Private.CoreLib]System.Span`1<uint8>", Parameter(device, "ReadBlock").ToString());

        static IlType Parameter(IlTypeDefinition type, string method) => type.Methods.Single(m => m.Name == method).Parameters[1].Type;
    }

    /// <summary>
    /// The failure the SdCard driver met: a program compiled here, generic over IBlockDevice, calls SdCard's ReadBlock and
    /// WriteBlock (ChipSharp.Components', built against System.Runtime) as the struct's own methods, with no heap.
    /// </summary>
    [Fact]
    public void A_program_generic_over_IBlockDevice_calls_SdCard_s_own_methods_on_a_chip_without_a_heap()
    {
        var assembly = LoadWithComponents("""
            using System;
            using ChipSharp.Components;

            class Program
            {
                static void Main()
                {
                    var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);
                    Span<byte> block = stackalloc byte[512];
                    if (card.Open())
                    {
                        Copy(ref card, block);
                    }
                }

                static void Copy<TDevice>(ref TDevice device, Span<byte> block) where TDevice : struct, IBlockDevice
                {
                    if (device.ReadBlock(0, block))
                    {
                        device.WriteBlock(1, block);
                    }
                }
            }
            """);

        var analysis = WholeProgramPass.Check(assembly, NoHeap());
        Assert.True(analysis.IsSupported, analysis.Details);
        var methods = WholeProgramPass.Analyze(assembly, NoHeap()).Methods.Select(method => method.DisplayName).ToList();
        Assert.Contains("ChipSharp.Components.SdCard.ReadBlock", methods);
        Assert.Contains("ChipSharp.Components.SdCard.WriteBlock", methods);
    }

    /// <summary>
    /// The other way round: ChipSharp.Components' Fat, generic over the device and built against System.Runtime, calls the
    /// ReadBlock and WriteBlock of a device struct of a program compiled here, with no heap: one that implements the
    /// interface implicitly, one explicitly (a MethodImpl, whose signature the program's IL names).
    /// </summary>
    [Fact]
    public void Fat_calls_the_program_s_own_device_struct_on_a_chip_without_a_heap()
    {
        var assembly = LoadWithComponents("""
            using System;
            using ChipSharp.Components;

            struct Disk : IBlockDevice
            {
                public uint BlockCount => 8192;

                public bool ReadBlock(uint block, Span<byte> data)
                {
                    data.Clear();
                    return data.Length == 512;
                }

                bool IBlockDevice.WriteBlock(uint block, ReadOnlySpan<byte> data) => data.Length == 512;
            }

            class Program
            {
                static void Main()
                {
                    Span<byte> sector = stackalloc byte[512];
                    var volume = new Fat<Disk>(new Disk(), sector);
                    if (volume.Mount())
                    {
                        volume.Flush();
                    }
                }
            }
            """);

        var analysis = WholeProgramPass.Check(assembly, NoHeap());
        Assert.True(analysis.IsSupported, analysis.Details);
        var methods = WholeProgramPass.Analyze(assembly, NoHeap()).Methods.Select(method => method.DisplayName).ToList();
        Assert.Contains("Disk.ReadBlock", methods);
        Assert.Contains("Disk.ChipSharp.Components.IBlockDevice.WriteBlock", methods);
    }

    /// <summary>
    /// A library built for .NET Standard, whose IL names netstandard's Span (made here against a netstandard of a few
    /// types with the real one's name, version and key, as a reference assembly is), and a program compiled here over
    /// it: the library's generic code calls the program's device struct's methods, with no heap.
    /// </summary>
    [Fact]
    public void A_library_built_against_netstandard_calls_the_program_s_device_struct_on_a_chip_without_a_heap()
    {
        var devices = Path.Combine(_scratch, "Devices.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(devices, CompileAgainstNetstandard(DevicesSource, "Devices"));
        var library = IlAssembly.Load(devices);
        var read = library.FindType("Devices.IDevice")!.Methods.Single(method => method.Name == "Read");
        Assert.Equal("[System.Private.CoreLib]System.Span`1<uint8>", read.Parameters[1].Type.ToString());

        var assembly = IlAssembly.Load(CSharpCompiler.Compile([DiskProgram], [devices], "Disks"), "Disks.dll", [library]);
        var analysis = WholeProgramPass.Check(assembly, NoHeap());
        Assert.True(analysis.IsSupported, analysis.Details);
        var methods = WholeProgramPass.Analyze(assembly, NoHeap()).Methods.Select(method => method.DisplayName).ToList();
        Assert.Contains("Disk.Read", methods);
        Assert.Contains("Disk.Write", methods);
    }

    /// <summary>
    /// A generic struct of the library built for .NET Standard over a .NET type, which the library's IL names in netstandard
    /// and the program's in System.Private.CoreLib: one instance, Pair&lt;TimeSpan&gt;, whose method both call.
    /// </summary>
    [Fact]
    public void A_generic_struct_over_a_NET_type_is_one_instance_whichever_assembly_the_IL_names_the_type_in()
    {
        var pairs = Path.Combine(_scratch, "Pairs.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(pairs, CompileAgainstNetstandard("""
            namespace Pairs
            {
                public struct Pair<T>
                {
                    public T First;
                    public T Second;

                    public T Last() => Second;
                }

                public static class Make
                {
                    public static Pair<System.TimeSpan> Twice(System.TimeSpan value)
                    {
                        Pair<System.TimeSpan> pair;
                        pair.First = value;
                        pair.Second = value;
                        pair.Last();
                        return pair;
                    }
                }
            }
            """, "Pairs"));

        var assembly = IlAssembly.Load(CSharpCompiler.Compile(["""
            using System;
            using Pairs;

            class Program
            {
                static void Main()
                {
                    Pair<TimeSpan> pair = Make.Twice(TimeSpan.FromSeconds(1));
                    Console.WriteLine(pair.Last().Ticks);
                }
            }
            """], [pairs], "Twice"), "Twice.dll", [IlAssembly.Load(pairs)]);

        var analysis = WholeProgramPass.Check(assembly);
        Assert.True(analysis.IsSupported, analysis.Details);
        var last = Assert.Single(analysis.ToProgram().Methods, method => method.Name == "Last");
        Assert.Equal("Pairs.Pair<System.TimeSpan>.Last", last.DisplayName);
    }

    /// <summary>The same program and library, both compiled here (against System.Private.CoreLib): as it always was.</summary>
    [Fact]
    public void A_library_and_a_program_compiled_against_the_same_assemblies_call_the_device_struct_on_a_chip_without_a_heap()
    {
        var devices = Path.Combine(_scratch, "Devices.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(devices, CSharpCompiler.Compile(DevicesSource, "Devices"));
        var library = IlAssembly.Load(devices);

        var assembly = IlAssembly.Load(CSharpCompiler.Compile([DiskProgram], [devices], "Disks"), "Disks.dll", [library]);
        var analysis = WholeProgramPass.Check(assembly, NoHeap());
        Assert.True(analysis.IsSupported, analysis.Details);
        var methods = WholeProgramPass.Analyze(assembly, NoHeap()).Methods.Select(method => method.DisplayName).ToList();
        Assert.Contains("Disk.Read", methods);
        Assert.Contains("Disk.Write", methods);
    }

    /// <summary>The program in <paramref name="source"/>, compiled here, with ChipSharp.Components (built with dotnet build).</summary>
    private static IlAssembly LoadWithComponents(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Facades");
        return IlAssembly.Load(bytes, "Facades.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }

    /// <summary>The Pico without a heap: an interface call there, which boxes, would be a problem.</summary>
    private TargetDescription NoHeap() => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    /// <summary>
    /// <paramref name="source"/> compiled into a library that references netstandard alone, as one built for .NET Standard
    /// does: against a netstandard made here of the few types it needs, with the name, version and public key of the
    /// runtime's netstandard (whose forwarders then lead to the types), so that a program compiled here can use it.
    /// </summary>
    private static byte[] CompileAgainstNetstandard(string source, string assemblyName)
    {
        var real = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "netstandard.dll");
        ImmutableArray<byte> key;
        Version version;
        using (var pe = new PEReader(File.OpenRead(real)))
        {
            var reader = pe.GetMetadataReader();
            var definition = reader.GetAssemblyDefinition();
            key = reader.GetBlobContent(definition.PublicKey);
            version = definition.Version;
        }

        var netstandard = Emit(CSharpCompilation.Create("netstandard",
            [CSharpSyntaxTree.ParseText($$"""
                [assembly: System.Reflection.AssemblyVersion("{{version}}")]

                namespace System
                {
                    public class Object { }
                    public abstract class ValueType { }
                    public abstract class Enum : ValueType { }
                    public struct Void { }
                    public struct Boolean { }
                    public struct Byte { }
                    public struct Int32 { }
                    public struct UInt32 { }
                    public struct IntPtr { }
                    public sealed class String { }
                    public abstract class Array { }
                    public class Attribute { }
                    public abstract class Delegate { }
                    public abstract class MulticastDelegate : Delegate { }
                    public struct RuntimeTypeHandle { }
                    public struct RuntimeMethodHandle { }
                    public struct RuntimeFieldHandle { }
                    public class Type { }
                    public struct TimeSpan { }
                    public struct Span<T> { }
                    public struct ReadOnlySpan<T> { }
                }

                namespace System.Reflection
                {
                    public sealed class AssemblyVersionAttribute : Attribute
                    {
                        public AssemblyVersionAttribute(string version) { }
                    }
                }
                """, Options)],
            [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, cryptoPublicKey: key, publicSign: true)));

        return Emit(CSharpCompilation.Create(assemblyName, [CSharpSyntaxTree.ParseText(source, Options)],
            [MetadataReference.CreateFromImage(netstandard)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release)));
    }

    // C# 10: a later C# marks the module with RefSafetyRulesAttribute, which the made-up netstandard does not have
    private static CSharpParseOptions Options => CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp10);

    private static byte[] Emit(CSharpCompilation compilation)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return image.ToArray();
    }
}
