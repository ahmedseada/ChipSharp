using System.Globalization;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Stm32.Peripherals;

namespace ChipSharp.Tests.Armv7m;

/// <summary>
/// chipsim's STM32F1 ADC (src/ChipSharp.Simulators/Stm32/Peripherals/Stm32F1Adc.cs, ADC1 and ADC2 of the Blue Pill),
/// ChipSharp's own model written from ST's reference manual RM0008 Rev 21, chapter 11: Renode has no ADC for the STM32F1,
/// so no recorded run of tests/scenarios/armv7m reaches it, and these checks are its proof. Each fact follows one of
/// RM0008's procedures through the registers, and checks each step against what the manual says (or the datasheet DS5319
/// Rev 20, for the times RM0008 leaves to it); each check names its section, which its message repeats. A fact's checks
/// run in order, as each depends on the state the ones before it leave. The ADC runs alone, on a machine whose time is
/// whole nanoseconds, advanced as Renode's RunFor advances it (quanta of 100 microseconds, each ending in a sync point).
/// </summary>
public sealed class Stm32F1AdcTests
{
    // the registers (RM0008 11.12.15, Table 72)
    private const long SR = 0x00, CR1 = 0x04, CR2 = 0x08, SMPR1 = 0x0C, SMPR2 = 0x10, JOFR1 = 0x14, HTR = 0x24, LTR = 0x28;
    private const long SQR1 = 0x2C, SQR2 = 0x30, SQR3 = 0x34, JSQR = 0x38, JDR1 = 0x3C, DR = 0x4C;

    // ADC_SR (11.12.1)
    private const uint AWD = 1, EOC = 2, JEOC = 4, JSTRT = 8, STRT = 16;

    // ADC_CR1 (11.12.2)
    private const uint EOCIE = 1 << 5, AWDIE = 1 << 6, JEOCIE = 1 << 7, SCAN = 1 << 8, AWDSGL = 1 << 9, JAUTO = 1 << 10;
    private const uint DISCEN = 1 << 11, JDISCEN = 1 << 12, JAWDEN = 1 << 22, AWDEN = 1 << 23;

    // ADC_CR2 (11.12.3); EXTSEL and JEXTSEL 111, SWSTART and JSWSTART (Tables 67 and 68)
    private const uint ADON = 1, CONT = 2, CAL = 4, RSTCAL = 8, DMA = 1 << 8, ALIGN = 1 << 11, JEXTTRIG = 1 << 15;
    private const uint EXTTRIG = 1 << 20, JSWSTART = 1 << 21, SWSTART = 1 << 22, TSVREFE = 1 << 23;
    private const uint EXTSEL_SW = 7u << 17, JEXTSEL_SW = 7u << 12;

    private readonly double[] _volts = new double[16];
    private readonly List<(long At, uint Dr)> _dma = [];
    private readonly List<(long At, bool Level)> _irq = [];
    private AdcMachine _machine = null!;
    private Stm32F1Adc _adc = null!;

    private long Now => _machine.Now;

    // reads SR without disturbing it (SR has no read side effects)
    private uint Sr => R(SR);

    [Fact]
    public void Each_register_reads_its_reset_value_after_a_reset()
    {
        Fresh();
        Equal("11.12.1", "ADC_SR resets to 0", 0, R(SR));
        Equal("11.12.2", "ADC_CR1 resets to 0", 0, R(CR1));
        Equal("11.12.3", "ADC_CR2 resets to 0", 0, R(CR2));
        Equal("11.12.4", "ADC_SMPR1 resets to 0", 0, R(SMPR1));
        Equal("11.12.5", "ADC_SMPR2 resets to 0", 0, R(SMPR2));
        for (var i = 0; i < 4; i++)
        {
            Equal("11.12.6", $"ADC_JOFR{i + 1} resets to 0", 0, R(JOFR1 + 4 * i));
        }

        Equal("11.12.7", "ADC_HTR resets to 0x0FFF", 0xFFF, R(HTR));
        Equal("11.12.8", "ADC_LTR resets to 0", 0, R(LTR));
        Equal("11.12.9", "ADC_SQR1 resets to 0", 0, R(SQR1));
        Equal("11.12.10", "ADC_SQR2 resets to 0", 0, R(SQR2));
        Equal("11.12.11", "ADC_SQR3 resets to 0", 0, R(SQR3));
        Equal("11.12.12", "ADC_JSQR resets to 0", 0, R(JSQR));
        for (var i = 0; i < 4; i++)
        {
            Equal("11.12.13", $"ADC_JDR{i + 1} resets to 0", 0, R(JDR1 + 4 * i));
        }

        Equal("11.12.14", "ADC_DR resets to 0", 0, R(DR));
        Equal("11.12.15", "an offset past the map (0x50) reads 0", 0, R(0x50));
        Check("11.11", "the interrupt line is low after reset", !_adc.IRQ.IsSet);
    }

