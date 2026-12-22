using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.EasyPdkProg;

/// <summary>
/// The words of a Padauk core that a blank chip reads and that easypdkprog's calibration finds and writes, for the
/// <see cref="Core"/> of a target's chip (its architecture's "pdk.core": targets/arch/pdk13.json, pdk14.json,
/// pdk15.json). The cores have the same instructions here, each in its own code (free-pdk's instruction sets,
/// https://free-pdk.github.io/instruction-sets/PDK13, PDK14, PDK15; checked against SDCC 4.6.0's sdaspdk13, sdaspdk14
/// and sdaspdk15), and easypdkprog 1.3 calibrates 13-, 14- and 15-bit images with the same ten-word algorithm
/// (fpdkiccalib.c):
/// <list type="table">
/// <item><term>a blank word</term><description>0x1FFF, 0x3FFF, 0x7FFF: every bit of the word set</description></item>
/// <item><term><c>and a, #k</c></term><description>0x1400, 0x2C00, 0x5400 | k: the calibration marker's words</description></item>
/// <item><term><c>mov a, #k</c></term><description>0x1700, 0x2F00, 0x5700 | k: the trim, after the calibration</description></item>
/// <item><term><c>mov io, a</c></term><description>0x0080, 0x0180, 0x0100 | io: into the register the marker names; io 5, 6 or 7 bits</description></item>
/// </list>
/// </summary>
/// <param name="Core">The core: 13, 14 or 15 bits a word.</param>
/// <param name="Blank">A blank word, every one of its bits set.</param>
/// <param name="OpcodeMask">The bits of a word above an 8-bit immediate (k): its operation.</param>
/// <param name="AndAImmediate"><c>and a, #k</c> without its k.</param>
/// <param name="MovAImmediate"><c>mov a, #k</c> without its k.</param>
/// <param name="MovIoA"><c>mov io, a</c> without its I/O address.</param>
/// <param name="IoMask">The bits of an I/O address in <c>mov io, a</c>: the core's I/O space less 1.</param>
public sealed record PdkWords(int Core, ushort Blank, ushort OpcodeMask, ushort AndAImmediate, ushort MovAImmediate,
    ushort MovIoA, ushort IoMask)
{
    /// <summary>The PDK13's (the PMS150C's): 13-bit words, 32 I/O registers.</summary>
    public static PdkWords Pdk13 { get; } = new(13, 0x1FFF, 0x1F00, 0x1400, 0x1700, 0x0080, 0x1F);

    /// <summary>The PDK14's (the PFS154's, the PMS154C's, ...): 14-bit words, 64 I/O registers.</summary>
    public static PdkWords Pdk14 { get; } = new(14, 0x3FFF, 0x3F00, 0x2C00, 0x2F00, 0x0180, 0x3F);

    /// <summary>The PDK15's (the PFS173's): 15-bit words, 128 I/O registers.</summary>
    public static PdkWords Pdk15 { get; } = new(15, 0x7FFF, 0x7F00, 0x5400, 0x5700, 0x0100, 0x7F);

    /// <summary>The words of core <paramref name="core"/>: 13, 14 or 15.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not one of the three.</exception>
    public static PdkWords For(int core) => core switch
    {
        13 => Pdk13,
        14 => Pdk14,
        15 => Pdk15,
        _ => throw new ArgumentOutOfRangeException(nameof(core), core, "A Padauk core is 13, 14 or 15."),
    };

    /// <summary>
    /// The words of <paramref name="target"/>'s core, its "pdk.core"; the PDK14's when it gives none (a target that does
    /// not inherit a Padauk architecture, as every easypdkprog target did before the PDK13 and PDK15).
    /// </summary>
    /// <exception cref="ChipSharpException">"pdk.core" is not 13, 14 or 15.</exception>
    public static PdkWords Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("pdk.core");
        if (text is null)
        {
            return Pdk14;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var core) && core is >= 13 and <= 15
            ? For(core)
            : throw new ChipSharpException($"Target '{target.Name}': its \"pdk.core\" is \"{text}\"; easypdkprog's " +
                "Padauk chips have the core 13, 14 or 15 (targets/arch/pdk13.json, pdk14.json, pdk15.json).");
    }
}
