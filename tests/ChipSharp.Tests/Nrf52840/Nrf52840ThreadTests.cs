using System.Runtime.InteropServices;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Nrf52840;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using LlvmTools = ChipSharp.Tests.Llvm.LlvmTools;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// The Thread build of the nRF52840 SuperMini (<see cref="ThreadBuild"/>): the target's copy a program that uses ThreadNetwork
/// is built for, and what a wrong one says; that no other program has anything of it; what is linked and how big it is; that
/// no file under Nordic's own licence can get in; and the C library functions OpenThread calls, run on the PC. The runs on
/// emulated boards are Nrf52840ThreadRenodeTests'.
/// </summary>
public sealed class Nrf52840ThreadTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("nrf52840-supermini")]
    [InlineData("nrf52840-supermini-usb")]
    public void The_Thread_copy_of_a_board_changes_the_heap_the_storage_and_the_interrupts_level_and_nothing_else(string board)
    {
        var target = Shipped.Load(board);
        Assert.True(ThreadBuild.Available(target));
        Assert.False(ThreadBuild.IsOn(target));

        var thread = ThreadBuild.On(target, new EspIdfThread(Router: false, Codes: true));

        Assert.True(ThreadBuild.IsOn(thread));
        Assert.False(ThreadBuild.Available(thread));
        Assert.Equal(new EspIdfThread(Router: false, Codes: true), ThreadBuild.Parts(thread));
        Assert.Equal(new EspIdfThread(true, false, true), ThreadBuild.Parts(ThreadBuild.On(target, new EspIdfThread(true, false, true))));
        Assert.Equal((192ul * 1024, 224ul * 1024), (thread.HeapSize, target.HeapSize));
        Assert.Equal((0xF0000ul, 0xF4000ul), ThreadBuild.Settings(target));     // four pages, where Storage's area ended
        Assert.Equal(("0xF0000", "0xF4000"), (thread.Setting("storage.to"), target.Setting("storage.to")));
        Assert.Contains("--defsym=__start_ot_flash_data=0xF0000", thread.Settings["link"]!["flags"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal((target.Name, target.StackSize), (thread.Name, thread.StackSize));
        Assert.Equal(target.Memory, thread.Memory);

        // the runtime's interrupts are one level above the lowest, which is OpenThread's loop's; elsewhere nothing is said
        var runtime = new Nrf52840Runtime();
        string Files(TargetDescription which) => string.Join('\n', runtime.Startup(which).Files.Select(file => file.FileName + "\n" + file.Content));
        Assert.Contains("#define CHIPSHARP_ARMV7M_EVENT_LEVEL 6u", Files(thread), StringComparison.Ordinal);
        Assert.DoesNotContain("#define CHIPSHARP_ARMV7M_EVENT_LEVEL", Files(target), StringComparison.Ordinal);
        Assert.Equal([Nrf52840Runtime.ThreadHeaderFileName], runtime.Startup(thread).Files.Select(file => file.FileName)
            .Except(runtime.Startup(target).Files.Select(file => file.FileName)));
    }

    [Theory]
    [InlineData("""{ "settings": "0xF1000" }""", "Target 'own': 'thread.settings' is the address where OpenThread's settings begin")] // three pages
    [InlineData("""{ "settings": "0xF4000" }""", "Target 'own': 'thread.settings' is the address where OpenThread's settings begin")]
    [InlineData("""{ "eventPriority": "low" }""", "Target 'own': 'thread.eventPriority' is the priority level")]
    [InlineData("""{ "heap": "much" }""", "Target 'own': 'thread.heap' is the heap's size")]
    [InlineData("""{ "clock": null }""", "Target 'own' cannot build a program with OpenThread")]
    public void A_board_file_that_says_it_wrongly_gets_a_message(string thread, string message)
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", $$"""{ "inherits": "nrf52840-supermini", "thread": {{thread}} }"""));
        var target = new TargetLoader(folder).Load("own");

        var error = Assert.Throws<ChipSharpException>(() => ThreadBuild.On(target, new EspIdfThread(true, false)));

        Assert.StartsWith(message, error.Message, StringComparison.Ordinal);
    }

    /// <summary>Setup never unpacks what is under Nordic's own licence, or SEGGER's.</summary>
    [Fact]
    public void Setup_leaves_out_the_folders_of_Nordics_SDK()
    {
        var path = Path.Combine(Repository.Root, "setup", "tools.json");
        foreach (var host in (string[])["windows-x64", "linux-x64"])
        {
            var exclude = ToolManifest.Load(path, host).Tools["ot-nrf528xx"].Download!.Exclude;
            Assert.All((string[])["config", "dependencies", "drivers/clock", "drivers/common", "drivers/power", "drivers/systick",
                    "drivers/usbd", "libraries", "segger_rtt", "softdevice"],
                folder => Assert.Contains("third_party/NordicSemiconductor/" + folder, exclude));
            Assert.Contains("third_party/jlink", exclude);
        }
    }

    private const string Router = """
        using ChipSharp.Hardware;

        ThreadNetwork.Open(5683);
        if (!(ThreadNetwork.HasNetwork ? ThreadNetwork.Join(ThreadRole.Router) : ThreadNetwork.Create("ChipSharp")))
        {
            Pin.Output(15);
        }

        while (true)
        {
            ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, 1);
            Timing.DelayMilliseconds(1000);
        }
        """;

    private const string EndDevice = """
        using System;
        using ChipSharp.Hardware;

        Span<char> code = stackalloc char[32];
        var count = 0;
        while (count < code.Length && Console.Read() is var key and not ('\r' or '\n'))
        {
            code[count++] = (char)key;
        }

        ThreadNetwork.JoinWithCode(code[..count]);
        while (true)
        {
            ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, 1);
            Timing.DelayMilliseconds(1000);
        }
        """;

    /// <summary>An end device as well, by its role: what adds boards is in a router's OpenThread alone.</summary>
    private const string Adds = """
        using System;
        using ChipSharp.Hardware;

        Span<char> code = stackalloc char[32];
        var count = 0;
        while (count < code.Length && Console.Read() is var key and not ('\r' or '\n'))
        {
            code[count++] = (char)key;
        }

        ThreadNetwork.Join();
        ThreadNetwork.AddWithCode(code[..count]);
        """;

    /// <summary>
    /// A router, an end device that joins by code and a board that adds others by theirs: each has what it needs of OpenThread and nothing of the other's, the
    /// radio's, its timers', the random numbers' and the loop's vectors go to the port, and the sizes are about
    /// those docs/hardware/thread.md has for programs that use the console too.
    /// </summary>
    [ThreadSourcesFact]
    public void Each_kind_of_board_links_what_it_needs_in_the_size_the_docs_say()
    {
        var router = Build(Router, "Router");
        var device = Build(EndDevice, "EndDevice");
        var adds = Build(Adds, "Adds");
        output.WriteLine($"{router.Result.BuildLine}\n{router.Result.Memory}\n{device.Result.BuildLine}\n{device.Result.Memory}\n" +
            $"{adds.Result.BuildLine}\n{adds.Result.Memory}");

        Assert.Equal("nrf52840-supermini: built with OpenThread as a router, as the program uses ThreadNetwork", router.Result.BuildLine);
        Assert.Equal("nrf52840-supermini: built with OpenThread as an end device that joins by code too, as the program uses " +
            "ThreadNetwork", device.Result.BuildLine);
        Assert.Equal("nrf52840-supermini: built with OpenThread as a router that adds boards by code too, as the program uses " +
            "ThreadNetwork", adds.Result.BuildLine);
        const string joiner = "MeshCoP6Joiner";      // the class Joiner; a router has JoinerRouter, which passes a joiner's messages on
        bool Has(ElfFile elf, string part) => elf.Symbols.Keys.Any(name => name.Contains(part, StringComparison.Ordinal));
        Assert.True(Has(router.Elf, "RouterTable") && !Has(router.Elf, joiner));
        Assert.True(Has(device.Elf, joiner) && !Has(device.Elf, "RouterTable"));
        const string commissioner = "MeshCoP12Commissioner";
        Assert.True(Has(adds.Elf, commissioner) && Has(adds.Elf, "RouterTable") && !Has(adds.Elf, joiner));
        Assert.True(!Has(router.Elf, commissioner) && !Has(device.Elf, commissioner));
        Assert.All((ElfFile[])[router.Elf, device.Elf, adds.Elf], elf =>
        {
            Assert.True(Has(elf, "nrf_802154_core_init"));
            Assert.All((int[])[1, 13, 20, 36], irq => Assert.Contains($"chipsharp_isr_irq{irq}", elf.Symbols.Keys));
            Assert.Equal((0xF0000u, 0xF4000u), (elf.Symbols["__start_ot_flash_data"], elf.Symbols["__stop_ot_flash_data"]));
            Assert.DoesNotContain(elf.Symbols.Keys, name => name.StartsWith("sd_", StringComparison.Ordinal)); // no SoftDevice
        });

        (double Flash, double Ram) Kilobytes(ElfFile elf)
        {
            double Size(Func<string, bool> which) => elf.Sections.Where(section => which(section.Name)).Sum(section => section.Size) / 1024.0;
            return (Size(name => name is ".vectors" or ".text" or ".ARM.exidx" or ".data"), Size(name => name is ".data" or ".bss"));
        }

        Assert.InRange(Kilobytes(router.Elf).Flash, 170, 200);
        Assert.InRange(Kilobytes(router.Elf).Ram, 17, 25);
        Assert.InRange(Kilobytes(device.Elf).Flash, 155, 185);
        Assert.InRange(Kilobytes(device.Elf).Ram, 19, 27);
        Assert.InRange(Kilobytes(adds.Elf).Flash, 215, 245);
        Assert.InRange(Kilobytes(adds.Elf).Ram, 24, 33);
    }

    /// <summary>
    /// A file or a header under Nordic's own licence, wherever it came from, stops the build: the platform's folder is copied
    /// here, without the folders setup leaves out, and the clause put into one of its files, then into a header.
    /// </summary>
    [ThreadSourcesFact]
    public void A_file_under_Nordics_own_licence_stops_the_build()
    {
        var copy = Path.Combine(_scratch, "ot-nrf528xx");
        var from = ThreadSources.Folder("ot-nrf528xx")!;
        string[] kept = ["src/src", "third_party/NordicSemiconductor/cmsis", "third_party/NordicSemiconductor/drivers/radio", "third_party/NordicSemiconductor/nrfx"];
        foreach (var file in kept.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(from, folder), "*.*", SearchOption.AllDirectories)))
        {
            var to = Path.Combine(copy, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        var target = ThreadBuild.On(Shipped.Load("nrf52840-supermini"), new EspIdfThread(true, false));
        SourceLibrary Thread() => new Nrf52840Runtime().Thread(target, name => name == "CHIPSHARP_OT_NRF528XX"
            ? copy
            : Environment.GetEnvironmentVariable(name));
        Assert.Equal("openthread", Thread().Name);                              // as setup unpacks it: enough, and accepted

        const string clause = "\n * 4. This software, with or without modification, must only be used with a\n *    Nordic " +
            "Semiconductor ASA integrated circuit.\n */\n";
        foreach (var name in (string[])["third_party/NordicSemiconductor/drivers/radio/nrf_802154.c", "third_party/NordicSemiconductor/nrfx/hal/nrf_radio.h"])
        {
            var path = Path.Combine(copy, name);
            var before = File.ReadAllText(path);
            File.WriteAllText(path, "/*" + clause + before);
            var error = Assert.Throws<ChipSharpException>(Thread);
            Assert.Contains(Path.GetFileName(name), error.Message, StringComparison.Ordinal);
            Assert.Contains("is under Nordic's own licence, which allows it on Nordic's chips only", error.Message, StringComparison.Ordinal);
            File.WriteAllText(path, before);
        }
    }

    /// <summary>Without the sources the build says how to get them, before it compiles anything.</summary>
    [Fact]
    public void Without_the_sources_the_build_names_setup()
    {
        var target = ThreadBuild.On(Shipped.Load("nrf52840-supermini"), new EspIdfThread(true, false));

        var error = Assert.Throws<ChipSharpException>(() => new Nrf52840Runtime().Thread(target,
            name => name == InstalledTools.RootVariable ? _scratch : null));

        Assert.Contains("chipsharp setup -t nrf52840-supermini", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The functions of chipsharp_openthread_libc.c that make and compare text, as a library of the PC's under names of their
    /// own: each result C11 7.21.6.5's for the format strings OpenThread has.
    /// </summary>
    [PicoFact]
    public async Task The_C_library_functions_OpenThread_calls_do_what_Cs_do()
    {
        Directory.CreateDirectory(_scratch);
        foreach (var name in (string[])[OpenThreadSources.LibcHeader, OpenThreadSources.LibcSource])
        {
            File.Copy(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared", name), Path.Combine(_scratch, name));
        }

        await File.WriteAllTextAsync(Path.Combine(_scratch, "libc_test.c"), """
            #define snprintf chip_snprintf
            #define vsnprintf chip_vsnprintf
            #define strlen chip_strlen
            #define strcmp chip_strcmp
            #define abort chip_abort
            #define exit chip_exit
            #define iscntrl chip_iscntrl
            #define isprint chip_isprint
            #define __cxa_pure_virtual chip_pure_virtual
            #include "chipsharp_openthread_libc.c"
            __attribute__((noreturn)) void chipsharp_fail(const char *message) { (void)message; for (;;) { } }

            #if defined(_WIN32)
            __declspec(dllexport)
            #endif
            int run(char *to, int room)
            {
                int at = 0;
            #define SAY(size, ...) { char line[size]; int all = snprintf(line, sizeof line, __VA_ARGS__); \
                at += snprintf(to + at, (size_t)(room - at), "%s|%d\n", line, all); }
                SAY(40, "%s %c%c %%", "text", 'o', 'k')
                SAY(40, "%d %i %u", -12, 34, 4000000000u)
                SAY(40, "%x %X %02x%02X", 0xbeef, 0xBEEF, 7, 0xab)
                SAY(40, "%04x:%04x %08lx", 0x1f, 0xfd00, 0ul)
                SAY(40, "[%5d][%-5d][%05d]", -42, -42, -42)
                SAY(40, "[%-6s][%6s][%.2s][%*s]", "ab", "ab", "abcd", 4, "x")
                SAY(48, "%llu %lld", 18446744073709551615ull, -9223372036854775807ll - 1)
                SAY(6, "%s", "longer than that")
                SAY(1, "%d", 123)
                SAY(40, "%d%d%d", strcmp("a", "b") < 0, strcmp("ab", "a") > 0, strcmp("ab", "ab"))
                SAY(40, "%d", (int)strlen("seven.."))
                return at;
            }
            """);
        var windows = OperatingSystem.IsWindows();
        var library = Path.Combine(_scratch, windows ? "libc_test.dll" : "libc_test.so");
        await LlvmTools.ClangAsync(_scratch, [.. windows ? ["--target=x86_64-pc-windows-msvc", "-Wl,-noentry"] : (string[])["-fPIC"],
            "-shared", "-nostdlib", "-fuse-ld=lld", "-ffreestanding", "-fno-builtin", "-fno-stack-protector", "-O1", "-Wall", "-Werror", "libc_test.c",
            "-o", library]);

        var loaded = NativeLibrary.Load(library);
        try
        {
            var run = Marshal.GetDelegateForFunctionPointer<Run>(NativeLibrary.GetExport(loaded, "run"));
            var text = new byte[2048];
            var count = run(text, text.Length);

            Assert.Equal("""
                text ok %|9
                -12 34 4000000000|17
                beef BEEF 07AB|14
                001f:fd00 00000000|18
                [  -42][-42  ][-0042]|21
                [ab    ][    ab][ab][   x]|26
                18446744073709551615 -9223372036854775808|41
                longe|16
                |3
                110|3
                7|1

                """.ReplaceLineEndings("\n"), Encoding.ASCII.GetString(text, 0, count));
        }
        finally
        {
            NativeLibrary.Free(loaded);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Run([Out] byte[] to, int room);

    private (BuildResult Result, ElfFile Elf) Build(string source, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nrf52840-supermini", TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"), KeepIntermediates = true,
        });
        return (result, ElfFile.Read(Path.ChangeExtension(result.OutputPath, ".elf")));
    }
}
