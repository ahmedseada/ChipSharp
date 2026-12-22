using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>A command's voltages in millivolts: the pair that enters programming mode and sends the key, then the operation's.</summary>
public readonly record struct PdkVoltages(int VddCommand, int VppCommand, int VddOperation, int VppOperation);

/// <summary>
/// A Padauk chip as a programmer meets it in its socket, for ChipSharp's own client of the Easy PDK protocol
/// (<see cref="EasyPdkClientFlasher"/>): its target's "programming" (targets/chip/pms150g.json), each fact a chip table's
/// (free-pdk's fpdkicdata.c): the IC's name, its programming algorithm (<see cref="Type"/>), its 12-bit id, the bits of an
/// address and of a word, its words, the words never written (<see cref="ExcludeStart"/> to before
/// <see cref="ExcludeEnd"/>: the factory's, the fuse), the read's and the write's voltages, the write block (words at once,
/// groups of pulses, pulses a group) and the scrambling of its words, when it has one; a flash chip's erase (its voltages
/// and its clocks: <see cref="Erase"/>, <see cref="EraseClocks"/>); and whether the blank check and the verify leave word
/// 0 out (<see cref="ExcludeFirst"/>: the PMS154C's, whose word 0 is the system's); and the VDD it may run at in the
/// socket, for <c>chipsharp start</c> (<see cref="RunMinMillivolts"/>, <see cref="RunMaxMillivolts"/>: its datasheet's
/// operating voltage; 0 when it gives none).
/// </summary>
public sealed record PdkProgramming(
    string Ic,
    byte Type,
    ushort Id,
    int AddressBits,
    int DataBits,
    int Words,
    int ExcludeStart,
    int ExcludeEnd,
    PdkVoltages Read,
    PdkVoltages Write,
    int BlockWords,
    int BlockGroups,
    int BlockPulses,
    PdkScramble? Scramble,
    PdkVoltages? Erase = null,
    int EraseClocks = 0,
    bool ExcludeFirst = false,
    int RunMinMillivolts = 0,
    int RunMaxMillivolts = 0)
{
    /// <summary>
    /// The programming algorithms by name, as the protocol numbers them (easypdkprog's fpdkicdata.h, FPDKICTYPE): OTP1_2
    /// 0x12, OTP2_1 0x21, OTP2_2 0x22, FLASH_1 0xF1, FLASH_2 0xF2.
    /// </summary>
    public static IReadOnlyDictionary<string, byte> Types { get; } = new Dictionary<string, byte>(StringComparer.Ordinal)
    {
        ["OTP1_2"] = 0x12, ["OTP2_1"] = 0x21, ["OTP2_2"] = 0x22, ["FLASH_1"] = 0xF1, ["FLASH_2"] = 0xF2,
    };

    /// <summary>A blank word: every one of its <see cref="DataBits"/> set.</summary>
    public ushort Blank => (ushort)((1 << DataBits) - 1);

    /// <summary>True for a one-time programmable chip's algorithm (OTP1_2, OTP2_1, OTP2_2), false for a flash chip's.</summary>
    public bool IsOtp => (Type & 0xF0) != 0xF0;

    /// <summary>The algorithm's name: "OTP1_2".</summary>
    public string TypeName => Types.FirstOrDefault(type => type.Value == Type).Key
        ?? string.Create(CultureInfo.InvariantCulture, $"type 0x{Type:x2}");

    /// <summary>
    /// The facts of <paramref name="target"/>'s "programming". An error that names the setting when one is missing or not
    /// what it must be.
    /// </summary>
    /// <exception cref="ChipSharpException">The target has no "programming", or a setting of it is missing or wrong.</exception>
    public static PdkProgramming Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings["programming"] is not JsonObject programming)
        {
            throw new ChipSharpException($"Target '{target.Name}' is flashed with ChipSharp's client of the Easy PDK protocol " +
                "but its chip's file has no \"programming\": the chip as a programmer meets it (targets/chip/pms150g.json " +
                "has one).");
        }

        ChipSharpException Wrong(string key, string what) =>
            new($"Target '{target.Name}': \"programming.{key}\" {what}.");

        string Text(string key) => programming[key] is JsonValue value && value.TryGetValue(out string? text)
            && !string.IsNullOrWhiteSpace(text)
                ? text.Trim()
                : throw Wrong(key, "is missing (a text)");

        int Number(JsonNode? node, string key)
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue(out int number))
                {
                    return number;
                }

                if (value.TryGetValue(out string? text))
                {
                    text = text.Trim();
                    var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                    if (int.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                            CultureInfo.InvariantCulture, out number))
                    {
                        return number;
                    }
                }
            }

            throw Wrong(key, "is missing or not a whole number");
        }

        int Millivolts(JsonNode? node, string key) => node is JsonValue value && value.TryGetValue(out double volts)
            && volts is >= 0 and < 20
                ? (int)Math.Round(volts * 1000)
                : throw Wrong(key, "is missing or not a voltage in volts");

        PdkVoltages Voltages(string key)
        {
            if (programming[key] is not JsonObject pair || pair["command"] is not JsonArray { Count: 2 } command
                || pair["operation"] is not JsonArray { Count: 2 } operation)
            {
                throw Wrong(key, "must be { \"command\": [VDD, VPP], \"operation\": [VDD, VPP] } in volts");
            }

            return new PdkVoltages(Millivolts(command[0], key), Millivolts(command[1], key), Millivolts(operation[0], key),
                Millivolts(operation[1], key));
        }

        var typeName = Text("type");
        if (!Types.TryGetValue(typeName, out var type))
        {
            throw Wrong("type", $"is \"{typeName}\", not one of {string.Join(", ", Types.Keys)}");
        }

        var id = Number(programming["id"], "id");
        var addressBits = Number(programming["addressBits"], "addressBits");
        var dataBits = Number(programming["dataBits"], "dataBits");
        var words = Number(programming["words"], "words");
        if (id is < 1 or > 0xFFF || addressBits is < 1 or > 16 || dataBits is < 13 or > 16 || words is < 1 or > 0x1000)
        {
            throw Wrong("id", "and its kin must be a 12-bit id, 1-16 address bits, 13-16 data bits and at most 4096 words");
        }

        if (programming["exclude"] is not JsonArray { Count: 2 } exclude)
        {
            throw Wrong("exclude", "must be [first, after the last]: the words never written");
        }

        var excludeStart = Number(exclude[0], "exclude");
        var excludeEnd = Number(exclude[1], "exclude");
        if (programming["block"] is not JsonObject block)
        {
            throw Wrong("block", "must be { \"words\": n, \"groups\": n, \"pulses\": n }");
        }

        var blockWords = Number(block["words"], "block.words");
        if (blockWords is < 1 or > 8)
        {
            throw Wrong("block.words", "must be 1 to 8 (the programmer's most)");
        }

        PdkScramble? scramble = null;
        if (programming["scramble"] is JsonObject scrambling)
        {
            scramble = PdkScramble.Create(Number(scrambling["length"], "scramble.length"),
                Number(scrambling["period"], "scramble.period"),
                scrambling["bits"] is JsonValue bits && bits.TryGetValue(out string? text) ? text : "")
                ?? throw Wrong("scramble", "must be { \"length\": n, \"period\": n > 0, \"bits\": 16 hex digits, each once }");
        }

        // a flash chip's erase: its voltages and its clocks (fpdkicdata.c's vdd_cmd_erase ... erase_clocks)
        PdkVoltages? erase = null;
        var eraseClocks = 0;
        var flash = (type & 0xF0) == 0xF0;
        if (programming["erase"] is JsonObject erasing)
        {
            erase = Voltages("erase");
            eraseClocks = Number(erasing["clocks"], "erase.clocks");
            if (eraseClocks is < 1 or > 255)
            {
                throw Wrong("erase.clocks", "must be 1 to 255");
            }
        }

        if (flash != erase.HasValue)
        {
            throw Wrong("erase", flash
                ? "is missing: a flash chip is erased before it is written ({ \"command\": [VDD, VPP], \"operation\": [VDD, VPP], \"clocks\": n })"
                : "is for a flash chip: a one-time programmable chip is never erased");
        }

        var excludeFirst = programming["excludeFirst"] switch
        {
            null => false,
            JsonValue value when value.TryGetValue(out bool flag) => flag,
            _ => throw Wrong("excludeFirst", "must be true or false"),
        };

        // the VDD the chip may run at, in chipsharp start (its datasheet's operating voltage)
        int runMin = 0, runMax = 0;
        if (programming["run"] is JsonObject run)
        {
            runMax = Millivolts(run["maxVdd"], "run.maxVdd");
            runMin = run["minVdd"] is null ? 0 : Millivolts(run["minVdd"], "run.minVdd");
            if (runMax is < 1000 or > 6500 || runMin >= runMax)
            {
                throw Wrong("run", "must be { \"minVdd\": volts, \"maxVdd\": volts }, the chip's operating voltage, at most 6.5 V");
            }
        }

        return new PdkProgramming(Text("ic"), type, (ushort)id, addressBits, dataBits, words, excludeStart, excludeEnd,
            Voltages("read"), Voltages("write"), blockWords, Number(block["groups"], "block.groups"),
            Number(block["pulses"], "block.pulses"), scramble, erase, eraseClocks, excludeFirst, runMin, runMax);
    }
}

