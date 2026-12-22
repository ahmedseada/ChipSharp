using System.Buffers.Binary;
using System.Diagnostics;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// Where a search of a 1-Wire bus (<see cref="OneWire.Search"/>, <see cref="OneWire.Next"/>) has got to: <c>default</c>
/// starts one, and each search that finds a device leaves here what the next needs (the ROM it found, and the last bit
/// where two devices differed), as Maxim's Application Note 187 keeps them. 16 bytes.
/// </summary>
public struct OneWireSearch
{
    internal ulong Rom;                    // the ROM the last search found
    internal byte LastDiscrepancy;         // the last bit (1 to 64) where devices differed and the search took 0
    internal bool Done;                    // the last search found the last device

    /// <summary>
    /// True when the last search found the last device on the bus: the next says false and starts again.
    /// </summary>
    public readonly bool Finished => Done;
}

/// <summary>
/// A 1-Wire bus on one pin (Maxim's, now Analog Devices': the DS18B20 thermometer, <see cref="Ds18b20"/>, and the other
/// 1-Wire parts), with its pull-up of 4.7 kOhm to the parts' supply. Make one with its pin; each exchange starts with
/// <see cref="Reset"/>, then a ROM command (<see cref="Skip"/> for the only device, <see cref="Select(ulong)"/> for one
/// by its ROM), then the device's own commands:
/// <code>
/// var bus = new OneWire(pin: 15);
/// var search = default(OneWireSearch);
/// while (bus.Search(ref search, out var rom))          // each device's ROM, once
/// {
///     Console.WriteLine(rom);                           // its byte 0 is its family: Ds18b20.Family for a DS18B20
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The signalling as the DS18B20 datasheet ("1-Wire signaling") and Paul Stoffregen's OneWire library have it. The chip
/// drives the line low with <see cref="Pin.Low"/> (never high on the way) and lets it go with <see cref="Pin.Release"/>
/// (an input with the pull-up), so the line is open drain, each in a few instructions of the runtime.
/// <see cref="Reset"/>: low 480 us, let go, a look for the devices' presence pulse (they pull low 15 to 60 us after the
/// release, for 60 to 240 us) over the next 240 us, and 240 us more. A write slot of a 1 is low for 1 to 15 us, then
/// let go; of a 0, low 60 us; a read slot is low for at least 1 us, let go, and the line read before 15 us from its
/// start (a device that sends a 0 holds it low until then); every slot lasts 60 us or more, with 1 us or more between
/// slots. Bytes go least significant bit first. Only devices with a supply of their own (VDD wired): parasite power
/// needs a strong pull-up during a conversion, which this bus does not give.
/// </para>
/// <para>
/// Each slot runs with interrupts off (<see cref="Interrupts.Off"/>: a written 0's 60 us low at most), so no handler
/// can stretch it, and back on between slots. Its short times (a slot's 1 us low at least, the read before 15 us) are
/// made of calls of <see cref="Pin.Read"/>, not of <see cref="Timing.DelayMicroseconds"/>, which waits at least 4 to 16
/// us on most chips: each <see cref="Reset"/> counts how many calls fit its 480 us low, and the slots then stretch the
/// low to about 3 us and read about 6 us after the release with that many, but no later than about 12 us after the fall
/// with the slot's own three calls counted, which the fast chips need (a Pin call there is a tenth of a microsecond, a
/// low of that a device may not see) and the slow ones do not (none on the Uno and the STM8S103, whose calls alone take
/// that long), and which adapts to a chip that runs faster than the simulators. Measured in the simulators (the pin
/// log, and a low driven at a known time after each fall that the read sees or not), a read slot is low 2 to 7 us and
/// read 5 to 11 us after its fall on every chip here: the Pico, the Uno, the CH32V003, the ESP32-C5, the ESP32, the
/// ESP32-S3 and the STM8S103 (docs/components/timing-protocol-parts.md, "1-Wire bus", has each chip's).
/// </para>
/// <para>
/// The reset and its look for presence run with interrupts on (480 us each way, longer than they should be held back),
/// as does the time between slots. Every 1-Wire answer worth having carries a CRC (<see cref="Crc8.Maxim"/>: a ROM's
/// eighth byte, a DS18B20's scratchpad's ninth), so a bit the line spoiled is caught: <see cref="Search"/> checks each
/// ROM's, and <see cref="Ds18b20.Read"/> its scratchpad's and tries once more.
/// </para>
/// <para>
/// <see cref="Search"/> is the search of Maxim's Application Note 187 (<see cref="Next"/>, generic over any
/// <see cref="IOneWireBus"/>): after SEARCH ROM (0xF0), for each of the 64 bits every device sends its bit and its
/// complement, the bus ANDing them; 1 and 0 is a bit they all have, 0 and 1 too, 0 and 0 a bit where they differ, which
/// the search takes as 0 the first time and 1 the next, and 1 and 1 no device at all; the search writes the bit it
/// takes, and the devices without it drop out until the next reset. Each search finds one ROM, in an order of the bits,
/// and the one after the last says false. A ROM is a <c>ulong</c> of its 8 bytes as they come, least significant first:
/// its byte 0 the family (0x28 a DS18B20), bytes 1 to 6 its serial number, byte 7 its CRC.
/// </para>
/// <para>
/// A struct of 3 bytes and no heap, on a chip without a heap too: the pin and the two counts <see cref="Reset"/> sets.
/// Keep it in a local or a static field that is not <c>readonly</c>, since <see cref="Reset"/> changes it. A bus made
/// with <c>default</c> rather than <c>new</c> has no pin: <see cref="Reset"/> says false. Every slot waits, so an
/// interrupt handler cannot call it. The DS18B20 takes 3.0 to 5.5 V: wire the pull-up to the board's logic voltage.
/// </para>
/// <para>
/// How it is tested: on .NET, its CRC against the datasheet's and Application Note 27's values, and <see cref="Next"/>
/// over a bus of simulated devices (several, two that differ only in their serial number's last bit, none, one that
/// leaves the bus halfway, one with a wrong CRC); a PC test that checks and lowers it in a program as
/// <c>chipsharp check</c> and <c>build</c> do for the Uno and the CH32V003 (no heap, no floating point); builds and sizes
/// for each chip; and in the simulators of the seven chips, its reset, write and read slots timed from the pin log and a
/// presence pulse driven on a schedule (<c>--input</c>) seen. No simulator has a 1-Wire device that answers each slot:
/// a real bus on a board is the first run of a search and a device's data.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Low"/>, <see cref="Pin.Release"/>, <see cref="Pin.Read"/>, <see cref="Interrupts"/>,
/// <see cref="Timing"/> and <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program,
/// and nothing of it into one that does not. <see cref="Next"/> and <see cref="Valid"/> run on .NET too; the rest
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct OneWire : IOneWireBus
{
    /// <summary>SEARCH ROM: the devices send their ROMs bit by bit (<see cref="Next"/>).</summary>
    public const byte SearchRom = 0xF0;

    /// <summary>READ ROM: the only device on the bus sends its ROM.</summary>
    public const byte ReadRom = 0x33;

    /// <summary>
    /// MATCH ROM, then a ROM's 8 bytes: only that device listens on until the next reset (<see cref="Select(ulong)"/>).
    /// </summary>
    public const byte MatchRom = 0x55;

    /// <summary>SKIP ROM: every device listens on, so the next command goes to all (<see cref="Skip"/>).</summary>
    public const byte SkipRom = 0xCC;

    /// <summary>ALARM SEARCH: a search that only devices with an alarm answer.</summary>
    public const byte AlarmSearch = 0xEC;

    private const int ResetMicroseconds = 480;         // the reset's low, and its high after
    private const int PresenceMicroseconds = 240;      // how long after the release it looks for a presence pulse
    private const int SlotMicroseconds = 60;           // a slot's length, at least, and a write 0's low
    private const int RecoveryMicroseconds = 5;        // between slots: at least 1 us
    private const int ReadMicroseconds = 6;            // a read slot's release to its read (its low half of it, 1 to
                                                       // 15 us; the read at the latest twice it from the fall, by 15 us)

    private readonly byte _pin;            // the pin + 1, so that 0 (default) is no pin
    private byte _low;                     // calls of Pin.Read in about 3 us, as the last Reset counted them
    private byte _read;                    // and in about 6 us, no later than about 12 us from a slot's fall

    /// <summary>The bus on <paramref name="pin"/>: lets the line go (an input with the pull-up).</summary>
    public OneWire(int pin)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        Pin.Release(_pin - 1);
    }

    /// <summary>
    /// The reset, which starts each exchange: true when at least one device answered with its presence pulse; false
    /// when none did, the line stayed low (no pull-up, or a short), or the bus has no pin. About 1 ms.
    /// </summary>
    public bool Reset()
    {
        var pin = _pin - 1;
        if (pin < 0)
        {
            return false;
        }

        // a line held low may be a device still in a slot: give it 250 us, as OneWire.cpp does
        if (!Pin.Read(pin))
        {
            Timing.DelayMicroseconds(250);
            if (!Pin.Read(pin))
            {
                return false;
            }
        }

        // low 480 us, counting the calls of Pin.Read that fit (the clock only every 16th: 16-18 us a read on the
        // CH32V003 and the STM8S103; a chip's Stopwatch counts microseconds)
        Pin.Low(pin);
        var start = Stopwatch.GetTimestamp();
        var calls = 0;
        do
        {
            Pin.Read(pin);
            calls++;
        }
        while ((calls & 15) != 0 || Stopwatch.GetTimestamp() - start < ResetMicroseconds);

        // the counts while the line is still low, with one division (some hundred microseconds on the STM8S103, which
        // after the release would pass a device's presence pulse by: it may end 75 us after it): calls in the 6 us from
        // a slot's release to its read, in its 3 us of low (half), and in the 12 us from its fall to its read at the
        // latest (twice, less the slot's own three calls: Low, Release, Read)
        var read = calls / (ResetMicroseconds / ReadMicroseconds);
        _low = Count(read >> 1);
        var latest = 2 * read - 3 - _low;
        _read = Count(read < latest ? read : latest);
        Pin.Release(pin);

        // the presence pulse: a look after the line has risen, for 240 us; then the rest of the 480 us high
        Stretch(pin, _read);
        var present = false;
        start = Stopwatch.GetTimestamp();
        calls = 0;
        do
        {
            if (!Pin.Read(pin))
            {
                present = true;
            }

            calls++;
        }
        while ((calls & 15) != 0 || Stopwatch.GetTimestamp() - start < PresenceMicroseconds);

        Timing.DelayMicroseconds(ResetMicroseconds - PresenceMicroseconds);
        return present && Pin.Read(pin);
    }

    /// <summary>
    /// Writes one bit in a slot of its own, with interrupts off: a 1 low about 3 us, a 0 low 60 us; about 65 us.
    /// </summary>
    public readonly void WriteBit(bool bit)
    {
        var pin = _pin - 1;
        var state = Interrupts.Off();
        Pin.Low(pin);
        if (bit)
        {
            if (_low != 0)
            {
                Stretch(pin, _low);
            }

            Pin.Release(pin);
            Interrupts.Restore(state);
            Timing.DelayMicroseconds(SlotMicroseconds);
        }
        else
        {
            Timing.DelayMicroseconds(SlotMicroseconds);
            Pin.Release(pin);
            Interrupts.Restore(state);
            Timing.DelayMicroseconds(RecoveryMicroseconds);
        }
    }

    /// <summary>
    /// Reads one bit in a slot of its own, with interrupts off: low about 3 us, let go, the line read about 6 us later;
    /// true when it was high (a 1). About 65 us.
    /// </summary>
    public readonly bool ReadBit()
    {
        var pin = _pin - 1;
        var state = Interrupts.Off();
        Pin.Low(pin);

        // no call at all where the counts are 0 (the Uno, the STM8S103): a call costs microseconds there, of the 15
        if (_low != 0)
        {
            Stretch(pin, _low);
        }

        Pin.Release(pin);
        if (_read != 0)
        {
            Stretch(pin, _read);
        }

        var bit = Pin.Read(pin);
        Interrupts.Restore(state);
        Timing.DelayMicroseconds(SlotMicroseconds - RecoveryMicroseconds);
        return bit;
    }

    /// <summary>Writes <paramref name="value"/>, least significant bit first: 8 slots, about 0.5 ms.</summary>
    public readonly void Write(byte value)
    {
        for (var bit = 0; bit < 8; bit++)
        {
            WriteBit((value & (1 << bit)) != 0);
        }
    }

    /// <summary>Reads a byte, least significant bit first: 8 slots, about 0.5 ms.</summary>
    public readonly byte Read()
    {
        var value = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            if (ReadBit())
            {
                value |= 1 << bit;
            }
        }

        return (byte)value;
    }

    /// <summary>
    /// SKIP ROM (0xCC), after a <see cref="Reset"/>: the next command goes to every device (the only one).
    /// </summary>
    public readonly void Skip() => Write(SkipRom);

    /// <summary>
    /// MATCH ROM (0x55) and <paramref name="rom"/>'s 8 bytes, after a <see cref="Reset"/>: only that device listens to
    /// the next command. A <paramref name="rom"/> of 0 is SKIP ROM instead, the only device.
    /// </summary>
    public void Select(ulong rom) => Select(ref this, rom);

    /// <summary>
    /// Finds the next device on the bus: true, with its ROM in <paramref name="rom"/>, until the last has been found;
    /// then false, and <paramref name="state"/> starts again. Start with <c>default</c>. About 14 ms a device.
    /// </summary>
    public bool Search(ref OneWireSearch state, out ulong rom) => Next(ref this, ref state, out rom);

    /// <summary>
    /// Maxim's Application Note 187 search over <paramref name="bus"/>: the next device's ROM in <paramref name="rom"/>
    /// and true; false (and 0) when no device answered the reset or the search, a ROM's CRC did not match, or the last
    /// was found the time before, and then <paramref name="state"/> is <c>default</c> again.
    /// </summary>
    public static bool Next<TBus>(ref TBus bus, ref OneWireSearch state, out ulong rom)
        where TBus : struct, IOneWireBus
    {
        rom = 0;
        if (state.Done || !bus.Reset())
        {
            state = default;
            return false;
        }

        // the ROM bytes, from the last one found: below the last discrepancy the search takes its bits again
        Span<byte> id = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(id, state.Rom);
        bus.Write(SearchRom);
        var lastZero = 0;
        for (var bit = 1; bit <= 64; bit++)
        {
            var index = (bit - 1) >> 3;
            var mask = 1 << ((bit - 1) & 7);
            var one = bus.ReadBit();
            var complement = bus.ReadBit();
            bool take;
            if (one && complement)
            {
                // no device answers
                state = default;
                return false;
            }

            if (one != complement)
            {
                // every device left has this bit
                take = one;
            }
            else
            {
                // devices differ here: 0 the first time, 1 at the last discrepancy, the last ROM's bit below it
                take = bit < state.LastDiscrepancy ? (id[index] & mask) != 0 : bit == state.LastDiscrepancy;
                if (!take)
                {
                    lastZero = bit;
                }
            }

            id[index] = (byte)(take ? id[index] | mask : id[index] & ~mask);
            bus.WriteBit(take);
        }

        if (id[0] == 0 || Crc8.Maxim(id) != 0)
        {
            state = default;
            return false;
        }

        rom = BinaryPrimitives.ReadUInt64LittleEndian(id);
        state.Rom = rom;
        state.LastDiscrepancy = (byte)lastZero;
        state.Done = lastZero == 0;
        return true;
    }

    /// <summary>
    /// MATCH ROM and <paramref name="rom"/> on <paramref name="bus"/>, after its reset (SKIP ROM for a
    /// <paramref name="rom"/> of 0), as <see cref="Select(ulong)"/>.
    /// </summary>
    public static void Select<TBus>(ref TBus bus, ulong rom)
        where TBus : struct, IOneWireBus
    {
        if (rom == 0)
        {
            bus.Write(SkipRom);
            return;
        }

        Span<byte> id = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(id, rom);
        bus.Write(MatchRom);
        for (var i = 0; i < 8; i++)
        {
            bus.Write(id[i]);
        }
    }

    /// <summary>
    /// True when <paramref name="rom"/>'s byte 7 is the CRC of its bytes 0 to 6 and its family is not 0.
    /// </summary>
    public static bool Valid(ulong rom)
    {
        Span<byte> id = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(id, rom);
        return id[0] != 0 && Crc8.Maxim(id) == 0;
    }

    /// <summary>The family of <paramref name="rom"/>, its byte 0: 0x28 for a DS18B20.</summary>
    public static int Family(ulong rom) => (int)(rom & 0xFF);

    /// <summary>A count of calls as a byte: 0 to 255.</summary>
    private static byte Count(int calls) => calls <= 0 ? (byte)0 : calls < 255 ? (byte)calls : (byte)255;

    /// <summary>Spends the time of <paramref name="calls"/> calls of Pin.Read: a slot's short times.</summary>
    private static void Stretch(int pin, int calls)
    {
        for (var i = 0; i < calls; i++)
        {
            Pin.Read(pin);
        }
    }
}
