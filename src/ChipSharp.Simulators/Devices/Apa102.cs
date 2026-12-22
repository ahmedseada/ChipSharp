using System.Globalization;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A chain of APA102 (or SK9822) LEDs on an SPI bus's clock and TX, for --spi &lt;bus&gt;=apa102
/// (<see cref="DeviceCatalog"/>), as tools/rp2040-sim/devices/apa102.mjs models it, from Shiji Lighting's APA102
/// datasheet: a start frame of 32 zero bits; a frame of 32 bits for each LED, three 1 bits, 5 bits of global
/// brightness, then blue, green and red, the high bit first; the data reaches the far end of a chain of n only after
/// n / 2 more clocks (Tim's "Understanding the APA102 Superled", cpldcpu.com, 2014), and an SK9822 shows what it took
/// only at the next 32 zero bits ("SK9822 - a clone of the APA102?", cpldcpu.com, 2016).
/// <para>
/// The chain takes every byte on TX (no chip select). It finds a frame from the bytes as they come: after at least 4
/// zero bytes, a byte whose top three bits are 1 starts the LEDs' frames, 4 bytes each, and a zero byte where the next
/// LED's would start ends them. What it prints, a line when the colours change, at the end of each frame:
/// </para>
/// <code>
/// SPI0 APA102 30 LEDs: ff0000/4 00ff00/4 ...   each LED's red, green and blue, then its global brightness (0 to 31)
/// </code>
/// and, once each: "the start frame had fewer than 32 zero bits" (fewer than 4 zero bytes before the LEDs' frames,
/// after a frame), "N zero bytes after the frames of M LEDs: the last LEDs need 4 (the SK9822's reset frame) and M / 2
/// bits" (fewer zero bytes after the last frame than 4 + (M + 15) / 16, counted when the next frame starts or the run
/// ends), "SPI mode 1: the LEDs read the data as the clock rises (mode 0 or 3)". The model shows that the program and
/// the driver work together on the chip's bus; only real LEDs show the colours.
/// </summary>
public sealed class Apa102(Action<string> report) : ISpiDevice
{
    private readonly HashSet<string> _said = [];
    private int _zeros;               // zero bytes in a row since the last LED's frame
    private List<byte[]>? _leds;      // the frames of the frame going on: [brightness byte, blue, green, red] each
    private List<byte> _frame = [];   // the bytes of the LED's frame going on
    private int _count;               // the LEDs in the last frame
    private int? _after;              // zero bytes after the last frame, until the next one starts
    private string? _printed;

    public string Name => "APA102";

    /// <summary>One byte from the bus; nothing comes back (the chain's data out is not RX).</summary>
    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once(string.Create(CultureInfo.InvariantCulture,
                $"SPI mode {mode}: the LEDs read the data as the clock rises (mode 0 or 3)"));
        }

        if (_leds is { } leds && _frame.Count > 0)
        {
            _frame.Add(value);
            if (_frame.Count == 4)
            {
                leds.Add([.. _frame]);
                _frame = [];
            }

            return null;
        }

        if (_leds is not null)
        {
            if ((value & 0xe0) == 0xe0)
            {
                _frame = [value]; // the next LED's frame
                return null;
            }

            End(); // a byte that starts no frame: the LEDs' frames have ended
        }

        if (value == 0)
        {
            _zeros++;
            return null;
        }

        if ((value & 0xe0) == 0xe0)
        {
            if (_after is null && _zeros < 4)
            {
                Once("the start frame had fewer than 32 zero bits");
            }

            CheckEnd(4);
            _leds = [];
            _frame = [value];
            _zeros = 0;
        }

        return null;
    }

    /// <summary>
    /// The run ends: a frame cut off is printed as far as it came; the end after the last frame is checked.
    /// </summary>
    public void Finish()
    {
        if (_leds is { Count: > 0 })
        {
            End();
            return;
        }

        CheckEnd(0);
    }

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            report($"APA102 {text}");
        }
    }

    // The LEDs' frames have ended: their colours, when they changed.
    private void End()
    {
        var leds = _leds!;
        _leds = null;
        _frame = [];
        _zeros = 0;
        _count = leds.Count;
        _after = 0;
        var colours = leds.Select(led => string.Create(CultureInfo.InvariantCulture,
            $"{JsText.Hex(led[3])}{JsText.Hex(led[2])}{JsText.Hex(led[1])}/{led[0] & 0x1f}"));
        var text = string.Create(CultureInfo.InvariantCulture, $"{leds.Count} LEDs: ") + string.Join(' ', colours);
        if (text != _printed)
        {
            report($"APA102 {text}");
            _printed = text;
        }
    }

    // The zero bytes after the last frame: 4 for the SK9822's reset frame and n / 2 bits for the far end of the chain,
    // and `start` more when the next frame's start frame is among them.
    private void CheckEnd(int start)
    {
        if (_after is not null && _zeros < 4 + ((_count + 15) / 16) + start)
        {
            Once(string.Create(CultureInfo.InvariantCulture,
                $"{_zeros - start} zero bytes after the frames of {_count} LEDs: the last LEDs need 4 (the SK9822's " +
                $"reset frame) and {_count} / 2 bits"));
        }

        _after = null;
    }
}
