namespace ChipSharp.Components;

/// <summary>
/// The scan behind <see cref="SevenSegmentDigits"/> and <see cref="LedMatrix"/>: LEDs wired as a grid, up to 8 lines that
/// every group shares (a display's segments A to DP, a matrix's columns) and a select line for each group (a digit's
/// common pin, a matrix's row), 1 to 8 groups, lit one group at a time. Each <see cref="Refresh{TPins}"/> turns the lit
/// group off, puts the next group's bits on the shared lines and turns that group on; called often enough, every group
/// seems lit at once.
/// </summary>
/// <remarks>
/// <para>
/// The levels: with a common cathode (a 7-segment display's COM, the 1088AS's rows) a line lights its LED when high and
/// a group is on when its select is low; with a common anode (the 1088BS's rows) the other way round; a transistor on
/// each select (an NPN under a cathode, a PNP over an anode) turns the select's level round once more.
/// </para>
/// <para>
/// The pins are kept as numbers + 1, a byte each, and the groups' bits a byte a group, each eight in two uints (0 to 3
/// in the low one, the first in bits 0 to 7; 4 to 7 in the high one): the struct is 27 bytes on a chip, and a byte of
/// them is found with shifts by a constant of 32-bit values (whole bytes: moves on the 8-bit chips, where a shift by
/// 8 × n is a loop and 64-bit values take twice the registers there).
/// </para>
/// <para>
/// Construction touches no pin: the first <see cref="Refresh{TPins}"/> writes every line and select to its off level
/// and only then makes it an output, so no LED lights for a moment. Through two 74HC595s in a chain
/// (<see cref="Shifted"/>, <see cref="Refresh(ref Hc595)"/>) there are no pins: each refresh sends two bytes, the lines'
/// to the chip nearest the board (Q0 line 0 to Q7 line 7), the selects' to the next (Q0 group 0 to Q7 group 7), and
/// latches them together.
/// </para>
/// </remarks>
internal struct LedScan
{
    /// <summary>The groups, at most (and the shared lines).</summary>
    public const int MaxCount = 8;

    private const byte LinesHigh = 1;          // a line lights its LED at a high level
    private const byte SelectHigh = 2;         // a group is on while its select is high
    private const byte Idle = 0xFF;            // _lit before the first refresh: the pins not set up yet

    private readonly uint _lines, _lines4;     // the shared lines' pins + 1, lines 0 to 3 and 4 to 7; 0 is no pin
    private readonly uint _selects, _selects4; // the selects' pins + 1, groups 0 to 3 and 4 to 7
    private uint _frame, _frame4;              // each group's lines (bit 0 for line 0), groups 0 to 3 and 4 to 7
    private readonly byte _count;              // the groups, 0 (default: none) to 8
    private readonly byte _levels;             // LinesHigh, SelectHigh
    private byte _lit;                         // the group lit now; Idle before the first refresh

    /// <summary>
    /// The grid with its shared lines on <paramref name="lines"/> (line 0 first, at most 8; -1 for one not wired) and a
    /// select for each group on <paramref name="selects"/> (group 0 first, at most 8). Touches no pin.
    /// </summary>
    public LedScan(ReadOnlySpan<int> lines, ReadOnlySpan<int> selects, bool commonAnode, bool transistors)
    {
        var count = selects.Length < MaxCount ? selects.Length : MaxCount;
        Packed(lines, lines.Length < MaxCount ? lines.Length : MaxCount, out _lines, out _lines4);
        Packed(selects, count, out _selects, out _selects4);
        _frame = _frame4 = 0;
        _count = (byte)count;
        _levels = Levels(commonAnode, transistors);
        _lit = Idle;
    }

    /// <summary>
    /// The grid with its 8 shared lines on the pins <paramref name="firstLine"/> to <paramref name="firstLine"/> + 7 and
    /// the selects of <paramref name="count"/> groups (1 to 8) on <paramref name="firstSelect"/> onwards. Touches no pin.
    /// </summary>
    public LedScan(int firstLine, int firstSelect, int count, bool commonAnode, bool transistors)
    {
        var groups = count < 0 ? 0 : count > MaxCount ? MaxCount : count;
        Run(firstLine, MaxCount, out _lines, out _lines4);
        Run(firstSelect, groups, out _selects, out _selects4);
        _frame = _frame4 = 0;
        _count = (byte)groups;
        _levels = Levels(commonAnode, transistors);
        _lit = Idle;
    }

