using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An NXP (Freescale) MPR121 capacitive touch controller on an I2C bus: twelve electrodes (pads, foil, fruit, wires),
/// each touched or not, at 0x5A (ADDR to GND, the modules' usual wiring), 0x5B (VDD), 0x5C (SDA) or 0x5D (SCL). Make
/// one, <see cref="Open"/> it, then <see cref="Read"/> which electrodes are touched as often as you like:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var pads = new Mpr121(bus: 0);                  // or new Mpr121(bus: 0, Mpr121Address.Vdd)
/// pads.Open();
/// int touched = pads.Read();                      // bit 0 for electrode 0 ... bit 11 for 11; -1 when it does not answer
/// bool three = pads.Touched(3);
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as NXP's datasheet ("MPR121, Proximity Capacitive Touch Sensor Controller", Rev. 4) has it, its
/// register map (table 1): the touch status at 0x00 and 0x01 (electrodes 0 to 11 in bits 0 to 11, OVCF in bit 15), each
/// electrode's filtered data at 0x04 on (10 bits, two bytes, the least significant first) and its baseline at 0x1E on
/// (the upper 8 of 10 bits), the baseline filters at 0x2B to 0x35 (MHD, NHD, NCL, FDL for rising, falling and touched),
/// each electrode's touch and release thresholds at 0x41 on, the debounce at 0x5B, the AFE and filter configurations at
/// 0x5C and 0x5D, the electrode configuration ECR at 0x5E (CL, bits 7:6, how the baseline starts; ELE_EN, bits 3:0, how
/// many electrodes run: 12 and up for all twelve; 0 is stop mode, in which alone the other registers may be written), and
/// the soft reset at 0x80 (0x63). <see cref="Open"/> resets the chip, checks that the filter configuration reads its
/// reset value 0x24 (anything else: false), writes the baseline filters, a touch threshold of 12 and a release threshold
/// of 6 for every electrode, no debounce, 16 µA and 6 samples (0x5C = 0x10), 0.5 µs, 4 samples and 1 ms (0x5D = 0x20),
/// then ECR 0x8C: twelve electrodes, the baseline starting from the first measurement's five upper bits. These are the
/// values Adafruit's MPR121 library writes for the common modules; the filters' meaning is in NXP's application note
/// AN3891 and the set-up in AN3944.
/// </para>
/// <para>
/// A struct of 3 bytes and no heap: four on a bus. Nothing allocates, nothing waits (but <see cref="Open"/>, 1 ms after
/// the reset) and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// and the data say -1, and <see cref="Touched"/> false. A touch is a fall of the filtered data below the baseline by the
/// touch threshold; <see cref="Thresholds"/> changes both thresholds (smaller is more sensitive), stopping the electrodes
/// for the moment it takes.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="ToElectrodes"/> runs on .NET too.
/// </para>
/// </remarks>
public struct Mpr121
{
    /// <summary>The address of an MPR121 whose ADDR pin is on GND (the modules' usual wiring); 0x5B to 0x5D with it on VDD, SDA or SCL.</summary>
    public const int Address = 0x5A;

    // the registers (datasheet table 1)
    private const int TouchStatus = 0x00;
    private const int FilteredData = 0x04;     // two bytes an electrode
    private const int BaselineData = 0x1E;     // one byte an electrode
    private const int Filters = 0x2B;          // MHDR to FDLT: 11 registers
    private const int Thresholds0 = 0x41;      // touch, release, for each of the 13
    private const int Debounce = 0x5B;         // then CONFIG1 (0x5C) and CONFIG2 (0x5D)
    private const int FilterConfiguration = 0x5D;
    private const int ElectrodeConfiguration = 0x5E;
    private const int SoftReset = 0x80;

    private const int ResetValue = 0x24;       // CONFIG2 (0x5D) after a reset
    private const int Run12 = 0x8C;            // ECR: CL 10, ELEPROX 0, ELE_EN 12

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;

    /// <summary>
    /// The MPR121 at <paramref name="address"/> (0x5A to 0x5D) on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets
    /// up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mpr121(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The MPR121 on <paramref name="bus"/> whose ADDR pin is wired to what <paramref name="address"/> says:
    /// <c>new Mpr121(bus: 0, Mpr121Address.Vdd)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mpr121(int bus, Mpr121Address address)
        : this(bus, (int)address)
    {
    }

