namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// Where an ESP32's or an ESP32-S3's GPIO matrix and IO MUX keep what <see cref="EspGpio"/> models (their SVDs, ESP-IDF's
/// io_mux_reg.h and gpio_ll.h): the pins, the offsets of the PRO CPU's interrupt status registers, of GPIO_PINn,
/// FUNCn_IN_SEL_CFG and FUNCn_OUT_SEL_CFG, each pin's IO MUX register, the IO MUX function that is GPIO (and the pins
/// whose function 0 is a GPIO too), GPIO_PINn's INT_ENA bits for the PRO CPU's interrupt and NMI, and the ESP32's RTC pads.
/// </summary>
internal sealed record EspGpioLayout
{
    /// <summary>The ESP32 (ESP32-D0WD, as the DevKitC's WROOM-32 has it): GPIO0-19, 21-23, 25-27 and 32-39 (34-39 input only).</summary>
    public static EspGpioLayout Esp32 { get; } = new()
    {
        Pins = Mask(Enumerable.Range(0, 20).Concat([21, 22, 23, 25, 26, 27]).Concat(Enumerable.Range(32, 8))),
        InputOnly = Mask(Enumerable.Range(34, 6)),
        PcpuInt = 0x68,
        PcpuNmiInt = 0x6C,
        PcpuInt1 = 0x7C,
        PcpuNmiInt1 = 0x80,
        Pin0 = 0x88,
        FuncIn0 = 0x130,
        FuncOut0 = 0x530,
        IoMux = new Dictionary<int, uint>
        {
            [0] = 0x44, [1] = 0x88, [2] = 0x40, [3] = 0x84, [4] = 0x48, [5] = 0x6C, [6] = 0x60, [7] = 0x64, [8] = 0x68,
            [9] = 0x54, [10] = 0x58, [11] = 0x5C, [12] = 0x34, [13] = 0x38, [14] = 0x30, [15] = 0x3C, [16] = 0x4C,
            [17] = 0x50, [18] = 0x70, [19] = 0x74, [21] = 0x7C, [22] = 0x80, [23] = 0x8C, [25] = 0x24, [26] = 0x28,
            [27] = 0x2C, [32] = 0x1C, [33] = 0x20, [34] = 0x14, [35] = 0x18, [36] = 0x04, [37] = 0x08, [38] = 0x0C,
            [39] = 0x10,
        },
        GpioFunction = 2,
        Function0Gpio = Mask([0, 2, 4, 5, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33, 34, 35, 36, 37, 38, 39]),
        CpuInterruptBit = 15,
        CpuNmiBit = 16,
        PinCount = 40,
        Strap = 0x13,
        // ESP-IDF's soc/esp32 rtc_io_periph.c (rtc_io_desc) and the SVD's RTCIO registers: TOUCH_PADn (MUX_SEL 19, RUE 27,
        // RDE 28), PAD_DACn (17, 27), XTAL_32K_PAD's X32P (17, 22) and X32N (18, 27), ADC_PAD and SENSOR_PADS (no pulls)
        RtcPads = new Dictionary<int, EspRtcPad>
        {
            [0] = new(0x98, 19, 27), [2] = new(0x9C, 19, 27), [4] = new(0x94, 19, 27), [12] = new(0xA8, 19, 27),
            [13] = new(0xA4, 19, 27), [14] = new(0xAC, 19, 27), [15] = new(0xA0, 19, 27), [25] = new(0x84, 17, 27),
            [26] = new(0x88, 17, 27), [27] = new(0xB0, 19, 27), [32] = new(0x8C, 17, 22), [33] = new(0x8C, 18, 27),
            [34] = new(0x80, 29, 0), [35] = new(0x80, 28, 0), [36] = new(0x7C, 27, 0), [37] = new(0x7C, 26, 0),
            [38] = new(0x7C, 25, 0), [39] = new(0x7C, 24, 0),
        },
    };