    [Fact]
    public void Each_register_keeps_its_own_bits_and_ADC2_leaves_out_ADC1s()
    {
        Fresh();
        W(CR1, 0xFFFFFFFF);
        Equal("11.12.2", "ADC_CR1 keeps bits 23-22 and 19-0, its reserved bits 31-24 and 21-20 read 0", 0x00CFFFFF, R(CR1));
        W(CR1, 0);
        W(CR2, 0xFFFFFFFE);
        Equal("11.12.3", "ADC_CR2 keeps bits 23-17, 15-11, 8 and 3-1 written with ADON clear (nothing runs), reserved bits 0",
            0x00FEF90E, R(CR2));
        W(CR2, 0);
        Equal("11.12.3", "with ADON clear, CAL, RSTCAL, SWSTART and JSWSTART are kept as written, and cleared by writing 0", 0, R(CR2));
        W(SMPR1, 0xFFFFFFFF);
        Equal("11.12.4", "ADC_SMPR1 keeps SMP10-SMP17 (bits 23-0)", 0x00FFFFFF, R(SMPR1));
        W(SMPR2, 0xFFFFFFFF);
        Equal("11.12.5", "ADC_SMPR2 keeps SMP0-SMP9 (bits 29-0)", 0x3FFFFFFF, R(SMPR2));
        W(JOFR1 + 8, 0xFFFFFFFF);
        Equal("11.12.6", "ADC_JOFR3 keeps JOFFSET3[11:0]", 0xFFF, R(JOFR1 + 8));
        W(HTR, 0xFFFF1234);
        Equal("11.12.7", "ADC_HTR keeps HT[11:0]", 0x234, R(HTR));
        W(LTR, 0xFFFFFFFF);
        Equal("11.12.8", "ADC_LTR keeps LT[11:0]", 0xFFF, R(LTR));
        W(SQR1, 0xFFFFFFFF);
        Equal("11.12.9", "ADC_SQR1 keeps L and SQ13-SQ16 (bits 23-0)", 0x00FFFFFF, R(SQR1));
        W(SQR2, 0xFFFFFFFF);
        Equal("11.12.10", "ADC_SQR2 keeps SQ7-SQ12 (bits 29-0)", 0x3FFFFFFF, R(SQR2));
        W(SQR3, 0xFFFFFFFF);
        Equal("11.12.11", "ADC_SQR3 keeps SQ1-SQ6 (bits 29-0)", 0x3FFFFFFF, R(SQR3));
        W(JSQR, 0xFFFFFFFF);
        Equal("11.12.12", "ADC_JSQR keeps JL and JSQ1-JSQ4 (bits 21-0)", 0x003FFFFF, R(JSQR));
        W(JDR1, 0x1234);
        Equal("11.12.13", "ADC_JDR1 is read-only", 0, R(JDR1));
        W(DR, 0x1234);
        Equal("11.12.14", "ADC_DR is read-only", 0, R(DR));

        Fresh(master: false);
        W(CR1, 0xFFFFFFFF);
        Equal("11.12.2", "ADC2: DUALMOD (bits 19-16) is reserved, reads 0", 0x00C0FFFF, R(CR1));
        W(CR2, 0xFFFFFFFE);
        Equal("11.12.3", "ADC2: TSVREFE (bit 23) is present only in ADC1, reads 0", 0x007EF90E, R(CR2));
    }

    [Fact]
    public void ADON_wakes_the_ADC_then_starts_a_conversion_once_tSTAB_is_over()
    {
        Fresh();
        _volts[0] = 1.0;
        W(CR2, ADON);
        Equal("11.3.1", "the first write of ADON 1 wakes the ADC: ADON reads 1", ADON, R(CR2) & ADON);
        Run(10_000);
        Equal("11.3.1", "... and starts no conversion (no STRT, no EOC after 10 us)", 0, Sr);

        // the second write of ADON 1, nothing else changed: a conversion (channel SQ1 = 0, 1.5 cycles: 14 ADC clocks)
        var t0 = Now;
        W(CR2, ADON);
        Equal("11.3.4", "ADON written 1 again starts a regular conversion: STRT set at once", STRT, Sr & STRT);
        RunTo(t0 + Clocks(14) - 1);
        Equal("11.3.6", "EOC is not set before the conversion's 14 ADC clocks (1.5 + 12.5)", 0, Sr & EOC);
        RunTo(t0 + Clocks(14));
        Equal("11.3.6", "EOC is set 14 ADC clocks after the start (1167 ns at 12 MHz)", EOC, Sr & EOC);
        Equal("11.3.4", "ADC_DR holds the conversion: 1.0 V of 3.3 is 1241 (floor(1.0 / 3.3 * 4096))", 1241, R(DR));
        Equal("11.12.1", "reading ADC_DR clears EOC", 0, Sr & EOC);
        Run(100_000);
        Equal("11.3.4", "single mode: the ADC stops after one conversion (no EOC 100 us later)", 0, Sr & EOC);

        W(SR, 0);
        W(CR2, ADON | ALIGN);
        Run(10_000);
        Equal("11.12.3", "ADON written 1 with another bit (ALIGN) changed starts no conversion", 0, Sr);

        // a start during the power-up waits for its end (tSTAB, 1 us: DS5319 Table 47; RM0008 11.3.1: conversion starts
        // "after ADC power-up time (tSTAB)")
        Fresh();
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        var on = Now;
        Run(200);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        Equal("11.3.1", "a start asked for during tSTAB waits: no STRT yet", 0, Sr & STRT);
        Equal("11.12.3", "... and SWSTART is still set until the conversion starts", SWSTART, R(CR2) & SWSTART);
        RunTo(on + 1000);
        Equal("11.3.1", "the conversion starts at the end of tSTAB: STRT", STRT, Sr & STRT);
        Equal("11.12.3", "SWSTART is cleared by hardware as the conversion starts", 0, R(CR2) & SWSTART);
        RunTo(on + 1000 + Clocks(14));
        Equal("11.3.6", "EOC 14 ADC clocks after the end of tSTAB", EOC, Sr & EOC);
    }

