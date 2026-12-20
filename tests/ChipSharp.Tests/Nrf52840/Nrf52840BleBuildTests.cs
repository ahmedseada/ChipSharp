using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// The BLE build of the nRF52840 SuperMini (step 3 of the Bluetooth LE study of 2026-12-20, decisions D6 and 5 of the
/// step): the same board name, and a program that calls Ble is linked for the SoftDevice S140 6.1.1 that the board's
/// bootloader keeps at 0x1000-0x26000, as a program that calls Wifi on the ESP32-S3 is built with ESP-IDF; every other
/// program is built exactly as before. Built the way chipsharp build builds (ChipSharpBuilder, its --keep for the .elf),
/// since the switch is the build's, after the program is translated. Written before step 3 exists, every test skipped
/// (<see cref="BleNrf52840CheckTests.NotYet"/>); un-skipping, each <c>[Fact(Skip = ...)]</c> becomes <c>[PicoFact]</c>
/// (they need LLVM), and keeps its <c>[RunsLong]</c>.
/// <para>
/// What the BLE build is (the study's 2.2 table): the program still at 0x26000 with its vector table there, nothing
/// loaded below it; the start-up leaves VTOR as reset leaves it, 0, the MBR's table, which forwards each interrupt to the
/// SoftDevice, which forwards the program's to its table at 0x26000; the program's RAM from the chip's
/// <c>"ble": { "ramStart" }</c> on (below it, the SoftDevice's: APP_RAM_BASE), the stack still at the RAM's end; the
/// SoftDevice's calls are SVC instructions with the numbers of S140 6.1.1's headers (nrf_sdm.h: SDM_SVC_BASE 0x10;
/// nrf_soc.h: SOC_SVC_BASE_NOT_AVAILABLE 0x2C; ble_ranges.h: BLE_SVC_BASE 0x60, BLE_GAP_SVC_BASE 0x6C). The Renode
/// stand-in runs it (Nrf52840BleRenodeTests).
/// </para>
/// </summary>
public sealed partial class Nrf52840BleBuildTests(ITestOutputHelper output) : IDisposable
{
    private const string NotYet = BleNrf52840CheckTests.NotYet;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// What a program without Ble uses of what the BLE build changes: the clock and the alarm (HFXO, TIMER1's
    /// interrupt, so VTOR), the console, Storage (the NVMC), the temperature (TEMP), a pin event, the heap.
    /// </summary>
    private const string WithoutBle = """
        using System;
        using System.Collections.Generic;
        using ChipSharp.Hardware;

        static class Program
        {
            static volatile int presses;

            static void Main()
            {
                Pin.Output(15);
                Pin.Input(22, Pull.Up);
                Pin.WatchFalling(22);
                var readings = new List<int>();
                Span<byte> stored = stackalloc byte[4];
                Storage.Erase(0, Storage.EraseSize);
                Storage.Write(0, stored);
                while (readings.Count < 10)
                {
                    readings.Add((int)Adc.Temperature());
                    Pin.Toggle(15);
                    Timing.DelayMilliseconds(500);
                    Console.WriteLine($"{readings.Count} readings, {presses} presses");
                }
            }

            [Interrupt(Event.Pin)]
            static void Pressed() => presses++;
        }
        """;

    /// <summary>A beacon (no heap), with the console and the delays, Stop and Advertise again.</summary>
    private const string Beacon = """
        using System;
        using ChipSharp.Hardware;

        static class Program
        {
            static void Main()
            {
                Console.WriteLine("beacon");
                Span<byte> data = stackalloc byte[] { 0xFF, 0xFF, 0 };
                Ble.Advertise("ChipSharp", data);
                Timing.DelayMilliseconds(1000);
                data[2] = 1;
                Ble.Advertise("ChipSharp", data);
                Timing.DelayMilliseconds(1000);
                Ble.Stop();
            }
        }
        """;

    /// <summary>A beacon with objects on the heap: the heap fits in the RAM the SoftDevice leaves.</summary>
    private const string BeaconWithHeap = """
        using System;
        using System.Collections.Generic;
        using ChipSharp.Hardware;

        static class Program
        {
            static void Main()
            {
                var names = new List<string> { "Chip", "Sharp" };
                Ble.Advertise(string.Concat(names[0], names[1]));
                Console.WriteLine(names.Count);
            }
        }
        """;