    /// <summary>
    /// The ESP32-C6: GPIO0-30 in one bank, its registers where the S3 has them (the C3's layout: GPIO_PCPU_INT 0x5C,
    /// GPIO_PIN0 0x74, FUNC0_IN_SEL_CFG 0x154, FUNC0_OUT_SEL_CFG 0x554; its SVD, ESP-IDF's soc/esp32c6 gpio_struct.h), each
    /// pin's IO MUX register at 0x04 + 4n (io_mux_reg.h), PIN_FUNC_GPIO 1 and function 0 a GPIO on GPIO0-3, 8-15 and 27
    /// (FUNC_..._GPIOn_0), INT_ENA's CPU bit 13 and NMI bit 14, an 8-bit OUT_SEL whose simple GPIO output is 128
    /// (SIG_GPIO_OUT_IDX); GPIO_STRAP (0x38) reads 0 (the latch of the strapping pins is not modelled), GPIO_DATE the
    /// SVD's reset value.
    /// </summary>
    public static EspGpioLayout Esp32c6 { get; } = new()
    {
        Pins = Mask(Enumerable.Range(0, 31)),
        InputOnly = 0,
        PcpuInt = 0x5C,
        PcpuNmiInt = 0x60,
        PcpuInt1 = 0x68,
        PcpuNmiInt1 = 0x6C,
        Pin0 = 0x74,
        FuncIn0 = 0x154,
        FuncOut0 = 0x554,
        IoMux = Enumerable.Range(0, 31).ToDictionary(n => n, n => 0x04 + 4 * (uint)n),
        GpioFunction = 1,
        Function0Gpio = Mask([0, 1, 2, 3, 8, 9, 10, 11, 12, 13, 14, 15, 27]),
        CpuInterruptBit = 13,
        CpuNmiBit = 14,
        PinCount = 31,
        Strap = 0,
        OutSelBits = 8,
        SimpleOutput = 128,
        DateOffset = 0x6FC,
        Date = 0x0220_1120,
    };

    /// <summary>
    /// The ESP32-C3: GPIO0-21 in one bank, the C6's register layout (its SVD: GPIO_PCPU_INT 0x5C, GPIO_PIN0 0x74,
    /// FUNC0_IN_SEL_CFG 0x154, FUNC0_OUT_SEL_CFG 0x554; ESP-IDF's soc/esp32c3 gpio_struct.h), each pin's IO MUX register at
    /// 0x04 + 4n (io_mux_reg.h), PIN_FUNC_GPIO 1 and function 0 a GPIO on GPIO0-3, 8-11, 18 and 19 (FUNC_..._GPIOn_0), an
    /// 8-bit OUT_SEL whose simple GPIO output is 128 (SIG_GPIO_OUT_IDX), and FUNCn_IN_SEL_CFG's 5-bit IN_SEL with the
    /// matrix's bit SEL at bit 6 (the C6's are 6 bits and bit 7); its constant inputs are 0x1E and 0x1F
    /// (GPIO_MATRIX_CONST_ONE_INPUT, _ZERO_INPUT); GPIO_STRAP reads 0, GPIO_DATE the SVD's reset value.
    /// </summary>
    public static EspGpioLayout Esp32c3 { get; } = new()
    {
        Pins = Mask(Enumerable.Range(0, 22)),
        InputOnly = 0,
        PcpuInt = 0x5C,
        PcpuNmiInt = 0x60,
        PcpuInt1 = 0x68,
        PcpuNmiInt1 = 0x6C,
        Pin0 = 0x74,
        FuncIn0 = 0x154,
        FuncOut0 = 0x554,
        IoMux = Enumerable.Range(0, 22).ToDictionary(n => n, n => 0x04 + 4 * (uint)n),
        GpioFunction = 1,
        Function0Gpio = Mask([0, 1, 2, 3, 8, 9, 10, 11, 18, 19]),
        CpuInterruptBit = 13,
        CpuNmiBit = 14,
        PinCount = 26,
        Strap = 0,
        OutSelBits = 8,
        SimpleOutput = 128,
        InSelMatrix = 0x40,
        InSelPinMask = 0x1F,
        DateOffset = 0x6FC,
        Date = 0x0200_6130,
    };

