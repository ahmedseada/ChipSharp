using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Xtensa;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The Xtensa decoder (<see cref="XtensaIsa"/>: the configurations' decode tables) against LLVM's (esp-clang's
/// llvm-objdump, -mcpu esp32 or esp32s3), an independent one: every opcode of the configuration, with random operands
/// (8 instances each), and 12 000 random words, each in a section of its own. Where LLVM decodes an instruction, its
/// length must be the simulator's and its opcode the simulator's operation; an opcode the configuration has that LLVM
/// does not know (it prints &lt;unknown&gt;) is counted, not checked; one LLVM decodes that the configuration does not have
/// (the ESP32's data cache and TLB extras LLVM's esp32 enables, the S3's 4-byte PIE forms the simulator leaves undecoded)
/// must be on the list below.
/// </summary>
public sealed partial class XtensaDecodeTests : IDisposable
{
    /// <summary>The opcodes LLVM's esp32 and esp32s3 have that the cores' configurations do not (or the simulator does not decode).</summary>
    private static readonly HashSet<string> LlvmOnly = new(StringComparer.Ordinal)
    {
        "dhi", "dhu", "dhwb", "dhwbi", "dii", "diu", "diwb", "diwbi", "dpfl", "dpfr", "dpfro", "dpfw", "dpfwo", "ihi", "ihu",
        "iii", "iiu", "ipf", "ipfl", "lict", "licw", "sict", "sicw", "ldct", "sdct", "rfme", "rfue", "clrex", "getex",
        "l32ex", "s32ex", "pptlb", "rptlb0", "rptlb1", "wptlb",
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [XtensaTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task Every_opcode_decodes_as_LLVM_decodes_it(string chip)
    {
        var isa = chip == "esp32" ? XtensaIsa.Esp32 : XtensaIsa.Esp32s3;
        var random = new Random(chip.Length);
        var words = new List<(uint Word, int Length, string Origin)>();
        foreach (var (mask, match, op, length) in isa.Patterns)
        {
            for (var i = 0; i < 8; i++)
            {
                var word = (match | ((uint)random.NextInt64() & ~mask)) & (length == 3 ? 0xFF_FFFFu : 0xFFFFu);
                if (isa.Decode(word, out _) == op)
                {
                    words.Add((word, length, op.ToString()));
                }
            }
        }

        for (var i = 0; i < 12_000; i++)
        {
            var word = (uint)random.NextInt64();
            var length = isa.Length(word & 0xFF);
            words.Add((word & (length switch { 2 => 0xFFFFu, 3 => 0xFF_FFFFu, _ => uint.MaxValue }), Math.Max(length, 3), "random"));
        }

        var decoded = await DisassembleAsync(chip, words.Select(w => (w.Word, w.Length)).ToList());
        var checkedCount = 0;
        var unknownToLlvm = 0;
        var failures = new List<string>();
        for (var i = 0; i < words.Count; i++)
        {
            var (word, length, origin) = words[i];
            var op = isa.Decode(word, out var ours);
            if (decoded[i] is not var (theirs, mnemonic))
            {
                unknownToLlvm += origin == "random" ? 0 : 1;
                continue;
            }

            var name = mnemonic.Replace('.', '_');
            if (op == XtensaOp.Illegal && ours != 4)
            {
                if (!LlvmOnly.Contains(name))
                {
                    failures.Add(string.Create(CultureInfo.InvariantCulture,
                        $"0x{word:x6}: LLVM decodes {mnemonic} ({theirs} bytes), the simulator nothing ({origin})"));
                }

                continue;
            }

            checkedCount++;
            if (theirs != ours)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture,
                    $"0x{word:x6}: LLVM decodes {mnemonic} of {theirs} bytes, the simulator {op} of {ours} ({origin})"));
            }
            else if (ours != 4 && Operation(name) != op)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture,
                    $"0x{word:x6}: LLVM decodes {mnemonic}, the simulator {op} ({origin})"));
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} of {words.Count} words decode otherwise:\n{string.Join('\n', failures.Take(60))}");
        Assert.True(checkedCount > 2_000, $"only {checkedCount} words were checked ({unknownToLlvm} opcodes' words unknown to LLVM)");
    }

    /// <summary>The simulator's operation for an opcode's name as the decode tables give it ("add_n", "rsr_sar", "mula_dd_ll").</summary>
    public static XtensaOp Operation(string name)
    {
        var group = name switch
        {
            _ when RegisterOp().IsMatch(name) => name[..3],
            _ when Mac16().IsMatch(name) => "mac16",
            "ee_wr_mask_gpio_out" or "ee_set_bit_gpio_out" or "ee_clr_bit_gpio_out" or "ee_get_gpio_in" => name,
            _ when name.StartsWith("ee_", StringComparison.Ordinal) || name is "ld_qr" or "st_qr" or "mv_qr" => "pie",
            _ when name.StartsWith("f64", StringComparison.Ordinal) || name is "rf64r" or "wf64r" => "dfp",
            _ => name,
        };
        var pascal = string.Concat(group.Split('_').Select(part => part.Length == 0 ? "" : char.ToUpperInvariant(part[0]) + part[1..]));
        return Enum.TryParse<XtensaOp>(pascal, out var op) ? op : XtensaOp.Illegal;
    }

    /// <summary>Each word, in a section of its own, as llvm-objdump decodes it: its length and mnemonic, or null for &lt;unknown&gt;.</summary>
    private async Task<List<(int Length, string Mnemonic)?>> DisassembleAsync(string chip, List<(uint Word, int Length)> words)
    {
        Directory.CreateDirectory(_scratch);
        var source = new StringBuilder();
        for (var i = 0; i < words.Count; i++)
        {
            var (word, length) = words[i];
            source.Append(CultureInfo.InvariantCulture, $"    .section .text.w{i},\"ax\",@progbits\n    .byte ");
            source.AppendJoin(", ", Enumerable.Range(0, length).Select(b => $"0x{(word >> (8 * b)) & 0xFF:x2}"));
            source.Append('\n');
        }

        var file = Path.Combine(_scratch, $"words-{chip}.S");
        await File.WriteAllTextAsync(file, source.ToString());
        var assembled = await LlvmTools.RunAsync(XtensaTools.Clang,
            ["--target=xtensa-esp-elf", $"-mcpu={chip}", "-fintegrated-as", "-c", file, "-o", file + ".o"], _scratch);
        Assert.True(assembled.ExitCode == 0, assembled.ToString());
        var dump = await LlvmTools.RunAsync(XtensaTools.Tool("llvm-objdump"), ["-d", $"--mcpu={chip}", file + ".o"], _scratch);
        Assert.True(dump.ExitCode == 0, dump.ToString());
        var result = new List<(int Length, string Mnemonic)?>(new (int, string)?[words.Count]);
        var section = -1;
        var seen = false;
        foreach (var line in dump.Output.Split('\n'))
        {
            var header = SectionHeader().Match(line);
            if (header.Success)
            {
                section = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
                seen = false;
                continue;
            }

            var instruction = InstructionLine().Match(line);
            if (section < 0 || seen || !instruction.Success)
            {
                continue;
            }

            seen = true;
            var bytes = instruction.Groups[1].Value.Trim().Split(' ').Length;
            var mnemonic = instruction.Groups[2].Value;
            result[section] = mnemonic == "<unknown>" ? null : (bytes, mnemonic);
        }

        return result;
    }

    [GeneratedRegex(@"^Disassembly of section \.text\.w(\d+):")]
    private static partial Regex SectionHeader();

    [GeneratedRegex(@"^\s*[0-9a-f]+:\s+((?:[0-9a-f]{2} )+)\s*(\S+)")]
    private static partial Regex InstructionLine();

    [GeneratedRegex(@"^(rsr|wsr|xsr|rur|wur)(_|$)")]
    private static partial Regex RegisterOp();

    [GeneratedRegex(@"^u?mul[as]?_(aa|ad|da|dd)_(ll|hl|lh|hh)(_ldinc|_lddec)?$")]
    private static partial Regex Mac16();
}