    /// <summary>
    /// D6 and decision 5: the BLE build is switched by the program's use of Ble, so a program without it is the program
    /// it was before step 3, byte for byte: built from the shipped target files, and from a copy of them in which the
    /// chip's "ble" is again what it was (the radio alone) and the board's has gone, the .uf2 and every loaded byte of
    /// the .elf are the same, and so are its symbols. And it is today's program: VTOR set to its table, its RAM from the
    /// MBR's 8 bytes on, no SVC, nothing of the SoftDevice's or of Bluetooth.
    /// </summary>
    [Fact(Skip = NotYet)]
    [RunsLong]
    public void A_program_without_Ble_builds_byte_for_byte_as_before_step_3()
    {
        var now = Build(WithoutBle, "WithoutBle", "now");
        var before = Build(WithoutBle, "WithoutBle", "before", BeforeStep3());

        Assert.Equal(File.ReadAllBytes(before.Result.OutputPath), File.ReadAllBytes(now.Result.OutputPath));
        Assert.Equal(Loaded(before.Elf), Loaded(now.Elf));
        Assert.Equal(before.Elf.Symbols.OrderBy(s => s.Key, StringComparer.Ordinal),
            now.Elf.Symbols.OrderBy(s => s.Key, StringComparer.Ordinal));

        // today's program: the RAM after the MBR's 8 bytes, VTOR (0xE000ED08) written by the start-up, no SVC, nothing of
        // the SoftDevice's or Bluetooth's
        Assert.Equal(Nrf52840Build.RamStart, now.Elf.Symbols[LinkerScript.DataStart]);
        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", now.ElfPath);
        Assert.Contains("0xed08", Stm32f103Build.Function(code, "chipsharp_start"));
        Assert.DoesNotMatch(Svc(), code);
        Assert.DoesNotContain(now.Elf.Symbols.Keys, name => name.StartsWith("sd_", StringComparison.Ordinal)
            || name.Contains("softdevice", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("chipsharp_ble", StringComparison.Ordinal)
            || name.StartsWith("ChipSharp_Runtime_Ble", StringComparison.Ordinal));
    }

    /// <summary>
    /// Decision 5: a program that calls Ble is linked for the SoftDevice. The program and its vector table at 0x26000 as
    /// before (the SoftDevice forwards the program's interrupts there), nothing loaded outside 0x26000-0xEA000; the start-up
    /// does not write VTOR (it stays at the MBR's table); the RAM from the chip's "ble.ramStart" on, the stack at the end;
    /// the calls a beacon makes, as SVC instructions of S140 6.1.1's numbers.
    /// </summary>
    [Fact(Skip = NotYet)]
    [RunsLong]
    public void A_program_that_uses_Ble_is_linked_for_the_SoftDevice()
    {
        var beacon = Build(Beacon, "Beacon", "beacon");
        var elf = beacon.Elf;
        output.WriteLine($"{beacon.Result.Memory}");

        Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
        {
            Assert.InRange(segment.PhysicalAddress, Nrf52840Build.FlashStart, Nrf52840Build.FlashEnd);
            Assert.InRange(segment.PhysicalAddress + (uint)segment.Data.Length, Nrf52840Build.FlashStart, Nrf52840Build.FlashEnd);
        });
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal((Nrf52840Build.FlashStart, 4u * 64), (vectors.Address, vectors.Size));
        Assert.Equal(Nrf52840Build.RamEnd, Word(elf, Nrf52840Build.FlashStart));          // the stack's top
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, Word(elf, Nrf52840Build.FlashStart + 4));