    /// <summary>The ESP32-S3: GPIO0-21 and 26-48 (26-32 the module's flash).</summary>
    public static EspGpioLayout Esp32s3 { get; } = new()
    {
        Pins = Mask(Enumerable.Range(0, 22).Concat(Enumerable.Range(26, 23))),
        InputOnly = 0,
        PcpuInt = 0x5C,
        PcpuNmiInt = 0x60,
        PcpuInt1 = 0x68,
        PcpuNmiInt1 = 0x6C,
        Pin0 = 0x74,
        FuncIn0 = 0x154,
        FuncOut0 = 0x554,
        IoMux = Enumerable.Range(0, 22).Concat(Enumerable.Range(26, 23)).ToDictionary(n => n, n => 0x04 + 4 * (uint)n),
        GpioFunction = 1,
        Function0Gpio = Mask(Enumerable.Range(0, 22).Concat(Enumerable.Range(33, 6)).Concat([45, 46])),
        CpuInterruptBit = 13,
        CpuNmiBit = 14,
        PinCount = 54,
        Strap = 0x08,
        DateOffset = 0x6FC,
        Date = 0x0190_7040,
        IoMuxDate = 0x0210_1220,
    };

    /// <summary>The pins the chip has, a bit each.</summary>
    public required ulong Pins { get; init; }

    /// <summary>The pins that have no output driver.</summary>
    public required ulong InputOnly { get; init; }

    /// <summary>GPIO_PCPU_INT, GPIO_PCPU_NMI_INT and their registers for pins 32 on.</summary>
    public required int PcpuInt { get; init; }

    public required int PcpuNmiInt { get; init; }

    public required int PcpuInt1 { get; init; }

    public required int PcpuNmiInt1 { get; init; }

    /// <summary>GPIO_PIN0's offset (GPIO_PINn at 4n more), GPIO_FUNC0_IN_SEL_CFG's (256 signals), GPIO_FUNC0_OUT_SEL_CFG's.</summary>
    public required int Pin0 { get; init; }

    public required int FuncIn0 { get; init; }

    public required int FuncOut0 { get; init; }

    /// <summary>Each pin's IO MUX register, by its offset in IO_MUX.</summary>
    public required IReadOnlyDictionary<int, uint> IoMux { get; init; }

    /// <summary>The IO MUX function (MCU_SEL) that is the pin's GPIO, on every pin (ESP-IDF's PIN_FUNC_GPIO).</summary>
    public required uint GpioFunction { get; init; }

    /// <summary>The pins whose function 0 is their GPIO too.</summary>
    public required ulong Function0Gpio { get; init; }

    /// <summary>GPIO_PINn's bits that let the pin's interrupt into the PRO CPU's interrupt and its NMI.</summary>
    public required int CpuInterruptBit { get; init; }

    public required int CpuNmiBit { get; init; }

    /// <summary>How many GPIO_PINn and FUNCn_OUT_SEL_CFG registers there are.</summary>
    public required int PinCount { get; init; }

    /// <summary>GPIO_STRAP: the strapping pins as the ROM latched them (SPI flash boot).</summary>
    public required uint Strap { get; init; }

    /// <summary>
    /// The ESP32's RTC pads (an RTC GPIO too), by GPIO number: their pulls are RTCIO's alone (ESP32 errata GPIO-3.6: on these
    /// pads IO MUX's FUN_WPU and FUN_WPD do nothing), and while MUX_SEL is set the pad is the RTC's, not the GPIO's. None on
    /// the S3, whose IO MUX has every pad's pulls.
    /// </summary>
    public IReadOnlyDictionary<int, EspRtcPad> RtcPads { get; init; } = new Dictionary<int, EspRtcPad>();

    /// <summary>
    /// The width of GPIO_FUNCn_OUT_SEL_CFG's OUT_SEL, in bits: 9 on the ESP32 and the S3 (INV_SEL bit 9, OEN_SEL bit 10),
    /// 8 on the C6 (INV_SEL bit 8, OEN_SEL bit 9; ESP-IDF's gpio_struct.h for each).
    /// </summary>
    public int OutSelBits { get; init; } = 9;

    /// <summary>OUT_SEL's simple GPIO output, GPIO_OUT's bit (SIG_GPIO_OUT_IDX: 256 on the ESP32 and the S3, 128 on the C6), which it resets to.</summary>
    public uint SimpleOutput { get; init; } = 256;

    /// <summary>OUT_SEL's mask.</summary>
    public uint OutSelMask => (1u << OutSelBits) - 1;

