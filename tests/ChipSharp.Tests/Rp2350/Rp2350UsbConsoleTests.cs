using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The RP2350's console on its own USB port (the board "rp2350-zero-usb", "consolePort": "usb"; not yet tried on a real
/// board): the setting and the files it builds in (none on the RP2350-Zero's UART0, every one after its own), and a build
/// that links every function of the contract with it. The device and the shared files' registers are
/// <see cref="PicoUsbConsoleTests"/>'s, which check both chips.
/// </summary>
public sealed class Rp2350UsbConsoleTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_console_is_UART0_unless_the_board_says_usb_and_only_then_are_the_USB_files_built_in()
    {
        var runtime = new Rp2350Runtime();
        var zero = Targets.Load("rp2350-zero");
        var usb = Targets.Load("rp2350-zero-usb");

        Assert.Equal("uart0", zero.Setting(UsbCdcConsole.ConsolePortSetting));
        Assert.False(Rp2350Runtime.ConsoleOnUsb(zero));
        var files = runtime.Startup(zero).Files.Select(f => f.FileName).ToList();
        Assert.All(PicoUsbConsoleTests.UsbFiles("rp2350"), file => Assert.DoesNotContain(file, files));

        Assert.True(Rp2350Runtime.ConsoleOnUsb(usb));
        var withUsb = runtime.Startup(usb).Files.Select(f => f.FileName).ToList();
        Assert.Equal(PicoUsbConsoleTests.UsbFiles("rp2350"), withUsb[^5..]);
        Assert.Equal(files, withUsb[..^5]);
        Assert.Equal(["rp2350-zero-usb", "rp2350-zero", "rp2350", "armv7m"], usb.InheritanceChain);
        Assert.Equal(("uf2-copy", "RP2350", "RP2350-Zero"), (usb.Flasher, usb.Setting("uf2Drive"), usb.Setting("boardName")));
        Assert.Equal(("0x1209", "0x0001", "ChipSharp RP2350-Zero"),
            (usb.Setting("usb.vid"), usb.Setting("usb.pid"), usb.Setting("usb.product")));
    }

    /// <summary>
    /// A program that takes the address of every function the board's target has links with the runtime's files, as a
    /// build takes them (the storage area's too), on "rp2350-zero-usb": the console's are rp2350_usb.c's, with the USB
    /// interrupt (IRQ 14), the program's end that goes on answering the PC and the HardFault's.
    /// </summary>
    [PicoFact]
    public void A_build_with_the_USB_console_defines_every_function_of_the_contract()
    {
        var target = Targets.Load("rp2350-zero-usb").WithoutHeap();
        var (names, symbols) = PicoUsbConsoleTests.LinkContract(target, new Rp2350Runtime(), _scratch);

        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        foreach (var symbol in new[] { "chipsharp_isr_irq14", "rp2350_usb_before_halt", "rp2350_usb_fault", "chipsharp_usb_write",
                     "chipsharp_usb_read", "chipsharp_rp2_usb_interrupt", "chipsharp_usb_setup", "chipsharp_usb_device" })
        {
            Assert.Contains(symbol, symbols.Keys);
        }
    }

    /// <summary>
    /// A program that uses Storage builds for the RP2350-Zero with the USB console as with UART0's (the storage area's
    /// file beside the USB console's), and the build reports its area: the flash after the image, in 4 KB sectors.
    /// </summary>
    [PicoFact]
    public void A_program_that_uses_Storage_builds_with_the_USB_console()
    {
        var result = PicoUsbConsoleTests.BuildStorageProgram("rp2350-zero-usb", _scratch);

        Assert.Equal(("flash", 4096UL), (result.Storage!.Memory, result.Storage.EraseSize));
        Assert.True(File.Exists(result.OutputPath), result.OutputPath);
    }
}