    private LedScan(int count, bool commonAnode, bool transistors)
    {
        _lines = _lines4 = _selects = _selects4 = _frame = _frame4 = 0;
        _count = (byte)(count < 0 ? 0 : count > MaxCount ? MaxCount : count);
        _levels = Levels(commonAnode, transistors);
        _lit = Idle;
    }

    /// <summary><paramref name="count"/> groups (1 to 8) through two 74HC595s in a chain, with no pins of its own.</summary>
    public static LedScan Shifted(int count, bool commonAnode, bool transistors) => new(count, commonAnode, transistors);

    /// <summary>The groups: 0 for one made with <c>default</c>.</summary>
    public readonly int Count => _count;

    /// <summary>The group lit now: -1 before the first refresh.</summary>
    public readonly int Lit => _lit == Idle ? -1 : _lit;

    /// <summary>The bits of <paramref name="group"/> (bit 0 for line 0); 0 for a group outside the grid.</summary>
    public readonly byte Shown(int group) => (uint)group < _count ? Byte(_frame, _frame4, group) : (byte)0;

    /// <summary>Gives <paramref name="group"/> the bits <paramref name="bits"/> (bit 0 for line 0); nothing for a group outside the grid.</summary>
    public void Show(int group, int bits)
    {
        if ((uint)group >= _count)
        {
            return;
        }

        // the byte's place in its uint: shifts by a constant
        var mask = 0xFFu;
        var value = (uint)(byte)bits;
        if ((group & 2) != 0)
        {
            mask <<= 16;
            value <<= 16;
        }

        if ((group & 1) != 0)
        {
            mask <<= 8;
            value <<= 8;
        }

        if ((group & 4) != 0)
        {
            _frame4 = (_frame4 & ~mask) | value;
        }
        else
        {
            _frame = (_frame & ~mask) | value;
        }
    }

    /// <summary>Gives each group its byte of <paramref name="groups"/>, group 0 the first; 0 to those it is too short for.</summary>
    public void Show(ReadOnlySpan<byte> groups)
    {
        Packed(groups, groups.Length < _count ? groups.Length : _count, out _frame, out _frame4);
    }

    /// <summary>Every group's bits 0: dark from the next refresh on.</summary>
    public void Clear() => _frame = _frame4 = 0;

    /// <summary>
    /// The next group on, through <paramref name="pins"/>: the group lit now off, the next one's bits on the shared lines,
    /// that group on. The first refresh sets every pin up first (its off level, then an output) and lights group 0.
    /// Nothing for one made with <c>default</c>.
    /// </summary>
    public void Refresh<TPins>(ref TPins pins) where TPins : struct, IPins
    {
        if (_count == 0)
        {
            return;
        }

        var linesHigh = (_levels & LinesHigh) != 0;
        var selectHigh = (_levels & SelectHigh) != 0;
        var next = 0;
        if (_lit == Idle)
        {
            Start(ref pins, linesHigh, selectHigh);
        }
        else
        {
            Write(ref pins, Byte(_selects, _selects4, _lit), !selectHigh);
            next = _lit + 1 == _count ? 0 : _lit + 1;
        }

        // the shared lines while every group is off, so no LED shows the last group's bits for a moment; a 1 above the
        // 8 bits ends the loop (a loop the compiler cannot count, which it keeps a loop instead of 8 copies)
        var bits = Byte(_frame, _frame4, next) | 0x100u;
        uint lines = _lines, later = _lines4;
        for (; bits != 1; bits >>= 1)
        {
            Write(ref pins, (byte)lines, ((bits & 1) != 0) == linesHigh);
            lines = (lines >> 8) | (later << 24);
            later >>= 8;
        }

        Write(ref pins, Byte(_selects, _selects4, next), selectHigh);
        _lit = (byte)next;
    }

    /// <summary>
    /// The next group on, through two 74HC595s in a chain: the next group's bits to the chip nearest the board, its
    /// select to the next chip (the others off), latched together.
    /// </summary>
    public void Refresh(ref Hc595 chain)
    {
        if (_count == 0)
        {
            return;
        }

        var next = _lit == Idle || _lit + 1 >= _count ? 0 : _lit + 1;
        var bytes = Chain(next);
        chain.Write(stackalloc byte[] { (byte)bytes, (byte)(bytes >> 8) });
        _lit = (byte)next;
    }

