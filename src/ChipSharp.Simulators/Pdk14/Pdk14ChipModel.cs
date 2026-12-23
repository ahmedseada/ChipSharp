using System.Globalization;
using ChipSharp.Isa.Padauk;

namespace ChipSharp.Simulators.Pdk14;

/// <summary>
/// What a Padauk chip is to <see cref="Pdk14Chip"/>: its core (<see cref="PdkCore"/>: PDK14 unless it says PDK13 or
/// PDK15), its memories, its oscillators, its factory's trim words, its ports and the addresses of the I/O registers it
/// has, by the names of its target file (targets/chip/&lt;chip&gt;.json's "ioRegisters"), its interrupt bits
/// ("interruptSources"), and the pins its timers drive. Every Padauk chip here has the same register layouts and the same
/// peripherals but port B, TM3 and the code options (ROP); what differs is here. One model a chip, in Models (e.g.
/// <see cref="Pdk14Models.Pfs154"/>), which SimulatorTargetTests holds to the chip's target file. The names keep "Pdk14"
/// (the family's first core): the class serves the PDK13 and PDK15 chips too.
/// </summary>
public sealed record Pdk14ChipModel
{
    /// <summary>The pins TM2's output codes (TM2C bits 2-3) select on most chips: none, PB2, PA3, PB4.</summary>
    public static readonly IReadOnlyList<string?> PortBTm2Outputs = [null, "PB2", "PA3", "PB4"];

    /// <summary>The pins TM3's output codes (TM3C bits 2-3) select: none, PB5, PB6, PB7.</summary>
    public static readonly IReadOnlyList<string?> PortBTm3Outputs = [null, "PB5", "PB6", "PB7"];

    /// <summary>The chip's name, as chipsim prints it (e.g. "PFS154"); in lower case, its target file's and chipsim's.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The core: <see cref="PdkCore.Pdk14"/> (the default), <see cref="PdkCore.Pdk13"/> or <see cref="PdkCore.Pdk15"/>, as the
    /// chip's target says (its arch file, "pdk.core").
    /// </summary>
    public PdkCore Core { get; init; } = PdkCore.Pdk14;

    /// <summary>
    /// Program memory, in words: 2048, 1536 or 1280 on the PDK14 chips, 1024 on the PMS150C, 3072 on the PFS173. The PC
    /// still counts the core's bits (<see cref="PdkCore.ProgramWords"/>); a word past these is blank.
    /// </summary>
    public required int RomWords { get; init; }

    /// <summary>RAM, in bytes (at most the core's <see cref="PdkCore.RamBytes"/>).</summary>
    public required int RamBytes { get; init; }

    /// <summary>Ticks of an ILRC clock (16 MHz / this): 291 for 55 kHz.</summary>
    public required int TicksPerIlrc { get; init; }

    /// <summary>CLKMD after reset: 0xF6 on every Padauk chip here (the ILRC the system clock, IHRC and ILRC on, the watchdog on).</summary>
    public byte ClkmdAtReset { get; init; } = 0xF6;

    /// <summary>
    /// The word address of the factory's IHRC trim, a <c>ret k</c> a program calls to read it (the flash chips'), or null
    /// when the chip has none (the OTP chips).
    /// </summary>
    public int? IhrcTrimWord { get; init; }

    /// <summary>The word address of the factory's bandgap trim (a <c>ret k</c>), or null.</summary>
    public int? BandgapTrimWord { get; init; }

    /// <summary>The value the factory's trim words return: any will do, the simulated IHRC being exactly 16 MHz.</summary>
    public byte FactoryTrim { get; init; } = 0x80;

    /// <summary>Port A's pins (bit n for PAn): PA0 and PA3-PA7 on every Padauk chip's package here.</summary>
    public byte PortAPins { get; init; } = 0xF9;

    /// <summary>Port A's push-pull outputs: all but PA5 (open drain) on most chips; all on the PFS172 and PFS122.</summary>
    public byte PortAPushPull { get; init; } = 0xDF;