        // the RAM above the SoftDevice's: from the chip's "ble.ramStart", the stack still at the RAM's end
        Assert.Equal(RamStart(), elf.Symbols[LinkerScript.DataStart]);
        Assert.True(elf.Symbols[LinkerScript.DataStart] > Nrf52840Build.RamStart);
        Assert.Equal(Nrf52840Build.RamEnd, elf.Symbols["__chipsharp_stack_top"]);

        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", beacon.ElfPath);
        // VTOR left at the MBR's table
        Assert.DoesNotContain("0xed08", Stm32f103Build.Function(code, "chipsharp_start"));
        // sd_softdevice_enable 0x10, sd_clock_hfclk_request 0x42 (0x2C + 22), sd_ble_enable 0x60,
        // sd_ble_gap_adv_set_configure 0x72, sd_ble_gap_adv_start 0x73, sd_ble_gap_adv_stop 0x74,
        // sd_ble_gap_device_name_set 0x7C
        var numbers = Svc().Matches(code).Select(m => Convert.ToInt32(m.Groups["n"].Value, 16)).ToHashSet();
        Assert.Superset(new HashSet<int> { 0x10, 0x42, 0x60, 0x72, 0x73, 0x74, 0x7C }, numbers);
        Assert.All((string[])["ChipSharp_Runtime_BleAdvertise", "ChipSharp_Runtime_BleStop", "chipsharp_ble_port_advertise"],
            name => Assert.True(elf.Symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    /// <summary>The heap of a beacon with objects: in the RAM the SoftDevice leaves, below the stack.</summary>
    [Fact(Skip = NotYet)]
    [RunsLong]
    public void A_beacon_with_objects_has_its_heap_above_the_SoftDevices_RAM()
    {
        var beacon = Build(BeaconWithHeap, "BeaconWithHeap", "heap");
        var symbols = beacon.Elf.Symbols;
        output.WriteLine($"{beacon.Result.Memory}");

        Assert.Contains("+ heap", beacon.Result.Memory.ToString(), StringComparison.Ordinal);
        Assert.Equal(RamStart(), symbols[LinkerScript.DataStart]);
        Assert.InRange(symbols[LinkerScript.HeapStart], RamStart(), symbols[LinkerScript.HeapEnd]);
        Assert.InRange(symbols[LinkerScript.HeapEnd], symbols[LinkerScript.HeapStart], Nrf52840Build.RamEnd - 8 * 1024);
    }

    /// <summary>What a build wrote, and its .elf (chipsharp build's --keep).</summary>
    private sealed record Built(BuildResult Result, string ElfPath, ElfFile Elf);

    /// <summary>
    /// Builds <paramref name="source"/> for nrf52840-supermini as chipsharp build does, keeping the .elf, into a folder of
    /// its own; from the shipped target files, or those in <paramref name="targetsFolder"/>.
    /// </summary>
    private Built Build(string source, string name, string folder, string? targetsFolder = null)
    {
        var dll = Path.Combine(_scratch, folder, name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nrf52840-supermini",
            TargetsFolder = targetsFolder ?? Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, folder, "out"),
            KeepIntermediates = true,
        });
        var elf = Assert.Single(result.IntermediatePaths, path => path.EndsWith(".elf", StringComparison.Ordinal));
        return new Built(result, elf, ElfFile.Read(elf));
    }

    /// <summary>
    /// A copy of the shipped target files with Bluetooth LE's as main had them before step 3: the chip's "ble" the radio
    /// alone, no "ble" in the SuperMini's file.
    /// </summary>
    private string BeforeStep3()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(_scratch, "targets-before");
        foreach (var file in Directory.GetFiles(shipped, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        void Rewrite(string file, Action<JsonObject> change)
        {
            var path = Path.Combine(targets, file);
            var json = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            })!.AsObject();
            change(json);
            File.WriteAllText(path, json.ToJsonString());
        }

        Rewrite(Path.Combine("chip", "nrf52840.json"),
            chip => chip["ble"] = new JsonObject { ["radio"] = "the chip's own 2.4 GHz radio, Bluetooth 5 LE" });
        Rewrite(Path.Combine("board", "nrf52840-supermini.json"), board => board.Remove("ble"));
        var loaded = new TargetLoader(targets).Load("nrf52840-supermini").Settings["ble"]!.AsObject();
        Assert.Equal(["radio"], loaded.Select(entry => entry.Key));
        return targets;
    }

    /// <summary>The chip's "ble.ramStart": where a program that uses Ble has its RAM.</summary>
    private static uint RamStart()
    {
        var text = (string)new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("nrf52840")
            .Settings["ble"]!["ramStart"]!;
        return uint.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary>Every loaded segment of <paramref name="elf"/>: its address and its bytes, as text to compare.</summary>
    private static List<string> Loaded(ElfFile elf) =>
    [
        .. elf.Segments.Where(s => s.Data.Length > 0).OrderBy(s => s.PhysicalAddress)
            .Select(s => $"0x{s.PhysicalAddress:x8} {s.MemorySize} {Convert.ToHexString(s.Data)}"),
    ];

    /// <summary>The word of the program's flash at <paramref name="address"/>.</summary>
    private static uint Word(ElfFile elf, uint address)
    {
        var segment = elf.Segments.Single(s => s.Data.Length > 0 && s.PhysicalAddress <= address
            && address + 4 <= s.PhysicalAddress + (uint)s.Data.Length);
        return BinaryPrimitives.ReadUInt32LittleEndian(segment.Data.AsSpan((int)(address - segment.PhysicalAddress)));
    }

    /// <summary>An SVC instruction in llvm-objdump's text, its number.</summary>
    [GeneratedRegex(@"\tsvc\t#0x(?<n>[0-9a-f]+)\b")]
    private static partial Regex Svc();
}
