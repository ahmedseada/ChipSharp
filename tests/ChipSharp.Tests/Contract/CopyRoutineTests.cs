using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Targets;
using ChipSharp.Tests.Esp32c3;
using ChipSharp.Tests.Memory;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The runtimes' memcpy, memmove and memset, which copy by words where they can (armv6m_memory.S, chipsharp_memory.c;
/// r/fast-memcpy, 0e680765): 60,660 cases of addresses, lengths and overlaps on the simulated Pico, ESP32-C3 and ESP32 leave
/// the bytes the PC's C library leaves, the neighbours' too; 4 and 256 bytes take no more cycles than they did when that was
/// measured; and no function of the runtimes but the ESP32's SD bus calls memcpy, whose words a device's registers or its
/// memory may not take.
/// </summary>
public sealed class CopyRoutineTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// After each case the whole buffer goes into a hash, and is held against a copy made byte by byte: the cases so far,
    /// those that were wrong and the hash, after memcpy, after memmove and after memset; on an Arm the names of its ABI too.
    /// </summary>
    private const string Cases = """
        typedef unsigned int u32; typedef unsigned char u8; typedef __SIZE_TYPE__ size_t;
        void *memcpy(void *, const void *, size_t); void *memmove(void *, const void *, size_t); void *memset(void *, int, size_t);
        void ChipSharp_Runtime_WriteLineInt32(int);
        static void out(u32 v) { ChipSharp_Runtime_WriteLineInt32((int)(v & 0x7fffffff)); }
        #define N 232
        static u8 a[N] __attribute__((aligned(8))), b[N] __attribute__((aligned(8))), c[N] __attribute__((aligned(8)));
        static u32 cases, wrong, hash = 2166136261u;
        static void *(*volatile cpy)(void *, const void *, size_t) = memcpy; static void *(*volatile mov)(void *, const void *, size_t) = memmove; static void *(*volatile fil)(void *, int, size_t) = memset;
        static void fresh(u32 k) { for (u32 i = 0; i < N; i++) { a[i] = (u8)(i * 7 + k); b[i] = c[i] = (u8)(i * 13 + 5 + (k >> 3)); } }
        static void judge(void *got, void *want) { u32 h = hash, bad = got != want; for (u32 i = 0; i < N; i++) { h = (h ^ b[i]) * 16777619u; bad |= b[i] ^ c[i]; } hash = h; cases++; wrong += bad != 0; }
        static void bytes(volatile u8 *to, const volatile u8 *from, u32 n, int back) { if (back) while (n-- > 0) to[n] = from[n]; else for (u32 i = 0; i < n; i++) to[i] = from[i]; }
        #ifdef __arm__
        void __aeabi_memcpy(void *, const void *, size_t); void __aeabi_memcpy4(void *, const void *, size_t); void __aeabi_memcpy8(void *, const void *, size_t); void __aeabi_memmove(void *, const void *, size_t); void __aeabi_memmove4(void *, const void *, size_t); void __aeabi_memmove8(void *, const void *, size_t);
        void __aeabi_memset(void *, size_t, int); void __aeabi_memset4(void *, size_t, int); void __aeabi_memset8(void *, size_t, int); void __aeabi_memclr(void *, size_t); void __aeabi_memclr4(void *, size_t); void __aeabi_memclr8(void *, size_t);
        #endif
        int chipsharp_entry(void)
        {
            for (u32 to = 0; to < 9; to++) for (u32 from = 0; from < 9; from++) for (u32 n = 0; n < 140; n++) { fresh(n); void *r = cpy(b + 40 + to, a + 20 + from, n); bytes(c + 40 + to, a + 20 + from, n, 0); judge(r, b + 40 + to); }
            out(cases); out(wrong); out(hash);
            for (int d = -40; d <= 40; d++) for (int from = 0; from < 5; from++) for (u32 n = 0; n < 100; n++) { fresh(n); void *r = mov(b + 60 + from + d, b + 60 + from, n); bytes(c + 60 + from + d, c + 60 + from, n, d > 0); judge(r, b + 60 + from + d); }
            out(cases); out(wrong); out(hash);
            for (u32 to = 0; to < 9; to++) for (u32 n = 0; n < 140; n++) for (int v = -1; v < 300; v += 43) { fresh(n); void *r = fil(b + 40 + to, v, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[40 + to + i] = (u8)v; judge(r, b + 40 + to); }
            out(cases); out(wrong); out(hash);
        #ifdef __arm__
            u32 before = wrong;
            for (u32 n = 0; n < 60; n++) for (u32 k = 0; k < 8; k++) // the RTABI's names, with the addresses each promises; a value of more than a byte
            {
                fresh(n); __aeabi_memcpy(b + 40 + k, a + 20, n); bytes(c + 40 + k, a + 20, n, 0); judge(0, 0); fresh(n); __aeabi_memcpy4(b + 40, a + 20, n); bytes(c + 40, a + 20, n, 0); judge(0, 0); fresh(n); __aeabi_memcpy8(b + 40, a + 24, n); bytes(c + 40, a + 24, n, 0); judge(0, 0);
                fresh(n); __aeabi_memmove(b + 40 + k, b + 42, n); bytes(c + 40 + k, c + 42, n, k > 2); judge(0, 0); fresh(n); __aeabi_memmove4(b + 40, b + 44, n); bytes(c + 40, c + 44, n, 0); judge(0, 0); fresh(n); __aeabi_memmove8(b + 48, b + 40, n); bytes(c + 48, c + 40, n, 1); judge(0, 0);
                fresh(n); __aeabi_memset(b + 40 + k, n, 0x1234 + (int)k); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[40 + k + i] = (u8)(0x34 + k); judge(0, 0); fresh(n); __aeabi_memset4(b + 44, n, -7); __aeabi_memset8(c + 48, 0, 1); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[44 + i] = (u8)-7; judge(0, 0); fresh(n); __aeabi_memset8(b + 48, n, 9); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[48 + i] = 9; judge(0, 0);
                fresh(n); __aeabi_memclr(b + 40 + k, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[40 + k + i] = 0; judge(0, 0); fresh(n); __aeabi_memclr4(b + 44, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[44 + i] = 0; judge(0, 0); fresh(n); __aeabi_memclr8(b + 48, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[48 + i] = 0; judge(0, 0);
            }
            out(cases); out(wrong - before);
        #endif
            return 0;
        }
        """;

    /// <summary>What the program prints on the PC with its own C library: cases, wrong, hash, three times.</summary>
    private static readonly string[] OnThePc =
        ["11340", "0", "1348300131", "51840", "0", "1470242867", "60660", "0", "760066373"];

    [SimulatorTheory]
    [InlineData("pico")]
    [InlineData("esp32c3")]
    [InlineData("esp32")]
    public async Task Every_address_length_and_overlap_leaves_the_bytes_the_PCs_C_library_leaves(string chip)
    {
        var run = await ChipRuns.RunAsync(chip, Build(chip, "Cases", Cases), 60_000);
        output.WriteLine(run.ToString());

        Assert.True(run.ExitCode == 0, run.ToString());
        var lines = run.Console.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(OnThePc, lines.Take(9));
        // 60 lengths at 8 addresses, twelve of the ABI's functions: none wrong
        Assert.Equal(chip == "pico" ? ["66420", "0"] : [], lines.Skip(9));
    }

    /// <summary>The cycles of a memcpy of 4 and of 256 bytes between addresses that are multiples of 8, less those of an empty function's call.</summary>
    private const string Cycles = """
        typedef unsigned int u32; typedef unsigned char u8; typedef __SIZE_TYPE__ size_t;
        void *memcpy(void *, const void *, size_t);
        void ChipSharp_Runtime_WriteLineInt32(int);
        #define R(a) (*(volatile u32 *)(a))
        #if defined(__arm__)
        // SysTick, at the CPU's clock
        #define REPEATS 1
        #define CYCLES(t) (t)
        static void start(void) { R(0xE000E014) = 0xffffff; R(0xE000E018) = 0; R(0xE000E010) = 5; }
        static u32 now(void) { return 0xffffffu - R(0xE000E018); }
        #elif defined(__riscv)
        // the simulator has no cycle counter: the system timer, 16 MHz to the CPU's 40
        #define REPEATS 64
        #define CYCLES(t) (((t) * 5 + 64) / 128)
        static void start(void) { }
        static u32 now(void) { R(0x60023004) = 1u << 30; while (!(R(0x60023004) & (1u << 29))) { } return R(0x60023044); }
        #else
        #define REPEATS 1
        #define CYCLES(t) (t)
        static void start(void) { }
        static u32 now(void) { u32 v; __asm__ volatile("rsr.ccount %0" : "=a"(v)); return v; }
        #endif

        static u8 to[256] __attribute__((aligned(8))), from[256] __attribute__((aligned(8)));
        typedef void *(*copy)(void *, const void *, size_t);
        __attribute__((noinline)) static void *nothing(void *a, const void *b, size_t n) { __asm__ volatile("" : : "r"(a), "r"(b), "r"(n)); return a; }
        static volatile copy copies[2] = { nothing, memcpy };

        // (once before, for the flash's cache)
        __attribute__((noinline)) static u32 one(copy f, size_t n)
        {
            f(to, from, n);
            __asm__ volatile("" ::: "memory");
            u32 before = now();
            for (int i = 0; i < REPEATS; i++) { f(to, from, n); __asm__ volatile("" ::: "memory"); }
            return now() - before;
        }

        int chipsharp_entry(void)
        {
            start();
            ChipSharp_Runtime_WriteLineInt32((int)CYCLES(one(copies[1], 4) - one(copies[0], 4)));
            ChipSharp_Runtime_WriteLineInt32((int)CYCLES(one(copies[1], 256) - one(copies[0], 256)));
            return 0;
        }
        """;

    /// <summary>A few cycles over what was measured; byte by byte 256 bytes took 1358 on the Pico, 458 on the C3 and 522 on the ESP32.</summary>
    [SimulatorTheory]
    [InlineData("pico", 26, 250)]
    [InlineData("esp32c3", 20, 235)]
    [InlineData("esp32", 20, 255)]
    public async Task Four_bytes_and_256_are_copied_within_a_limit_of_cycles(string chip, int four, int many)
    {
        var run = await ChipRuns.RunAsync(chip, Build(chip, "Cycles", Cycles), 1_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        var cycles = run.Console.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(line => int.Parse(line, CultureInfo.InvariantCulture)).ToArray();
        output.WriteLine($"{chip}: {string.Join(", ", cycles)}");
        Assert.Equal(2, cycles.Length);
        Assert.InRange(cycles[0], 1, four);
        Assert.InRange(cycles[1], 64, many);
    }

    /// <summary>
    /// A program with every function of the board's contract: the functions whose code calls memcpy, by the disassembly. The
    /// ESP32's and ESP32-S3's SD driver copies between its own buffers and the program's.
    /// </summary>
    [SimulatorTheory]
    [InlineData("pico")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void No_function_of_a_runtime_calls_memcpy_but_the_SD_bus(string board)
    {
        var target = Targets.Load(board).WithoutHeap();
        PicoUsbConsoleTests.LinkContract(target, Runtime(target), _scratch);
        var elf = Assert.Single(Directory.GetFiles(_scratch, "*.elf", SearchOption.AllDirectories));
        var isXtensa = target.Runtime is "esp32" or "esp32s3";
        var code = isXtensa
            ? XtensaBuild.Tool("llvm-objdump", "-d", "--no-show-raw-insn", "--mcpu=" + target.Runtime, elf)
            : Esp32c3Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", elf);

        // an Xtensa's call is by a register, loaded with the function's address from a word beside the code (l32r)
        var segments = ElfFile.Read(elf).Segments;
        var labels = Regex.Matches(code, @"^(?<address>[0-9a-f]+) <(?<name>[^>]+)>:", RegexOptions.Multiline)
            .ToLookup(label => Convert.ToUInt32(label.Groups["address"].Value, 16), label => label.Groups["name"].Value);
        var callers = new List<string>();
        var (function, calls) = ("", 0);
        foreach (var line in code.Split('\n'))
        {
            if (Regex.Match(line, @"^[0-9a-f]+ <(?<name>[^>]+)>:") is { Success: true } label)
            {
                function = label.Groups["name"].Value;
            }
            else if (Regex.Match(line, @"\t(?<how>bl|b|jal|j|call\d+|l32r)\t(\w+, )?0x(?<address>[0-9a-f]+)") is { Success: true } call
                     && labels[Target(call)].ToList() is { Count: > 0 } called)
            {
                calls++;
                if (called.Exists(name => Regex.IsMatch(name, @"^(memcpy|__aeabi_memcpy\d?)$"))
                    && !Regex.IsMatch(function, @"^(mem\w+|__aeabi_mem\w+)$"))
                {
                    callers.Add(function);
                }
            }
        }

        output.WriteLine($"{board}: {calls} calls, memcpy in {string.Join(", ", callers.Distinct())}");
        Assert.True(calls > 100, $"{calls} calls read");
        Assert.All(callers, name => Assert.Contains("sd", name, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(isXtensa, callers.Count > 0);

        uint Target(Match call)
        {
            var address = Convert.ToUInt32(call.Groups["address"].Value, 16);
            return call.Groups["how"].Value == "l32r" ? Word(address) : address;
        }

        // (the words between the functions read as instructions too, some of an address outside the program: 0)
        uint Word(uint address)
        {
            var segment = segments.FirstOrDefault(part => address >= part.VirtualAddress && address + 4 <= part.VirtualAddress + part.Data.Length);
            return segment is null ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(segment.Data.AsSpan((int)(address - segment.VirtualAddress)));
        }
    }

    /// <summary>A C program with the whole runtime of <paramref name="chip"/>'s board, without a heap: the image to run.</summary>
    private string Build(string chip, string name, string program)
    {
        var target = Targets.Load(ChipRuns.Of(chip).Board).WithoutHeap();
        var runtime = Runtime(target);
        var code = new GeneratedCode(
        [
            .. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files, .. runtime.Atomics(target).Files,
            new GeneratedFile("program.c", program),
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions
        {
            OutputFolder = Path.Combine(_scratch, chip), ProgramName = name, UseCache = false,
        }).Build(code, target);
        if (chip != "pico")
        {
            return binary.Path;
        }

        var uf2 = Path.ChangeExtension(binary.Path, ".uf2");
        using var image = File.Create(uf2);
        new Uf2ImageFormat().Package(binary, target, image);
        return uf2;
    }

    private static IArchRuntime Runtime(TargetDescription target) => ((IArchRuntime[])
        [new Rp2040Runtime(), new Esp32c3Runtime(), new Esp32c5Runtime(), new Esp32c6Runtime(), new Esp32Runtime(), new Esp32s3Runtime()])
        .Single(runtime => runtime.Name == target.Runtime);
}