    [Fact]
    public void The_calibration_takes_tCAL_and_leaves_its_code_in_DR()
    {
        Fresh(calibrationCode: 0x2A);
        var t0 = PowerUp();
        W(CR2, ADON | RSTCAL);
        Equal("11.12.3", "RSTCAL reads 1 once set", RSTCAL, R(CR2) & RSTCAL);
        Equal("11.12.3", "RSTCAL with ADON: no conversion starts", 0, Sr);
        RunTo(t0 + Clocks(1));
        Equal("11.12.3", "RSTCAL is cleared by hardware once the calibration registers are initialised (1 ADC clock here)", 0, R(CR2) & RSTCAL);

        var t1 = Now;
        W(CR2, ADON | CAL);
        Equal("11.4", "CAL set starts the calibration: CAL reads 1", CAL, R(CR2) & CAL);
        W(CR2, ADON);
        Equal("11.12.3", "CAL is reset by hardware only: a write of 0 does not stop the calibration", CAL, R(CR2) & CAL);
        RunTo(t1 + Clocks(83) - 1);
        Equal("11.4", "the calibration is not over before tCAL (83 ADC clocks, DS5319 Table 47)", CAL, R(CR2) & CAL);
        RunTo(t1 + Clocks(83));
        Equal("11.4", "CAL is reset by hardware once the calibration is over (83 ADC clocks: 6917 ns at 12 MHz)", 0, R(CR2) & CAL);
        Equal("11.4", "the calibration code is in ADC_DR as the calibration ends", 0x2A, R(DR));
        Equal("11.4", "the calibration sets no flag", 0, Sr);

        // a conversion asked for during the calibration does nothing (11.4: "Once calibration is over ... normal
        // conversion can be performed")
        W(CR2, ADON | CAL | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | CAL | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(Clocks(83) + 1000);
        Equal("11.4", "no conversion during the calibration (no STRT, no EOC)", 0, Sr);

        // CAL with ADON clear: nothing (11.4: "the ADC must have been in power-on state (ADON bit = '1')")
        Fresh();
        W(CR2, CAL);
        Run(100_000);
        Equal("11.4", "CAL written with ADON clear: no calibration runs, CAL stays set", CAL, R(CR2) & CAL);
    }

    [Fact]
    public void SWSTART_starts_the_regular_group_only_with_EXTTRIG_and_EXTSEL_111()
    {
        Fresh();
        _volts[4] = 2.0;
        PowerUp();
        W(SQR3, 4); // SQ1 = channel 4
        W(CR2, ADON | SWSTART);
        Equal("11.7", "SWSTART without EXTTRIG starts nothing", 0, Sr);
        Equal("11.12.3", "... and SWSTART stays set", SWSTART, R(CR2) & SWSTART);
        W(CR2, ADON);
        W(CR2, ADON | EXTTRIG | (4u << 17) | SWSTART);
        Equal("11.12.3", "SWSTART with EXTSEL 100 (TIM3_TRGO, not SWSTART) starts nothing", 0, Sr);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        Equal("11.12.3", "SWSTART with EXTTRIG and EXTSEL 111 starts the regular group, SWSTART cleared as it starts", 0, R(CR2) & SWSTART);
        Equal("11.12.1", "STRT is set as the regular conversion starts", STRT, Sr & STRT);
        RunTo(t0 + Clocks(14));
        Equal("11.3.4", "EOC after the conversion; DR has channel 4's 2.0 V: 2482", 2482, R(DR));
    }

    [Fact]
    public void A_conversion_takes_its_channels_sampling_time_then_twelve_and_a_half_ADC_clocks()
    {
        double[] sample = [1.5, 7.5, 13.5, 28.5, 41.5, 55.5, 71.5, 239.5];
        for (var code = 0; code < 8; code++)
        {
            Fresh();
            PowerUp();
            W(SMPR2, (uint)code << 6); // SMP2
            W(SQR3, 2);
            W(CR2, ADON | EXTTRIG | EXTSEL_SW);
            var t0 = Now;
            W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
            var total = sample[code] + 12.5;
            RunTo(t0 + Clocks(total) - 1);
            var before = Sr & EOC;
            RunTo(t0 + Clocks(total));
            Check("11.6", $"SMP2 = {code}: Tconv = {sample[code]} + 12.5 = {total} ADC clocks ({Clocks(total)} ns): EOC then, not before",
                before == 0 && (Sr & EOC) != 0);
        }

        // SMPR1's channels (10-17): channel 16 with 239.5 cycles: 252 ADC clocks, 21 us
        Fresh();
        PowerUp();
        W(SMPR1, 7u << 18);
        W(SQR3, 16);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | TSVREFE);
        var start = Now;
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | TSVREFE | SWSTART);
        RunTo(start + 21_000 - 1);
        var early = Sr & EOC;
        RunTo(start + 21_000);
        Check("11.6", "SMP16 = 111 (in ADC_SMPR1): 239.5 + 12.5 = 252 ADC clocks, 21 us at 12 MHz", early == 0 && (Sr & EOC) != 0);

