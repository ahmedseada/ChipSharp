using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A chip on an SPI bus as a part's logic reaches it: transfers with its chip select low around each, the one pin of
/// its own it has besides (the nRF24L01+'s CE, the RC522's reset), and waits. <see cref="SpiDevice"/> is the real one;
/// a part's core (<see cref="Rc522Core{TDevice}"/>, <see cref="Nrf24Core{TDevice}"/>) takes the device as a type
/// argument (<c>where TDevice : struct, ISpiDevice</c>), so ChipSharp calls the struct's methods directly, with no heap,
/// and a test on .NET gives the same core a fake chip instead.
/// </summary>
public interface ISpiDevice
{
    /// <summary>
    /// One transfer: chip select low, <paramref name="bytes"/> sent one after another, most significant bit first, each
    /// replaced by the byte that came back while it went, then chip select high.
    /// </summary>
    void Transfer(Span<byte> bytes);

    /// <summary>Sets the chip's own pin (the nRF24L01+'s CE, the RC522's reset) high or low; nothing when it has none.</summary>
    void Enable(bool high);

    /// <summary>Waits at least <paramref name="microseconds"/>.</summary>
    void Wait(int microseconds);
}

/// <summary>
/// A chip on an SPI bus of the board, through <see cref="Spi"/> and <see cref="Pin"/>: its chip select, low around each
/// transfer, and an optional pin of its own (the nRF24L01+'s CE, the RC522's reset). <see cref="Spi.Open"/> the bus
/// first; then a part made with its pins (<c>new Rc522(bus: 0, cs: 17)</c>) makes one of these.
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
/// var chip = new SpiDevice(bus: 0, cs: 17, enable: 20);   // CS high, pin 20 low
/// Span&lt;byte&gt; bytes = [1, 0];                            // on the stack
/// chip.Transfer(bytes);                                     // 1 and 0 sent, what came back in their place
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A readonly struct of 3 bytes: the bus, and the two pins + 1, so that one made with <c>default</c> has none and is no
/// chip: its transfers answer zeros, as a bus with nothing on it does, and touch no bus or pin, and its waits do
/// nothing (so a part made with <c>default</c> finds no chip at once). Nothing allocates, nothing stops the program.
/// </para>
/// <para>
/// Plain C# over <see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and <see cref="Timing.DelayMicroseconds"/>; on
/// .NET itself those reach ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public readonly struct SpiDevice : ISpiDevice
{
    private readonly byte _bus;
    private readonly byte _select;             // the CS pin + 1; 0 (made with default): no chip
    private readonly byte _enable;             // the chip's own pin + 1; 0: none

    /// <summary>
    /// The chip on the SPI <paramref name="bus"/>, which <see cref="Spi.Open"/> has set up, its chip select on
    /// <paramref name="cs"/> (made an output, high) and its own pin, if it has one wired, on <paramref name="enable"/>
    /// (made an output, low; -1 for none).
    /// </summary>
    public SpiDevice(int bus, int cs, int enable = -1)
    {
        _bus = (byte)bus;
        _select = (uint)cs < 255 ? (byte)(cs + 1) : (byte)0;
        _enable = (uint)enable < 255 ? (byte)(enable + 1) : (byte)0;
        if (_select != 0)
        {
            Pin.Output(cs);
            Pin.Write(cs, true);
        }

        if (_enable != 0)
        {
            Pin.Output(enable);
            Pin.Write(enable, false);
        }
    }

    /// <summary>
    /// Chip select low, <paramref name="bytes"/> out while the answer comes in (<see cref="Spi.Transfer"/>, into the
    /// same span), chip select high. Zeros back, and nothing sent, from one made with <c>default</c>.
    /// </summary>
    public void Transfer(Span<byte> bytes)
    {
        if (_select == 0)
        {
            bytes.Clear();
            return;
        }

        Pin.Write(_select - 1, false);
        Spi.Transfer(_bus, bytes, bytes);
        Pin.Write(_select - 1, true);
    }

    /// <summary>Sets the chip's own pin high or low; nothing when it has none.</summary>
    public void Enable(bool high)
    {
        if (_enable != 0)
        {
            Pin.Write(_enable - 1, high);
        }
    }

    /// <summary>Waits at least <paramref name="microseconds"/> (<see cref="Timing.DelayMicroseconds"/>); nothing for one made with <c>default</c>.</summary>
    public void Wait(int microseconds)
    {
        if (_select != 0)
        {
            Timing.DelayMicroseconds(microseconds);
        }
    }
}
