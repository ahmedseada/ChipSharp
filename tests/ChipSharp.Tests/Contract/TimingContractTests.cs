using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Pfs154;
using ChipSharp.Runtime.Stm8s103;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The hardware contract's functions for timing-critical lines (ChipSharp.Hardware's Interrupts, Pin.Low, Pin.Release and
/// Pin.PulseIn): the native code's only, not the interpreter's; on the SDCC chips, whose linker takes a module whole,
/// each in a module of its own, so a program that never calls one links none of it; the PC's Interrupts doing nothing.
/// </summary>
public sealed class TimingContractTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly string[] Added =
    [
        "ChipSharp_Runtime_PinLow", "ChipSharp_Runtime_PinRelease", "ChipSharp_Runtime_PinPulseIn",
        "ChipSharp_Runtime_InterruptsOff", "ChipSharp_Runtime_InterruptsRestore",
    ];

    [Fact]
    public void The_functions_are_the_native_codes_with_PulseIn_a_wait_and_the_others_a_handlers_too()
    {
        // native code's only (the Wi-Fi functions are too: only these five's own place is checked here)
        Assert.All(Added, name => Assert.False(HardwareContract.Find(name)!.Interpreter));
        Assert.All(Added, name => Assert.Equal(HardwareFunctionKind.Runtime, HardwareContract.Find(name)!.Kind));
        Assert.Equal(["ChipSharp_Runtime_PinPulseIn"], Added.Where(name => !HardwareContract.Find(name)!.Reentrant));
        Assert.Equal("pulseIn", HardwareContract.Find("ChipSharp_Runtime_PinPulseIn")!.Guard);
        Assert.All(Added.Where(name => name != "ChipSharp_Runtime_PinPulseIn"),
            name => Assert.Null(HardwareContract.Find(name)!.Guard));
        Assert.Equal("ChipSharp.Hardware.Pin.PulseIn(int, bool, int)", HardwareContract.Find("ChipSharp_Runtime_PinPulseIn")!.CSharp);
        Assert.Equal("ChipSharp.Hardware.Interrupts.Off()", HardwareContract.Find("ChipSharp_Runtime_InterruptsOff")!.CSharp);
    }

    [Fact]
    public void On_the_STM8S103_each_is_a_module_of_its_own_and_the_open_drain_pins_share_only_their_table()
    {
        var target = Targets.Load("stm8s103-board");
        var files = new Stm8s103Runtime().Startup(target).Files;

        Assert.Equal("stm8s103f3_pins_low.c", DefiningFile(files, "ChipSharp_Runtime_PinLow").FileName);
        Assert.Equal("stm8s103f3_pins_release.c", DefiningFile(files, "ChipSharp_Runtime_PinRelease").FileName);
        Assert.Equal("stm8s103f3_pins_pulsein.c", DefiningFile(files, "ChipSharp_Runtime_PinPulseIn").FileName);
        Assert.Equal("stm8_interrupts_api.c", DefiningFile(files, "ChipSharp_Runtime_InterruptsOff").FileName);
        Assert.Equal("stm8_interrupts_api.c", DefiningFile(files, "ChipSharp_Runtime_InterruptsRestore").FileName);
        // the runtime's own pair stays in a module without them, which nearly every program links
        var helpers = Assert.Single(files, f => f.FileName == "stm8_interrupts_helpers.c");
        Assert.Contains("u8 chipsharp_interrupts_off(void)", helpers.Content);
        Assert.Empty(ContractFunctions(helpers.Content));
        // the masks the three and Pin.Read take a pin's bit from
        var line = Assert.Single(files, f => f.FileName == "stm8s103f3_pins_line.c");
        Assert.Contains("const u8 chipsharp_line_masks[", line.Content);
        Assert.Empty(ContractFunctions(line.Content));
        Assert.All(files.Where(f => f.FileName.EndsWith(".c", StringComparison.Ordinal) && f.FileName != "stm8_startup.c"),
            file => Assert.True(file.Library, file.FileName));
    }

    [Fact]
    public void On_the_PFS154_each_is_a_file_of_its_own_in_the_library_and_PulseIn_is_in_none()
    {
        var target = Targets.Load("pfs154-bare");
        var files = new Pfs154Runtime().Startup(target).Files;

        Assert.Equal("pfs154_pin_low.s", DefiningFile(files, "ChipSharp_Runtime_PinLow").FileName);
        Assert.Equal("pfs154_pin_release.s", DefiningFile(files, "ChipSharp_Runtime_PinRelease").FileName);
        Assert.Equal("pfs154_interrupts.s", DefiningFile(files, "ChipSharp_Runtime_InterruptsOff").FileName);
        Assert.Equal("pfs154_interrupts.s", DefiningFile(files, "ChipSharp_Runtime_InterruptsRestore").FileName);
        Assert.All(new[] { "pfs154_pin_low.s", "pfs154_pin_release.s", "pfs154_interrupts.s" },
            name => Assert.True(Assert.Single(files, f => f.FileName == name).Library, name));
        Assert.DoesNotContain(files, f => f.FileName != HardwareContract.HeaderFileName
            && f.Content.Contains("ChipSharp_Runtime_PinPulseIn", StringComparison.Ordinal));
        Assert.False(target.HasCapability("pulseIn"));
        Assert.DoesNotContain(HardwareContract.For(target), f => f.Name == "ChipSharp_Runtime_PinPulseIn");
        // Off keeps them off through the runtime's own functions: the byte their interrupts_back looks at
        var interrupts = Assert.Single(files, f => f.FileName == "pfs154_interrupts.s").Content;
        Assert.Contains("mov _chipsharp_pdk14_in_interrupt, a", interrupts);
        Assert.Contains("clear _chipsharp_pdk14_in_interrupt", interrupts);
    }

    [Fact]
    public void The_PCs_runtime_has_Interrupts_doing_nothing_and_no_pins()
    {
        var source = string.Concat(new WindowsX64Runtime().Startup(Targets.Load("host")).Files.Select(f => f.Content));

        Assert.Contains("int ChipSharp_Runtime_InterruptsOff(void)\n{\n    return 0;\n}", source.ReplaceLineEndings("\n"));
        Assert.Contains("void ChipSharp_Runtime_InterruptsRestore(int state)", source);
        Assert.DoesNotContain("ChipSharp_Runtime_PinLow", source);
        Assert.DoesNotContain("ChipSharp_Runtime_PinPulseIn", source);
    }

    /// <summary>The one file of <paramref name="files"/> that defines <paramref name="name"/> (C, or assembly's label).</summary>
    private static GeneratedFile DefiningFile(IReadOnlyList<GeneratedFile> files, string name) =>
        Assert.Single(files, f => Regex.IsMatch(f.Content.ReplaceLineEndings("\n"),
            $@"(\b{Regex.Escape(name)}\([^;{{]*\)[^;{{]*\n?\{{|^_{Regex.Escape(name)}::)", RegexOptions.Multiline));

    /// <summary>The functions of the contract that <paramref name="c"/> defines.</summary>
    private static List<string> ContractFunctions(string c) =>
    [
        .. HardwareContract.Functions.Select(f => f.Name)
            .Where(name => Regex.IsMatch(c.ReplaceLineEndings("\n"), $@"\b{Regex.Escape(name)}\([^;{{]*\)[^;{{]*\n?\{{")),
    ];
}
