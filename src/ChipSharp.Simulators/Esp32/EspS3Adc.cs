using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32-S3's SAR ADCs read one at a time through their RTC controllers, and its temperature sensor, in SENS (at
/// 0x6000_8800; registers by the SVD, behaviour as ESP-IDF's hal/esp32s3 adc_ll.h and temperature_sensor_ll.h drive them).
/// A conversion of ADC1 starts when SENS_SAR_MEAS1_CTRL2's MEAS1_START_SAR goes from 0 to 1 with MEAS1_START_FORCE set
/// (software, not the ULP), on the channel SAR1_EN_PAD's lowest set bit names (channel n is GPIO n + 1); after a
/// conversion's time (12 microseconds) MEAS1_DONE_SAR is set and MEAS1_DATA_SAR holds the 12-bit result, the voltage on the
/// pin (<see cref="AnalogInputs"/>, from --adc) at the channel's attenuation (SENS_SAR_ATTEN1, two bits a channel) as ESP-IDF
/// converts it for the S3 (Vout = Dout * Vmax / Dmax, Dmax 4095, Vmax 950, 1250, 1750 and 3100 mV for 0, 2.5, 6 and
/// 12 dB: its ADC guide), inverted when SAR1_DATA_INV is set. ADC2 is the same in MEAS2_CTRL2, SAR2_EN_PAD and ATTEN2 (its
/// channel n is GPIO n + 11), its result's flag bits 0 (the arbiter always grants the RTC controller here: no radio). The
/// converters read 0 until the program has powered the SAR as ESP-IDF does (SENS_SAR_POWER_XPD_SAR's FORCE_XPD_SAR 3 and
/// SENS_SAR_PERI_CLK_GATE_CONF's SARADC_CLK_EN). SENS_SAR_SLAVE_ADDR1's MEAS_STATUS reads idle. A conversion before which
/// the SAR block on the analog I2C bus (<see cref="EspS3AnalogI2c"/>) does not hold what ESP-IDF writes before every
/// reading (adc_oneshot_read: adc_hal_calibration_init's DREF 4 and adc_set_hw_calibration_code's initial code of the
/// eFuses, for the unit and the channel's attenuation) reads the same, but chipsim says, once a unit, that a chip's
/// reading would be off. The temperature sensor (SENS_SAR_TSENS_CTRL's POWER_UP, with its clock, TSENS_CLK_EN) reads the
/// chip at 25 degrees Celsius through the range TSENS_DAC sets (ESP-IDF's temperature_sensor_periph.c: 15 is the offset
/// 0, 11 and 10 are 1 and 2, 7 and 5 are -1 and -2; each step of offset about 28 degrees): 104 counts at the offset 0,
/// as celsius = 0.4386 * count - 27.88 * offset - 20.52; a TSENS_DAC of none of those (0 after reset) reads as the offset
/// 0, with a line once that says a chip's would not. TSENS_READY is set while DUMP_OUT is.
/// </summary>
internal sealed class EspS3Adc(SimulatedChip chip, AnalogInputs inputs, EspS3AnalogI2c analog)
{
    private const uint Reader1Ctrl = 0x00, Meas1Ctrl2 = 0x0C, Atten1 = 0x14, Reader2Ctrl = 0x24, Meas2Ctrl2 = 0x30,
        Atten2 = 0x38, PowerXpdSar = 0x3C, SlaveAddr1 = 0x40, TsensCtrl = 0x50, TsensCtrl2 = 0x54, PeriClkGateConf = 0x104;
    private const uint StartSar = 1u << 17, StartForce = 1u << 18, Done = 1u << 16;
    private const long ConversionTicks = 12 * SimulatedChip.TicksPerSecond / 1_000_000;

    /// <summary>The volts 4095 is at each attenuation (ESP-IDF's ADC guide for the S3).</summary>
    private static readonly double[] FullScaleVolts = [0.95, 1.25, 1.75, 3.1];

    private readonly Dictionary<uint, uint> _registers = new()
    {
        [Reader1Ctrl] = 0x2004_0002, [Atten1] = 0xFFFF_FFFF, [Reader2Ctrl] = 0x4005_0002, [Atten2] = 0xFFFF_FFFF,
        [TsensCtrl] = 0x0001_9000, [TsensCtrl2] = 0x0000_4002,
    };

    private readonly Unit[] _units = [new(), new()];
    private bool _rangePrinted;

    /// <summary>The analog inputs' pins by name: ADC1's channels 0-9 (GPIO1-GPIO10), then ADC2's (GPIO11-GPIO20).</summary>
    public static IReadOnlyList<string> Pins { get; } = [.. Enumerable.Range(1, 20).Select(n => "GPIO" + n)];

    /// <summary>The volts a reading of 4096 would be at 12 dB: 3.1 V is 4095.</summary>
    public const double ReferenceVolts = 3.1 * 4096 / 4095;

