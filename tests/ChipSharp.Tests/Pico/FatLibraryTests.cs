using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Abstractions;
using ChipSharp.Components;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' Fat as a library: its types and members, its numbers (time stamps, 8.3 names) on .NET, and a
/// program over a device struct of its own compiled by ChipSharp for a chip without a heap, with only
/// what it calls: a program that only reads has none of the code that writes, and one that does not use Fat none of
/// it. (<see cref="FatImageTests"/> runs it over disk images.)
/// </summary>
public sealed class FatLibraryTests : IDisposable
{
    /// <summary>The methods of Fat that write: none of them is in a program that only reads.</summary>
    private static readonly string[] Writing =
        ["Write", "Create", "Append", "Make", "Delete", "CreateDirectory", "Allocate", "SetLink", "Release", "Fresh", "Fill", "Format",
         "Update", "Vacant", "Zero", "Put16", "Put32", "Flush"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Fat_is_a_ref_struct_over_a_struct_device_and_its_file_directory_and_entry_are_small_structs()
    {
        var fat = typeof(Fat<>);
        Assert.Equal("ChipSharp.Components", fat.Namespace);
        Assert.True(fat.IsByRefLike);
        var device = Assert.Single(fat.GetGenericArguments());
        Assert.True(device.GenericParameterAttributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint));
        Assert.Equal([typeof(IBlockDevice)], device.GetGenericParameterConstraints().Where(t => t.IsInterface));

        static string Signature(MethodInfo method) =>
            $"{method.ReturnType.Name} {method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})";
        Assert.Equal(
            [
                "Boolean Append(ReadOnlySpan`1, FatFile&)", "Boolean Close(FatFile&)", "Boolean Create(ReadOnlySpan`1, FatFile&)",
                "Boolean CreateDirectory(ReadOnlySpan`1)", "Boolean Delete(ReadOnlySpan`1)", "Boolean Find(ReadOnlySpan`1, FatEntry&)",
                "Boolean Flush()", "Boolean Flush(FatFile&)", "Boolean Format()", "Boolean Mount()", "Boolean Next(FatDirectory&, FatEntry&)",
                "Boolean Open(ReadOnlySpan`1, FatFile&)", "Boolean OpenDirectory(ReadOnlySpan`1, FatDirectory&)",
                "Boolean Seek(FatFile&, UInt32)", "Int32 Read(FatFile&, Span`1)", "Int32 Write(FatFile&, ReadOnlySpan`1)",
                "UInt32 FreeClusters()",
            ],
            fat.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName)
                .Select(Signature).Order(StringComparer.Ordinal));
        Assert.Equal(["ClusterBytes", "Clusters", "Device", "Error", "Time", "Type"],
            fat.GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));

        // plain numbers: a file 24 bytes, a directory 20, an entry 28 (its name in three numbers); the volume itself
        // its device, its buffer and 54 bytes
        Assert.Equal(24, Unsafe.SizeOf<FatFile>());
        Assert.Equal(20, Unsafe.SizeOf<FatDirectory>());
        Assert.Equal(28, Unsafe.SizeOf<FatEntry>());
        Assert.NotNull(typeof(FatEntry).GetCustomAttribute<IsReadOnlyAttribute>());
        Assert.Equal(["IsOpen", "Position", "Size"], typeof(FatFile).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(typeof(FatFile).GetProperties(), p => p.SetMethod?.IsPublic == true);
        Assert.DoesNotContain(typeof(FatDirectory).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            m => m is not ConstructorInfo);

        // no static fields anywhere (constants are no fields of the program's)
        Assert.All(new[] { fat, typeof(Fat), typeof(FatFile), typeof(FatDirectory), typeof(FatEntry) }, type =>
            Assert.DoesNotContain(type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic), f => !f.IsLiteral));
        Assert.Equal(17, Enum.GetValues<FatError>().Length);
        Assert.Equal([0, 12, 16, 32], Enum.GetValues<FatType>().Select(t => (int)t));
    }

    [Fact]
    public void Stamp_packs_a_date_and_a_time_as_FAT_does_and_keeps_each_part_in_its_range()
    {
        Assert.Equal(0x5D7D645Cu, Fat.Stamp(2026, 11, 29, 12, 34, 56));
        Assert.Equal(0x5D7D645Cu, Fat.Stamp(2026, 11, 29, 12, 34, 57));                // seconds in twos
        Assert.Equal(0x00210000u, Fat.Stamp(1980, 1, 1, 0, 0, 0));
        Assert.Equal(0xFF9FBF7Du, Fat.Stamp(2107, 12, 31, 23, 59, 58));
        Assert.Equal(0x28210000u, Fat.Stamp(2000, 1, 1, 0, 0, 0));
        Assert.Equal(Fat.Stamp(1980, 1, 1, 0, 0, 0), Fat.Stamp(1900, 0, 0, -1, -1, -1));
        Assert.Equal(Fat.Stamp(2107, 12, 31, 23, 59, 59), Fat.Stamp(3000, 13, 32, 24, 60, 60));

        // as DateTime has it: the date in the top 16 bits, the time in the low 16
        var when = new DateTime(2031, 7, 14, 9, 8, 6);
        uint stamp = Fat.Stamp(when.Year, when.Month, when.Day, when.Hour, when.Minute, when.Second);
        Assert.Equal(when, new DateTime(1980 + (int)(stamp >> 25), (int)(stamp >> 21) & 15, (int)(stamp >> 16) & 31,
            (int)(stamp >> 11) & 31, (int)(stamp >> 5) & 63, (int)(stamp & 31) * 2));
    }

    [Theory]
    [InlineData("HELLO.TXT", "HELLO   TXT")]
    [InlineData("hello.txt", "HELLO   TXT")]
    [InlineData("foo.bar", "FOO     BAR")]
    [InlineData("FOO", "FOO        ")]
    [InlineData("PICKLE.A", "PICKLE  A  ")]
    [InlineData("prettybg.big", "PRETTYBGBIG")]
    [InlineData("LONGFI~1.TXT", "LONGFI~1TXT")]
    [InlineData("A$%'-_@~.`!(", "A$%'-_@~`!(")]
    [InlineData("){}^#&", "){}^#&     ")]
    [InlineData("README.", "README     ")]
    public void ShortName_writes_an_8_3_name_as_a_directory_entry_has_it(string name, string entry)
    {
        var into = new byte[11];
        Assert.True(Fat.ShortName(name, into), name);
        Assert.Equal(entry, System.Text.Encoding.ASCII.GetString(into));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(".big")]
    [InlineData("TOOLONGNAME")]
    [InlineData("NINECHARS.TXT")]
    [InlineData("A.TEXT")]
    [InlineData("A.B.C")]
    [InlineData("A B.TXT")]
    [InlineData("A+B")]
    [InlineData("A,B")]
    [InlineData("A;B")]
    [InlineData("A=B")]
    [InlineData("A[B]")]
    [InlineData("A|B")]
    [InlineData("A\"B")]
    [InlineData("A*")]
    [InlineData("A?")]
    [InlineData("A:B")]
    [InlineData("A<B>")]
    [InlineData("A/B")]
    [InlineData("A\\B")]
    [InlineData("éTÉ.TXT")]
    [InlineData("A\tB")]
    public void ShortName_refuses_what_is_no_8_3_name(string name)
    {
        Assert.False(Fat.ShortName(name, new byte[11]), name);
        Assert.False(Fat.ShortName("A.TXT", new byte[10]));
    }

    [Fact]
    public async Task A_program_that_only_reads_compiles_with_no_heap_and_has_none_of_the_code_that_writes()
    {
        var tiny = NoHeap;

        var reader = IlAssembly.Load(await FatPrograms.GetAsync(FatPrograms.Reader));
        Assert.Empty(WholeProgramPass.Check(reader, tiny).Problems);
        var program = WholeProgramPass.Analyze(reader, tiny);
        Assert.False(IlToTir.Lower(program).UsesHeap);
        var methods = FatMethods(program);
        Assert.Superset(new HashSet<string> { ".ctor", "Mount", "Open", "Read", "OpenDirectory", "Next", "Load", "Link", "Follow" },
            methods);
        Assert.Empty(methods.Intersect(Writing));

        // the logger has them
        var logger = IlAssembly.Load(await FatPrograms.GetAsync(FatPrograms.Logger));
        Assert.Empty(WholeProgramPass.Check(logger, tiny).Problems);
        var written = WholeProgramPass.Analyze(logger, tiny);
        Assert.False(IlToTir.Lower(written).UsesHeap);
        Assert.Superset(new HashSet<string> { "Append", "Make", "Write", "Close", "Allocate", "SetLink", "Fill", "Vacant" },
            FatMethods(written));
        Assert.DoesNotContain("Delete", FatMethods(written));
    }

    [Fact]
    public async Task Every_member_compiles_with_no_heap_for_a_chip_without_one_and_a_program_without_Fat_has_none_of_it()
    {
        var tiny = NoHeap;

        var everything = IlAssembly.Load(await FatPrograms.GetAsync(FatPrograms.Everything));
        Assert.Empty(WholeProgramPass.Check(everything, tiny).Problems);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(everything, tiny));
        Assert.False(module.UsesHeap);
        // the device's methods called directly, no box; of the runtime only printing, copying and the stops for a span
        // used wrongly (which it never is)
        Assert.Contains(module.Functions, f => f.Name.Contains("RamDisk", StringComparison.Ordinal)
            && f.Name.Contains("ReadBlock", StringComparison.Ordinal));
        Assert.All(module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name),
            name => Assert.True(name.StartsWith("ChipSharp.Runtime.WriteLine", StringComparison.Ordinal) || name is "memmove" or "memset"
                || name.EndsWith("OutOfRange", StringComparison.Ordinal)
                || name is "ChipSharp.Runtime.DestinationTooShort" or "ChipSharp.Runtime.Overflow", name));

        var baseline = WholeProgramPass.Analyze(IlAssembly.Load(await FatPrograms.GetAsync(FatPrograms.Baseline)), tiny);
        Assert.DoesNotContain(baseline.Methods, method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.",
            StringComparison.Ordinal));
    }

    /// <summary>The Pico without its heap, as a chip of 2 KB has none (and with a console, which the programs print on).</summary>
    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    /// <summary>The names of Fat's methods in <paramref name="program"/>.</summary>
    private static HashSet<string> FatMethods(IlProgram program) =>
        [.. program.Methods.Where(method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.Fat<",
            StringComparison.Ordinal)).Select(method => method.Name)];
}
