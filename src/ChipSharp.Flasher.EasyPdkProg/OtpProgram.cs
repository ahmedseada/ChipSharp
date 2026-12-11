using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>
/// A program for a one-time programmable (OTP) Padauk chip (the PMS154C, the PMS171B, the PMS152), as
/// <c>chipsharp flash</c> checks it before easypdkprog writes it. An OTP chip's bits go from 1 to 0 once, for good: it
/// cannot be erased, and a second write can only clear more bits. So the program must fit the chip's program memory
/// (<see cref="Read"/>), and the chip in the programmer's socket is read first and compared with it
/// (<see cref="Compare"/>): a blank chip is written, one that holds this program already is left as it is, and one that
/// holds anything else is refused. A target's chip is OTP when its program memory says so
/// (<see cref="IsOneTimeProgrammable"/>): <c>"memory": { "program": { ..., "otp": true } }</c>.
/// <para>
/// The words compared are those of the program memory (the region "link.code" names, which SDCC links the program
/// into), as easypdkprog's .hex has them: two bytes a word, low byte first, 14 bits each (PDK14, whose blank word reads
/// 0x3FFF). Word 0 is not compared: on Padauk's OTP chips it is the system's ("System Using": PMS154C datasheet V1.07,
/// 5.1, Table 1), and easypdkprog neither blank-checks nor verifies it on the PMS154B and PMS154C (easypdkprog 1.3,
/// fpdkicdata.c: exclude_code_first_instr); every ChipSharp program has a nop there (SDCC's start-up). Nor are the
/// words past the program memory: the factory's values and the fuse (fpdkicdata.c: exclude_code_start and
/// exclude_code_end), which no ChipSharp program fills.
/// </para>
/// <para>
/// What a chip holds after easypdkprog wrote a program into it (easypdkprog 1.3, easypdkprog.c, its write command): each
/// word of the .hex from word 0 to its last, a byte the file does not give as 0xFF (so a word the program does not fill
/// stays blank), nothing after its last word; then each calibration it found and ran rewritten (fpdkiccalib.c,
/// FPDKCALIB_RemoveCalibration, the PDK14's ten-word algorithm): <c>nop, nop, mov a, #trim, nop, nop, mov register, a,
/// nop, nop, nop, nop</c>, 0x0000, 0x0000, 0x2F00 | trim, 0x0000, 0x0000, 0x0180 | register, then four 0x0000, the
/// register the marker's last word names (0x0b, IHRCR; see <see cref="EasyPdkProgFlasher.IhrcCalibrationMarker"/>).
/// easypdkprog's own blank check before a write and its verify after it still run; this check comes before them.
/// </para>
/// </summary>
public sealed class OtpProgram
{
    /// <summary>A blank word of a PDK14 chip, every one of its 14 bits set, as easypdkprog reads it.</summary>
    public const ushort BlankWord = 0x3FFF;

    /// <summary>The bytes of the .hex one word takes (easypdkprog's: two, low byte first).</summary>
    private const int WordBytes = 2;

    /// <summary>The words of a calibration marker on the PDK14 (fpdkiccalib.c: 'R', 'C', then eight more).</summary>
    private const int MarkerWords = 10;

    private readonly ushort?[] _words;

    private OtpProgram(ushort?[] words, int start, int end, IReadOnlyList<int> calibrations)
    {
        _words = words;
        Start = start;
        End = end;
        Calibrations = calibrations;
    }

    /// <summary>The first word compared: the program memory's first, but never word 0 (the system's).</summary>
    public int Start { get; }

    /// <summary>The word after the program memory's last (2024 on the PMS154C: words 0x000-0x7E7).</summary>
    public int End { get; }

    /// <summary>
    /// Where each calibration marker the program has starts (its first word), which easypdkprog replaces with its
    /// calibration loop and, after the calibration, with the trim (fpdkiccalib.c: 'R', 'C', then eight <c>and a, #k</c>).
    /// </summary>
    public IReadOnlyList<int> Calibrations { get; }