    /// <summary>Whether SENS's register at <paramref name="offset"/> is one this model keeps (the others are the chip's).</summary>
    public static bool Owns(uint offset) => offset < 0x200;

    public uint Read(uint offset)
    {
        Settle();
        switch (offset)
        {
            case Meas1Ctrl2:
            case Meas2Ctrl2:
                var unit = _units[offset == Meas1Ctrl2 ? 0 : 1];
                return (_registers.GetValueOrDefault(offset) & ~0x1_FFFFu) | (unit.Done ? Done : 0) | unit.Result;
            case SlaveAddr1:
                return _registers.GetValueOrDefault(offset) & ~(0xFFu << 22); // MEAS_STATUS: idle
            case TsensCtrl:
                var control = _registers.GetValueOrDefault(TsensCtrl);
                var on = (control & (1u << 22)) != 0 && (_registers.GetValueOrDefault(PeriClkGateConf) & (1u << 29)) != 0;
                return (control & ~0x1FFu) | (on ? SensorCounts() : 0u) | (on && (control & (1u << 24)) != 0 ? 1u << 8 : 0u);
            default:
                return _registers.GetValueOrDefault(offset);
        }
    }

    public void Write(uint offset, uint value)
    {
        Settle();
        if (offset is Meas1Ctrl2 or Meas2Ctrl2)
        {
            var rising = (value & StartSar) != 0 && (_registers.GetValueOrDefault(offset) & StartSar) == 0;
            _registers[offset] = value & ~0x1_FFFFu;
            var number = offset == Meas1Ctrl2 ? 0 : 1;
            if (rising && (value & StartForce) != 0)
            {
                Convert(number, value);
            }
            else if ((value & StartSar) == 0)
            {
                _units[number].Done = false;
            }

            return;
        }

        _registers[offset] = value;
    }

    private void Settle()
    {
        foreach (var unit in _units)
        {
            if (!unit.Done && chip.Ticks >= unit.DoneAt)
            {
                unit.Done = true;
                unit.DoneAt = long.MaxValue;
            }
        }
    }

    /// <summary>The temperature sensor's reading of 25 degrees Celsius through the range TSENS_DAC sets.</summary>
    private uint SensorCounts()
    {
        int? offset = analog.TsensDac switch { 5 => -2, 7 => -1, 15 => 0, 11 => 1, 10 => 2, _ => null };
        if (offset is null && !_rangePrinted)
        {
            _rangePrinted = true;
            chip.Print($"the temperature sensor read with TSENS_DAC {analog.TsensDac}, none of ESP-IDF's ranges (15 for -10 to " +
                "80 degrees Celsius, the offset 0: temperature_sensor_periph.c): chipsim reads it as the offset 0, a chip " +
                "would not");
        }

        return (uint)Math.Round((25 + 20.52 + 27.88 * (offset ?? 0)) / 0.4386);
    }

    private void Convert(int number, uint control)
    {
        var unit = _units[number];
        var pads = (control >> 19) & 0xFFF;
        var channel = pads == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount(pads);
        var powered = ((_registers.GetValueOrDefault(PowerXpdSar) >> 29) & 3) == 3 &&
            (_registers.GetValueOrDefault(PeriClkGateConf) & (1u << 30)) != 0;
        unit.Result = 0;
        if (powered && channel is >= 0 and < 10)
        {
            var attenuation = (int)((_registers.GetValueOrDefault(number == 0 ? Atten1 : Atten2) >> (2 * channel)) & 3);
            var code = EspS3AnalogI2c.InitialCode(number, attenuation);
            if ((analog.Dref(number) != 4 || analog.Code(number) != code) && !unit.UncalibratedPrinted)
            {
                unit.UncalibratedPrinted = true;
                chip.Print($"SAR ADC{number + 1} converts without what ESP-IDF writes before a reading (DREF 4 and the " +
                    $"eFuses' initial code {code} at the channel's attenuation, over the analog I2C bus): DREF " +
                    $"{analog.Dref(number)} and code {analog.Code(number)} here, so a chip's reading would be off");
            }

            var volts = inputs.Volts(Pins[10 * number + channel]);
            var reading = (uint)Math.Clamp(Math.Floor(volts / FullScaleVolts[attenuation] * 4095), 0, 4095);
            var inverted = (_registers.GetValueOrDefault(number == 0 ? Reader1Ctrl : Reader2Ctrl) & (number == 0 ? 1u << 28 : 1u << 29)) != 0;
            unit.Result = inverted ? 4095 - reading : reading;
        }

        unit.Done = false;
        unit.DoneAt = chip.Ticks + ConversionTicks;
    }

    private sealed class Unit
    {
        public bool Done { get; set; }

        public long DoneAt { get; set; } = long.MaxValue;

        public uint Result { get; set; }

        public bool UncalibratedPrinted { get; set; }
    }
}
