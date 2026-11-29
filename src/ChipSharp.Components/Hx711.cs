using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An HX711, the 24-bit converter of load-cell (scale) modules, on two pins: its clock, PD_SCK (SCK), which the chip
/// drives, and its data, DOUT (DT). Make one, <see cref="Tare"/> it with nothing on the scale, then each
/// <see cref="Units"/> weighs:
/// <code>
/// var scale = new Hx711(clock: 14, data: 15);      // channel A, gain 128
/// scale.CountsPerUnit = 420;                       // counts a gram: your load cell's, from a known weight
/// if (scale.Tare() &amp;&amp; scale.Units(out var grams))
/// {
///     Console.WriteLine(grams);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Avia Semiconductor's HX711 datasheet ("Serial interface", Tables 3 and 4, "Power down") and Bogdan
/// Necula's HX711 library have it. DOUT is high while the chip converts and goes low once a result is ready
/// (<see cref="Ready"/>: 10 a second on the common modules, 80 with RATE high). <see cref="Read"/> waits for that, up
/// to its timeout (200 ms unless said), then gives 25 to 27 pulses on PD_SCK: the first 24 shift the result out, most
/// significant bit first, each read while PD_SCK is high (DOUT changes after each rise), and the rest choose the next
/// conversion: 25 pulses channel A at gain 128, 26 channel B at gain 32, 27 channel A at gain 64
/// (<see cref="Pulses"/>). The choice is for the conversion after, so the first reading after <c>new</c>, and after
/// <see cref="PowerUp"/>, is at the chip's own gain 128; and a conversion after a change of channel or gain takes 400
/// ms to settle (at 10 a second). The result is 24-bit two's complement, 0x800000 to 0x7FFFFF (where it stays past the
/// input's range): <see cref="SignExtend"/>. <see cref="Tare"/> keeps the average with nothing on the scale as
/// <see cref="Offset"/>, and <see cref="Units"/> is (reading - offset) / <see cref="CountsPerUnit"/>, cut off toward 0
/// (<see cref="ToUnits"/>); counts a unit are the reading with a known weight on, less the offset, divided by the
/// weight.
/// </para>
/// <para>
/// Timing: PD_SCK must stay high 0.2 to 50 us a pulse, and high longer than 60 us powers the chip down. A pulse here is
/// a Pin.Write, a Pin.Read and a Pin.Write: high from 0.3 us (the Pico) to 18 us (the STM8S103), whatever the chip. The
/// pulses run with interrupts off (<see cref="Interrupts.Off"/>, as Bogdan Necula's library does around the 24 bits),
/// so no handler can stretch a high towards the 60 us: about 10 us in all on the Pico, under a millisecond on the Uno
/// and the STM8S103. The wait for DOUT runs with them on.
/// </para>
/// <para>
/// A struct of 12 bytes and no heap: several converters at once, on a chip without a heap too. Keep it in a local or a
/// static field that is not <c>readonly</c>: <see cref="Tare"/> and the setters change it. A converter made with
/// <c>default</c> rather than <c>new</c> has no pins: <see cref="Read"/> says false at once. Nothing stops the program:
/// a reading that does not come in time is false, with 0. <see cref="Read"/> waits for a conversion (one comes every
/// 100 ms; <see cref="Tare"/>, ten of them, about a second), so an interrupt handler cannot call it, nor what calls it.
/// The HX711 takes 2.6 to 5.5 V: power the module from the board's logic voltage, so that DOUT does not go above what
/// the pins stand.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, the sign of the 24 bits at their ends, the pulses for each gain, and the
/// arithmetic of the tare and the units; and a PC test that checks and lowers it in a program as <c>chipsharp check</c>
/// and <c>build</c> do for the Uno and the CH32V003 (no heap, no floating point). Builds for each chip, runs in the
/// simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Input(int)"/>, <see cref="Pin.Write"/>,
/// <see cref="Pin.Read"/>, <see cref="Interrupts"/> and <see cref="Stopwatch"/>: ChipSharp compiles what a program
/// calls of it with the program, and nothing of it into one that does not. The static methods run on .NET too; the rest
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Hx711
{
    private const int ResultBits = 24;
    private const int MostTimes = 255;     // the readings Average takes at most: 255 of 2^23 still fit an int

    // each pin + 1, so that 0 (a converter made with default) is pin -1, which Pin ignores
    private readonly byte _clock, _data;
    private readonly byte _pulses;         // 25, 26 or 27: the channel and gain of the next conversion
    private int _offset;
    private int _countsPerUnit;

    /// <summary>
    /// The HX711 whose PD_SCK is on <paramref name="clock"/> and DOUT on <paramref name="data"/>, reading channel A at
    /// gain 128 or 64, or (gain 32) channel B: makes PD_SCK an output, low (the chip on), and DOUT an input. A gain
    /// other than 32 or 64 is 128.
    /// </summary>
    public Hx711(int clock, int data, int gain = 128)
    {
        _clock = Stored(clock);
        _data = Stored(data);
        _pulses = (byte)Pulses(gain);
        Pin.Output(_clock - 1);
        Pin.Input(_data - 1);
    }

    /// <summary>True when a conversion is ready (DOUT low), so that <see cref="Read"/> does not wait.</summary>
    public readonly bool Ready => _data != 0 && !Pin.Read(_data - 1);

    /// <summary>
    /// What <see cref="Tare"/> found with nothing on the scale, in counts; <see cref="Units"/> takes it off.
    /// </summary>
    public int Offset
    {
        readonly get => _offset;
        set => _offset = value;
    }

    /// <summary>
    /// The counts a unit (a gram, say) of the load cell: <see cref="Units"/> divides by it; 0 counts as 1.
    /// </summary>
    public int CountsPerUnit
    {
        readonly get => _countsPerUnit;
        set => _countsPerUnit = value;
    }

    /// <summary>
    /// One reading, in counts, signed: true when a conversion was ready within <paramref name="timeoutMilliseconds"/>
    /// (200 unless said); false, with 0, when not, or the converter has no pins.
    /// </summary>
    public readonly bool Read(out int raw, int timeoutMilliseconds = 200)
    {
        raw = 0;
        var clock = _clock - 1;
        var data = _data - 1;
        if (clock < 0 || data < 0)
        {
            return false;
        }

        // a chip's Stopwatch counts microseconds
        var bound = timeoutMilliseconds * 1000;
        var start = Stopwatch.GetTimestamp();
        while (Pin.Read(data))
        {
            if (Stopwatch.GetTimestamp() - start > bound)
            {
                return false;
            }
        }

        var state = Interrupts.Off();
        var result = Shift(clock, data, _pulses);
        Interrupts.Restore(state);
        raw = SignExtend(result);
        return true;
    }

    /// <summary>
    /// The average of <paramref name="times"/> readings (1 to 255; fewer is 1, more 255), cut off toward 0: true when
    /// each came in time; false, with 0, at the first that did not.
    /// </summary>
    public readonly bool Average(int times, out int raw)
    {
        var count = times < 1 ? 1 : times > MostTimes ? MostTimes : times;
        var sum = 0;
        for (var i = 0; i < count; i++)
        {
            if (!Read(out var one))
            {
                raw = 0;
                return false;
            }

            sum += one;
        }

        raw = sum / count;
        return true;
    }

    /// <summary>
    /// Takes the average of <paramref name="times"/> readings (10 unless said) as the <see cref="Offset"/>, with
    /// nothing on the scale: true when it did; false, with the offset as it was, when a reading did not come.
    /// </summary>
    public bool Tare(int times = 10)
    {
        if (!Average(times, out var raw))
        {
            return false;
        }

        _offset = raw;
        return true;
    }

    /// <summary>
    /// The weight on the scale, in units: the average of <paramref name="times"/> readings (1 unless said), less the
    /// <see cref="Offset"/>, divided by <see cref="CountsPerUnit"/>. False, with 0, when a reading did not come.
    /// </summary>
    public readonly bool Units(out int units, int times = 1)
    {
        if (!Average(times, out var raw))
        {
            units = 0;
            return false;
        }

        units = ToUnits(raw, _offset, _countsPerUnit);
        return true;
    }

    /// <summary>
    /// Powers the chip down: PD_SCK high, which after 60 us turns it off until <see cref="PowerUp"/>.
    /// </summary>
    public readonly void PowerDown()
    {
        Pin.Write(_clock - 1, false);
        Pin.Write(_clock - 1, true);
    }

    /// <summary>
    /// Powers the chip up again: PD_SCK low, which resets it to channel A, gain 128; its first conversion comes after
    /// 400 ms (at 10 a second), and the gain the converter was made with only from the one after.
    /// </summary>
    public readonly void PowerUp() => Pin.Write(_clock - 1, false);

    /// <summary>
    /// A 24-bit two's-complement result as an int: 0x7FFFFF is 8388607, 0x800000 is -8388608 and 0xFFFFFF is -1; the
    /// bits above 24 are ignored.
    /// </summary>
    public static int SignExtend(int raw24) => (raw24 << 8) >> 8;

    /// <summary>
    /// The pulses on PD_SCK that read a result and choose the next conversion's channel and gain (datasheet Table 3):
    /// 25 for channel A at 128, 26 for channel B at 32, 27 for channel A at 64; any other gain is 128.
    /// </summary>
    public static int Pulses(int gain) => gain == 64 ? 27 : gain == 32 ? 26 : 25;

    /// <summary>
    /// A reading in units: (<paramref name="raw"/> - <paramref name="offset"/>) / <paramref name="countsPerUnit"/>, cut
    /// off toward 0, with a <paramref name="countsPerUnit"/> of 0 counted as 1.
    /// </summary>
    public static int ToUnits(int raw, int offset, int countsPerUnit) =>
        (raw - offset) / (countsPerUnit == 0 ? 1 : countsPerUnit);

    /// <summary>
    /// The timing, with interrupts off: <paramref name="pulses"/> pulses on <paramref name="clock"/>, DOUT read while
    /// each is high; the first 24 bits, most significant first.
    /// </summary>
    private static int Shift(int clock, int data, int pulses)
    {
        var value = 0;
        for (var pulse = 0; pulse < pulses; pulse++)
        {
            Pin.Write(clock, true);
            var bit = Pin.Read(data);
            Pin.Write(clock, false);
            if (pulse < ResultBits)
            {
                value = value << 1 | (bit ? 1 : 0);
            }
        }

        return value;
    }

    /// <summary>A pin as the fields keep it: its number + 1; 0 for -1 and any other that is not 0 to 254.</summary>
    private static byte Stored(int pin) => (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
}
