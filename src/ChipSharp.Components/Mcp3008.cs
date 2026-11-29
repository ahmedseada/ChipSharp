using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An MCP3008 analog-to-digital converter on an SPI bus: eight analog inputs (CH0 to CH7), 10 bits each (0 to 1023 for
/// 0 V to its VREF), with a chip select of its own; or its 12-bit sibling, the MCP3208 (0 to 4095). For a board
/// without analog inputs, or with too few. <see cref="Spi.Open"/> the bus, then make one:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
/// var adc = new Mcp3008(bus: 0, cs: 17);              // CS high: idle
/// int raw = adc.Read(0);                              // CH0: 0 to 1023
/// int mv = adc.Millivolts(1, 3300);                   // CH1 in millivolts, VREF on 3.3 V
/// var fine = new Mcp3008(bus: 0, cs: 20, twelveBits: true);   // an MCP3208: 0 to 4095
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it reads one, as Microchip's datasheets have it (MCP3004/3008, DS21295, section 5.0 and figure 6-1; MCP3204/3208,
/// DS21298, figure 6-1): CS low, then three bytes each way, then CS high, which starts the next conversion afresh. The
/// MCP3008 is sent 0x01 (the start bit), then the input (single-ended or differential, and its number, in bits 7 to
/// 4), then 0x00, and answers its 10 bits in the last two bytes: the second's bits 1 and 0, then the third.
/// The MCP3208 is sent 0x06 or 0x04 with its number's bit 2, then bits 1 and 0 in bits 7 and 6, then 0x00, and answers
/// 12 bits: the second byte's bits 3 to 0, then the third. A reading is 1024 (4096) × VIN / VREF.
/// </para>
/// <para>
/// SPI mode 0 (or 3), MSB first, as <see cref="Spi"/> sends. Its clock: at most 3.6 MHz at 5 V and 1.35 MHz at 2.7 V
/// (the MCP3208: 2 and 1 MHz), so 1 MHz on a 3.3 V board; not much below 10 kHz, or its sample capacitor loses charge
/// before the conversion ends. Power it from the board's 3.3 V on a 3.3 V board (VREF too, its range then 0 to 3.3 V);
/// on the Uno, 5 V. <see cref="ReadDifferential"/> reads a pair: pair 0 is CH0 against CH1, pair 1 CH1 against CH0,
/// pair 2 CH2 against CH3, ... pair 7 CH7 against CH6 (the datasheet's table 5-2); a negative difference reads 0.
/// </para>
/// <para>
/// A readonly struct of 3 bytes, no heap: several converters at once, on a chip without a heap too. Nothing waits
/// (a reading takes 24 clocks of the bus, 24 us at 1 MHz), so an interrupt handler can read it; nothing allocates;
/// nothing stops the program: a channel outside 0 to 7, or a converter made with <c>default</c> (no chip select),
/// reads -1. Its own chip select keeps it off the bus between readings, as other devices on the bus need.
/// </para>
/// <para>
/// How it is proven: on .NET, <see cref="Command"/> and <see cref="Decode"/> (the frame for every input, and the bits
/// of the answer) against the datasheets' figures; built for the Pico, the Uno, the CH32V003 and the ESP32-C5 within
/// its size; and run on the simulated Pico against the simulators' SPI loopback, which shows the frames sent and CS
/// low around each in the pins' log. No simulator has an MCP3008, so its readings there are not real ones: the
/// numbers are proven on .NET only.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Transfer"/>, <see cref="Pin.Output"/> and <see cref="Pin.Write"/>: ChipSharp compiles
/// what a program calls of it with the program, and nothing of it into one that does not. <see cref="Command"/> and
/// <see cref="Decode"/> run on .NET too; the rest reaches ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct Mcp3008
{
    private readonly byte _bus;
    private readonly byte _select;             // the CS pin + 1; 0 (made with default): no converter
    private readonly bool _twelveBits;         // an MCP3208

    /// <summary>
    /// An MCP3008 (or an MCP3208, with <paramref name="twelveBits"/>) on the SPI <paramref name="bus"/>, which
    /// <see cref="Spi.Open"/> has set up, its chip select on <paramref name="cs"/>: makes that pin an output, high.
    /// </summary>
    public Mcp3008(int bus, int cs, bool twelveBits = false)
    {
        _bus = (byte)bus;
        _select = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        _twelveBits = twelveBits;
        Pin.Output(_select - 1);
        Pin.Write(_select - 1, true);
    }

    /// <summary>
    /// The single-ended input <paramref name="channel"/> (0 to 7) against ground: 0 to 1023 (4095 on an MCP3208);
    /// -1 for any other channel or a converter made with <c>default</c>.
    /// </summary>
    public int Read(int channel) => Convert(channel, true);

    /// <summary>
    /// The difference of the pair <paramref name="pair"/> (0 to 7: CH0 - CH1, CH1 - CH0, CH2 - CH3, CH3 - CH2, ...),
    /// 0 to 1023 (4095), 0 when it is negative; -1 for any other pair or a converter made with <c>default</c>.
    /// </summary>
    public int ReadDifferential(int pair) => Convert(pair, false);

    /// <summary>
    /// The single-ended input <paramref name="channel"/> in millivolts, for a VREF of
    /// <paramref name="referenceMillivolts"/> (3300 on a 3.3 V board): reading × VREF / 1024 (4096); -1 as for
    /// <see cref="Read"/>.
    /// </summary>
    public int Millivolts(int channel, int referenceMillivolts)
    {
        var reading = Read(channel);
        // 32-bit: 4095 x 5000 mV is far inside an int, and 64-bit arithmetic is costly on the small chips
        return reading < 0 ? -1 : reading * referenceMillivolts >> (_twelveBits ? 12 : 10);
    }

    /// <summary>
    /// The three bytes that ask an MCP3008 (an MCP3208, with <paramref name="twelveBits"/>) for the input
    /// <paramref name="channel"/> (0 to 7; bits above 2 are dropped), single-ended or (not <paramref name="single"/>)
    /// the differential pair of that number, into <paramref name="frame"/>'s first three bytes: 0x01, 0x80 | channel
    /// &lt;&lt; 4, 0x00 single-ended (0x00 | channel &lt;&lt; 4 differential); for the MCP3208, 0x06 | channel &gt;&gt; 2
    /// (0x04 differential), (channel &amp; 3) &lt;&lt; 6, 0x00.
    /// </summary>
    public static void Command(int channel, bool single, bool twelveBits, Span<byte> frame)
    {
        channel &= 7;
        if (twelveBits)
        {
            frame[0] = (byte)((single ? 0x06 : 0x04) | (channel >> 2));
            frame[1] = (byte)((channel & 3) << 6);
        }
        else
        {
            frame[0] = 0x01;
            frame[1] = (byte)((single ? 0x80 : 0x00) | (channel << 4));
        }

        frame[2] = 0x00;
    }

    /// <summary>
    /// The reading in the three bytes <paramref name="answer"/> that came back while <see cref="Command"/>'s frame went:
    /// (answer[1] &amp; 0x03) &lt;&lt; 8 | answer[2] for the MCP3008, (answer[1] &amp; 0x0F) &lt;&lt; 8 | answer[2]
    /// for the MCP3208 (<paramref name="twelveBits"/>).
    /// </summary>
    public static int Decode(ReadOnlySpan<byte> answer, bool twelveBits) =>
        ((answer[1] & (twelveBits ? 0x0F : 0x03)) << 8) | answer[2];

    /// <summary>One conversion of the input or pair <paramref name="channel"/>: CS low, the frame, CS high.</summary>
    private int Convert(int channel, bool single)
    {
        if ((uint)channel > 7 || _select == 0)
        {
            return -1;
        }

        Span<byte> frame = stackalloc byte[3];
        Command(channel, single, _twelveBits, frame);
        Pin.Write(_select - 1, false);
        Spi.Transfer(_bus, frame, frame);
        Pin.Write(_select - 1, true);
        return Decode(frame, _twelveBits);
    }
}
