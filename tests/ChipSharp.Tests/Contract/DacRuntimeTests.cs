using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The analog outputs of the hardware contract in the ESP32's and the STM32H743's runtimes: each defines the four
/// functions in its analog inputs' file (esp32_adc.c, stm32h743_adc.c: no file of their own, so that a program without
/// them keeps its ELF's symbol table, and the ESP image its ELF's SHA-256); and what the C, chipsim's model of the
/// ESP32's DACs and Renode's model of the STM32H743's DAC1 take of the registers is the SVDs' (Espressif's esp32.svd,
/// ST's STM32H743x.svd): the second channel's fields where the C takes them from the first's, the offsets and bits the
/// models watch, and the reset value that makes the ESP32's DACs the cosine generator's until Dac.Output.
/// </summary>
public sealed class DacRuntimeTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly string[] Functions =
        ["ChipSharp_Runtime_DacOutput", "ChipSharp_Runtime_DacWrite", "ChipSharp_Runtime_DacVolts", "ChipSharp_Runtime_DacStop"];

    [Fact]
    public void Each_runtime_defines_the_four_functions_in_its_analog_inputs_file_and_ships_no_file_of_their_own()
    {
        var esp32 = new Esp32Runtime().Startup(Targets.Load("esp32-devkitc")).Files;
        var h743 = new Stm32h743Runtime().Startup(Targets.Load("weact-h743")).Files;

        foreach (var (files, name) in new[] { (esp32, Esp32Runtime.AdcFileName), (h743, Stm32h743Runtime.AdcFileName) })
        {
            var c = Assert.Single(files, f => f.FileName == name).Content;
            Assert.All(Functions, function => Assert.Matches(@"\nvoid " + function + @"\(", c));
            Assert.All(files.Where(f => f.FileName != name && f.FileName != HardwareContract.HeaderFileName),
                f => Assert.DoesNotContain("ChipSharp_Runtime_Dac", f.Content, StringComparison.Ordinal));
            Assert.DoesNotContain(files, f => f.FileName.Contains("dac", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void The_ESP32s_registers_are_the_SVDs_DAC2s_fields_at_DAC1s_bits_and_the_cosine_generator_after_reset()
    {
        var chip = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "esp32.svd"));
        int Bit(string register, string field) => chip.Register(register)!.Fields.Single(f => f.Name == field).Offset;
        ChipField Field(string register, string field) => chip.Register(register)!.Fields.Single(f => f.Name == field);

        // the C sets DAC2's step and power with DAC1's masks
        foreach (var field in new[] { "DAC", "XPD_DAC", "DAC_XPD_FORCE" })
        {
            var (dac1, dac2) = (Field("RTC_IO_PAD_DAC1", "PDAC1_" + field), Field("RTC_IO_PAD_DAC2", "PDAC2_" + field));
            Assert.Equal((dac1.Offset, dac1.Width), (dac2.Offset, dac2.Width));
        }

        // chipsim's model (EspDac): the offsets from RTCIO's and SENS's bases, the bits, the reset
        var rtcIo = chip.Peripherals.Single(p => p.Name == "RTC_IO").Base;
        var sens = chip.Peripherals.Single(p => p.Name == "SENS").Base;
        ulong Offset(string register, ulong peripheral) => chip.Register(register)!.Address - peripheral;
        Assert.Equal((0x84UL, 0x88UL), (Offset("RTC_IO_PAD_DAC1", rtcIo), Offset("RTC_IO_PAD_DAC2", rtcIo)));
        Assert.Equal((0x98UL, 0x9CUL), (Offset("SENS_SAR_DAC_CTRL1", sens), Offset("SENS_SAR_DAC_CTRL2", sens)));
        Assert.Equal((19, 8, 18, 10), (Bit("RTC_IO_PAD_DAC1", "PDAC1_DAC"), Field("RTC_IO_PAD_DAC1", "PDAC1_DAC").Width,
            Bit("RTC_IO_PAD_DAC1", "PDAC1_XPD_DAC"), Bit("RTC_IO_PAD_DAC1", "PDAC1_DAC_XPD_FORCE")));
        Assert.Equal((22, 24, 25), (Bit("SENS_SAR_DAC_CTRL1", "DAC_DIG_FORCE"), Bit("SENS_SAR_DAC_CTRL2", "DAC_CW_EN1"),
            Bit("SENS_SAR_DAC_CTRL2", "DAC_CW_EN2")));
        Assert.Equal(0x0300_0000UL, chip.Register("SENS_SAR_DAC_CTRL2")!.Reset);
        Assert.Equal((0x0UL, 4), (Field("SENS_SAR_MEAS_CTRL2", "SAR1_DAC_XPD_FSM").Mask & 0xFFFFFFF0,
            Field("SENS_SAR_MEAS_CTRL2", "SAR1_DAC_XPD_FSM").Width));
        Assert.Equal(3UL, chip.Register("SENS_SAR_MEAS_CTRL2")!.Reset & 0xF);
    }

    [Fact]
    public void The_STM32H743s_registers_are_the_SVDs_channel_2s_fields_16_bits_above_channel_1s()
    {
        var chip = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "STM32H743x.svd"));
        ChipField Field(string register, string field) => chip.Register(register)!.Fields.Single(f => f.Name == field);
        ulong Address(string register) => chip.Register(register)!.Address;

        // the C takes channel 2's halves of CR and MCR as channel 1's shifted by 16
        Assert.Equal(Field("DAC_CR", "EN1").Mask << 16, Field("DAC_CR", "EN2").Mask);
        Assert.Equal(Field("DAC_MCR", "MODE1").Mask << 16, Field("DAC_MCR", "MODE2").Mask);
        Assert.Equal((0, 3), (Field("DAC_MCR", "MODE1").Offset, Field("DAC_MCR", "MODE1").Width));
        Assert.Equal(0UL, chip.Register("DAC_MCR")!.Reset);
        Assert.Equal(29, Field("RCC_APB1LENR", "DAC12EN").Offset);

        // Renode's model of DAC1 (RenodeMachine.H743's overlay, RenodeScript.DacWatch): the offsets it keeps and
        // watches
        var dac = Address("DAC_CR");
        Assert.Equal(0x4000_7400UL, dac);
        Assert.Equal([0x08UL, 0x14UL, 0x20UL, 0x2CUL, 0x30UL, 0x3CUL, 0x48UL, 0x4CUL],
            new[] { "DAC_DHR12R1", "DAC_DHR12R2", "DAC_DHR12RD", "DAC_DOR1", "DAC_DOR2", "DAC_MCR", "DAC_SHHR", "DAC_SHRR" }
                .Select(name => Address(name) - dac));
        Assert.Equal((0x0001_0001UL, 0x0001_0001UL), (chip.Register("DAC_SHHR")!.Reset, chip.Register("DAC_SHRR")!.Reset));
        Assert.Equal((0, 12, 16), (Field("DAC_DHR12RD", "DACC1DHR").Offset, Field("DAC_DHR12RD", "DACC1DHR").Width,
            Field("DAC_DHR12RD", "DACC2DHR").Offset));
    }

    [Theory]
    [InlineData("esp32-devkitc", "esp32_adc.c", 255, 255)]
    [InlineData("weact-h743", "stm32h743_adc.c", 4095, 4096)]
    public void The_target_files_steps_are_the_runtimes(string board, string file, int highest, int divisor)
    {
        var target = Targets.Load(board);
        var project = board == "esp32-devkitc" ? "ChipSharp.Runtime.Esp32" : "ChipSharp.Runtime.Stm32h743";
        var c = File.ReadAllText(Path.Combine(Repository.Root, "src", project, file));

        Assert.Equal($"[0,{highest}]", target.Settings["dac"]!["value"]!.ToJsonString());
        Assert.Matches($@"#define DAC_HIGHEST {highest}\b", c);
        Assert.Matches(divisor == highest ? @"volts \* DAC_HIGHEST / DAC_REFERENCE" : @"volts \* DAC_STEPS / DAC_REFERENCE", c);
        Assert.Matches(@"#define DAC_REFERENCE 3\.3\b", c);
    }
}