        // the input is sampled at the end of the sampling time: a change after it is not in the conversion
        Fresh();
        PowerUp();
        _volts[5] = 1.0;
        W(SMPR2, 7u << 15); // SMP5 = 239.5
        W(SQR3, 5);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        var s0 = Now;
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        RunTo(s0 + Clocks(239.5) + 1);
        _volts[5] = 3.0;
        RunTo(s0 + Clocks(252));
        Equal("11.6", "the ADC samples the input during the sampling time: a change after it is not converted (1.0 V: 1241)", 1241, R(DR));
    }

    [Fact]
    public void The_data_is_aligned_right_or_left_and_an_input_above_VREF_reads_full_scale()
    {
        Fresh();
        _volts[3] = 1.65;
        PowerUp();
        W(SQR3, 3);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(2000);
        Equal("11.5", "right alignment (ALIGN 0): D11-D0 in bits 11-0, 1.65 V is 2048", 0x800, R(DR));
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | ALIGN);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | ALIGN | SWSTART);
        Run(2000);
        Equal("11.5", "left alignment (ALIGN 1): D11-D0 in bits 15-4", 0x8000, R(DR));
        _volts[3] = 5.0;
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | ALIGN | SWSTART);
        Run(2000);
        Equal("11.2", "an input at or above VREF+ reads the full scale, 4095 (left aligned: 0xFFF0)", 0xFFF0, R(DR));
    }

    [Fact]
    public void The_status_bits_are_cleared_by_writing_0_and_kept_by_writing_1()
    {
        Fresh();
        PowerUp();
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(2000);
        Equal("11.12.1", "after a conversion STRT and EOC are set", STRT | EOC, Sr);
        W(SR, 0x1F);
        Equal("11.12.1", "rc_w0: writing 1 has no effect", STRT | EOC, Sr);
        W(SR, ~EOC);
        Equal("11.12.1", "rc_w0: writing 0 to EOC clears it alone", STRT, Sr);
        W(SR, 0);
        Equal("11.12.1", "rc_w0: writing 0 to STRT clears it", 0, Sr);
    }

    [Fact]
    public void EOC_with_EOCIE_raises_the_interrupt_until_DR_is_read()
    {
        Fresh();
        PowerUp();
        W(CR1, EOCIE);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        Check("11.11", "no interrupt before the end of conversion", !_adc.IRQ.IsSet);
        RunTo(t0 + Clocks(14));
        Check("11.11", "EOC with EOCIE raises the interrupt (Table 71), at the end of conversion",
            _adc.IRQ.IsSet && _irq[^1].At == t0 + Clocks(14));
        R(DR);
        Check("11.11", "reading ADC_DR clears EOC and the interrupt with it", !_adc.IRQ.IsSet);
        W(CR1, 0);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(2000);
        Check("11.12.2", "EOCIE clear: EOC set, no interrupt", (Sr & EOC) != 0 && !_adc.IRQ.IsSet);
        W(CR1, EOCIE);
        Check("11.12.2", "EOCIE set while EOC is set: the interrupt at once", _adc.IRQ.IsSet);
    }

    [Fact]
    public void Continuous_mode_starts_a_conversion_as_soon_as_one_ends()
    {
        Fresh();
        PowerUp();
        _volts[0] = 0.5;
        W(CR2, ADON | CONT | EXTTRIG | EXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | CONT | EXTTRIG | EXTSEL_SW | SWSTART);
        var times = new List<long>();
        for (var k = 1; k <= 5; k++)
        {
            RunTo(t0 + Clocks(14 * k) - 1);
            var before = Sr & EOC;
            RunTo(t0 + Clocks(14 * k));
            if (before == 0 && (Sr & EOC) != 0)
            {
                times.Add(Now - t0);
            }

            _volts[0] = 0.5 + 0.1 * k;
            R(DR);
        }

        Check("11.3.5", "continuous: a conversion starts as soon as one ends, EOC after each (5 at 14, 28, 42, 56, 70 ADC clocks)",
            times.Count == 5 && times.SequenceEqual(Enumerable.Range(1, 5).Select(k => Clocks(14 * k))), string.Join(",", times));
        RunTo(t0 + Clocks(14 * 6));
        Equal("11.3.5", "each conversion's data in ADC_DR (the 6th sampled 1.0 V: 1241)", 1241, R(DR));
        W(CR2, ADON | EXTTRIG | EXTSEL_SW);
        RunTo(t0 + Clocks(14 * 7));
        var afterCont = Sr & EOC;
        R(DR);
        Run(10_000);
        Check("11.12.3", "CONT cleared: the conversion under way ends, then no more", afterCont != 0 && (Sr & EOC) == 0);
    }

    [Fact]
    public void Scan_mode_converts_the_regular_sequence_with_a_DMA_request_at_each_end()
    {
        Fresh();
        PowerUp();
        _volts[1] = 0.33;
        _volts[5] = 1.65;
        _volts[9] = 3.0;
        W(CR1, SCAN);
        W(SQR1, 2u << 20); // L = 2: three conversions
        W(SQR3, 1 | (5 << 5) | (9 << 10));
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | SWSTART);
        RunTo(t0 + Clocks(14));
        Equal("11.12.2", "scan: no EOC after the first conversion of the group", 0, Sr & EOC);
        RunTo(t0 + Clocks(42));
        Equal("11.3.8", "scan: EOC at the end of the group's last conversion", EOC, Sr & EOC);
        Check("11.8", "a DMA request at each regular conversion's end, ADC_DR then each channel's: 409, 2048, 3723",
            _dma.Count == 3 && _dma.Select(d => d.Dr).SequenceEqual([409u, 2048u, 3723u])
            && _dma.Select(d => d.At - t0).SequenceEqual([Clocks(14), Clocks(28), Clocks(42)]), Requests());
        Run(10_000);
        Check("11.3.8", "scan without CONT: the group once, then the ADC stops", _dma.Count == 3);

        // scan with CONT: from the first channel again
        _dma.Clear();
        R(DR);
        W(CR2, ADON | DMA | CONT | EXTTRIG | EXTSEL_SW);
        var t1 = Now;
        W(CR2, ADON | DMA | CONT | EXTTRIG | EXTSEL_SW | SWSTART);
        RunTo(t1 + Clocks(14 * 7));
        Check("11.3.8", "scan with CONT: conversion continues again from the first channel (1, 5, 9, 1, 5, 9, 1)",
            _dma.Select(d => d.Dr).SequenceEqual([409u, 2048u, 3723u, 409u, 2048u, 3723u, 409u]), Requests());
        W(CR2, ADON);
        Run(10_000);

        // without SCAN only SQ1, whatever L
        Fresh();
        PowerUp();
        W(SQR1, 2u << 20);
        W(SQR3, 1 | (5 << 5) | (9 << 10));
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(10_000);
        Check("11.3.4", "without SCAN one conversion (SQ1) whatever L", _dma.Count == 1);

        // ADC2 makes no DMA request
        Fresh(master: false);
        PowerUp();
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(10_000);
        Check("11.8", "only ADC1 (and ADC3) generate a DMA request: none from ADC2", _dma.Count == 0 && (Sr & EOC) != 0);
    }

    [Fact]
    public void The_analog_watchdog_flags_a_reading_outside_its_thresholds()
    {
        Fresh();
        PowerUp();
        W(HTR, 3000);
        W(LTR, 1000);
        _volts[0] = 1.65; // 2048
        _volts[1] = 3.0;  // 3723
        _volts[2] = 0.3;  // 372
        Convert(1);
        Equal("11.3.7", "the watchdog disabled (AWDEN and JAWDEN 0): no AWD above HT", 0, Sr & AWD);
        W(CR1, AWDEN);
        Convert(0);
        Equal("11.3.7", "AWDEN, a reading inside LT-HT: no AWD", 0, Sr & AWD);
        Convert(1);
        Equal("11.3.7", "AWDEN, a reading above HT: AWD", AWD, Sr & AWD);
        W(SR, 0);
        Convert(2);
        Equal("11.3.7", "AWDEN, a reading below LT: AWD", AWD, Sr & AWD);
        W(SR, 0);
        W(CR1, AWDEN | AWDIE);
        Convert(1);
        Check("11.11", "AWD with AWDIE raises the interrupt (Table 71)", _adc.IRQ.IsSet);
        W(SR, 0);
        Check("11.11", "AWD cleared by software: the interrupt falls", !_adc.IRQ.IsSet);
        W(CR1, AWDEN | AWDSGL | 2);
        Convert(1);
        Equal("11.3.7", "AWDSGL with AWDCH 2 (Table 66): channel 1 above HT is not guarded", 0, Sr & AWD);
        Convert(2);
        Equal("11.3.7", "AWDSGL with AWDCH 2: channel 2 below LT sets AWD", AWD, Sr & AWD);
        W(SR, 0);
        W(CR1, AWDEN);
        Convert(1, ALIGN);
        Equal("11.3.7", "the comparison is done before the alignment (ALIGN 1, 3723 above HT 3000): AWD", AWD, Sr & AWD);
        W(SR, 0);
        W(CR1, JAWDEN);
        Convert(1);
        Equal("11.3.7", "JAWDEN alone does not guard the regular channels (Table 66)", 0, Sr & AWD);
        W(HTR, 0xFFF);
        W(LTR, 0);
        W(CR1, AWDEN);
        _volts[1] = 9.0;
        Convert(1);
        Equal("11.12.7", "HTR at its reset value 0xFFF: nothing reads above it", 0, Sr & AWD);
    }

    [Fact]
    public void ADC1s_channels_16_and_17_are_the_temperature_sensor_and_VREFINT_with_TSVREFE()
    {
        Fresh();
        PowerUp();
        Convert(16);
        Equal("11.10", "channel 16 with TSVREFE clear: the sensor is off (0)", 0, R(DR));
        Convert(16, TSVREFE);
        Equal("11.10", "channel 16 with TSVREFE: the sensor's V25 at 25 C, 1.43 V (DS5319 Table 51): 1774", 1774, R(DR));
        var reading = R(DR);
        var celsius = (1.43 - reading * 3.3 / 4096) / 0.0043 + 25;
        Check("11.10", "the formula (V25 - VSENSE) / Avg_Slope + 25 gives back 25 C within a step", Math.Abs(celsius - 25) < 0.2,
            celsius.ToString(CultureInfo.InvariantCulture));
        _adc.TemperatureCelsius = 50;
        Convert(16, TSVREFE);
        celsius = (1.43 - R(DR) * 3.3 / 4096) / 0.0043 + 25;
        Check("11.10", "at 50 C the formula gives back 50 C within a step (VSENSE 1.3225 V: 1641)",
            Math.Abs(celsius - 50) < 0.2 && R(DR) == 1641, celsius.ToString(CultureInfo.InvariantCulture));
        Convert(17, TSVREFE);
        Equal("11.3.3", "channel 17 is VREFINT, 1.20 V (DS5319 Table 12): 1489", 1489, R(DR));
        Convert(17);
        Equal("11.10", "channel 17 with TSVREFE clear: 0", 0, R(DR));
        Convert(18, TSVREFE);
        Equal("11.12.2", "a reserved channel (18) reads 0", 0, R(DR));

        Fresh(master: false);
        PowerUp();
        Convert(16, TSVREFE);
        Equal("11.12.2", "ADC2's channel 16 is VSS: 0", 0, R(DR));
        Convert(17, TSVREFE);
        Equal("11.12.2", "ADC2's channel 17 is VSS: 0", 0, R(DR));
    }

    [Fact]
    public void The_injected_group_converts_into_JDRx_less_JOFRx_with_its_sign_extended()
    {
        Fresh();
        PowerUp();
        _volts[2] = 0.5;  // 620
        _volts[3] = 1.0;  // 1241
        _volts[7] = 2.0;  // 2482
        // JL = 0: JSQ4 alone (11.12.12, note 1)
        W(JSQR, 7u << 15);
        W(CR1, JEOCIE);
        W(CR2, ADON | JEXTTRIG | JEXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | JEXTTRIG | JEXTSEL_SW | JSWSTART);
        Equal("11.12.3", "JSWSTART is cleared by hardware as the injected conversion starts", 0, R(CR2) & JSWSTART);
        Equal("11.12.1", "JSTRT is set as the injected group starts", JSTRT, Sr & JSTRT);
        RunTo(t0 + Clocks(14));
        Equal("11.12.12", "JL = 0 converts JSQ4 alone (channel 7) into ADC_JDR1", 2482, R(JDR1));
        Equal("11.12.1", "JEOC and EOC at the end of the injected group", JEOC | EOC, Sr & (JEOC | EOC));
        Check("11.11", "JEOC with JEOCIE raises the interrupt (Table 71)", _adc.IRQ.IsSet);
        Equal("11.12.14", "the injected conversion leaves ADC_DR alone", 0, R(DR));

        // RM0008's example: ADC_JSQR[21:0] = 10 00011 00011 00111 00010 converts 7, 3, 3 in scan mode
        Fresh();
        PowerUp();
        _volts[2] = 0.5;
        _volts[3] = 1.0;
        _volts[7] = 2.0;
        W(JSQR, (2u << 20) | (3u << 15) | (3u << 10) | (7u << 5) | 2u);
        W(CR1, SCAN);
        W(JOFR1 + 4, 41);   // JOFR2
        W(JOFR1 + 8, 1300); // JOFR3
        W(CR2, ADON | JEXTTRIG | JEXTSEL_SW);
        var t1 = Now;
        W(CR2, ADON | JEXTTRIG | JEXTSEL_SW | JSWSTART);
        RunTo(t1 + Clocks(28));
        Equal("11.12.12", "scan, JL = 2: no JEOC before the third conversion", 0, Sr & JEOC);
        RunTo(t1 + Clocks(42));
        Equal("11.12.12", "RM0008's example: channels 7, 3, 3 (not 2, 7, 3): ADC_JDR1 = channel 7's 2482", 2482, R(JDR1));
        Equal("11.12.6", "ADC_JDR2 = channel 3's 1241 less JOFR2's 41 = 1200", 1200, R(JDR1 + 4));
        Equal("11.5", "ADC_JDR3 = 1241 - 1300 = -59, its sign extended (SEXT in bits 15-12): 0xFFC5", 0xFFC5, R(JDR1 + 8));
        Equal("11.12.1", "JEOC and EOC at the group's end", JEOC | EOC, Sr & (JEOC | EOC));
        W(CR2, ADON | ALIGN | JEXTTRIG | JEXTSEL_SW);
        W(CR2, ADON | ALIGN | JEXTTRIG | JEXTSEL_SW | JSWSTART);
        Run(10_000);
        Equal("11.5", "left aligned injected data: SEXT in bit 15, D11-D0 in bits 14-3: -59 is 0xFE28", 0xFE28, R(JDR1 + 8));
        Equal("11.5", "left aligned, positive: 2482 << 3", 2482u << 3, R(JDR1));
    }

    [Fact]
    public void An_injected_trigger_interrupts_a_regular_conversion_which_then_resumes()
    {
        // triggered injection (11.3.9): JAUTO clear, SCAN set; an injected trigger during a regular conversion resets it,
        // the injected group converts, then the regular conversion resumes from the one interrupted
        Fresh();
        PowerUp();
        _volts[1] = 1.0;
        _volts[2] = 2.0;
        _volts[6] = 3.0;
        W(CR1, SCAN);
        W(SQR1, 1u << 20);         // two regular conversions: 1, 2
        W(SQR3, 1 | (2 << 5));
        W(JSQR, 6u << 15);         // injected: channel 6
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | JEXTTRIG | JEXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | JEXTTRIG | JEXTSEL_SW | SWSTART);
        RunTo(t0 + Clocks(14) + Clocks(5)); // in the second regular conversion
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | JEXTTRIG | JEXTSEL_SW | JSWSTART);
        var tj = Now;
        RunTo(tj + Clocks(14));
        Equal("11.3.9", "the injected group converts at once in the regular one's place (channel 6: 3723 in JDR1)", 3723, R(JDR1));
        RunTo(tj + Clocks(28));
        Check("11.3.9", "the regular conversion interrupted is resumed after the injected group (DMA: 1241 then 2482, the second at its end)",
            _dma.Select(d => d.Dr).SequenceEqual([1241u, 2482u]) && _dma[1].At == tj + Clocks(28), Requests());
    }

    [Fact]
    public void Auto_injection_converts_the_injected_group_after_the_regular_one()
    {
        // JAUTO: the injected group after the regular one, 1 ADC clock between (ADCPRE 4 to 8), 2 with ADCPRE 2 (11.3.9)
        foreach (var prescaler in new[] { 6, 2 })
        {
            Fresh(prescaler: prescaler);
            PowerUp();
            _volts[1] = 1.0;
            _volts[6] = 3.0;
            W(CR1, JAUTO);
            W(SQR3, 1);
            W(JSQR, 6u << 15);
            W(CR2, ADON | EXTTRIG | EXTSEL_SW);
            var t0 = Now;
            W(CR2, ADON | EXTTRIG | EXTSEL_SW | SWSTART);
            var gap = prescaler == 2 ? 2 : 1;
            RunTo(t0 + Clocks(14 + gap + 14) - 1);
            var before = Sr & JEOC;
            RunTo(t0 + Clocks(14 + gap + 14));
            Check("11.3.9", $"auto-injection, ADCPRE {prescaler}: the injected group follows the regular one after {gap} ADC clock(s): JEOC at {14 + gap + 14} clocks",
                before == 0 && (Sr & JEOC) != 0 && R(JDR1) == 3723 && R(DR) == 1241);
        }

        // with CONT: regular then injected, continuously
        Fresh();
        PowerUp();
        W(CR1, JAUTO | EOCIE);
        W(SQR3, 1);
        W(JSQR, 6u << 15);
        W(CR2, ADON | CONT | DMA | EXTTRIG | EXTSEL_SW);
        var t1 = Now;
        W(CR2, ADON | CONT | DMA | EXTTRIG | EXTSEL_SW | SWSTART);
        RunTo(t1 + 2 * Clocks(14 + 1 + 14 + 1));
        Check("11.3.9", "JAUTO with CONT: regular and injected converted continuously (regular ends at 14 and 44 ADC clocks)",
            _dma.Count == 2 && _dma[0].At == t1 + Clocks(14) && _dma[1].At == t1 + Clocks(14 + 1 + 14 + 1 + 14), Requests());
        W(CR2, ADON);
    }

    [Fact]
    public void Discontinuous_mode_converts_the_next_subgroup_at_each_trigger()
    {
        // RM0008's example (11.3.10): n = 3, channels 0, 1, 2, 3, 6, 7, 9, 10
        Fresh();
        PowerUp();
        for (var c = 0; c < 16; c++)
        {
            _volts[c] = 0.1 * (c + 1);
        }

        uint[] channels = [0, 1, 2, 3, 6, 7, 9, 10];
        W(CR1, DISCEN | (2u << 13));
        W(SQR1, 7u << 20);
        W(SQR3, channels[0] | (channels[1] << 5) | (channels[2] << 10) | (channels[3] << 15) | (channels[4] << 20) | (channels[5] << 25));
        W(SQR2, channels[6] | (channels[7] << 5));
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW);
        var eocs = 0;
        foreach (var subgroup in new[] { new[] { 0, 1, 2 }, new[] { 3, 6, 7 }, new[] { 9, 10 }, new[] { 0, 1, 2 } })
        {
            _dma.Clear();
            W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | SWSTART);
            var t = Now;
            for (var i = 0; i < subgroup.Length; i++)
            {
                RunTo(t + Clocks(14 * (i + 1)));
                if ((Sr & EOC) != 0)
                {
                    eocs++;
                    W(SR, 0);
                }
            }

            Run(10_000);
            var got = _dma.Select(d => d.Dr).ToArray();
            var want = subgroup.Select(c => (uint)Math.Floor(0.1 * (c + 1) / 3.3 * 4096)).ToArray();
            Check("11.3.10", $"discontinuous, a trigger converts the next subgroup: channels {string.Join(", ", subgroup)}",
                got.SequenceEqual(want), $"{string.Join(",", got)} vs {string.Join(",", want)}");
        }

        Check("11.3.10", "an EOC at each conversion of a subgroup (11 in the four triggers)", eocs == 11,
            eocs.ToString(CultureInfo.InvariantCulture));

        // injected (11.3.10's example): channels 1, 2, 3 one a trigger; EOC and JEOC with the third
        Fresh();
        PowerUp();
        _volts[1] = 1.0;
        _volts[2] = 2.0;
        _volts[3] = 3.0;
        W(CR1, JDISCEN);
        W(JSQR, (2u << 20) | (3u << 15) | (2u << 10) | (1u << 5));
        W(CR2, ADON | JEXTTRIG | JEXTSEL_SW);
        var flags = new List<uint>();
        for (var k = 0; k < 4; k++)
        {
            W(CR2, ADON | JEXTTRIG | JEXTSEL_SW | JSWSTART);
            Run(2000);
            flags.Add(Sr & (JEOC | EOC));
            W(SR, 0);
        }

        Check("11.3.10", "injected discontinuous: channel 1, 2, then 3 with EOC and JEOC, then 1 again",
            flags.SequenceEqual([0u, 0u, JEOC | EOC, 0u]) && R(JDR1) == 1241 && R(JDR1 + 4) == 2482 && R(JDR1 + 8) == 3723,
            string.Join(",", flags));
    }

    [Fact]
    public void A_sequence_register_written_during_a_conversion_restarts_it_on_the_new_group()
    {
        // "If the ADC_SQRx or ADC_JSQR registers are modified during a conversion, the current conversion is reset and a
        // new start pulse is sent to the ADC to convert the new chosen group" (11.3.3)
        Fresh();
        PowerUp();
        _volts[1] = 1.0;
        _volts[4] = 2.0;
        W(SQR3, 1);
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW);
        var t0 = Now;
        W(CR2, ADON | DMA | EXTTRIG | EXTSEL_SW | SWSTART);
        RunTo(t0 + Clocks(7));
        W(SQR3, 4);
        var t1 = Now;
        RunTo(t1 + Clocks(14));
        Check("11.3.3", "SQR3 written mid-conversion: that conversion is reset, the new group converted from then (channel 4, 14 ADC clocks later)",
            _dma.Count == 1 && _dma[0].Dr == 2482 && _dma[0].At == t1 + Clocks(14), Requests());
    }

    [Fact]
    public void An_external_event_starts_only_the_group_whose_trigger_selects_it()
    {
        // external events (11.7, Table 67): only the selected one, with EXTTRIG, on its rising edge
        Fresh();
        PowerUp();
        W(CR2, ADON | (4u << 17)); // EXTSEL 100: TIM3_TRGO
        _adc.RegularTriggerEdge(4);
        Run(2000);
        Equal("11.7", "EXTTRIG clear: an external event starts nothing", 0, Sr);
        W(CR2, ADON | EXTTRIG | (4u << 17));
        _adc.RegularTriggerEdge(3);
        Run(2000);
        Equal("11.7", "EXTTRIG with EXTSEL 100: TIM2_CC2's event (011) starts nothing", 0, Sr);
        _adc.RegularTriggerEdge(4);
        Run(2000);
        Equal("11.7", "EXTTRIG with EXTSEL 100: TIM3_TRGO's event starts the regular group", STRT | EOC, Sr);
        W(SR, 0);
        W(CR2, ADON | JEXTTRIG | (1u << 12)); // JEXTSEL 001: TIM1_CC4
        _adc.InjectedTriggerEdge(1);
        Run(2000);
        Equal("11.7", "JEXTTRIG with JEXTSEL 001: TIM1_CC4's event starts the injected group (Table 68)", JSTRT | JEOC | EOC, Sr);
    }

    [Fact]
    public void ADON_cleared_stops_the_conversions_and_powers_the_ADC_down()
    {
        Fresh();
        PowerUp();
        W(CR2, ADON | CONT | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | CONT | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(5000);
        W(CR2, CONT | EXTTRIG | EXTSEL_SW);
        R(DR);
        W(SR, 0);
        Run(10_000);
        Equal("11.3.1", "ADON cleared: the conversion stops and the ADC powers down (no EOC after)", 0, Sr);
        W(CR2, CONT | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(10_000);
        Equal("11.3.1", "powered down: SWSTART starts nothing", 0, Sr);
    }

    [Fact]
    public void A_reset_puts_every_register_back_and_stops_the_conversions()
    {
        Fresh();
        PowerUp();
        W(CR1, EOCIE | SCAN);
        W(HTR, 5);
        W(CR2, ADON | CONT | EXTTRIG | EXTSEL_SW);
        W(CR2, ADON | CONT | EXTTRIG | EXTSEL_SW | SWSTART);
        Run(5000);
        _adc.Reset();
        Check("Table 72", "a reset (RCC_APB2RSTR's ADC1RST: RM0008 7.3.4) puts every register back to its reset value",
            R(SR) == 0 && R(CR1) == 0 && R(CR2) == 0 && R(HTR) == 0xFFF && R(DR) == 0 && !_adc.IRQ.IsSet);
        Run(10_000);
        Equal("Table 72", "... and the conversions stop", 0, R(SR));
    }

    [Fact]
    public void The_runtimes_start_calibrates_then_converts_a_channel_at_its_longest_sampling_time()
    {
        // ChipSharp's runtime's own sequence (src/ChipSharp.Runtime.Stm32f103/stm32f103_adc.c), RM0008's procedures:
        // power up, reset the calibration, calibrate, then one conversion of a channel at 239.5 cycles, read DR
        Fresh();
        _volts[0] = 2.5;
        W(CR1, 0);
        W(CR2, (7u << 17) | EXTTRIG);
        W(SMPR2, 0x3FFFFFFF);
        W(SMPR1, 7u << 18);
        W(SQR1, 0);
        W(CR2, R(CR2) | ADON);
        Run(2000);
        W(CR2, R(CR2) | RSTCAL);
        var polls = 0;
        while ((R(CR2) & RSTCAL) != 0 && polls++ < 1000)
        {
            Run(10);
        }

        W(CR2, R(CR2) | CAL);
        var t0 = Now;
        while ((R(CR2) & CAL) != 0 && polls++ < 2000)
        {
            Run(10);
        }

        Check("11.4", "the runtime's start: RSTCAL then CAL clear by themselves, the calibration 83 ADC clocks long (within the 10 ns polls)",
            polls < 2000 && Now - t0 >= Clocks(83) && Now - t0 < Clocks(83) + 10, (Now - t0).ToString(CultureInfo.InvariantCulture));
        Equal("11.4", "the runtime's start: no conversion ran meanwhile (no STRT, no EOC)", 0, Sr);
        W(SQR3, 0);
        W(CR2, R(CR2) | SWSTART);
        var t1 = Now;
        while ((Sr & EOC) == 0 && Now - t1 < 100_000)
        {
            Run(10);
        }

        Check("11.6", "the runtime's conversion: EOC 252 ADC clocks (21 us) after SWSTART", Now - t1 == 21_000,
            (Now - t1).ToString(CultureInfo.InvariantCulture));
        Equal("11.3.4", "the runtime's conversion: 2.5 V of 3.3 V is 3103", 3103, R(DR) & 0xFFF);
        Equal("11.12.1", "the runtime's read of DR cleared EOC", 0, Sr & EOC);
    }

    // ADC clocks at 12 MHz, in ns (rounded as the model rounds a time from its chain's start)
    private static long Clocks(double clocks, double hz = 12e6) => (long)Math.Round(clocks * 1e9 / hz);

    private static void Check(string section, string what, bool ok, string detail = "") =>
        Assert.True(ok, $"RM0008 {section}: {what}{(detail.Length > 0 ? $" ({detail})" : "")}");

    private static void Equal(string section, string what, ulong expected, ulong actual) =>
        Check(section, what, expected == actual, $"expected 0x{expected:X}, got 0x{actual:X}");

    // a fresh machine and ADC1 (12 MHz: the Blue Pill's PCLK2 72 MHz over ADCPRE 6), or ADC2
    private void Fresh(bool master = true, uint calibrationCode = 0, int prescaler = 6, uint frequency = 12_000_000)
    {
        _machine = new AdcMachine();
        Array.Clear(_volts);
        _dma.Clear();
        _irq.Clear();
        _adc = new Stm32F1Adc(_machine.Machine, master, frequency, prescaler)
        {
            ChannelVolts = channel => _volts[channel],
            CalibrationCode = calibrationCode,
        };
        _adc.DMARequest.AddStateChangedHook(level =>
        {
            if (level)
            {
                _dma.Add((Now, _adc.ReadDoubleWord(DR)));
            }
        });
        _adc.IRQ.AddStateChangedHook(level => _irq.Add((Now, level)));
    }

    private uint R(long offset) => _adc.ReadDoubleWord(offset);

    private void W(long offset, uint value) => _adc.WriteDoubleWord(offset, value);

    private void Run(long nanoseconds) => _machine.Run(nanoseconds);

    // on to the time t, in ns from the machine's start
    private void RunTo(long t)
    {
        if (t > Now)
        {
            Run(t - Now);
        }
    }

    // the ADC on and past tSTAB (1 us at most, DS5319 Table 47); the time then
    private long PowerUp()
    {
        W(CR2, ADON);
        Run(1000);
        return Now;
    }

    // one regular conversion of a channel, started by SWSTART, and 2 us for it
    private void Convert(uint channel, uint cr2 = 0)
    {
        W(SQR3, channel);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | cr2);
        W(CR2, ADON | EXTTRIG | EXTSEL_SW | cr2 | SWSTART);
        Run(2000);
    }

    // the DMA requests so far, each its time and DR's value, for a message
    private string Requests() => string.Join(",", _dma.Select(d => string.Create(CultureInfo.InvariantCulture, $"({d.At}, {d.Dr})")));

    /// <summary>
    /// A machine (Renode's framework, ported: Machine) for the ADC alone, on a chip with no CPU whose time is whole
    /// nanoseconds: its alarms run at their exact nanosecond, in the order they were set, and <see cref="Run"/> advances
    /// it as Renode's RunFor does, in quanta of 100 microseconds (USBTimeSources.Quantum) from the run's start, each
    /// ending in a sync point, the last at the run's end.
    /// </summary>
    private sealed class AdcMachine
    {
        private readonly NanosecondChip _chip = new();

        public AdcMachine() => Machine = new Machine(_chip);

        public Machine Machine { get; }

        public long Now => _chip.Now;

        public void Run(long nanoseconds)
        {
            var end = _chip.Now + nanoseconds;
            var quantum = (long)USBTimeSources.Quantum.Ticks;
            while (_chip.Now < end)
            {
                _chip.AdvanceTo(Math.Min(end, _chip.Now + quantum));
                USBTimeSources.Of(Machine).SyncPoint();
            }
        }
    }

    /// <summary>A chip with no CPU, whose time is whole nanoseconds, its alarms run at their time and in the order they were set.</summary>
    private sealed class NanosecondChip : SimulatedChip
    {
        private readonly List<(long At, long Order, Action Action)> _events = [];
        private long _order;

        public override string Name => "the ADC's machine";

        public override IReadOnlyList<GpioPort> Ports => [];

        public override int ImageBytes => 0;

        public override byte[] Ram => [];

        public override int ProgramCounter => 0;

        public override double Nanoseconds => Now;

        public long Now { get; private set; }

        public override void Schedule(double nanoseconds, Action action, bool signal = false) =>
            _events.Add((Now + (long)Math.Round(nanoseconds), _order++, action));

        public override void Unschedule(Action action) => _events.RemoveAll(e => ReferenceEquals(e.Action, action));

        // the alarms due by end, each at its time; then the time is end
        public void AdvanceTo(long end)
        {
            while (_events.Any(e => e.At <= end))
            {
                var next = _events.Where(e => e.At <= end).OrderBy(e => e.At).ThenBy(e => e.Order).First();
                _events.Remove(next);
                Now = Math.Max(Now, next.At);
                next.Action();
            }

            Now = end;
        }

        protected override void Step(long limit)
        {
        }
    }
}
