using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A 74HC165 shift register for inputs: eight inputs (A to H: buttons, switches, other chips' outputs) read through
/// three wires, its serial output (QH), its clock (CLK) and its load (SH/LD); several in a chain, each one's QH to the
/// one before it's SER, still take three. Over an SPI bus the program has opened (RX to QH, SCK to CLK, a pin of the
/// program's to SH/LD), or on any three pins, bit by bit:
/// <code>
/// Spi.Open(1, sck: 10, tx: -1, rx: 12, frequency: 1_000_000, mode: 0);
/// var keys = new Hc165(bus: 1, load: 13);            // SH/LD high: ready
/// byte pressed = keys.Read();                         // bit 0 input A ... bit 7 input H
/// var panel = Hc165.Pins(data: 2, clock: 3, load: 4, count: 2);   // two in a chain, no SPI
/// bool h2 = Hc165.Bit(panel.ReadAll(), 15);           // input H of the second chip
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it reads it, as Texas Instruments' datasheet (SN74HC165, SCLS116, the function table and the timing) has it:
/// SH/LD low loads all eight inputs at once (it need not wait for a clock), and QH then shows H; with SH/LD high,
/// each rising edge of CLK (CLK INH low) moves every bit one further on, G to QH, and so on, and SER into A's stage.
/// So it drives SH/LD low for a microsecond (the datasheet asks for tens of nanoseconds), high again, then reads eight
/// bits a chip, H first: over SPI, mode 0, a byte whose bit 7 is H and bit 0 is A (the chip moves to the next bit on
/// the same rising edge the bus samples on, which works because the 74HC165 takes longer to change QH than the bus
/// needs it held); on pins (<see cref="Pins"/>) it reads QH and then pulses CLK, eight times a byte (before the
/// clock, not after it as the Arduino's <c>shiftIn</c> does, which would lose H). In a chain the first byte read is
/// the nearest chip's, the one whose QH is on the board's pin. CLK INH to GND, as most modules have it. SPI up to some
/// 5 MHz at 3.3 V (the datasheet's 20 MHz at 4.5 V shrinks to 4 MHz at 2 V).
/// </para>
/// <para>
/// QH always drives (it has no third state): on an SPI bus shared with other devices it fights their MISO. Give it a
/// bus of its own, or a 74HC125 buffer that its own select enables.
/// </para>
/// <para>
/// A readonly struct of 4 bytes, no heap: several at once, on a chip without a heap too. One made with <c>default</c>
/// rather than <c>new</c> or <see cref="Pins"/> has no pins and reads 0; a pin below 0 or above 254 is no pin (and a
/// missing data pin reads 0). Nothing allocates and nothing stops the program. The load waits a microsecond, so an
/// interrupt handler cannot read it (<c>chipsharp check</c> says so): read it in <c>Main</c>, e.g. when a handler has
/// set a flag.
/// </para>
/// <para>
/// How it is proven: on .NET, <see cref="Inputs"/> and <see cref="Bit"/> (the inputs of a chain, nearest chip first)
/// against the datasheet's order; built for the Pico, the Uno, the CH32V003 and the ESP32-C5 within its size; and run
/// on the simulated Pico and Uno to show SH/LD going low and high before the first clock in the pins' log. No simulator
/// has a 74HC165, so the bits it reads there are 0: the order of the bits is proven on .NET only.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Read"/>, <see cref="Pin.Read"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program calls of it with the program, and nothing
/// of it into one that does not. <see cref="Inputs"/> and <see cref="Bit"/> run on .NET too; the rest reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Hc165
{
    // the pins + 1, so that 0 (a register made with default) is pin -1, which Pin ignores
    private readonly byte _load;               // SH/LD
    private readonly byte _data;               // QH, on pins; 0 over SPI
    private readonly byte _clock;              // CLK on pins; over SPI the bus itself (not + 1)
    private readonly byte _count;              // the chips in the chain, 1 to 4

    /// <summary>
    /// <paramref name="count"/> 74HC165s (1 to 4) in a chain on the SPI <paramref name="bus"/>, which
    /// <see cref="Spi.Open"/> has set up (mode 0, its RX on QH), their SH/LD on <paramref name="load"/>: makes that pin
    /// an output, high.
    /// </summary>
    public Hc165(int bus, int load, int count = 1)
        : this(0, (byte)bus, Stored(load), count)
    {
    }

    private Hc165(byte data, byte clock, byte load, int count)
    {
        _data = data;
        _clock = clock;
        _load = load;
        _count = (byte)(count < 1 ? 1 : count > 4 ? 4 : count);
        Pin.Output(_load - 1);
        Pin.Write(_load - 1, true);
        if (data != 0)
        {
            Pin.Input(_data - 1);
            Pin.Output(_clock - 1);
        }
    }

    /// <summary>
    /// <paramref name="count"/> 74HC165s (1 to 4) in a chain on three pins, with no SPI: QH on <paramref name="data"/>
    /// (an input), CLK on <paramref name="clock"/> (an output, low), SH/LD on <paramref name="load"/> (an output, high).
    /// </summary>
    public static Hc165 Pins(int data, int clock, int load, int count = 1)
    {
        // without its data pin a register on pins reads nothing: no load either, as default has none
        var stored = Stored(data);
        return new Hc165(stored, Stored(clock), stored == 0 ? (byte)0 : Stored(load), count);
    }

    /// <summary>The nearest chip's inputs: bit 0 for A to bit 7 for H (1 for a high input); 0 with no pins.</summary>
    public byte Read()
    {
        Span<byte> one = stackalloc byte[1];
        Read(one);
        return one[0];
    }

    /// <summary>
    /// Loads every chip's inputs and reads as many chips as <paramref name="values"/> holds: <c>values[0]</c> the
    /// nearest one's, <c>values[1]</c> the next one's, bit 0 for A to bit 7 for H. All 0 with no pins. A span longer
    /// than the chain reads what the last chip's SER is tied to.
    /// </summary>
    public void Read(Span<byte> values)
    {
        if (_load == 0)
        {
            values.Clear();
            return;
        }

        Pin.Write(_load - 1, false);
        Timing.DelayMicroseconds(1);
        Pin.Write(_load - 1, true);
        if (_data == 0)
        {
            Spi.Read(_clock, values);
            return;
        }

        for (var chip = 0; chip < values.Length; chip++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value << 1) | (Pin.Read(_data - 1) ? 1 : 0);
                Pin.Write(_clock - 1, true);
                Pin.Write(_clock - 1, false);
            }

            values[chip] = (byte)value;
        }
    }

    /// <summary>
    /// Every chip's inputs of the chain (<c>count</c> of them) at once: bits 0 to 7 the nearest chip's A to H, bits 8
    /// to 15 the next one's, and so on; 0 with no pins.
    /// </summary>
    public uint ReadAll()
    {
        Span<byte> values = stackalloc byte[4];
        var chain = values[.._count];
        Read(chain);
        return Inputs(chain);
    }

    /// <summary>
    /// The bytes of a chain as one number, <paramref name="values"/>[0] (the nearest chip's, as
    /// <see cref="Read(Span{byte})"/> gives them) in bits 0 to 7, <paramref name="values"/>[1] in 8 to 15, and so on;
    /// the bytes after the fourth are left out.
    /// </summary>
    public static uint Inputs(ReadOnlySpan<byte> values)
    {
        uint inputs = 0;
        for (var chip = values.Length < 4 ? values.Length - 1 : 3; chip >= 0; chip--)
        {
            inputs = (inputs << 8) | values[chip];
        }

        return inputs;
    }

    /// <summary>
    /// Whether the input <paramref name="input"/> is high in <paramref name="inputs"/> (as <see cref="ReadAll"/> gives
    /// them): 0 to 7 the nearest chip's A to H, 8 to 15 the next one's, and so on; false for any other.
    /// </summary>
    public static bool Bit(uint inputs, int input) => (uint)input < 32 && ((inputs >> input) & 1) != 0;

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