    /// <summary>
    /// True when <paramref name="target"/>'s chip is one-time programmable: the program memory region (the one
    /// "link.code" names, else "program") has <c>"otp": true</c>.
    /// </summary>
    public static bool IsOneTimeProgrammable(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);

        return string.Equals(target.Setting($"memory.{CodeRegion(target)}.otp"), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The program in <paramref name="hexPath"/> for <paramref name="target"/>'s OTP chip: its words, which must all be
    /// in the program memory. Otherwise an error that says where the program goes past it, or that it has none.
    /// </summary>
    /// <exception cref="ChipSharpException">The file is not Intel HEX, it has no words, or it does not fit.</exception>
    public static OtpProgram Read(string hexPath, TargetDescription target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hexPath);
        ArgumentNullException.ThrowIfNull(target);

        var code = CodeRegion(target);
        if (!target.Memory.TryGetValue(code, out var region))
        {
            throw new ChipSharpException(
                $"Target '{target.Name}' has no memory region '{code}', where its program goes (\"link.code\").");
        }

        var start = (int)(region.Origin / WordBytes);
        var end = (int)(region.End / WordBytes);
        var words = new ushort?[end];
        int? outside = null;
        foreach (var (address, data) in IntelHexFile.Read(hexPath).Blocks)
        {
            for (var i = 0; i < data.Length; i++)
            {
                var word = (address + (long)i) / WordBytes;
                if (word < start || word >= end)
                {
                    outside ??= (int)Math.Min(word, int.MaxValue);
                    continue;
                }

                // a byte the file does not give is 0xFF, as easypdkprog fills its buffer before it loads the file
                var value = words[word] ?? 0xFFFF;
                words[word] = (ushort)((address + i) % WordBytes == 0 ? (value & 0xFF00) | data[i] : (value & 0x00FF) | data[i] << 8);
            }
        }

        var name = Path.GetFileName(hexPath);
        if (outside is { } past)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{name}' does not fit the {target.Name}'s program memory: it fills word 0x{past:x3}, and a program has " +
                $"words 0x{start:x3}-0x{end - 1:x3} there ({end - start} words). It was not built for this board: flash " +
                $"the program's .dll, or the .hex chipsharp build -t {target.Name} wrote. Nothing was written."));
        }

        if (words.All(word => word is null))
        {
            throw new ChipSharpException($"'{name}' holds no program words: there is nothing to write. Nothing was written.");
        }

        return new OtpProgram(words, Math.Max(start, 1), end, Markers(words));
    }

    /// <summary>
    /// What <paramref name="chip"/> holds, the words easypdkprog read from the chip from word 0 (at least
    /// <see cref="End"/> of them), against this program: <see cref="OtpChipState.Blank"/> when every word compared is
    /// blank; <see cref="OtpChipState.ThisProgram"/> when every word is this program's as easypdkprog writes it, each
    /// calibration rewritten with a trim; <see cref="OtpChipState.ThisProgramUncalibrated"/> when the words are, but a
    /// calibration's are not rewritten so (the calibration failed, or easypdkprog was given --nocalibrate);
    /// <see cref="OtpChipState.AnotherProgram"/> otherwise. Its detail says the trims, the calibration's words or the
    /// first word that differs.
    /// </summary>
    public OtpComparison Compare(IReadOnlyList<ushort> chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (chip.Count < End)
        {
            throw new ArgumentException($"The chip's words must reach the program memory's end, word {End}.", nameof(chip));
        }

        var blank = true;
        var differences = new List<int>();
        for (var word = Start; word < End; word++)
        {
            var read = chip[word] & BlankWord;
            blank &= read == BlankWord;
            if (!Calibrations.Any(at => word >= at && word < at + MarkerWords) && read != Expected(word))
            {
                differences.Add(word);
            }
        }

        if (blank)
        {
            return new OtpComparison(OtpChipState.Blank, "every word of its program memory is blank");
        }

        if (differences.Count > 0)
        {
            var first = differences[0];
            return new OtpComparison(OtpChipState.AnotherProgram, string.Create(CultureInfo.InvariantCulture,
                $"word 0x{first:x3} holds 0x{chip[first] & BlankWord:x4} where this program has 0x{Expected(first):x4}") +
                (differences.Count switch
                {
                    1 => "",
                    2 => ", and 1 more word differs",
                    var count => $", and {count - 1} more words differ",
                }));
        }

        var trims = new List<string>();
        foreach (var at in Calibrations)
        {
            if (Trim(chip, at) is not { } trim)
            {
                return new OtpComparison(OtpChipState.ThisProgramUncalibrated, string.Create(CultureInfo.InvariantCulture,
                    $"the {Kind(at)} calibration's words, 0x{at:x3}-0x{at + MarkerWords - 1:x3}, do not hold a trim as " +
                    $"easypdkprog writes it after a calibration"));
            }

            trims.Add(string.Create(CultureInfo.InvariantCulture, $"{Kind(at)}R 0x{trim:x2}"));
        }

        return new OtpComparison(OtpChipState.ThisProgram,
            trims.Count == 0 ? "" : $"its clock calibrated: {string.Join(", ", trims)}");
    }

    /// <summary>The word the chip holds at <paramref name="word"/> after a write of this program: its own, else blank.</summary>
    private int Expected(int word) => (_words[word] ?? BlankWord) & BlankWord;

    /// <summary>
    /// The trim easypdkprog wrote at the calibration that starts at <paramref name="at"/> (FPDKCALIB_RemoveCalibration's
    /// words, above), or null when the chip's words there are not those.
    /// </summary>
    private int? Trim(IReadOnlyList<ushort> chip, int at)
    {
        int Read(int i) => chip[at + i] & BlankWord;
        var register = _words[at + MarkerWords - 1]!.Value & 0x3F;
        int[] nops = [0, 1, 3, 4, 6, 7, 8, 9];
        return nops.All(i => Read(i) == 0) && (Read(2) & 0x3F00) == 0x2F00 && Read(5) == (0x0180 | register)
            ? Read(2) & 0xFF
            : null;
    }

    /// <summary>The oscillator the calibration at <paramref name="at"/> trims, from the marker's third word: IHRC (1), ILRC (2).</summary>
    private string Kind(int at) => (_words[at + 2]!.Value & 0xFF) switch
    {
        1 => "IHRC",
        2 => "ILRC",
        var type => "type " + type.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The program memory region: the one "link.code" names, else "program".</summary>
    private static string CodeRegion(TargetDescription target) =>
        target.Setting("link.code") is { Length: > 0 } code ? code : "program";

    /// <summary>
    /// Where each calibration marker starts, as easypdkprog finds them (fpdkiccalib.c, the PDK14's ten-word algorithm):
    /// <c>and a, #'R'</c> (0x2C52), <c>and a, #'C'</c> (0x2C43), then eight <c>and a, #k</c> (0x2C00 | k).
    /// </summary>
    private static List<int> Markers(ushort?[] words)
    {
        var markers = new List<int>();
        for (var at = 0; at + MarkerWords <= words.Length; at++)
        {
            if (words[at] == 0x2C52 && words[at + 1] == 0x2C43
                && Enumerable.Range(2, MarkerWords - 2).All(i => words[at + i] is { } word && (word & 0x3F00) == 0x2C00))
            {
                markers.Add(at);
                at += MarkerWords - 1;
            }
        }

        return markers;
    }
}

/// <summary>What an OTP chip in the programmer's socket holds, against the program to write (<see cref="OtpProgram.Compare"/>).</summary>
public enum OtpChipState
{
    /// <summary>Nothing: it is blank, and can be written.</summary>
    Blank,

    /// <summary>This program, written and calibrated: there is nothing to write.</summary>
    ThisProgram,

    /// <summary>This program, but a calibration of it did not finish: the chip cannot be written again.</summary>
    ThisProgramUncalibrated,

    /// <summary>Something else: another program, or part of one. The chip cannot be written again.</summary>
    AnotherProgram,
}

/// <summary>What <see cref="OtpProgram.Compare"/> found: the chip's <paramref name="State"/>, and the <paramref name="Detail"/> a message gives.</summary>
public sealed record OtpComparison(OtpChipState State, string Detail);
