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

    /// <summary>True when the last search found the last device on the bus: the next says false and starts again.</summary>
    public readonly bool Finished => Done;
}

/// <summary>
/// A 1-Wire bus on one pin (Maxim's, now Analog Devices': the DS18B20 thermometer, <see cref="Ds18b20"/>, and the other
/// 1-Wire parts), with its pull-up of 4.7 kOhm to the parts' supply. Make one with its pin; each exchange starts with
/// <see cref="Reset"/>, then a ROM command (<see cref="Skip"/> for the only device, <see cref="Select(ulong)"/> for one by its
/// ROM), then the device's own commands:
/// <code>
/// var bus = new OneWire(pin: 15);
/// var search = default(OneWireSearch);
/// while (bus.Search(ref search, out var rom))          // each device's ROM, once
/// {
///     Console.WriteLine(rom);                           // its byte 0 is its family: 0x28 for a DS18B20
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The signalling as the DS18B20 datasheet ("1-Wire signaling") and Paul Stoffregen's OneWire library have it. The chip
/// drives the line low with <see cref="Pin.Output"/> (which drives a pin low, never high) and lets it go with
/// <see cref="Pin.Input(int, Pull)"/> and the pull-up, so the line is open drain. <see cref="Reset"/>: low 480 us, let go,
/// a look for the devices' presence pulse (they pull low 15 to 60 us after the release, for 60 to 240 us) over the
/// next 240 us, and 240 us more. A write slot of a 1 is low for 1 to 15 us, then let go; of a 0, low 60 us; a read
/// slot is low for at least 1 us, let go, and the line read before 15 us from its start (a device that sends a 0 holds it
/// low until then); every slot lasts 60 us or more, with 1 us or more between slots. Bytes go least significant bit
/// first. Only devices with a supply of their own (VDD wired): parasite power needs a strong pull-up during a
/// conversion, which this bus does not give.
/// </para>
/// <para>
/// The short times (a slot's 1 us low, the 15 us to the read) are made of Pin calls, not of
/// <see cref="Timing.DelayMicroseconds"/>, which waits at least 4 to 16 us on most chips. A call takes from 0.15 us
/// (the Pico) to 10 us (the STM8S103), so each <see cref="Reset"/> counts how many calls of <see cref="Pin.Read"/> fit
/// its 480 us low, and the slots then stretch the low to about 2 us and read about 7 us after the release with that many
/// calls: the same code meets the times on the Pico, the CH32V003, the ESP32-C5, the ESP32 and the ESP32-S3 (a read
/// sampled 8 to 11 us after the slot's start) and adapts to a chip that runs faster. <b>It does not meet them on the Uno,
/// the Nano or the STM8S103</b>: there a Pin call takes 7 to 23 us, so a read slot is sampled 29 to 39 us after its
/// start, past the 15 us, and a 1 can be written as a 0. It builds there, out of spec; ChipSharp.Hardware's coming
/// <c>Pin.Low</c>, <c>Pin.Release</c> and <c>Interrupts.Off</c> (fast open-drain calls, and interrupts off for a slot)
/// are what will bring them in, and the slots are three small methods, which those take over.
/// </para>
/// <para>
/// Nothing turns interrupts off yet: a timer, a serial port or the program's own event that runs inside a slot can
/// spoil a bit. Every 1-Wire answer worth having carries a CRC (<see cref="Crc8.Maxim"/>: a ROM's eighth byte, a
/// DS18B20's scratchpad's ninth), so a spoiled one is caught: <see cref="Search"/> checks each ROM's, and
/// <see cref="Ds18b20.Read"/> its scratchpad's and tries once more.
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
/// Keep it in a local or a static field that is not <c>readonly</c>, since <see cref="Reset"/> changes it. A bus made with
/// <c>default</c> rather than <c>new</c> has no pin: <see cref="Reset"/> says false. Every slot waits, so an interrupt
/// handler cannot call it. The DS18B20 takes 3.0 to 5.5 V: wire the pull-up to the board's logic voltage.
/// </para>
/// <para>
/// How it is tested so far: on .NET, its CRC against the datasheet's and Application Note 27's values, and
/// <see cref="Next"/> over a bus of simulated devices (several, two that differ only in their last bit, none, one that
/// leaves the bus halfway). The slots themselves run only on a chip: builds for each chip, runs in the simulators and on a
/// board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="Pin.Output"/>, <see cref="Pin.Input(int, Pull)"/>, <see cref="Pin.Read"/>,
/// <see cref="Timing"/> and <see cref="Stopwatch"/>: ChipSharp compiles what a program calls of it with the program, and
/// nothing of it into one that does not. <see cref="Next"/> and <see cref="Valid"/> run on .NET too; the rest reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct OneWire : IOneWireBus
{
    /// <summary>SEARCH ROM: the devices send their ROMs bit by bit (<see cref="Next"/>).</summary>
    public const byte SearchRom = 0xF0;

    /// <summary>READ ROM: the only device on the bus sends its ROM.</summary>
    public const byte ReadRom = 0x33;

    /// <summary>MATCH ROM, then a ROM's 8 bytes: only that device listens on until the next reset (<see cref="Select(ulong)"/>).</summary>
    public const byte MatchRom = 0x55;

    /// <summary>SKIP ROM: every device listens on, so the next command goes to all (<see cref="Skip"/>).</summary>
    public const byte SkipRom = 0xCC;

    /// <summary>ALARM SEARCH: a search that only devices with an alarm answer.</summary>
    public const byte AlarmSearch = 0xEC;

    private const int ResetMicroseconds = 480;         // the reset's low, and its high after
    private const int PresenceMicroseconds = 240;      // how long after the release it looks for a presence pulse
    private const int SlotMicroseconds = 60;           // a slot's length, at least, and a write 0's low
    private const int RecoveryMicroseconds = 5;        // between slots: at least 1 us
    private const int LowMicroseconds = 2;             // a write 1's or a read slot's low: 1 to 15 us
    private const int ReadMicroseconds = 7;            // from a read slot's release to its read: before 15 us from its start

    private readonly byte _pin;            // the pin + 1, so that 0 (default) is no pin
    private byte _low;                     // calls of Pin.Read in about LowMicroseconds, as the last Reset counted them
    private byte _read;                    // and in about ReadMicroseconds

    /// <summary>The bus on <paramref name="pin"/>: lets the line go (an input with the pull-up).</summary>
    public OneWire(int pin)
    {
        _pin = (uint)pin < 255 ? (byte)(pin + 1) : (byte)0;
        Pin.Input(_pin - 1, Pull.Up);
    }

    /// <summary>
    /// The reset, which starts each exchange: true when at least one device answered with its presence pulse; false when
    /// none did, the line stayed low (no pull-up, or a short), or the bus has no pin. About 1 ms.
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
        Pin.Output(pin);
        var start = Stopwatch.GetTimestamp();
        var calls = 0;
        do
        {
            Pin.Read(pin);
            calls++;
        }
        while ((calls & 15) != 0 || Stopwatch.GetTimestamp() - start < ResetMicroseconds);

        Pin.Input(pin, Pull.Up);
        _low = Scaled(calls, LowMicroseconds);
        _read = Scaled(calls, ReadMicroseconds);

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

    /// <summary>Writes one bit in a slot of its own: a 1 low about 2 us, a 0 low 60 us; about 65 us.</summary>
    public readonly void WriteBit(bool bit)
    {
        var pin = _pin - 1;
        Pin.Output(pin);
        if (bit)
        {
            Stretch(pin, _low);
            Pin.Input(pin, Pull.Up);
            Timing.DelayMicroseconds(SlotMicroseconds);
        }
        else
        {
            Timing.DelayMicroseconds(SlotMicroseconds);
            Pin.Input(pin, Pull.Up);
            Timing.DelayMicroseconds(RecoveryMicroseconds);
        }
    }

    /// <summary>
    /// Reads one bit in a slot of its own: low about 2 us, let go, the line read about 7 us later; true when it was high
    /// (a 1). About 65 us.
    /// </summary>
    public readonly bool ReadBit()
    {
        var pin = _pin - 1;
        Pin.Output(pin);
        Stretch(pin, _low);
        Pin.Input(pin, Pull.Up);
        Stretch(pin, _read);
        var bit = Pin.Read(pin);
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

    /// <summary>SKIP ROM (0xCC), after a <see cref="Reset"/>: the next command goes to every device (the only one).</summary>
    public readonly void Skip() => Write(SkipRom);

    /// <summary>
    /// MATCH ROM (0x55) and <paramref name="rom"/>'s 8 bytes, after a <see cref="Reset"/>: only that device listens to the
    /// next command. A <paramref name="rom"/> of 0 is SKIP ROM instead, the only device.
    /// </summary>
    public void Select(ulong rom) => Select(ref this, rom);

    /// <summary>
    /// Finds the next device on the bus: true, with its ROM in <paramref name="rom"/>, until the last has been found;
    /// then false, and <paramref name="state"/> starts again. Start with <c>default</c>. About 13 ms a device.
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

    /// <summary>True when <paramref name="rom"/>'s byte 7 is the CRC of its bytes 0 to 6 and its family is not 0.</summary>
    public static bool Valid(ulong rom)
    {
        Span<byte> id = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(id, rom);
        return id[0] != 0 && Crc8.Maxim(id) == 0;
    }

    /// <summary>The family of <paramref name="rom"/>, its byte 0: 0x28 for a DS18B20.</summary>
    public static int Family(ulong rom) => (int)(rom & 0xFF);

    /// <summary>Calls of Pin.Read in <paramref name="microseconds"/>, from those that fit the reset's 480 us: 255 at most.</summary>
    private static byte Scaled(int calls, int microseconds)
    {
        var scaled = calls * microseconds / ResetMicroseconds;
        return scaled < 255 ? (byte)scaled : (byte)255;
    }

    /// <summary>Spends the time of <paramref name="calls"/> calls of Pin.Read: a slot's short times.</summary>
    private static void Stretch(int pin, int calls)
    {
        for (var i = 0; i < calls; i++)
        {
            Pin.Read(pin);
        }
    }
}