    /// <summary>
    /// GPIO_FUNCn_IN_SEL_CFG's bit that takes the signal from the matrix (SIG_IN_SEL, SEL): bit 7 on the ESP32, the S3 and
    /// the C6, bit 6 on the C3.
    /// </summary>
    public uint InSelMatrix { get; init; } = 0x80;

    /// <summary>GPIO_FUNCn_IN_SEL_CFG's IN_SEL, the pin: 6 bits on the ESP32, the S3 and the C6, 5 on the C3.</summary>
    public uint InSelPinMask { get; init; } = 0x3F;

    /// <summary>GPIO's and IO_MUX's date registers (the S3's; the ESP32's GPIO has none).</summary>
    public int DateOffset { get; init; } = -1;

    public uint Date { get; init; }

    public uint IoMuxDate { get; init; }

    private static ulong Mask(IEnumerable<int> pins) => pins.Aggregate(0UL, (mask, pin) => mask | (1UL << pin));
}

/// <summary>
/// What a peripheral does with a pin whose output it has (its signal selected in the GPIO matrix, or its IO MUX function
/// chosen): drives it at <paramref name="High"/>, measured as PWM when <paramref name="PwmPeriodTicks"/> is above 0 (an LEDC
/// channel's), or lets it go (<paramref name="Released"/>: an open-drain line, I2C's, which the pull holds high).
/// </summary>
internal readonly record struct EspDrive(bool High, long PwmPeriodTicks = 0, bool Released = false);

/// <summary>
/// An ESP32 RTC pad's side in RTCIO: <paramref name="Register"/> its register's offset there, <paramref name="Mux"/> the bit
/// of its MUX_SEL (set: the RTC's pad), <paramref name="Pull"/> its pull-up's bit (RUE; the pull-down's, RDE, is the one
/// above), 0 for a pad without pulls.
/// </summary>
internal sealed record EspRtcPad(uint Register, int Mux, int Pull);

/// <summary>
/// The GPIO matrix and IO MUX of the ESP32 (TRM v5, chapter 4 IO_MUX and GPIO Matrix) and the ESP32-S3 (TRM, chapter 6),
/// for plain I/O (<see cref="EspGpioLayout"/> gives where each keeps its registers). A pin is a GPIO output when its IO
/// MUX function (MCU_SEL) is its GPIO (ESP-IDF's PIN_FUNC_GPIO; function 0 on the pins where it is a GPIO too), its
/// GPIO_FUNCn_OUT_SEL_CFG selects 256 (the simple GPIO output: GPIO_OUT's bit, inverted by INV_SEL) and GPIO_ENABLE's
/// bit is set; GPIO_PINn's PAD_DRIVER makes it open-drain; an input-only pin (the ESP32's GPIO34-39) never drives.
/// GPIO_OUT, GPIO_ENABLE (and their W1TS, W1TC, and their *1 registers for pins 32 on), GPIO_IN and GPIO_IN1 (the pins'
/// levels where IO MUX's FUN_IE is on, else 0), the pad's pulls in IO MUX (FUN_WPU, FUN_WPD): an input nothing drives
/// reads high with its pull-up, low with its pull-down (or with neither), and an --input's level whatever its pulls; on
/// the ESP32's RTC pads the pulls are RTCIO's (RUE, RDE), as on the chip (ESP32 errata GPIO-3.6), and a pad whose MUX_SEL
/// is set is the RTC's (the GPIO neither drives nor reads it).
/// GPIO_PINn's INT_TYPE (1 rising, 2 falling, 3 both edges, 4 low level, 5 high level) sets the pin's bit of GPIO_STATUS
/// (W1TS, W1TC; STATUS1), and INT_ENA's PRO CPU bit lets it into GPIO_PCPU_INT and the interrupt source GPIO, its NMI bit
/// into GPIO_PCPU_NMI_INT and GPIO_NMI. The input selections (FUNCn_IN_SEL_CFG) and the other registers only keep what is
/// written. As the ROM leaves the chip, every pin is an input with FUN_IE on and MCU_SEL 0, and no pull (the reset values
/// of the ESP32's strapping pins' pulls are not modelled).
/// <para>
/// The peripherals' side (the ESP32's: a chip that sets <see cref="Peripheral"/>). A pin whose GPIO_FUNCn_OUT_SEL_CFG
/// selects a peripheral's output signal (not 256) while its IO MUX function is the GPIO, or whose IO MUX function is
/// another, carries what the peripheral does with it (<see cref="EspDrive"/>): driven, with OEN_SEL 0 when the peripheral
/// says so and with OEN_SEL 1 when GPIO_ENABLE's bit does (TRM v5, 4.3.3), its level inverted by INV_SEL; a PWM signal is
/// measured as PWM. A peripheral's input signal reads the pin its GPIO_FUNCn_IN_SEL_CFG names while SIG_IN_SEL (bit 7) is
/// set (0x30 and 0x38: the constants 0 and 1), else its IO MUX function's pad (<see cref="InputPin"/>).
/// </para>
/// </summary>
internal sealed class EspGpio
{
    private readonly EspGpioLayout _layout;
    private readonly GpioPort[] _ports;
    private readonly uint[] _pin;
    private readonly uint[] _outSel;
    private readonly Dictionary<int, uint> _ioMux = [];
    private readonly Dictionary<uint, int> _ioMuxPins = [];
    private readonly Dictionary<uint, uint> _other = [];
    private readonly Dictionary<uint, uint> _rtcIo = [];
    private readonly bool[] _driven;
    private readonly bool[] _drivenHigh;
    private ulong _out, _enable, _status, _levels;

