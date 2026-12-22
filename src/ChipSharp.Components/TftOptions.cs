using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// What differs between the modules of one TFT chip (<see cref="St7796"/>, <see cref="Ili9488"/>), as their glass is wired:
/// <c>None</c> suits most, and an IPS panel is <see cref="Inverted"/>. Combined with <c>|</c>:
/// <c>TftOptions.Inverted | TftOptions.Mirrored</c>.
/// </summary>
/// <remarks>
/// How to see it on a module that no page describes: every colour the wrong way round, black for white, wants
/// <see cref="Inverted"/>; red for blue wants <see cref="RedFirst"/>; text as in a mirror wants <see cref="Mirrored"/>.
/// </remarks>
[Flags]
public enum TftOptions : byte
{
    /// <summary>A TN panel, blue before red: most of the 3.5- and 4.0-inch modules.</summary>
    None = 0,

    /// <summary>The panel shows each colour the other way round, which the chip undoes (INVON): the IPS panels.</summary>
    Inverted = 1,

    /// <summary>The panel's red comes before its blue (RGB; without this BGR).</summary>
    RedFirst = 2,

    /// <summary>The chip's columns run the other way across the glass.</summary>
    Mirrored = 4,
}

/// <summary>What <see cref="St7796"/> and <see cref="Ili9488"/> share beside <see cref="Tft"/>'s drawing: the size, the set-up's steps and the rotation.</summary>
internal static class LargeTft
{
    /// <summary>The panel's short side, across in rotations 0 and 2.</summary>
    public const int Short = 320;

    /// <summary>Its long side.</summary>
    public const int Long = 480;

    // the commands, the same in both chips (ILI9488 V100 section 5.2, ST7796S V1.0 section 9.2)
    private const byte SoftwareReset = 0x01;
    private const byte SleepOut = 0x11;
    private const byte InvertOff = 0x20;
    private const byte InvertOn = 0x21;
    private const byte DisplayOn = 0x29;
    private const byte MemoryAccess = 0x36;

    // MADCTL's bits
    private const byte MX = 0x40;
    private const byte Bgr = 0x08;

    /// <summary>
    /// What draws on a panel of 320x480 as <paramref name="rotation"/> turns it; one with no pins, which draws nothing, when
    /// there is no DC pin.
    /// </summary>
    public static Tft Drawing(int bus, int cs, int dc, int rotation) => (uint)dc >= 255 ? default
        : (rotation & 1) == 0 ? new Tft(bus, cs, dc, Short, Long) : new Tft(bus, cs, dc, Long, Short);

    /// <summary>A reset pin as the panels keep it, its number + 1 (0: none), made an output, high.</summary>
    public static byte ResetPin(int reset)
    {
        if ((uint)reset >= 255)
        {
            return 0;
        }

        Pin.Write(reset, true);
        Pin.Output(reset);
        return (byte)(reset + 1);
    }

    /// <summary>
    /// Resets the panel, sends its <paramref name="table"/> (each a command, the count of its values, the values), turns it
    /// and switches it on: 0.24 s.
    /// </summary>
    public static void Open(Tft tft, byte reset, ReadOnlySpan<byte> table, int rotation, TftOptions options)
    {
        if (tft.Width == 0)
        {
            return;                                                    // made with default, or with no DC
        }

        // a pulse of 10 us at least, or the command; after either 120 ms before SLPOUT when the panel was on (ILI9488 13.4
        // and 5.2.2; ST7796S 9.2.2)
        if (reset != 0)
        {
            Pin.Write(reset - 1, false);
            Timing.DelayMilliseconds(1);
            Pin.Write(reset - 1, true);
        }
        else
        {
            tft.Command(SoftwareReset, default);
        }

        Timing.DelayMilliseconds(120);
        for (var at = 0; at < table.Length; at += 2 + table[at + 1])
        {
            tft.Command(table[at], table.Slice(at + 2, table[at + 1]));
        }

        Span<byte> access = stackalloc byte[1];
        access[0] = MemoryAccessFor(rotation, options);
        tft.Command(MemoryAccess, access);
        tft.Command((options & TftOptions.Inverted) != 0 ? InvertOn : InvertOff, default);
        tft.Command(SleepOut, default);
        Timing.DelayMilliseconds(120);                                 // 5 ms do for the next command, 120 for the voltages
        tft.Command(DisplayOn, default);
    }

    /// <summary>
    /// MADCTL: the axes' directions of <see cref="Tft"/>'s ILI9341, whose modules' glass runs the same way, the columns the
    /// other way for a mirrored one, and the colours' order.
    /// </summary>
    public static byte MemoryAccessFor(int rotation, TftOptions options)
    {
        int access = Tft.MemoryAccessFor(TftPanel.Ili9341, rotation);
        access ^= (options & TftOptions.Mirrored) != 0 ? MX : 0;
        access ^= (options & TftOptions.RedFirst) != 0 ? Bgr : 0;
        return (byte)access;
    }
}
