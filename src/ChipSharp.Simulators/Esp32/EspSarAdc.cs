using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32's two SAR ADCs as their RTC controllers run them (SENS at 0x3FF4_8800; TRM v5, 31.3.4; registers by the SVD;
/// behaviour as ESP-IDF's hal/esp32 adc_ll.h drives them): ADC1's 8 channels on GPIO36, 37, 38, 39, 32, 33, 34 and 35 and
/// ADC2's 10 on GPIO4, 0, 2, 15, 13, 12, 14, 27, 25 and 26 (soc/esp32 adc_channel.h). A conversion starts when
/// SENS_SAR_MEAS_START1's MEAS1_START_SAR goes from 0 to 1 with MEAS1_START_FORCE set (software, not the ULP), of the
/// channel of SAR1_EN_PAD's lowest bit (with SAR1_EN_PAD_FORCE), on the RTC controller (SENS_SAR_READ_CTRL's SAR1_DIG_FORCE
/// 0); ADC2's the same in SENS_SAR_MEAS_START2 and SENS_SAR_READ_CTRL2, and only while APB_CTRL's SARADC_SAR2_MUX gives
/// ADC2 to the digital side's controllers rather than Wi-Fi's power detector. After 20 microseconds MEAS1_DONE_SAR is set
/// and MEAS1_DATA_SAR holds the result: the voltage on the pin (<see cref="AnalogInputs"/>, from --adc) as a part of the
/// channel's full scale at its attenuation (SENS_SAR_ATTEN1/2, two bits a channel), in the width SAR1_SAMPLE_BIT says (9 to
/// 12 bits), the full scales being ESP-IDF's line for each attenuation with the design's Vref of 1100 mV
/// (esp_adc/esp32/adc_cali_line_fitting.c, adc1_vref_atten_scale: 57431, 76236, 105481 and 196602 / 65536 times Vref: 0.96,
/// 1.28, 1.77 and 3.30 V; ADC2's are within 0.3% of them; the offsets of ESP-IDF's line and the curve above about 2.9 V at
/// 12 dB are not modelled). The controller's raw data is the complement of that: SAR1_DATA_INV (and SAR2_DATA_INV) gives
/// it the right way round, as ESP-IDF sets it (ADC_LL_DATA_INVERT_DEFAULT 1). The converter reads 0 unless the program has
/// powered the SAR by software (SENS_SAR_MEAS_WAIT2's FORCE_XPD_SAR 3). The ESP32 has no temperature sensor here (the TRM
/// documents none).
/// </summary>
internal sealed class EspSarAdc(SimulatedChip chip, AnalogInputs inputs, Func<uint> apbSaradcCtrl)
{
    /// <summary>
    /// SENS_SAR_MEAS_CTRL2's offset from SENS's base, and its reset value: SAR1_DAC_XPD_FSM (bits 0-3) 3 (the SVD). ESP-IDF
    /// says that with it at its reset value a conversion of ADC1's RTC controller makes the DACs put out a voltage
    /// (v6.1's hal/esp32 dac_ll.h, dac_ll_sync_by_adc; adc_oneshot_hal.c's s_disable_dac), and clears it, as ChipSharp's
    /// runtime does: an ADC1 conversion with it set is printed once, <c>ADC1 converts with SAR1_DAC_XPD_FSM 3: ...</c>.
    /// The voltage itself is not modelled.
    /// </summary>
    public const uint MeasCtrl2 = 0xA0, MeasCtrl2Reset = 0x3;

    private const uint ReadCtrl = 0x00, MeasWait2 = 0x0C, Atten1 = 0x34, Atten2 = 0x38, MeasStart1 = 0x54, ReadCtrl2 = 0x90,
        MeasStart2 = 0x94;
    private const uint Done = 1u << 16, StartSar = 1u << 17, StartForce = 1u << 18, EnPadForce = 1u << 31;
    private const long ConversionTicks = 20 * SimulatedChip.TicksPerSecond / 1_000_000;

    /// <summary>The volts 4096 counts are at each attenuation (0, 2.5, 6 and 12 dB).</summary>
    private static readonly double[] FullScaleVolts = [.. new[] { 57431, 76236, 105481, 196602 }.Select(scale => 1.1 * scale / 65536)];