    public EspGpio(SimulatedChip chip, EspGpioLayout layout)
    {
        _layout = layout;
        _pin = new uint[layout.PinCount];
        _outSel = new uint[layout.PinCount];
        _driven = new bool[layout.PinCount];
        _drivenHigh = new bool[layout.PinCount];
        Array.Fill(_outSel, layout.SimpleOutput);
        _ports = [.. Enumerable.Range(0, 7).Select(p => new GpioPort(chip, (char)('A' + p), (byte)(layout.Pins >> (8 * p)), 8 * p))];
        for (var p = 0; p < _ports.Length; p++)
        {
            var first = p * 8;
            _ports[p].LevelChanged = (bit, high) => LevelChanged(first + bit, high);
        }

        foreach (var (n, offset) in layout.IoMux)
        {
            _ioMux[n] = (2u << 10) | (1u << 9);
            _ioMuxPins[offset] = n;
        }

        Apply();
    }

    public IReadOnlyList<GpioPort> Ports => _ports;

    /// <summary>Called when GPIO_STATUS or what lets it in may have changed.</summary>
    public Action? Changed { get; set; }

    /// <summary>
    /// What a peripheral does with a pin whose output it has: given the pin, its IO MUX function and its OUT_SEL (the
    /// signal), null when no peripheral has it. Null on a chip whose peripherals do not reach the pins (the S3's here).
    /// </summary>
    public Func<int, uint, uint, EspDrive?>? Peripheral { get; set; }

    /// <summary>A peripheral's output changed: the pins that carry it follow.</summary>
    public void SignalChanged()
    {
        Apply();
        SetLevelStatus();
        Changed?.Invoke();
    }

