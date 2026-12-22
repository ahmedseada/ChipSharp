using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// The ams AS5600 magnetic angle sensor, at I2C address 0x36, as its datasheet (v1-06, 2018-Jun-20) describes it, figure
/// 21, and tools/rp2040-sim/devices/as5600.mjs models it: ZMCO (0x00); ZPOS (0x01-0x02), MPOS (0x03-0x04), MANG
/// (0x05-0x06) and CONF (0x07-0x08), which the program writes and which are lost at power-off; STATUS (0x0B: MD bit 5, a
/// magnet detected; ML bit 4, too weak; MH bit 3, too strong); RAW ANGLE (0x0C-0x0D); ANGLE (0x0E-0x0F); AGC (0x1A);
/// MAGNITUDE (0x1B-0x1C). Each 12-bit value has its bits 11:8 in the low four bits of its first register. The address
/// pointer goes up a byte each byte, but a read of RAW ANGLE, ANGLE or MAGNITUDE begun at its high byte goes back to it
/// after the low byte, so a read again reads the same pair ("Automatic Increment of the Address Pointer"). The other
/// registers read-only; BURN (0xFF) is not carried out: a write to it is printed (AS5600 0x36 BURN 80 written), so that a
/// test sees one.
/// <para>
/// The magnet is still, at the raw angle the option gives (as5600@1024, a quarter turn; 0 when none is given), or missing
/// (as5600@none), too weak (as5600@weak) or too strong (as5600@strong), which STATUS, AGC and MAGNITUDE follow: AGC in the
/// middle of its 0-255 range (5 V) for a magnet that is right and at an end for one that is not, MAGNITUDE 2000, 300 or
/// 3900 (these numbers are the model's: the datasheet gives none). ANGLE is RAW ANGLE from ZPOS on; with MPOS (or MANG)
/// set too, scaled to 4096 over the range from ZPOS, as "Angle Programming" says the output is, capped at 4095 past it
/// (the datasheet's ZPOS/MPOS/MANG section reads otherwise of the resolution, and says nothing of past the range: a test
/// should lean on the start position alone). Bits 7:4 of ZPOS's and MPOS's first registers, blank in figure 21, hold 0101
/// here, as note 1 says a chip's blank fields may hold factory settings, so that a write that does not keep them shows.
/// </para>
/// </summary>
public sealed partial class As5600 : RegisterDevice
{
    private const int Zpos = 0x01, Mpos = 0x03, Mang = 0x05, Status = 0x0B, RawAngle = 0x0C, Angle = 0x0E, Agc = 0x1A;
    private const int Magnitude = 0x1B, Burn = 0xFF, WritableLast = 0x08; // ZPOS to CONF: 0x01 to 0x08
    private const int Factory = 0x50; // bits 7:4 of ZPOS's and MPOS's first registers

    private static readonly Dictionary<string, (int Status, int Agc, int Magnitude)> Magnets = new(StringComparer.Ordinal)
    {
        ["good"] = (0x20, 128, 2000),
        ["none"] = (0x00, 255, 0),
        ["weak"] = (0x30, 255, 300),
        ["strong"] = (0x28, 0, 3900),
    };

    private readonly int _address;
    private readonly Action<string> _log;
    private readonly (int Status, int Agc, int Magnitude) _magnet;
    private readonly int _raw;
    private int? _pair; // the special pair a read began at, whose high byte the pointer goes back to

    public As5600(int address, Action<string> log, string? at)
        : base("AS5600")
    {
        _address = address;
        _log = log;
        var (magnet, raw) = at is null ? ("good", 0) : ParseMagnet(at) ?? throw new ArgumentException($"'{at}' is no magnet.", nameof(at));
        _magnet = Magnets[magnet];
        _raw = magnet == "good" ? raw : 0;
        Registers[Zpos] = Factory;
        Registers[Mpos] = Factory;
    }

    /// <summary>
    /// What follows '@' in --i2c 0:0x36=as5600@&lt;this&gt;: a raw angle from 0 to 4095, or none, weak or strong; null when it
    /// is none of them.
    /// </summary>
    public static (string Magnet, int Raw)? ParseMagnet(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text is "none" or "weak" or "strong")
        {
            return (text, 0);
        }

        // the digits' value: Number(text) <= 4095 in as5600.mjs (no more than four digits after any leading zeros)
        return DigitsPattern().IsMatch(text) && text.TrimStart('0').Length <= 4 &&
            int.Parse(text, CultureInfo.InvariantCulture) is var raw && raw <= 4095
            ? ("good", raw)
            : null;
    }

    public override bool Start(bool read)
    {
        base.Start(read);
        _pair = read && Pointer is RawAngle or Angle or Magnitude ? Pointer : null;
        return true;
    }

    public override bool Write(byte value)
    {
        if (!Chosen)
        {
            return base.Write(value);
        }

        var register = Pointer;
        if (register == Burn)
        {
            _log($"AS5600 0x{_address:x} BURN {value:x2} written");
        }

        if (register is >= Zpos and <= WritableLast)
        {
            return base.Write(value);
        }

        // a read-only register keeps what it has; the pointer goes on
        Pointer = (Pointer + 1) & 0xFF;
        return true;
    }

    public override byte Read()
    {
        var at = Pointer;
        var value = Value(at);
        Pointer = _pair is { } pair && at == pair + 1 ? pair : (at + 1) & 0xFF;
        return value;
    }

    protected override byte Value(int register) => register switch
    {
        Status => (byte)_magnet.Status,
        RawAngle or RawAngle + 1 => ByteOf(_raw, register - RawAngle),
        Angle or Angle + 1 => ByteOf(AngleNow(), register - Angle),
        Agc => (byte)_magnet.Agc,
        Magnitude or Magnitude + 1 => ByteOf(_magnet.Magnitude, register - Magnitude),
        _ => register <= WritableLast ? Registers[register] : (byte)0,
    };

    // The first (bits 11:8) or second (7:0) register of a 12-bit value.
    private static byte ByteOf(int value, int second) => (byte)(second != 0 ? value & 0xFF : (value >> 8) & 0x0F);

    // ANGLE: RAW ANGLE from ZPOS on, scaled to the range from ZPOS to MPOS (or MANG) when one is set
    private int AngleNow()
    {
        var zero = Twelve(Zpos);
        var max = Twelve(Mpos);
        var range = max != 0 ? (max - zero) & 0xFFF : Twelve(Mang);
        var offset = (_raw - zero) & 0xFFF;
        return range == 0 ? offset : Math.Min(4095, offset * 4096 / range);
    }

    private int Twelve(int register) => ((Registers[register] & 0x0F) << 8) | Registers[register + 1];

    [GeneratedRegex(@"^\d+\z")]
    private static partial Regex DigitsPattern();
}
