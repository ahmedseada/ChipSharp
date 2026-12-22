using ChipSharp.Abstractions;
using ChipSharp.Flasher.StLink;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.CmsisDap;

/// <summary>
/// The flasher "cmsis-dap": ChipSharp's own CMSIS-DAP client, with no outside tool. It writes a program into an STM32F1
/// (the Blue Pill), an STM32F4 (the Black Pill) or an STM32H742/743/750/753 (the WeAct H743), as the flasher "stlink"
/// does, but through a CMSIS-DAP probe on the chip's SWD pins: a Raspberry Pi Debug Probe (or a Pico running Raspberry
/// Pi's debugprobe firmware, once called picoprobe), a WCH-LinkE in its ARM mode, a DAPLink. The targets name the flasher
/// "stlink"; <c>--flasher cmsis-dap</c> picks this one, and reads the same settings ("stlink.chip", "stlink.family",
/// "stlink.connectUnderReset", and probe-rs's). What a flash does:
/// <list type="number">
/// <item>The probe found by its USB ids (<see cref="Programmer"/>; <see cref="FlashOptions.Port"/> its serial number when
/// more than one is plugged in), its CMSIS-DAP v2 interface found in its USB descriptors and opened
/// (<see cref="CmsisDapUsb"/>), through ChipSharp's own USB access (usbfs on Linux, WinUSB on Windows). CMSIS-DAP v1
/// (USB HID) is not spoken: such a probe is flashed with --flasher probe-rs.</item>
/// <item>The probe asked what it is (DAP_Info), connected as SWD at 1 MHz, the reset pin held when the target says
/// "connectUnderReset"; the chip's debug port brought up (a line reset, the JTAG-to-SWD switch, its id, its power: ADIv5,
/// <see cref="SwdTarget"/>).</item>
/// <item>The rest as the flasher "stlink" does it, the same code (<see cref="StmSession"/>): the chip checked (its core,
/// its device id, its read-out protection), reset and stopped, the pages or sectors erased and the program written
/// (<see cref="StmFlash"/>), read back and compared, the chip reset to run it, and the probe let go
/// (DAP_Disconnect).</item>
/// </list>
/// The program is the .elf the build writes, or a .hex, or a .bin written at the flash's origin (<see cref="FlashImage"/>).
/// Every failure is a <see cref="ChipSharpException"/> that says what is wrong and what to do: no probe (an ST-LINK or a
/// WCH-LinkE in its RISC-V mode named when one is there instead), one that cannot be opened, CMSIS-DAP v1 only, no chip on
/// the wires, another chip than the target's, read-out protection, a flash controller's refusal, a read-back that
/// differs, a USB timeout.
/// </summary>
public sealed class CmsisDapFlasher : IFlasher
{
    /// <summary>The flasher's name, which <c>--flasher</c> takes.</summary>
    public const string FlasherName = "cmsis-dap";

    /// <summary>The flasher that does the same through the outside tool (probe-rs), for messages.</summary>
    public const string FallbackName = "probe-rs";

    /// <summary>How a CMSIS-DAP probe is wired to the board, for messages.</summary>
    internal const string SwdWiring =
        "its SWDIO (SD on a Raspberry Pi Debug Probe) to the board's SWDIO or DIO pin (PA13), SWCLK (SC) to SWCLK or CLK " +
        "(PA14), GND to GND, and its 3.3V to 3.3V or the board powered through its USB port (a Raspberry Pi Debug Probe " +
        "gives no power)";

    /// <summary>
    /// The CMSIS-DAP probes, by USB id: the Raspberry Pi Debug Probe and Raspberry Pi's debugprobe firmware on a Pico
    /// 2e8a:000c (debugprobe's usb_descriptors.c, MIT: its CMSIS-DAP v2 interface 0); a WCH-LinkE in its ARM mode 1a86:8012
    /// (probe-rs's tools.rs); Arm's DAPLink 0d28:0204 (pyOCD's common.py, Apache-2.0). Which interface is CMSIS-DAP v2 is
    /// read from the probe's descriptors (<see cref="CmsisDapUsb"/>), so <see cref="UsbProgrammer.Interface"/> is only
    /// where that starts. On Windows a probe's CMSIS-DAP v2 interface gets WinUSB by itself (its MS OS descriptors ask
    /// for it), or through Zadig.
    /// </summary>
    public static UsbProgrammer Programmer { get; } = new("CMSIS-DAP probe",
        [new UsbId(0x2e8a, 0x000c), new UsbId(0x1a86, 0x8012), new UsbId(0x0d28, 0x0204)], 0)
    {
        Fallback = FallbackName,
        Wiring = SwdWiring,
        OtherKinds = "An ST-LINK is flashed with --flasher stlink; a probe of another kind (a J-Link, a CMSIS-DAP probe with " +
            "other USB ids) with --flasher probe-rs.",
        Others = "probe-rs, OpenOCD, pyOCD, Keil MDK, another debugger",
        WindowsDriver = "WinUSB on its CMSIS-DAP v2 interface, which Windows installs by itself for most probes, and Zadig " +
            "otherwise (https://zadig.akeo.ie: Options > List All Devices, the probe's CMSIS-DAP v2 interface, WinUSB, Install " +
            "Driver)",
    };

    private readonly IUsbHost _host;
    private readonly Action<int> _sleep;

    public CmsisDapFlasher()
        : this(UsbHost.System, Thread.Sleep)
    {
    }

    /// <summary>For proofs: the probes of <paramref name="host"/>, and <paramref name="sleep"/> for each wait (so many milliseconds).</summary>
    internal CmsisDapFlasher(IUsbHost host, Action<int> sleep)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(sleep);
        _host = host;
        _sleep = sleep;
    }

    public string Name => FlasherName;

    public Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(() => Flash(imagePath, target, options, progress, cancellationToken), cancellationToken);
    }

    /// <summary><see cref="FlashAsync"/>, on the caller's thread.</summary>
    public void Flash(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        // everything about the target and the program before the probe is looked for
        var settings = StLinkSettings.Read(target, FlasherName, "ChipSharp's CMSIS-DAP client");
        var image = FlashImage.Read(Path.GetFullPath(imagePath), target, settings, FlasherName);
        var (link, endpoints) = CmsisDapUsb.Open(_host, options.Port, Programmer);
        using (link)
        {
            new CmsisDapSession(link, endpoints, _sleep, settings, image, target, Path.GetFileName(imagePath), progress,
                cancellationToken).Run();
        }
    }
}