/// <summary>
/// How a chip keeps its words scrambled (the PMS150G's: free-pdk's development table, scramble_code_block_length,
/// scramble_code_block_repeat and scramble_code_shuffle_bits): in each run of <see cref="Period"/> words from word 0, the
/// first <see cref="Length"/> words have their bits moved, the rest not. The bits move as <see cref="Bits"/> says, its 16
/// hex digits MSB first: the chip's bit at position (15 - p) is the program word's bit at position (15 - digit p). The
/// programmer moves the words it is given and reads back what the chip holds; the PC moves them in both directions.
/// </summary>
public sealed class PdkScramble
{
    private readonly int[] _programBit = new int[16];   // for each bit of the chip's word, the program word's bit it holds

    private PdkScramble(int length, int period, string bits)
    {
        Length = length;
        Period = period;
        Bits = bits;
        for (var p = 0; p < 16; p++)
        {
            _programBit[15 - p] = 15 - Convert.ToInt32(bits[p].ToString(), 16);
        }
    }

    /// <summary>The words moved in each run of <see cref="Period"/>.</summary>
    public int Length { get; }

    /// <summary>The run's words.</summary>
    public int Period { get; }

    /// <summary>The 16 hex digits that say where each bit goes.</summary>
    public string Bits { get; }

    /// <summary>The scrambling, or null when <paramref name="bits"/> is not 16 hex digits naming each bit once, or the period is not above 0.</summary>
    public static PdkScramble? Create(int length, int period, string bits)
    {
        if (length < 0 || period < 1 || bits is not { Length: 16 }
            || !bits.All(Uri.IsHexDigit)
            || bits.Select(digit => char.ToLowerInvariant(digit)).Distinct().Count() != 16)
        {
            return null;
        }

        return new PdkScramble(length, period, bits);
    }