    private readonly Dictionary<uint, uint> _registers = [];
    private readonly Unit[] _units = [new(), new()];
    private bool _dacSyncShown; // an ADC1 conversion with SAR1_DAC_XPD_FSM set was printed

    /// <summary>The analog inputs' pins by name: ADC1's channels 0-7, then ADC2's 0-9.</summary>
    public static IReadOnlyList<string> Pins { get; } =
    [
        "GPIO36", "GPIO37", "GPIO38", "GPIO39", "GPIO32", "GPIO33", "GPIO34", "GPIO35",
        "GPIO4", "GPIO0", "GPIO2", "GPIO15", "GPIO13", "GPIO12", "GPIO14", "GPIO27", "GPIO25", "GPIO26",
    ];

    /// <summary>The volts a reading of the full scale is at 12 dB: the inputs' reference.</summary>
    public static double ReferenceVolts => FullScaleVolts[3];

    /// <summary>Whether <paramref name="offset"/> is one of the registers this models (the rest of SENS keeps what is written).</summary>
    public static bool Owns(uint offset) => offset is MeasStart1 or MeasStart2;

    public uint Read(uint offset)
    {
        var unit = offset == MeasStart1 ? 0 : 1;
        var state = _units[unit];
        var value = _registers.GetValueOrDefault(offset);
        var done = state.DoneAt != long.MaxValue && chip.Ticks >= state.DoneAt;
        return (value & ~(Done | 0xFFFFu)) | (done ? Done | state.Result : 0);
    }

    public void Write(uint offset, uint value, Func<uint, uint> sens)
    {
        var unit = offset == MeasStart1 ? 0 : 1;
        var rising = (value & StartSar) != 0 && (_registers.GetValueOrDefault(offset) & StartSar) == 0;
        _registers[offset] = value & ~(Done | 0xFFFFu);
        if ((value & StartSar) == 0)
        {
            _units[unit].DoneAt = long.MaxValue; // the start low: the done bit and the data go
        }

        if (rising && (value & StartForce) != 0)
        {
            Convert(unit, value, sens);
        }
    }

    private void Convert(int unit, uint start, Func<uint, uint> sens)
    {
        var state = _units[unit];
        var readCtrl = sens(unit == 0 ? ReadCtrl : ReadCtrl2);
        var digital = unit == 0 ? (readCtrl & (1u << 27)) != 0 : (readCtrl & (1u << 28)) != 0;
        var inverted = unit == 0 ? (readCtrl & (1u << 28)) != 0 : (readCtrl & (1u << 29)) != 0;
        if (digital || (unit == 1 && (apbSaradcCtrl() & (1u << 2)) == 0))
        {
            state.DoneAt = long.MaxValue; // not the RTC controller's: it never ends
            return;
        }

        var dacSync = sens(MeasCtrl2) & 0xFu;
        if (unit == 0 && dacSync != 0 && !_dacSyncShown)
        {
            chip.Print($"ADC1 converts with SAR1_DAC_XPD_FSM {dacSync}: the DACs' power follows ADC1's controller " +
                "(ESP-IDF: GPIO25 and GPIO26 then put out a voltage; not modelled)");
            _dacSyncShown = true;
        }

        var pads = (start >> 19) & (unit == 0 ? 0xFFu : 0x3FFu);
        var bits = 9 + (int)((readCtrl >> 16) & 3);
        var mask = (1u << bits) - 1;
        uint value = 0;
        var powered = ((sens(MeasWait2) >> 18) & 3) == 3;
        if (powered && (start & EnPadForce) != 0 && pads != 0)
        {
            var channel = System.Numerics.BitOperations.TrailingZeroCount(pads);
            var attenuation = (int)((sens(unit == 0 ? Atten1 : Atten2) >> (2 * channel)) & 3);
            var volts = inputs.Volts(Pins[(unit == 0 ? 0 : 8) + channel]);
            value = (uint)Math.Clamp(Math.Floor(volts / FullScaleVolts[attenuation] * 4096), 0, 4095) >> (12 - bits);
        }

        state.Result = inverted ? value : ~value & mask;
        state.DoneAt = chip.Ticks + ConversionTicks;
    }

    private sealed class Unit
    {
        public uint Result { get; set; }

        public long DoneAt { get; set; } = long.MaxValue;
    }
}