    /// <summary>Port B's pins: PB0-PB7; 0 on a chip with no port B (the PMS150C), which then has no PB registers.</summary>
    public byte PortBPins { get; init; } = 0xFF;

    /// <summary>Port B's push-pull outputs: all on most chips; all but PB0 (open drain) on the PMS171B.</summary>
    public byte PortBPushPull { get; init; } = 0xFF;

    /// <summary>Port B's pins with a pull-high (PBPH): all on most chips; all but PB0 on the PMS171B (PBPH bit 0 reserved).</summary>
    public byte PortBPullHigh { get; init; } = 0xFF;

    /// <summary>
    /// The pin each of TM2's output codes (TM2C bits 2-3: 0-3) drives, by name, null for none: none, PB2, PA3, PB4 on
    /// most chips (<see cref="PortBTm2Outputs"/>); none, none (reserved), PA3, PA4 on the PMS150C.
    /// </summary>
    public IReadOnlyList<string?> Tm2Outputs { get; init; } = PortBTm2Outputs;

    /// <summary>The pin each of TM3's output codes drives, on a chip with TM3: none, PB5, PB6, PB7 (<see cref="PortBTm3Outputs"/>).</summary>
    public IReadOnlyList<string?> Tm3Outputs { get; init; } = PortBTm3Outputs;

    /// <summary>
    /// The I/O registers the simulator models, by the names of the chip's target file: flag, sp, clkmd, inten, intrq,
    /// t16m, misc, tm2b, integs, padier, pa, pac, paph, tm2s, tm2c, tm2ct; pbdier, pb, pbc and pbph on a chip with port
    /// B; tm3c, tm3ct, tm3s and tm3b on a chip with TM3; rop on a chip with the code options. FLAG (0x00) and SP (0x02)
    /// are the core's. Every address is in the core's I/O space (<see cref="PdkCore.IoSpace"/>).
    /// </summary>
    public required IReadOnlyDictionary<string, int> IoRegisters { get; init; }

    /// <summary>The interrupt requests the simulator raises, as INTRQ / INTEN bit numbers, by the target file's names.</summary>
    public required IReadOnlyDictionary<string, int> InterruptBits { get; init; }

    /// <summary>
    /// Instructions of the core the chip does not have, or may not have, each with why: one the program runs stops the
    /// run as a failure with that reason, so that a program that relies on it cannot pass unseen. Empty on most chips.
    /// </summary>
    public IReadOnlyDictionary<PdkOp, string> Unsupported { get; init; } = new Dictionary<PdkOp, string>();

    /// <summary>Whether the chip has port B (its pins in <see cref="PortBPins"/>, its registers in <see cref="IoRegisters"/>).</summary>
    public bool HasPortB => PortBPins != 0;

    /// <summary>Whether the chip has TM3 (its registers in <see cref="IoRegisters"/>).</summary>
    public bool HasTm3 => IoRegisters.ContainsKey("tm3c");

    /// <summary>The address of ROP, the code options, or null when the chip has none.</summary>
    public int? Rop => IoRegisters.TryGetValue("rop", out var address) ? address : null;

    /// <summary>The address of the I/O register <paramref name="name"/>, which the chip must have.</summary>
    public int Register(string name) => IoRegisters.TryGetValue(name, out var address)
        ? address
        : throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
            $"The {Name}'s model has no I/O register '{name}'."));

    /// <summary>The mask of the interrupt request <paramref name="name"/> in INTRQ and INTEN, 0 when the chip has none.</summary>
    public byte Request(string name) => InterruptBits.TryGetValue(name, out var bit) ? (byte)(1 << bit) : (byte)0;
}

/// <summary>The Padauk chips chipsim has (PDK13, PDK14 and PDK15), one file each in Models.</summary>
public static partial class Pdk14Models
{
}