    /// <summary>True when the word at <paramref name="index"/> has its bits moved.</summary>
    public bool Moves(int index) => index % Period < Length;

    /// <summary>The program's words as the chip is to hold them, from word 0.</summary>
    public ushort[] ToChip(IReadOnlyList<ushort> words) =>
        [.. words.Select((word, index) => Moves(index) ? Move(word, toChip: true) : word)];

    /// <summary>The chip's words as the program has them, from word 0.</summary>
    public ushort[] FromChip(IReadOnlyList<ushort> words) =>
        [.. words.Select((word, index) => Moves(index) ? Move(word, toChip: false) : word)];

    private ushort Move(ushort word, bool toChip)
    {
        var moved = 0;
        for (var chipBit = 0; chipBit < 16; chipBit++)
        {
            var programBit = _programBit[chipBit];
            var (from, to) = toChip ? (programBit, chipBit) : (chipBit, programBit);
            moved |= ((word >> from) & 1) << to;
        }

        return (ushort)moved;
    }
}

/// <summary>
/// The calibration loop easypdkprog writes in place of a program's IHRC or ILRC calibration marker, and the words it
/// leaves after the calibration, so that a programmer that runs 'C' (PdkSharp's, the Easy PDK's) times the chip as
/// easypdkprog has it do (written from the facts of the loop, its instructions and the programmer's timing: easypdkprog
/// 1.3's fpdkiccalib.c, the ten-word algorithm, the same for 13, 14 and 15 bits; no code of it). The ten words of the
/// marker (<c>and a, #'R'</c>, <c>and a, #'C'</c>, the kind, the clock in 4 bytes, the millivolts in 2, the register) become:
/// <code>
/// set1 PAC.3        PA3 an output
/// set1 PADIER.4     PA4's digital input on
/// mov a, #0xff
/// add a, #1         the trim starts at 0
/// set1 PA.3         the loop: PA3 high,
/// mov register, a   the trim into the register the marker names,
/// t0sn PA.4         and one more while the programmer holds PA4 high,
/// add a, #1
/// set0 PA.3         PA3 low,
/// goto (the set1 PA.3)    7 cycles a pass (goto takes 2, t0sn 2 when it skips)
/// </code>
/// and after the calibration <c>nop, nop, mov a, #trim, nop, nop, mov register, a, nop, nop, nop, nop</c>: every change
/// clears bits only (a nop is 0), as a one-time programmable word allows. PA is 0x10, PAC 0x11, PADIER 0x0D on every
/// Padauk chip the loop runs on.
/// </summary>
public static class PdkCalibrationLoop
{
    /// <summary>The words of a marker and of its loop.</summary>
    public const int Words = 10;