    /// <summary>
    /// The two bytes a 74HC595 chain is sent to light <paramref name="group"/>, at the wiring's levels: the group's bits
    /// in bits 0 to 7 (for the chip nearest the board), its select in bits 8 to 15, the other selects off.
    /// </summary>
    internal readonly int Chain(int group)
    {
        var lines = (uint)Byte(_frame, _frame4, group);
        var select = (uint)Byte(0x0804_0201, 0x8040_2010, group);      // 1 << group, by the same shifts
        return (byte)((_levels & LinesHigh) != 0 ? lines : ~lines)
            | ((byte)((_levels & SelectHigh) != 0 ? select : ~select) << 8);
    }

    /// <summary>Every shared line and select at its off level, then an output: nothing lights while they become outputs.</summary>
    private readonly void Start<TPins>(ref TPins pins, bool linesHigh, bool selectHigh) where TPins : struct, IPins
    {
        Outputs(ref pins, _lines, _lines4, !linesHigh);
        Outputs(ref pins, _selects, _selects4, !selectHigh);
    }

    /// <summary>
    /// Each pin kept in <paramref name="low"/> and <paramref name="high"/> (numbers + 1, a byte each) at
    /// <paramref name="level"/>, then an output; until no pin is left (a loop the compiler cannot count).
    /// </summary>
    private static void Outputs<TPins>(ref TPins pins, uint low, uint high, bool level) where TPins : struct, IPins
    {
        while ((low | high) != 0)
        {
            var stored = (byte)low;
            if (stored != 0)
            {
                pins.Write(stored - 1, level);
                pins.Output(stored - 1);
            }

            low = (low >> 8) | (high << 24);
            high >>= 8;
        }
    }

    /// <summary>Writes <paramref name="high"/> to the pin kept as <paramref name="stored"/> (its number + 1); nothing for 0, no pin.</summary>
    private static void Write<TPins>(ref TPins pins, byte stored, bool high) where TPins : struct, IPins
    {
        if (stored != 0)
        {
            pins.Write(stored - 1, high);
        }
    }

    private static byte Levels(bool commonAnode, bool transistors) =>
        (byte)((commonAnode ? 0 : LinesHigh) | (commonAnode != transistors ? SelectHigh : 0));

    /// <summary>
    /// Byte <paramref name="index"/> (0 to 7) of the eight kept in <paramref name="low"/> (0 to 3) and
    /// <paramref name="high"/> (4 to 7): shifts by a constant, where one by 8 × index is a loop on the 8-bit chips.
    /// </summary>
    private static byte Byte(uint low, uint high, int index)
    {
        var half = (index & 4) != 0 ? high : low;
        if ((index & 2) != 0)
        {
            half >>= 16;
        }

        if ((index & 1) != 0)
        {
            half >>= 8;
        }

        return (byte)half;
    }

    /// <summary>The first <paramref name="count"/> pins of <paramref name="pins"/> as numbers + 1, a byte each, the first in bits 0 to 7 of <paramref name="low"/>.</summary>
    private static void Packed(ReadOnlySpan<int> pins, int count, out uint low, out uint high)
    {
        low = high = 0;
        for (var i = MaxCount - 1; i >= 0; i--)
        {
            // the last pin first, each one before it shifted in below it
            high = (high << 8) | (low >> 24);
            low = (low << 8) | (i < count ? Stored(pins[i]) : 0u);
        }
    }

    /// <summary>The first <paramref name="count"/> bytes of <paramref name="bytes"/>, kept as <see cref="Packed(ReadOnlySpan{int}, int, out uint, out uint)"/> keeps pins.</summary>
    private static void Packed(ReadOnlySpan<byte> bytes, int count, out uint low, out uint high)
    {
        low = high = 0;
        for (var i = MaxCount - 1; i >= 0; i--)
        {
            high = (high << 8) | (low >> 24);
            low = (low << 8) | (i < count ? bytes[i] : 0u);
        }
    }

    /// <summary>The pins <paramref name="first"/> to <paramref name="first"/> + <paramref name="count"/> - 1, kept as <see cref="Packed(ReadOnlySpan{int}, int, out uint, out uint)"/> keeps them.</summary>
    private static void Run(int first, int count, out uint low, out uint high)
    {
        low = high = 0;
        for (var i = MaxCount - 1; i >= 0; i--)
        {
            high = (high << 8) | (low >> 24);
            low = (low << 8) | (i < count ? Stored(first + i) : 0u);
        }
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static uint Stored(int pin) => (uint)pin < 255 ? (uint)(pin + 1) : 0u;
}
