using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// Native CAN's shared half (src/ChipSharp.Runtime.Shared's chipsharp_can.h, which every chip's CAN file includes): the
/// bit timing search, compiled for the PC as it is and run there with each controller's limits and clock as the chips'
/// files give them; and the targets' "bitrates", which chipsharp check takes a constant bitrate against, are exactly the
/// standard ones the search finds a timing for.
/// </summary>
public sealed class CanRuntimeTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly int[] Standard = [10000, 20000, 50000, 100000, 125000, 250000, 500000, 800000, 1000000];

    /// <summary>
    /// Each controller: its clock, its limits (prescaler min, max, step, seg1 max, seg2 max, SJW max), the initializer as its C
    /// file writes it, that file, and a board of it.
    /// </summary>
    private static readonly (string Name, uint Clock, uint[] Limits, string Initializer, string File, string Board)[] Controllers =
    [
        ("esp32", 40_000_000, [2, 128, 2, 16, 8, 4], "{ 2u, TWAI_PRESCALER_MAX, 2u, 16u, 8u, 4u }",
            "ChipSharp.Runtime.Espressif/espressif_twai.c", "esp32-devkitc"),
        ("esp32s3", 40_000_000, [2, 16384, 2, 16, 8, 4], "{ 2u, TWAI_PRESCALER_MAX, 2u, 16u, 8u, 4u }",
            "ChipSharp.Runtime.Espressif/espressif_twai.c", "esp32s3-devkitc"),
        ("esp32c3", 40_000_000, [2, 16384, 2, 16, 8, 4], "{ 2u, TWAI_PRESCALER_MAX, 2u, 16u, 8u, 4u }",
            "ChipSharp.Runtime.Espressif/espressif_twai.c", "esp32c3-supermini"),
        ("esp32c6", 40_000_000, [2, 32768, 2, 16, 8, 4], "{ 2u, TWAI_PRESCALER_MAX, 2u, 16u, 8u, 4u }",
            "ChipSharp.Runtime.Espressif/espressif_twai.c", "esp32c6-supermini"),
        ("esp32c5", 48_000_000, [1, 255, 1, 190, 63, 31], "{ 1u, 255u, 1u, 190u, 63u, 31u }",
            "ChipSharp.Runtime.Esp32c5/esp32c5_twai.c", "esp32c5-devkitc"),
        ("stm32f103", 36_000_000, [1, 1024, 1, 16, 8, 4], "{ 1u, 1024u, 1u, 16u, 8u, 4u }",
            "ChipSharp.Runtime.Stm32f103/stm32f103_can.c", "bluepill"),
        ("stm32h743", 25_000_000, [1, 512, 1, 256, 128, 128], "{ 1u, 512u, 1u, 256u, 128u, 128u }",
            "ChipSharp.Runtime.Stm32h743/stm32h743_can.c", "weact-h743"),
    ];

    private static readonly Lazy<Dictionary<(string Controller, int Bitrate), string>> Results = new(Run);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [HostTheory]
    [InlineData("esp32", 500000, "4/16/3/3")]
    [InlineData("esp32", 1000000, "2/14/5/4")]
    [InlineData("esp32", 125000, "16/16/3/3")]
    [InlineData("esp32", 10000, "none")]
    [InlineData("esp32s3", 500000, "4/16/3/3")]
    [InlineData("stm32f103", 500000, "4/15/2/2")]
    [InlineData("stm32h743", 500000, "2/21/3/3")]
    [InlineData("stm32h743", 800000, "none")]
    [InlineData("esp32c5", 500000, "4/20/3/3")]
    public void The_bit_timing_search_finds_these_timings_prescaler_seg1_seg2_and_jump_width(string controller, int bitrate,
        string timing)
    {
        Assert.Equal(timing, Results.Value[(controller, bitrate)]);
    }

    [HostFact]
    public void Every_timing_makes_its_bitrate_exactly_with_the_sample_point_near_the_recommended_one()
    {
        foreach (var (name, clock, limits, _, _, _) in Controllers)
        {
            foreach (var bitrate in Standard)
            {
                var found = Results.Value[(name, bitrate)];
                if (found == "none")
                {
                    continue;
                }

                var parts = found.Split('/').Select(part => uint.Parse(part, CultureInfo.InvariantCulture)).ToArray();
                var (prescaler, seg1, seg2, sjw) = (parts[0], parts[1], parts[2], parts[3]);
                var quanta = 1 + seg1 + seg2;
                Assert.True(clock == (ulong)bitrate * prescaler * quanta, $"{name} {bitrate}: {found}");
                Assert.InRange(prescaler, limits[0], limits[1]);
                Assert.Equal(0u, (prescaler - limits[0]) % limits[2]);
                Assert.InRange(seg1, 1u, limits[3]);
                Assert.InRange(seg2, 1u, limits[4]);
                Assert.InRange(sjw, 1u, Math.Min(limits[5], seg2));
                Assert.InRange(quanta, 4u, 25u);
                // ISO 11898's recommended sample point: 87.5% up to 500 kbit/s, 80% at 800, 75% at 1000
                var target = bitrate > 800000 ? 750 : bitrate > 500000 ? 800 : 875;
                Assert.True(Math.Abs((int)((1 + seg1) * 1000 / quanta) - target) <= 100, $"{name} {bitrate}: {found}");
            }
        }
    }

    [HostFact]
    public void Each_targets_bitrates_are_the_standard_ones_its_controller_makes_exactly()
    {
        foreach (var (name, _, _, initializer, file, board) in Controllers)
        {
            // the limits here are the C file's (it writes the initializer, and the chip's header TWAI_PRESCALER_MAX)
            Assert.Contains($"static const struct chipsharp_can_limits limits = {initializer};",
                File.ReadAllText(Path.Combine(Repository.Root, "src", file)));
            var made = Standard.Where(bitrate => Results.Value[(name, bitrate)] != "none").ToList();
            var listed = Targets.Load(board).Settings["can"]!["bitrates"]!.AsArray().Select(node => node!.GetValue<int>()).ToList();
            Assert.True(made.SequenceEqual(listed), $"{board}: the runtime makes {string.Join(", ", made)}; \"can.bitrates\" " +
                $"says {string.Join(", ", listed)}");
        }

        // a bitrate that is not a standard one has no timing on any controller
        Assert.All(Controllers, controller => Assert.Equal("none", Results.Value[(controller.Name, 333333)]));
    }

    /// <summary>
    /// The search for every controller and bitrate (the standard ones and 333333), in one program built for the PC with the
    /// windows-x64 runtime and chipsharp_can.h as the runtime ships it: "prescaler/seg1/seg2/sjw", or "none".
    /// </summary>
    private static Dictionary<(string Controller, int Bitrate), string> Run()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "can-timing-" + Guid.NewGuid().ToString("N"));
        try
        {
            int[] bitrates = [.. Standard, 333333];
            // the three names every chip's CAN file gives the header for its messages first
            var program = new StringBuilder("#define CAN_CHIP_NAME \"the PC\"\n#define CAN_BUSES_TEXT \"one\"\n")
                .Append("#define CAN_BITRATES_TEXT \"the standard ones\"\n#include \"chipsharp_can.h\"\n\n")
                .Append("static void text(const char *s) { unsigned int n = 0; while (s[n]) n++; chipsharp_console_write(s, n); }\n")
                .Append("static void number(unsigned int value) { char digits[12]; int n = 11; digits[n] = 0; ")
                .Append("do { digits[--n] = (char)('0' + value % 10u); value /= 10u; } while (value); text(digits + n); }\n\n")
                .Append("static void one(unsigned int clock, chipsharp_i32 bitrate, const struct chipsharp_can_limits *limits)\n{\n")
                .Append("    struct chipsharp_can_timing timing;\n")
                .Append("    if (!chipsharp_can_timing(clock, bitrate, limits, &timing)) { text(\"none\\n\"); return; }\n")
                .Append("    number(timing.prescaler); text(\"/\"); number(timing.seg1); text(\"/\"); number(timing.seg2); text(\"/\");\n")
                .Append("    number(timing.sjw); text(\"\\n\");\n}\n\n")
                .Append("int chipsharp_entry(void)\n{\n");
            foreach (var (name, clock, limits, _, _, _) in Controllers)
            {
                program.Append("    {\n        static const struct chipsharp_can_limits limits = { ")
                    .Append(string.Join(", ", limits.Select(limit => limit + "u"))).Append(" };\n");
                foreach (var bitrate in bitrates)
                {
                    program.Append("        one(").Append(clock).Append("u, ").Append(bitrate).Append(", &limits);\n");
                }

                program.Append("    }\n");
            }

            program.Append("    return 0;\n}\n");
            var host = Targets.Load("host").WithoutHeap();
            IArchRuntime runtime = new WindowsX64Runtime();
            var code = new GeneratedCode(
            [
                .. runtime.Startup(host).Files, .. runtime.InterruptEntry(host).Files, .. runtime.Atomics(host).Files,
                new GeneratedFile(HardwareContract.HeaderFileName, HardwareHeader.Text),
                new GeneratedFile(CanRuntime.HeaderFileName,
                    File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared", CanRuntime.HeaderFileName))),
                new GeneratedFile("timing.c", program.ToString()),
            ]);
            var exe = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = "Timing", UseCache = false })
                .Build(code, host).Path;
            var run = HostRun.RunAsync(exe, [], folder).GetAwaiter().GetResult();
            var lines = Encoding.ASCII.GetString(run.Output).ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(Controllers.Length * bitrates.Length, lines.Length);
            var results = new Dictionary<(string, int), string>();
            var i = 0;
            foreach (var (name, _, _, _, _, _) in Controllers)
            {
                foreach (var bitrate in bitrates)
                {
                    results[(name, bitrate)] = lines[i++];
                }
            }

            return results;
        }
        finally
        {
            Scratch.Delete(folder);
        }
    }
}
