using System.Runtime.CompilerServices;
namespace ChipSharp.Simulators.Xtensa;

/// <summary>
/// The instruction set of an Xtensa core configuration: which bytes are which instruction, and how many bytes it has.
/// The formats (Xtensa Instruction Set Architecture Reference Manual, chapter 3): op0, the low four bits of the first
/// byte, gives the length, 3 bytes (op0 0-7), 2 (8-13, the Code Density Option's narrow forms) or, on the ESP32-S3, 4
/// (14 and 15, the 32-bit format of its PIE vector instructions; on the ESP32 they are not instructions); then the
/// first of the configuration's patterns (<see cref="XtensaIsa"/>'s tables) the instruction matches is its operation.
/// The special and user registers RSR, WSR, XSR, RUR and WUR may name are the configuration's; another number is an
/// illegal instruction.
/// </summary>
public sealed partial class XtensaIsa
{
    private readonly Pattern[][] _wide = new Pattern[4096][];
    private readonly Pattern[][] _narrow = new Pattern[16][];
    private readonly bool[] _readable = new bool[256], _writable = new bool[256], _exchangeable = new bool[256];
    private readonly bool[] _userReadable = new bool[256], _userWritable = new bool[256];

    private XtensaIsa(string name, Pattern[] wide, Pattern[] narrowA, Pattern[] narrowB, bool fourByteFormat,
        byte[] rsr, byte[] wsr, byte[] xsr, byte[] rur, byte[] wur)
    {
        Name = name;
        FourByteFormat = fourByteFormat;
        Patterns = [.. wide.Select(p => (p.Mask, p.Match, p.Op, 3)), .. narrowA.Select(p => (p.Mask, p.Match, p.Op, 2)),
            .. narrowB.Select(p => (p.Mask, p.Match, p.Op, 2))];
        // the 24-bit patterns by op0, op1 and op2 (bits 0-3, 16-19, 20-23), each in the tables' order
        for (var key = 0; key < 4096; key++)
        {
            var word = (uint)(key & 0xF) | ((uint)(key >> 4) << 16);
            _wide[key] = [.. wide.Where(p => (p.Mask & 0xFF000F) == 0 || (word & p.Mask & 0xFF000F) == (p.Match & 0xFF000F))];
        }

        for (var op0 = 8; op0 < 14; op0++)
        {
            _narrow[op0] = [.. (op0 < 12 ? narrowA : narrowB).Where(p => (p.Match & 0xF) == op0)];
        }

        foreach (var (set, numbers) in new[] { (_readable, rsr), (_writable, wsr), (_exchangeable, xsr), (_userReadable, rur),
            (_userWritable, wur) })
        {
            foreach (var number in numbers)
            {
                set[number] = true;
            }
        }
    }

    private static readonly Lazy<XtensaIsa> Esp32Isa = new(() => new("esp32", Esp32Wide, Esp32NarrowA, Esp32NarrowB, false,
        Esp32Rsr, Esp32Wsr, Esp32Xsr, Esp32Rur, Esp32Wur));

    private static readonly Lazy<XtensaIsa> Esp32s3Isa = new(() => new("esp32s3", Esp32s3Wide, Esp32s3NarrowA, Esp32s3NarrowB,
        true, Esp32s3Rsr, Esp32s3Wsr, Esp32s3Xsr, Esp32s3Rur, Esp32s3Wur));

    /// <summary>The ESP32's cores (Xtensa LX6, Tensilica's "esp32" configuration).</summary>
    public static XtensaIsa Esp32 => Esp32Isa.Value;

    /// <summary>The ESP32-S3's cores (Xtensa LX7, the "esp32s3" configuration): the ESP32's ISA, SALT and SALTU, the PIE.</summary>
    public static XtensaIsa Esp32s3 => Esp32s3Isa.Value;

    /// <summary>The configuration's name, as clang's -mcpu takes it.</summary>
    public string Name { get; }

    /// <summary>
    /// Every pattern of the configuration, in decode order: the bits an opcode fixes (Mask) and their values (Match), its
    /// operation and its length (3, or 2 for the narrow forms).
    /// </summary>
    public IReadOnlyList<(uint Mask, uint Match, XtensaOp Op, int Length)> Patterns { get; }

    /// <summary>Whether op0 14 and 15 start 4-byte instructions (the ESP32-S3's PIE), rather than none.</summary>
    public bool FourByteFormat { get; }

    /// <summary>The length in bytes of the instruction whose first byte is <paramref name="first"/>: 2, 3 or 4; 0 for none.</summary>
    public int Length(uint first) => (first & 0xF) switch
    {
        < 8 => 3,
        < 14 => 2,
        _ => FourByteFormat ? 4 : 0,
    };

    /// <summary>
    /// The operation of the instruction in the low bytes of <paramref name="word"/> (little-endian, as fetched), and its
    /// <paramref name="length"/> (0 when op0 starts none); <see cref="XtensaOp.Illegal"/> for an encoding the core does
    /// not have, and for every 4-byte instruction (the simulator does not model the PIE).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public XtensaOp Decode(uint word, out int length)
    {
        var op0 = word & 0xF;
        if (op0 < 8)
        {
            length = 3;
            var wide = word & 0xFF_FFFF;
            foreach (var pattern in _wide[(int)(op0 | ((wide >> 12) & 0xFF0))])
            {
                if ((wide & pattern.Mask) == pattern.Match)
                {
                    return pattern.Op;
                }
            }

            return XtensaOp.Illegal;
        }

        if (op0 < 14)
        {
            length = 2;
            var narrow = word & 0xFFFF;
            foreach (var pattern in _narrow[op0])
            {
                if ((narrow & pattern.Mask) == pattern.Match)
                {
                    return pattern.Op;
                }
            }

            return XtensaOp.Illegal;
        }

        length = FourByteFormat ? 4 : 0;
        return XtensaOp.Illegal;
    }

    /// <summary>Whether RSR may read special register <paramref name="number"/>.</summary>
    public bool CanRead(int number) => _readable[number & 0xFF];

    /// <summary>Whether WSR may write special register <paramref name="number"/>.</summary>
    public bool CanWrite(int number) => _writable[number & 0xFF];

    /// <summary>Whether XSR may exchange special register <paramref name="number"/>.</summary>
    public bool CanExchange(int number) => _exchangeable[number & 0xFF];

    /// <summary>Whether RUR may read user register <paramref name="number"/>.</summary>
    public bool CanReadUser(int number) => _userReadable[number & 0xFF];

    /// <summary>Whether WUR may write user register <paramref name="number"/>.</summary>
    public bool CanWriteUser(int number) => _userWritable[number & 0xFF];

    public override string ToString() => Name;

    /// <summary>The bits an opcode fixes (<paramref name="Mask"/>) and their values (<paramref name="Match"/>).</summary>
    private readonly record struct Pattern(uint Mask, uint Match, XtensaOp Op);
}
