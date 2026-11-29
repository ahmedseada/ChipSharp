using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DS18B20 thermometer (Maxim's, now Analog Devices'; the DS1822 reads the same) on a <see cref="OneWire"/> bus, with
/// VDD wired (no parasite power). Make one with the bus and the sensor's ROM (or 0 for the only sensor on the bus),
/// then <see cref="ConvertAndWait"/> measures and <see cref="Read"/> takes the measurement:
/// <code>
/// var bus = new OneWire(pin: 15);                  // with a 4.7 kOhm pull-up to 3.3 V
/// var water = new Ds18b20(bus);                    // the only sensor; new Ds18b20(bus, rom) for one of several
/// if (water.ConvertAndWait() &amp;&amp; water.Read())     // 750 ms at 12 bits
/// {
///     Console.WriteLine(water.CelsiusHundredths);  // 2506: 25.06 °C
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as the DS18B20 datasheet has it ("Function commands", "Memory", "Operation: measuring temperature")
/// and Miles Burton's DallasTemperature library does it. Each exchange is a <see cref="OneWire.Reset"/>, then SKIP ROM
/// (0xCC) for a ROM of 0 or MATCH ROM (0x55) and the ROM's 8 bytes, then a function command: <see cref="Convert"/>
/// sends CONVERT T (0x44) and returns at once; <see cref="ConvertAndWait"/> then reads time slots, which the sensor
/// answers with 0 while it converts and 1 once it has done (all of them, when SKIP ROM started several), up to a little
/// more than the resolution's time: 93.75, 187.5, 375 or 750 ms for 9, 10, 11 or 12 bits (<see cref="Milliseconds"/>).
/// <see cref="Read"/> sends READ SCRATCHPAD (0xBE) and reads the 9 bytes: the temperature (low byte, then high), TH and
/// TL, the configuration, three reserved bytes and their CRC (<see cref="Crc8.Maxim"/>), which it checks; one that does
/// not match is read once more. Only the CRC is checked, not the reserved bytes, which many clones of the DS18B20 send
/// otherwise. <see cref="Resolution"/> writes the configuration (WRITE SCRATCHPAD, 0x4E, with TH and TL as they were)
/// and reads it back; the sensor keeps it until it loses power (COPY SCRATCHPAD, 0x48, to keep it longer, is not sent).
/// </para>
/// <para>
/// The temperature is a signed 16-bit number of sixteenths of a degree (datasheet Table 1: 0x0191 is +25.0625 °C,
/// 0xFF5E is -10.125 °C, 0xFC90 is -55 °C), whose lowest 1 to 3 bits mean nothing at 11 to 9 bits of resolution:
/// <see cref="Sixteenths"/> clears them, from the resolution in the scratchpad's configuration byte (bits 6 and 5:
/// 0x1F is 9 bits, 0x7F 12). <see cref="CelsiusHundredths"/> is its hundredths, cut off toward 0. The sensor's value
/// after power-up, before its first conversion, is +85 °C (0x0550): a reading of exactly 85 °C right after power-up
/// is that, not the temperature.
/// </para>
/// <para>
/// Timing is the bus's: <see cref="OneWire"/>'s slots, each with interrupts off, are meant to meet the 1-Wire times on
/// every chip here but the PFS154 (to be measured in the simulators and on the boards). An exchange is a reset (1 ms)
/// and 0.5 ms a byte: <see cref="Read"/> takes about 7 ms with SKIP ROM, 11 ms with MATCH ROM.
/// </para>
/// <para>
/// A struct of 16 bytes and no heap: several sensors at once, on a chip without a heap too, each with its ROM (from
/// <see cref="OneWire.Search"/>) and its own copy of the bus. Keep it in a local or a static field that is not
/// <c>readonly</c>: its methods change it. Nothing stops the program: each method says false when no sensor answers or
/// a CRC does not match, and a failed <see cref="Read"/> leaves the temperature as it was (0 before the first). Each
/// waits, so an interrupt handler cannot call them. Several sensors can measure at once: <see cref="Start"/> with a ROM
/// of 0 starts them all, <see cref="Wait"/> waits for them, then each <see cref="Read"/> takes its own.
/// </para>
/// <para>
/// How it is tested so far: on .NET, its decoding against the datasheet's Table 1, at each resolution, its CRC, and the
/// whole exchanges (convert, wait, read, set the resolution) over a bus of simulated DS18B20s, with a CRC spoiled once
/// and twice; and a PC test that checks and lowers it in a program as <c>chipsharp check</c> and <c>build</c> do for
/// the Uno and the CH32V003 (no heap, no floating point). Builds for each chip, runs in the simulators and on a board
/// come later.
/// </para>
/// <para>
/// Plain C# over <see cref="OneWire"/>, generic over any <see cref="IOneWireBus"/> (<see cref="Start"/>,
/// <see cref="Wait"/>, <see cref="Temperature"/>, <see cref="Fetch"/>, <see cref="Configure"/>): ChipSharp compiles
/// what a program calls of it with the program. The static methods run on .NET too, over a bus of the program's; the
/// rest reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Ds18b20
{
    /// <summary>A DS18B20's family, its ROM's byte 0.</summary>
    public const int Family = 0x28;

    /// <summary>CONVERT T: the sensor measures (<see cref="Convert"/>).</summary>
    public const byte ConvertT = 0x44;

    /// <summary>WRITE SCRATCHPAD, then TH, TL and the configuration.</summary>
    public const byte WriteScratchpad = 0x4E;

    /// <summary>READ SCRATCHPAD: the sensor sends its 9 bytes (<see cref="Read"/>).</summary>
    public const byte ReadScratchpad = 0xBE;

    /// <summary>COPY SCRATCHPAD: TH, TL and the configuration into the sensor's EEPROM.</summary>
    public const byte CopyScratchpad = 0x48;

    /// <summary>RECALL E2: TH, TL and the configuration back from the EEPROM.</summary>
    public const byte RecallE2 = 0xB8;

    /// <summary>READ POWER SUPPLY: a sensor on parasite power answers the next slot with 0.</summary>
    public const byte ReadPowerSupply = 0xB4;

    private const int ScratchpadLength = 9;

    private readonly ulong _rom;           // 0: the only sensor, SKIP ROM
    private OneWire _bus;
    private byte _bits;                    // the resolution the last Read saw: 9 to 12, 0 before
    private short _sixteenths;

    /// <summary>
    /// The sensor on <paramref name="bus"/> whose ROM is <paramref name="rom"/> (from <see cref="OneWire.Search"/>), or
    /// with 0 the only device on the bus (SKIP ROM). Nothing is sent until a method is called.
    /// </summary>
    public Ds18b20(OneWire bus, ulong rom = 0)
    {
        _bus = bus;
        _rom = rom;
    }

    /// <summary>
    /// The temperature the last good <see cref="Read"/> read, in sixteenths of a degree Celsius: 401 is 25.0625 °C.
    /// </summary>
    public readonly int CelsiusSixteenths => _sixteenths;

    /// <summary>The temperature in hundredths of a degree Celsius, cut off toward 0: 2506 is 25.06 °C.</summary>
    public readonly int CelsiusHundredths => Hundredths(_sixteenths);

    /// <summary>The temperature in degrees Celsius.</summary>
    public readonly double Celsius => _sixteenths / 16.0;

    /// <summary>The resolution the last good <see cref="Read"/> saw, 9 to 12 bits; 0 before one.</summary>
    public readonly int Bits => _bits;

    /// <summary>Starts a measurement and returns at once: true when a device answered the reset.</summary>
    public bool Convert() => Start(ref _bus, _rom);

    /// <summary>
    /// Starts a measurement and waits for it, up to a little more than its resolution's time (750 ms at 12 bits, the
    /// sensor's own unless set): true when the sensor said it had done; false when no device answered, or it did not
    /// finish in time.
    /// </summary>
    public bool ConvertAndWait() =>
        Start(ref _bus, _rom) && Wait(ref _bus, Milliseconds(_bits == 0 ? 12 : _bits));

    /// <summary>
    /// Reads the measurement: true when the scratchpad came with its CRC (on the first try or the second), and then
    /// <see cref="CelsiusSixteenths"/> and <see cref="Bits"/> are its; false, with them as they were, when no device
    /// answered or the CRC did not match twice.
    /// </summary>
    public bool Read()
    {
        if (!Temperature(ref _bus, _rom, out var sixteenths, out var bits))
        {
            return false;
        }

        _sixteenths = (short)sixteenths;
        _bits = (byte)bits;
        return true;
    }

    /// <summary>
    /// Sets the resolution to <paramref name="bits"/>, 9 to 12 (below 9 is 9, above 12 is 12): true when the sensor
    /// took it, as read back.
    /// </summary>
    public bool Resolution(int bits)
    {
        if (!Configure(ref _bus, _rom, bits))
        {
            return false;
        }

        _bits = (byte)Clamp(bits);
        return true;
    }

    /// <summary>
    /// Starts a measurement on <paramref name="bus"/>: a reset, the ROM (SKIP ROM for 0: every sensor on the bus) and
    /// CONVERT T. True when a device answered the reset.
    /// </summary>
    public static bool Start<TBus>(ref TBus bus, ulong rom)
        where TBus : struct, IOneWireBus
    {
        if (!bus.Reset())
        {
            return false;
        }

        OneWire.Select(ref bus, rom);
        bus.Write(ConvertT);
        return true;
    }

    /// <summary>
    /// Waits, after <see cref="Start"/>, for the measurement on <paramref name="bus"/> to finish, reading slots until
    /// one is 1: true when one was; false after 16 slots a millisecond of <paramref name="milliseconds"/> (each slot
    /// lasts more than 60 us, so at least that long).
    /// </summary>
    public static bool Wait<TBus>(ref TBus bus, int milliseconds)
        where TBus : struct, IOneWireBus
    {
        var slots = milliseconds * 16;
        for (var slot = 0; slot < slots; slot++)
        {
            if (bus.ReadBit())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reads the temperature of the sensor <paramref name="rom"/> (0: the only one) on <paramref name="bus"/>, as
    /// <see cref="Read"/>: its scratchpad, once more when the first did not come or its CRC did not match. True with
    /// its <paramref name="sixteenths"/> and resolution in <paramref name="bits"/>; false, with 0s, when neither came.
    /// </summary>
    public static bool Temperature<TBus>(ref TBus bus, ulong rom, out int sixteenths, out int bits)
        where TBus : struct, IOneWireBus
    {
        Span<byte> scratchpad = stackalloc byte[ScratchpadLength];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (Fetch(ref bus, rom, scratchpad))
            {
                sixteenths = Sixteenths(scratchpad);
                bits = BitsOf(scratchpad[4]);
                return true;
            }
        }

        sixteenths = 0;
        bits = 0;
        return false;
    }

    /// <summary>
    /// Reads the 9 bytes of the scratchpad of the sensor <paramref name="rom"/> (0: the only one) on
    /// <paramref name="bus"/> into <paramref name="scratchpad"/>, at least 9 long: true when a device answered and the
    /// bytes are <see cref="Valid"/>.
    /// </summary>
    public static bool Fetch<TBus>(ref TBus bus, ulong rom, Span<byte> scratchpad)
        where TBus : struct, IOneWireBus
    {
        if (scratchpad.Length < ScratchpadLength || !bus.Reset())
        {
            return false;
        }

        OneWire.Select(ref bus, rom);
        bus.Write(ReadScratchpad);
        for (var i = 0; i < ScratchpadLength; i++)
        {
            scratchpad[i] = bus.Read();
        }

        return Valid(scratchpad);
    }

    /// <summary>
    /// Sets the resolution of the sensor <paramref name="rom"/> on <paramref name="bus"/> to <paramref name="bits"/>
    /// (9 to 12): reads its scratchpad for TH and TL, writes them back with the configuration, and reads it again. True
    /// when the configuration read back is the one written.
    /// </summary>
    public static bool Configure<TBus>(ref TBus bus, ulong rom, int bits)
        where TBus : struct, IOneWireBus
    {
        Span<byte> scratchpad = stackalloc byte[ScratchpadLength];
        if (!Fetch(ref bus, rom, scratchpad) || !bus.Reset())
        {
            return false;
        }

        var configuration = Configuration(bits);
        OneWire.Select(ref bus, rom);
        bus.Write(WriteScratchpad);
        bus.Write(scratchpad[2]);
        bus.Write(scratchpad[3]);
        bus.Write(configuration);
        return Fetch(ref bus, rom, scratchpad) && scratchpad[4] == configuration;
    }

    /// <summary>
    /// The temperature of a <paramref name="scratchpad"/>, in sixteenths of a degree Celsius: its bytes 0 and 1,
    /// signed, with the bits its resolution (byte 4) leaves undefined cleared. Datasheet Table 1: 0x07D0 is 2000 (+125
    /// °C), 0xFC90 -880 (-55 °C). 0 for fewer than 5 bytes.
    /// </summary>
    public static int Sixteenths(ReadOnlySpan<byte> scratchpad)
    {
        if (scratchpad.Length < 5)
        {
            return 0;
        }

        var raw = (short)(scratchpad[1] << 8 | scratchpad[0]);
        var undefined = (1 << (12 - BitsOf(scratchpad[4]))) - 1;
        return raw & ~undefined;
    }

    /// <summary>
    /// True when <paramref name="scratchpad"/>'s 9 bytes end with the CRC of the 8 before (<see cref="Crc8.Maxim"/>),
    /// and are not all 0 (a line held low reads so, and its CRC is 0 too).
    /// </summary>
    public static bool Valid(ReadOnlySpan<byte> scratchpad)
    {
        if (scratchpad.Length < ScratchpadLength)
        {
            return false;
        }

        var any = 0;
        for (var i = 0; i < ScratchpadLength; i++)
        {
            any |= scratchpad[i];
        }

        return any != 0 && Crc8.Maxim(scratchpad.Slice(0, ScratchpadLength)) == 0;
    }

    /// <summary>
    /// The resolution a configuration byte sets, its bits 6 and 5: 0x1F is 9 bits, 0x3F 10, 0x5F 11, 0x7F 12.
    /// </summary>
    public static int BitsOf(byte configuration) => 9 + ((configuration >> 5) & 3);

    /// <summary>
    /// The configuration byte for <paramref name="bits"/>, 9 to 12 (below 9 is 9, above 12 is 12): 0x1F to 0x7F.
    /// </summary>
    public static byte Configuration(int bits) => (byte)((Clamp(bits) - 9) << 5 | 0x1F);

    /// <summary>
    /// The longest a measurement at <paramref name="bits"/> takes, in whole milliseconds rounded up: 94, 188, 375 and
    /// 750 for 9 to 12 bits (the datasheet's 93.75, 187.5, 375 and 750).
    /// </summary>
    public static int Milliseconds(int bits)
    {
        var halvings = 12 - Clamp(bits);
        return (750 + (1 << halvings) - 1) >> halvings;
    }

    /// <summary>
    /// Sixteenths of a degree in hundredths, cut off toward 0: 401 (25.0625 °C) is 2506, -162 (-10.125 °C) -1012.
    /// </summary>
    public static int Hundredths(int sixteenths) => sixteenths * 25 / 4;

    /// <summary>A resolution of 9 to 12 bits.</summary>
    private static int Clamp(int bits) => bits < 9 ? 9 : bits > 12 ? 12 : bits;
}