    /// <summary>Whether a pin carries the output signal <paramref name="signal"/> through the GPIO matrix.</summary>
    public bool OutputRouted(int signal)
    {
        for (var n = 0; n < _outSel.Length; n++)
        {
            if (Has(n) && (_layout.InputOnly & (1UL << n)) == 0 && IsGpio(n) && !RtcOwned(n) && (_outSel[n] & _layout.OutSelMask) == signal)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The pin the input signal <paramref name="signal"/> reads through the GPIO matrix (its IN_SEL with SIG_IN_SEL set),
    /// -2 for one of the matrix's constants (0x30, 0x38), or -1 when it reads its IO MUX function's pad instead (SIG_IN_SEL
    /// clear).
    /// </summary>
    public int InputPin(int signal)
    {
        var value = _other.GetValueOrDefault((uint)(_layout.FuncIn0 + 4 * signal));
        if ((value & _layout.InSelMatrix) == 0)
        {
            return -1;
        }

        var pin = (int)(value & _layout.InSelPinMask);
        return Has(pin) ? pin : -2;
    }

    /// <summary>The pin's IO MUX function (MCU_SEL), or -1 while an RTC pad is the RTC's.</summary>
    public int Function(int n) => !_ioMux.TryGetValue(n, out var mux) || RtcOwned(n) ? -1 : (int)((mux >> 12) & 7);

    /// <summary>Whether GPIOn is a pin of the chip.</summary>
    public bool Has(int n) => n is >= 0 and < 64 && (_layout.Pins & (1UL << n)) != 0;

    /// <summary>The interrupt sources GPIO and GPIO_NMI: a pin's status bit with its PRO CPU interrupt (or NMI) on.</summary>
    public bool InterruptPending => (_status & Enabled(_layout.CpuInterruptBit)) != 0;

    public bool NmiPending => (_status & Enabled(_layout.CpuNmiBit)) != 0;

    /// <summary>Whether a pin's interrupt is on, so that an input to come could raise it.</summary>
    public bool InterruptsOn
    {
        get
        {
            for (var n = 0; n < _pin.Length; n++)
            {
                if ((_pin[n] & ((1u << _layout.CpuInterruptBit) | (1u << _layout.CpuNmiBit))) != 0 && ((_pin[n] >> 7) & 7) is >= 1 and <= 5)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private ulong Enabled(int bit)
    {
        ulong mask = 0;
        for (var n = 0; n < _pin.Length; n++)
        {
            mask |= (ulong)((_pin[n] >> bit) & 1) << n;
        }

        return mask;
    }

    /// <summary>GPIO_IN (and IN1): the levels of the pins whose input is on.</summary>
    private ulong In
    {
        get
        {
            ulong enabled = 0;
            foreach (var (n, value) in _ioMux)
            {
                enabled |= (ulong)((value >> 9) & 1 & (RtcOwned(n) ? 0u : 1u)) << n;
            }

            return _levels & enabled;
        }
    }

    public uint Read(uint offset)
    {
        var l = _layout;
        switch (offset)
        {
            case 0x04: return (uint)_out;
            case 0x10: return (uint)(_out >> 32);
            case 0x20: return (uint)_enable;
            case 0x2C: return (uint)(_enable >> 32);
            case 0x38: return l.Strap;
            case 0x3C: return (uint)In;
            case 0x40: return (uint)(In >> 32);
            case 0x44: return (uint)_status;
            case 0x50: return (uint)(_status >> 32);
        }

        var o = (int)offset;
        if (o == l.DateOffset)
        {
            return l.Date;
        }

        if (o == l.PcpuInt || o == l.PcpuInt1)
        {
            var value = _status & Enabled(l.CpuInterruptBit);
            return (uint)(o == l.PcpuInt ? value : value >> 32);
        }

        if (o == l.PcpuNmiInt || o == l.PcpuNmiInt1)
        {
            var value = _status & Enabled(l.CpuNmiBit);
            return (uint)(o == l.PcpuNmiInt ? value : value >> 32);
        }

        if (o >= l.Pin0 && o < l.Pin0 + 4 * l.PinCount)
        {
            return _pin[(o - l.Pin0) / 4];
        }

        if (o >= l.FuncOut0 && o < l.FuncOut0 + 4 * l.PinCount)
        {
            return _outSel[(o - l.FuncOut0) / 4];
        }

        return _other.GetValueOrDefault(offset);
    }

    public void Write(uint offset, uint value)
    {
        var l = _layout;
        var valid = l.Pins;
        switch (offset)
        {
            case 0x04: _out = ((_out & ~0xFFFF_FFFFUL) | value) & valid; break;
            case 0x08: _out |= value & valid; break;
            case 0x0C: _out &= ~(ulong)value; break;
            case 0x10: _out = ((_out & 0xFFFF_FFFFUL) | ((ulong)value << 32)) & valid; break;
            case 0x14: _out |= ((ulong)value << 32) & valid; break;
            case 0x18: _out &= ~((ulong)value << 32); break;
            case 0x20: _enable = ((_enable & ~0xFFFF_FFFFUL) | value) & valid; break;
            case 0x24: _enable |= value & valid; break;
            case 0x28: _enable &= ~(ulong)value; break;
            case 0x2C: _enable = ((_enable & 0xFFFF_FFFFUL) | ((ulong)value << 32)) & valid; break;
            case 0x30: _enable |= ((ulong)value << 32) & valid; break;
            case 0x34: _enable &= ~((ulong)value << 32); break;
            case 0x44: _status = ((_status & ~0xFFFF_FFFFUL) | value) & valid; break;
            case 0x48: _status |= value & valid; break;
            case 0x4C: _status &= ~(ulong)value; break;
            case 0x50: _status = ((_status & 0xFFFF_FFFFUL) | ((ulong)value << 32)) & valid; break;
            case 0x54: _status |= ((ulong)value << 32) & valid; break;
            case 0x58: _status &= ~((ulong)value << 32); break;
            default:
                var o = (int)offset;
                if (o >= l.Pin0 && o < l.Pin0 + 4 * l.PinCount)
                {
                    _pin[(o - l.Pin0) / 4] = value & 0x3_E79F;
                }
                else if (o >= l.FuncOut0 && o < l.FuncOut0 + 4 * l.PinCount)
                {
                    _outSel[(o - l.FuncOut0) / 4] = value & 0xFFF;
                }
                else
                {
                    _other[offset] = value;
                    return;
                }

                break;
        }

        Apply();
        SetLevelStatus();
        Changed?.Invoke();
    }

    public uint ReadIoMux(uint offset)
    {
        if (_ioMuxPins.TryGetValue(offset, out var n))
        {
            return _ioMux[n];
        }

        return offset == 0x1FC && _layout.IoMuxDate != 0 ? _layout.IoMuxDate : _other.GetValueOrDefault(0x1_0000 + offset);
    }

    public void WriteIoMux(uint offset, uint value)
    {
        if (_ioMuxPins.TryGetValue(offset, out var n))
        {
            _ioMux[n] = value & 0xFFFF;
            Apply();
            SetLevelStatus();
            Changed?.Invoke();
        }
        else
        {
            _other[0x1_0000 + offset] = value;
        }
    }

    /// <summary>RTCIO's registers (the ESP32's): what is written, and the pads' pulls and MUX_SEL from it.</summary>
    public uint ReadRtcIo(uint offset) => _rtcIo.GetValueOrDefault(offset);

    public void WriteRtcIo(uint offset, uint value)
    {
        _rtcIo[offset] = value;
        Apply();
        SetLevelStatus();
        Changed?.Invoke();
    }

    /// <summary>Whether the pad is an RTC pad given to the RTC (its MUX_SEL set): the GPIO neither drives nor reads it.</summary>
    private bool RtcOwned(int n) =>
        _layout.RtcPads.TryGetValue(n, out var pad) && (_rtcIo.GetValueOrDefault(pad.Register) & (1u << pad.Mux)) != 0;

    /// <summary>The pad's pulls: an RTC pad's RTCIO RUE and RDE, any other's IO MUX FUN_WPU and FUN_WPD.</summary>
    private (bool Up, bool Down) Pulls(int n)
    {
        if (_layout.RtcPads.TryGetValue(n, out var pad))
        {
            var rtc = _rtcIo.GetValueOrDefault(pad.Register);
            return pad.Pull == 0 ? (false, false) : ((rtc & (1u << pad.Pull)) != 0, (rtc & (1u << (pad.Pull + 1))) != 0);
        }

        var mux = _ioMux.GetValueOrDefault(n);
        return ((mux & (1u << 8)) != 0, (mux & (1u << 7)) != 0);
    }

    /// <summary>Whether the pin's IO MUX function is its GPIO.</summary>
    private bool IsGpio(int n)
    {
        var function = (_ioMux.GetValueOrDefault(n) >> 12) & 7;
        return function == _layout.GpioFunction || (function == 0 && (_layout.Function0Gpio & (1UL << n)) != 0);
    }

    /// <summary>Gives the ports what the registers say each pin does; they print what changed.</summary>
    private void Apply()
    {
        for (var p = 0; p < _ports.Length; p++)
        {
            byte output = 0, direction = 0, pushPull = 0, pullUp = 0, pullDown = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                var n = p * 8 + bit;
                if (!Has(n))
                {
                    continue;
                }

                var mask = (byte)(1 << bit);
                var outSel = n < _outSel.Length ? _outSel[n] : _layout.SimpleOutput;
                var inverted = ((outSel >> _layout.OutSelBits) & 1) != 0;
                if (n < _outSel.Length && PeripheralDrive(n, outSel) is { } peripheral)
                {
                    if (!peripheral.Released && peripheral.PwmPeriodTicks <= 0)
                    {
                        direction |= mask;
                        if (peripheral.High != inverted)
                        {
                            output |= mask;
                        }
                    }
                }
                else
                {
                    if (IsGpio(n) && !RtcOwned(n) && (outSel & _layout.OutSelMask) == _layout.SimpleOutput && (_enable & (1UL << n)) != 0
                        && (_layout.InputOnly & (1UL << n)) == 0)
                    {
                        direction |= mask;
                    }

                    if ((((_out >> n) & 1) != 0) != inverted)
                    {
                        output |= mask;
                    }
                }

                if (n >= _pin.Length || (_pin[n] & 4) == 0)
                {
                    pushPull |= mask;
                }

                var (up, down) = Pulls(n);
                if (up)
                {
                    pullUp |= mask;
                }

                if (down)
                {
                    pullDown |= mask;
                }
            }

            var port = _ports[p];
            port.Output = output;
            port.Direction = direction;
            port.PushPull = pushPull;
            port.PullUp = pullUp;
            port.PullDown = pullDown;
            for (var bit = 0; bit < 8 && Peripheral is not null; bit++)
            {
                var n = p * 8 + bit;
                if (n >= _outSel.Length || !Has(n))
                {
                    continue;
                }

                if (PeripheralDrive(n, _outSel[n]) is { PwmPeriodTicks: > 0 } pwm)
                {
                    var high = pwm.High != (((_outSel[n] >> _layout.OutSelBits) & 1) != 0);
                    if (!_driven[n] || _drivenHigh[n] != high)
                    {
                        _driven[n] = true;
                        _drivenHigh[n] = high;
                        port.DriveFromPeripheral(bit, true, high, pwm.PwmPeriodTicks);
                    }
                }
                else if (_driven[n])
                {
                    _driven[n] = false;
                    port.DriveFromPeripheral(bit, false, false, 1);
                }
            }

            port.Update();
        }

        _levels = 0;
        for (var p = 0; p < _ports.Length; p++)
        {
            _levels |= (ulong)_ports[p].Levels << (8 * p);
        }
    }

    /// <summary>
    /// What a peripheral does with the pin (null for none): its IO MUX function another than the GPIO, or its OUT_SEL a
    /// peripheral's signal; with OEN_SEL set, only while GPIO_ENABLE's bit is. A pin without an output driver has none.
    /// </summary>
    private EspDrive? PeripheralDrive(int n, uint outSel)
    {
        if (Peripheral is null || RtcOwned(n) || (_layout.InputOnly & (1UL << n)) != 0)
        {
            return null;
        }

        var function = (_ioMux.GetValueOrDefault(n) >> 12) & 7;
        if (IsGpio(n) && (outSel & _layout.OutSelMask) == _layout.SimpleOutput)
        {
            return null;
        }

        if (IsGpio(n) && ((outSel >> (_layout.OutSelBits + 1)) & 1) != 0 && (_enable & (1UL << n)) == 0)
        {
            return null;
        }

        return Peripheral(n, IsGpio(n) ? _layout.GpioFunction : function, outSel & _layout.OutSelMask);
    }

    /// <summary>Called when a pin's level changes (the pin, whether it is high now): a peripheral's input that reads it follows.</summary>
    public Action<int, bool>? PinLevelChanged { get; set; }

    private void LevelChanged(int n, bool high)
    {
        PinLevelChanged?.Invoke(n, high);
        _levels = high ? _levels | (1UL << n) : _levels & ~(1UL << n);
        if (n < _pin.Length && (_ioMux.GetValueOrDefault(n) & (1u << 9)) != 0 && !RtcOwned(n))
        {
            var type = (_pin[n] >> 7) & 7;
            if ((type == 1 && high) || (type == 2 && !high) || type == 3)
            {
                _status |= 1UL << n;
            }
        }

        SetLevelStatus();
        Changed?.Invoke();
    }

    /// <summary>The level-triggered pins set their status bit while their level holds.</summary>
    private void SetLevelStatus()
    {
        var levels = In;
        for (var n = 0; n < _pin.Length; n++)
        {
            var type = (_pin[n] >> 7) & 7;
            if ((type == 4 && (levels & (1UL << n)) == 0) || (type == 5 && (levels & (1UL << n)) != 0))
            {
                _status |= 1UL << n;
            }
        }
    }
}
