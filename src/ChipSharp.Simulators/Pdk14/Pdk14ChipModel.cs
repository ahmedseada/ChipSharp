using System.Globalization;

namespace ChipSharp.Simulators.Pdk14;

/// <summary>
/// What a Padauk PDK14 chip is to <see cref="Pdk14Chip"/>: its memories, its oscillators, its factory's trim words, its
/// ports and the addresses of the I/O registers it has, by the names of its target file (targets/chip/&lt;chip&gt;.json's
/// "ioRegisters"), and its interrupt bits ("interruptSources"). Every PDK14 chip has the same core, the same register
/// layouts and the same peripherals but TM3 and the code options (ROP); what differs is here. One model a chip, in
/// Models (e.g. <see cref="Pdk14Models.Pfs154"/>), which SimulatorTargetTests holds to the chip's target file.
/// </summary>
public sealed record Pdk14ChipModel
{
    /// <summary>The chip's name, as chipsim prints it (e.g. "PFS154"); in lower case, its target file's and chipsim's.</summary>
    public required string Name { get; init; }

    /// <summary>Program memory, in words: 2048, 1536 or 1280. The PC still counts 11 bits; a word past these is blank.</summary>
    public required int RomWords { get; init; }

    /// <summary>RAM, in bytes.</summary>
    public required int RamBytes { get; init; }

    /// <summary>Ticks of an ILRC clock (16 MHz / this): 291 for 55 kHz.</summary>
    public required int TicksPerIlrc { get; init; }

    /// <summary>CLKMD after reset: 0xF6 on every PDK14 chip (the ILRC the system clock, IHRC and ILRC on, the watchdog on).</summary>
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

    /// <summary>Port A's pins (bit n for PAn): PA0 and PA3-PA7 on every PDK14 chip's 16-pin package.</summary>
    public byte PortAPins { get; init; } = 0xF9;

    /// <summary>Port A's push-pull outputs: all but PA5 (open drain) on most chips; all on the PFS172 and PFS122.</summary>
    public byte PortAPushPull { get; init; } = 0xDF;

    /// <summary>Port B's pins: PB0-PB7.</summary>
    public byte PortBPins { get; init; } = 0xFF;

    /// <summary>Port B's push-pull outputs: all on most chips; all but PB0 (open drain) on the PMS171B.</summary>
    public byte PortBPushPull { get; init; } = 0xFF;

    /// <summary>Port B's pins with a pull-high (PBPH): all on most chips; all but PB0 on the PMS171B (PBPH bit 0 reserved).</summary>
    public byte PortBPullHigh { get; init; } = 0xFF;

    /// <summary>
    /// The I/O registers the simulator models, by the names of the chip's target file: flag, sp, clkmd, inten, intrq,
    /// t16m, misc, tm2b, integs, padier, pbdier, pa, pac, paph, pb, pbc, pbph, tm2s, tm2c, tm2ct; tm3c, tm3ct, tm3s and
    /// tm3b on a chip with TM3; rop on a chip with the code options. FLAG (0x00) and SP (0x02) are the core's.
    /// </summary>
    public required IReadOnlyDictionary<string, int> IoRegisters { get; init; }

    /// <summary>The interrupt requests the simulator raises, as INTRQ / INTEN bit numbers, by the target file's names.</summary>
    public required IReadOnlyDictionary<string, int> InterruptBits { get; init; }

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

/// <summary>The PDK14 chips chipsim has, one file each in Models.</summary>
public static partial class Pdk14Models
{
}
