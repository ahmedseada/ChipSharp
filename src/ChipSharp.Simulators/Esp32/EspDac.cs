using System.Globalization;

namespace ChipSharp.Simulators.Esp32;

/// <summary>
/// The ESP32's two 8-bit DACs (TRM v5.9, 31.4; registers by the SVD; behaviour as ESP-IDF's hal/esp32 dac_ll.h drives
/// them): DAC1 on GPIO25 and DAC2 on GPIO26. A channel is on while its RTCIO register, RTC_IO_PAD_DAC1 or _DAC2, has
/// both PDACn_XPD_DAC (bit 18) and PDACn_DAC_XPD_FORCE (bit 10) set (ESP-IDF's dac_ll_pad_power_on sets both); its step
/// is PDACn_DAC (bits 19-26), and its output VDD3P3_RTC (the board's 3.3 V) * step / 255 (31.4.3), while
/// SENS_SAR_DAC_CTRL2's DAC_CW_ENn (bits 24 and 25, set at reset: the chip resets the register to 0x03000000) and
/// SENS_SAR_DAC_CTRL1's DAC_DIG_FORCE (bit 22) are clear; the cosine generator's wave and DMA's data are not modelled,
/// and a channel that takes them says so. Each change of a channel's output is printed:
/// <c>GPIO25 DAC 1.294 V (step 100)</c>, <c>GPIO25 DAC off</c>. Not modelled: how near 0 V and the supply the buffer
/// gets, its output impedance and settling time (the TRM gives no figures: the output is the formula's, at once),
/// the voltage SENS_SAR_MEAS_CTRL2's SAR1_DAC_XPD_FSM makes (ADC1's controller powering the DAC: <see cref="EspSarAdc"/>
/// prints an ADC1 conversion with it set, once), and the pad's other users: the GPIO driving the pin as well is the
/// program's mistake, not seen here.
/// </summary>
internal sealed class EspDac(SimulatedChip chip, Func<uint, uint> rtcIo, Func<uint, uint> sens)
{
    /// <summary>The volts step 255 is: VDD3P3_RTC, the DevKitC's 3.3 V.</summary>
    public const double ReferenceVolts = 3.3;

    /// <summary>SENS_SAR_DAC_CTRL2's reset value: both channels' DAC_CW_ENn set (the SVD, the TRM's 31.23).</summary>
    public const uint DacCtrl2Reset = 0x0300_0000;

    /// <summary>The offsets of SENS_SAR_DAC_CTRL1 and _CTRL2 from SENS's base.</summary>
    public const uint DacCtrl1 = 0x98, DacCtrl2 = 0x9C;

    private const uint PadDac1 = 0x84, PadDac2 = 0x88; // from RTCIO's base
    private const uint XpdDac = 1u << 18, XpdForce = 1u << 10, DigForce = 1u << 22;

    private readonly string?[] _shown = new string?[2];

    /// <summary>The pin of channel 0 (DAC1) or 1 (DAC2).</summary>
    public static string Pin(int channel) => channel == 0 ? "GPIO25" : "GPIO26";

    /// <summary>Whether <paramref name="offset"/>, from RTCIO's base, is a DAC's register.</summary>
    public static bool OwnsRtcIo(uint offset) => offset is PadDac1 or PadDac2;

    /// <summary>Each channel's output in volts; null while it is off, or not the register's step.</summary>
    public double?[] Volts { get; } = new double?[2];

    /// <summary>Looks at the registers again after a write of RTCIO or SENS; prints each output that changed.</summary>
    public void Update()
    {
        for (var channel = 0; channel < 2; channel++)
        {
            var pad = rtcIo(channel == 0 ? PadDac1 : PadDac2);
            double? volts = null;
            string shown;
            if ((pad & (XpdDac | XpdForce)) != (XpdDac | XpdForce))
            {
                shown = "off";
            }
            else if ((sens(DacCtrl1) & DigForce) != 0)
            {
                shown = "on, DMA's data (not modelled)";
            }
            else if ((sens(DacCtrl2) & (1u << (24 + channel))) != 0)
            {
                shown = "on, the cosine generator's wave (not modelled)";
            }
            else
            {
                var step = (pad >> 19) & 0xFF;
                volts = ReferenceVolts * step / 255;
                shown = string.Create(CultureInfo.InvariantCulture, $"{volts:0.000} V (step {step})");
            }

            Volts[channel] = volts;
            if (shown != (_shown[channel] ?? "off"))
            {
                chip.Print($"{Pin(channel)} DAC {shown}");
                chip.OnAnalogOutputChanged(Pin(channel), volts);
            }

            _shown[channel] = shown;
        }
    }
}
