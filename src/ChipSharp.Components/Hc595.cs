using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A 74HC595 shift register: eight outputs (Q0 to Q7) from three wires, its serial data (SER, DS), its shift clock
/// (SRCLK, SHCP) and its latch (RCLK, STCP); several in a chain, each one's QH' (Q7S) to the next one's SER, still take
/// three. Over an SPI bus the program has opened (TX to SER, SCK to SRCLK, a pin of the program's to RCLK), or on any
/// three pins, bit by bit, where there is no SPI:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 8_000_000, mode: 0);
/// var leds = new Hc595(bus: 0, latch: 17);          // Q0 to Q7 low until written
/// leds.Write(129);                                   // Q7 and Q0 high (128 + 1: bit n is Qn), the others low
/// leds.Write(3, true);                               // Q3 high too: 137
/// var slow = Hc595.Pins(data: 2, clock: 3, latch: 4, count: 2);   // two in a chain, no SPI
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it drives it, as Texas Instruments' datasheet (SN74HC595, SCLS041, the function table) has it: each rising edge
/// of SRCLK moves SER into the shift register's first stage and every stage one further on (QH' gives the last one to
/// the next chip); a rising edge of RCLK copies the shift register to the outputs, so they change at once and only
/// then. A byte goes most significant bit first, so its bit 7 ends at Q7 and its bit 0 at Q0, the byte
/// <see cref="SevenSegment.Pattern(int)"/> gives when Q0 to Q7 drive a display's A to DP; then the latch pin goes
/// high and low again. Over SPI that is mode 0 (or 3: the 74HC595 reads SER on SRCLK's rising edge) at up to 8 to
/// 10 MHz at 3.3 to 5 V (the datasheet's maximum is some 25 MHz at 4.5 V, 5 MHz at 2 V); the bus's RX may stay
/// unused (-1). On pins (<see cref="Pins"/>) it sets SER, then drives SRCLK high and low, eight times a byte, as the
/// Arduino's <c>shiftOut</c> does: 24 <see cref="Pin.Write"/>s a byte. OE (output enable)
/// to GND and SRCLR (reset) high, as most modules have them: its outputs always drive, and they start low only after
/// the first write (a 74HC595 powers up with any outputs; pull OE high through a resistor if that matters).
/// </para>
/// <para>
/// A chain: the first byte sent ends in the chip farthest from the board. <see cref="Write(ReadOnlySpan{byte})"/> takes
/// the bytes nearest first, <c>values[0]</c> for the chip whose SER is on the board's pin, and sends them the other
/// way round; <see cref="Write(int, bool)"/> and <see cref="Outputs"/> count the outputs the same way, 0 to 7 the
/// nearest chip's Q0 to Q7, 8 to 15 the next one's, up to 32 for four chips (<c>count</c>, 1 to 4; a longer chain is
/// written whole with <see cref="Write(ReadOnlySpan{byte})"/>). <see cref="Write(byte)"/> sends one byte: in a chain,
/// every chip then shows what the one before it showed, as the 74HC595 itself does.
/// </para>
/// <para>
/// A struct of 8 bytes, no heap: several at once, on a chip without a heap too. It keeps what the outputs show
/// (<see cref="Outputs"/>), so that <see cref="Write(int, bool)"/> changes one output and leaves the others: keep it in
/// one place (a local, or a static field that is not readonly) and pass it with <c>ref</c>, as a copy keeps its own.
/// One made with <c>default</c> rather than <c>new</c> or <see cref="Pins"/> has no pins and sends nothing; a pin
/// below 0 or above 254 is no pin. Nothing waits and nothing allocates, so an interrupt handler can call it; nothing
/// stops the program: an output outside the chain is ignored.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="Shift"/>, <see cref="Set"/> and <see cref="Byte"/> (what a chain
/// shows after each byte, which byte goes first) against a model of the datasheet's function table, bit by bit; and
/// <c>chipsharp check</c> passes it, with no heap, in a program for the Uno (on the PC too). Its flash on each chip:
/// the table in docs/components/i2c-spi-parts.md. Runs on each chip, in the simulators and on boards, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Write"/>, <see cref="Pin.Output"/> and <see cref="Pin.Write"/>: ChipSharp compiles what
/// a program calls of it with the program, and nothing of it into one that does not. <see cref="Shift"/>,
/// <see cref="Set"/> and <see cref="Byte"/> run on .NET too; the rest reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Hc595
{
    // the pins + 1, so that 0 (a register made with default) is pin -1, which Pin ignores
    private readonly byte _latch;              // RCLK
    private readonly byte _data;               // SER, on pins; 0 over SPI
    private readonly byte _clock;              // SRCLK on pins; over SPI the bus itself (not + 1)
    private readonly byte _count;              // the chips in the chain, 1 to 4
    private uint _outputs;                     // what they show, the nearest chip in bits 0 to 7

    /// <summary>
    /// <paramref name="count"/> 74HC595s (1 to 4) in a chain on the SPI <paramref name="bus"/>, which
    /// <see cref="Spi.Open"/> has set up (mode 0), their latch (RCLK) on <paramref name="latch"/>: makes that pin an
    /// output, low. The outputs stay as they are until the first write.
    /// </summary>
    public Hc595(int bus, int latch, int count = 1)
        : this(0, (byte)bus, Stored(latch), count)
    {
    }

    private Hc595(byte data, byte clock, byte latch, int count)
    {
        _data = data;
        _clock = clock;
        _latch = latch;
        _count = (byte)(count < 1 ? 1 : count > 4 ? 4 : count);
        _outputs = 0;
        Pin.Output(_latch - 1);
        if (data != 0)
        {
            Pin.Output(_data - 1);
            Pin.Output(_clock - 1);
        }
    }

    /// <summary>
    /// <paramref name="count"/> 74HC595s (1 to 4) in a chain on three pins, with no SPI: SER on
    /// <paramref name="data"/>, SRCLK on <paramref name="clock"/>, RCLK on <paramref name="latch"/>; makes them
    /// outputs, low. The outputs stay as they are until the first write.
    /// </summary>
    public static Hc595 Pins(int data, int clock, int latch, int count = 1)
    {
        // without its data pin a register on pins sends nothing: no latch either, as default has none
        var stored = Stored(data);
        return new Hc595(stored, Stored(clock), stored == 0 ? (byte)0 : Stored(latch), count);
    }

    /// <summary>
    /// What the outputs show, as the register last sent them: bit 0 for the nearest chip's Q0 to bit 7 for its Q7, bits
    /// 8 to 15 for the next chip's, and so on (0 before the first write).
    /// </summary>
    public readonly uint Outputs => _outputs;

    /// <summary>
    /// Sends <paramref name="value"/> and latches it: the nearest chip's Q0 to Q7 show its bits 0 to 7. In a chain each
    /// other chip then shows what the one before it showed.
    /// </summary>
    public void Write(byte value)
    {
        Send(value);
        Latch();
        _outputs = Shifted(_outputs, value, _count);
    }

    /// <summary>
    /// Sends <paramref name="values"/>, one byte a chip, and latches them: <c>values[0]</c> to the nearest chip,
    /// <c>values[1]</c> to the next, and so on (sent the other way round, the farthest chip's first). Nothing for an
    /// empty span.
    /// </summary>
    public void Write(params ReadOnlySpan<byte> values)
    {
        if (values.IsEmpty)
        {
            return;
        }

        for (var chip = values.Length - 1; chip >= 0; chip--)
        {
            var value = values[chip];
            Send(value);
            _outputs = Shifted(_outputs, value, _count);
        }

        Latch();
    }

    /// <summary>
    /// Drives <paramref name="output"/> high or low, the others as they are: 0 to 7 the nearest chip's Q0 to Q7, 8 to
    /// 15 the next one's, and so on; it sends every chip's byte again. Nothing for an output outside the chain.
    /// </summary>
    public void Write(int output, bool high)
    {
        if ((uint)output >= 8u * _count)
        {
            return;
        }

        _outputs = Set(_outputs, output, high);
        for (var chip = _count - 1; chip >= 0; chip--)
        {
            Send(Byte(_outputs, chip));
        }

        Latch();
    }

    /// <summary>
    /// What a chain of <paramref name="count"/> chips (1 to 4) shows, as <see cref="Outputs"/> has it, once
    /// <paramref name="value"/> has been shifted in after <paramref name="outputs"/>: the nearest chip takes the byte,
    /// each other one the byte of the one before it, and the farthest one's leaves the chain.
    /// </summary>
    public static uint Shift(uint outputs, byte value, int count)
    {
        // a shift by a constant, and the chain's bytes kept by conversions (a shift by a number worked out is a loop on
        // the small chips, and each 32-bit mask four bytes of code there)
        return Shifted(outputs, value, (byte)(count < 1 ? 1 : count > 4 ? 4 : count));
    }

    /// <summary><see cref="Shift"/> for a chain of <paramref name="count"/> chips, 1 to 4, as the fields keep it: a byte.</summary>
    private static uint Shifted(uint outputs, byte value, byte count)
    {
        var shifted = (outputs << 8) | value;
        return count == 1 ? value : count == 2 ? (ushort)shifted : count == 3 ? shifted & 0xFF_FFFF : shifted;
    }

    /// <summary>
    /// <paramref name="outputs"/> with the output <paramref name="output"/> (0 to 31, as <see cref="Outputs"/> counts
    /// them) set when <paramref name="high"/>, cleared when not; any other output leaves them as they are.
    /// </summary>
    public static uint Set(uint outputs, int output, bool high)
    {
        if ((uint)output > 31)
        {
            return outputs;
        }

        var bit = 1u << output;
        return high ? outputs | bit : outputs & ~bit;
    }

    /// <summary>The byte of the chip <paramref name="chip"/> (0 the nearest, to 3) in <paramref name="outputs"/>.</summary>
    public static byte Byte(uint outputs, int chip) => (byte)(outputs >> (8 * (chip & 3)));

    /// <summary>Shifts one byte in, most significant bit first, over SPI or on the pins.</summary>
    private readonly void Send(byte value)
    {
        if (_latch == 0)
        {
            return;
        }

        if (_data == 0)
        {
            Spi.Write(_clock, stackalloc byte[] { value });
            return;
        }

        // bits 8 to 1 the value's, bit 0 a 1 that ends the loop when it reaches bit 8 (a loop the compiler cannot count,
        // which it keeps a loop instead of 8 copies)
        int data = _data - 1, clock = _clock - 1;
        for (var bits = (value << 1) | 1; bits != 0x100; bits = (bits << 1) & 0x1FF)
        {
            Pin.Write(data, (bits & 0x100) != 0);
            Pin.Write(clock, true);
            Pin.Write(clock, false);
        }
    }

    /// <summary>The latch pin high and low again: its rising edge shows what the chips hold.</summary>
    private readonly void Latch()
    {
        Pin.Write(_latch - 1, true);
        Pin.Write(_latch - 1, false);
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