    /// <summary>The cycles of one pass of the loop, which the programmer is told ('C''s last u32): 7 on every core.</summary>
    public const int Cycles = 7;

    private const int Pa = 0x10, Pac = 0x11, Padier = 0x0D;

    /// <summary>
    /// The calibration a marker at <paramref name="at"/> asks for, from its words in <paramref name="words"/>: the kind
    /// (1 IHRC, 2 ILRC), the clock in hertz, the millivolts during the calibration, the register the trim goes into.
    /// </summary>
    public static (int Kind, uint Hertz, int Millivolts, int Register) Marker(IReadOnlyList<ushort> words, int at)
    {
        ArgumentNullException.ThrowIfNull(words);
        int Byte(int i) => words[at + i] & 0xFF;
        return (Byte(2), (uint)(Byte(3) | Byte(4) << 8 | Byte(5) << 16 | Byte(6) << 24), Byte(7) | Byte(8) << 8, Byte(9));
    }

    /// <summary>The loop's ten words for a marker at <paramref name="at"/> whose trim goes into <paramref name="register"/>.</summary>
    public static ushort[] Loop(int core, int at, int register)
    {
        var codes = Codes(core);
        return
        [
            codes.Bit(codes.Set1, Pac, 3),
            codes.Bit(codes.Set1, Padier, 4),
            (ushort)(codes.MovAImmediate | 0xFF),
            (ushort)(codes.AddAImmediate | 1),
            codes.Bit(codes.Set1, Pa, 3),
            (ushort)(codes.MovIoA | register),
            codes.Bit(codes.T0sn, Pa, 4),
            (ushort)(codes.AddAImmediate | 1),
            codes.Bit(codes.Set0, Pa, 3),
            (ushort)(codes.Goto | (at + 4)),
        ];
    }

    /// <summary>The ten words after the calibration: the trim moved into <paramref name="register"/>, nops around it.</summary>
    public static ushort[] Trimmed(int core, int register, byte trim)
    {
        var codes = Codes(core);
        return [0, 0, (ushort)(codes.MovAImmediate | trim), 0, 0, (ushort)(codes.MovIoA | register), 0, 0, 0, 0];
    }

    // a core's codes (free-pdk's instruction sets, https://free-pdk.github.io/instruction-sets/PDK13, PDK14, PDK15):
    // set1/set0/t0sn io.n as the base | n << (the I/O address's bits) | io; mov a, #k; add a, #k; mov io, a; goto
    private sealed record CoreCodes(int IoBits, ushort Set1, ushort Set0, ushort T0sn, ushort MovAImmediate,
        ushort AddAImmediate, ushort MovIoA, ushort Goto)
    {
        public ushort Bit(ushort operation, int io, int bit) => (ushort)(operation | bit << IoBits | io);
    }

    private static CoreCodes Codes(int core) => core switch
    {
        13 => new CoreCodes(5, 0x0F00, 0x0E00, 0x0C00, 0x1700, 0x1000, 0x0080, 0x1800),
        14 => new CoreCodes(6, 0x1E00, 0x1C00, 0x1800, 0x2F00, 0x2800, 0x0180, 0x3000),
        15 => new CoreCodes(7, 0x3C00, 0x3800, 0x3000, 0x5700, 0x5000, 0x0100, 0x6000),
        _ => throw new ArgumentOutOfRangeException(nameof(core), core, "A Padauk core is 13, 14 or 15."),
    };
}