    /// <summary>
    /// Resets the chip, checks it, and starts all twelve electrodes with a touch threshold of <paramref name="touch"/> and
    /// a release threshold of <paramref name="release"/> (12 and 6 unless said; 1 to 255). True when an MPR121 answered;
    /// false when nothing answers or another chip does, and then <see cref="Read"/> says -1.
    /// </summary>
    public bool Open(int touch = 12, int release = 6)
    {
        _open = false;
        Span<byte> one = stackalloc byte[1];
        if (!I2cRegisters.Write(_bus, _address, SoftReset, 0x63))
        {
            return false;
        }

        Timing.DelayMilliseconds(1);
        if (!I2cRegisters.Read(_bus, _address, FilterConfiguration, one) || one[0] != ResetValue)
        {
            return false;
        }

        // the baseline filters, rising (MHD, NHD, NCL, FDL), falling, then touched (NHD, NCL, FDL)
        Span<byte> filters = stackalloc byte[12];
        filters[0] = Filters;
        filters[1] = 0x01;
        filters[2] = 0x01;
        filters[3] = 0x0E;
        filters[4] = 0x00;
        filters[5] = 0x01;
        filters[6] = 0x05;
        filters[7] = 0x01;
        filters[8] = 0x00;
        filters[9] = 0x00;
        filters[10] = 0x00;
        filters[11] = 0x00;

        // no debounce, CONFIG1 16 uA and 6 samples, CONFIG2 0.5 us, 4 samples, 1 ms
        Span<byte> configuration = stackalloc byte[4];
        configuration[0] = Debounce;
        configuration[1] = 0x00;
        configuration[2] = 0x10;
        configuration[3] = 0x20;
        if (!I2c.Write(_bus, _address, filters) || !WriteThresholds(touch, release) || !I2c.Write(_bus, _address, configuration)
            || !I2cRegisters.Write(_bus, _address, ElectrodeConfiguration, Run12))
        {
            return false;
        }

        _open = true;
        return true;
    }

    /// <summary>
    /// Which electrodes are touched: bit 0 for electrode 0 to bit 11 for electrode 11; -1 before <see cref="Open"/> or when
    /// the chip does not answer.
    /// </summary>
    public readonly int Read()
    {
        Span<byte> status = stackalloc byte[2];
        return _open && I2cRegisters.Read(_bus, _address, TouchStatus, status) ? ToElectrodes(status[0], status[1]) : -1;
    }

    /// <summary>Whether <paramref name="electrode"/> (0 to 11) is touched; false for another, or when the chip does not answer.</summary>
    public readonly bool Touched(int electrode)
    {
        var touched = Read();
        return (uint)electrode < 12 && touched >= 0 && ((touched >> electrode) & 1) != 0;
    }

    /// <summary>
    /// <paramref name="electrode"/>'s filtered data (0 to 11), 0 to 1023: it falls when a finger comes near; -1 for another
    /// electrode, before <see cref="Open"/> or when the chip does not answer.
    /// </summary>
    public readonly int Filtered(int electrode)
    {
        Span<byte> data = stackalloc byte[2];
        return _open && (uint)electrode < 12 && I2cRegisters.Read(_bus, _address, FilteredData + 2 * electrode, data)
            ? (data[1] & 0x03) << 8 | data[0]
            : -1;
    }

    /// <summary>
    /// <paramref name="electrode"/>'s baseline (0 to 11), 0 to 1020 (the chip keeps its upper 8 bits): the filtered data
    /// with nothing near; -1 for another electrode, before <see cref="Open"/> or when the chip does not answer.
    /// </summary>
    public readonly int Baseline(int electrode)
    {
        Span<byte> data = stackalloc byte[1];
        return _open && (uint)electrode < 12 && I2cRegisters.Read(_bus, _address, BaselineData + electrode, data) ? data[0] << 2 : -1;
    }

    /// <summary>
    /// Changes every electrode's touch threshold to <paramref name="touch"/> and release threshold to
    /// <paramref name="release"/> (1 to 255): stop mode, the thresholds, then the electrodes running again. True when the
    /// chip took them.
    /// </summary>
    public readonly bool Thresholds(int touch, int release) =>
        _open && I2cRegisters.Write(_bus, _address, ElectrodeConfiguration, 0) && WriteThresholds(touch, release)
        && I2cRegisters.Write(_bus, _address, ElectrodeConfiguration, Run12);

    /// <summary>
    /// The touched electrodes from the two status bytes (0x00 and 0x01): bits 0 to 11, the proximity and OVCF bits
    /// dropped. 0x05, 0x10 is 5 (electrodes 0 and 2).
    /// </summary>
    public static int ToElectrodes(byte low, byte high) => (high & 0x0F) << 8 | low;

    /// <summary>The 26 threshold registers from 0x41 (touch, release, for electrodes 0 to 11 and the proximity one), in one transfer.</summary>
    private readonly bool WriteThresholds(int touch, int release)
    {
        Span<byte> thresholds = stackalloc byte[27];
        thresholds[0] = Thresholds0;
        for (var i = 1; i < 27; i += 2)
        {
            thresholds[i] = (byte)Math.Clamp(touch, 1, 255);
            thresholds[i + 1] = (byte)Math.Clamp(release, 1, 255);
        }

        return I2c.Write(_bus, _address, thresholds);
    }
}

/// <summary>Where an MPR121 answers, by what its ADDR pin is wired to (NXP's datasheet, "Serial Communication": four addresses).</summary>
public enum Mpr121Address
{
    /// <summary>ADDR to GND (the modules' usual wiring): address 90, which modules write 0x5A (<see cref="Mpr121.Address"/>).</summary>
    Gnd = 0x5A,

    /// <summary>ADDR to VDD: address 91 (0x5B).</summary>
    Vdd = 0x5B,

    /// <summary>ADDR to SDA: address 92 (0x5C).</summary>
    Sda = 0x5C,

    /// <summary>ADDR to SCL: address 93 (0x5D).</summary>
    Scl = 0x5D,
}
