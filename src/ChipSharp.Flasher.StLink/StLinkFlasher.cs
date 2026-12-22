using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The flasher "stlink": ChipSharp's own ST-LINK client, with no outside tool. It writes a program into an STM32F1 (the
/// Blue Pill's STM32F103C8, a GD32F103C8 clone too), an STM32F4 (the Black Pill's STM32F411CE) or an STM32H742/743/750/753
/// (the WeAct board's STM32H743VI) through an ST-LINK V2, V2-1 or V3 on the chip's SWD pins, then resets the chip, which
/// runs it. It replaces the flasher "probe-rs" for those boards, which stays registered: <c>--flasher probe-rs</c> runs
/// probe-rs instead. What a flash does:
/// <list type="number">
/// <item>The ST-LINK found by its USB ids (<see cref="Programmer"/>; <see cref="FlashOptions.Port"/> its serial number when
/// more than one is plugged in) and opened through ChipSharp's own USB access (usbfs on Linux, WinUSB on Windows).</item>
/// <item>Out of the mode it is in (DFU, SWIM, debug), its firmware checked (V2J26 or later on a V2), the target voltage
/// read, the SWD clock set (1 MHz; 950 kHz on a V2), SWD entered (with the reset pin held low first when the target says
/// "stlink.connectUnderReset" or "probeRs.connectUnderReset": the core is then stopped as the pin is let go).</item>
/// <item>The chip checked: its core (CPUID) and its device id (DBGMCU_IDCODE) must be the target's chip (for an STM32F1
/// any STM32F1, or a clone with a Cortex-M3 that gives no STM32's id); its read-out protection must be off.</item>
/// <item>The chip reset and stopped at its first instruction, its watchdogs frozen while it is stopped; the pages or
/// sectors the program has bytes in erased, the program written, the flash locked again (<see cref="StmFlash"/>).</item>
/// <item>The flash read back and compared, byte for byte, with the program (as probe-rs's --verify does).</item>
/// <item>The chip reset to run it, and the ST-LINK let go.</item>
/// </list>
/// The program is the .elf the build writes (these targets have no "image"), or a .hex, or a .bin written at the flash's
/// origin (<see cref="FlashImage"/>). Every failure is a <see cref="ChipSharpException"/> that says what is wrong and what
/// to do: no ST-LINK, one that cannot be opened (<see cref="UsbProgrammer.Open"/>), old firmware, no chip on the wires,
/// another chip than the target's, read-out protection, a flash controller's refusal, a read-back that differs, a USB
/// timeout.
/// </summary>
public sealed class StLinkFlasher : IFlasher
{
    /// <summary>The flasher's name, a target's "flasher".</summary>
    public const string FlasherName = "stlink";

    /// <summary>ST's ST-LINK firmware upgrade, for messages.</summary>
    internal const string Upgrade =
        "ST's ST-LINK upgrade (STSW-LINK007, https://www.st.com/en/development-tools/stsw-link007.html, which updates a " +
        "clone too)";

    /// <summary>How the ST-LINK is wired to the board, for messages.</summary>
    internal const string SwdWiring =
        "its SWDIO to the board's SWDIO or DIO pin (PA13), SWCLK to SWCLK or CLK (PA14), GND to GND, and 3.3V to 3.3V (or " +
        "power the board through its USB port)";

    /// <summary>
    /// The ST-LINKs, by USB id (stlink-org's stlink_hw.c, from ST's TN1235; probe-rs's USB_PID_EP_MAP): the V2 0483:3748,
    /// the V2-1 0483:374b (and 3752 without its mass storage), the V3 0483:374e, 374f, 3753 and 3754; their debug protocol
    /// on interface 0. On Windows they need WinUSB, which ST's own driver is built on.
    /// </summary>
    public static UsbProgrammer Programmer { get; } = new("ST-LINK",
        [
            new UsbId(0x0483, 0x3748), new UsbId(0x0483, 0x374b), new UsbId(0x0483, 0x3752), new UsbId(0x0483, 0x374e),
            new UsbId(0x0483, 0x374f), new UsbId(0x0483, 0x3753), new UsbId(0x0483, 0x3754),
        ], 0)
    {
        Fallback = "probe-rs",
        Wiring = SwdWiring,
        OtherKinds = "A CMSIS-DAP probe (a Raspberry Pi Debug Probe, a WCH-LinkE in its ARM mode, a DAPLink) is flashed " +
            "with --flasher cmsis-dap; a probe of another kind (a J-Link, a CMSIS-DAP probe with v1 only) with --flasher " +
            "probe-rs.",
        Others = "STM32CubeProgrammer, STM32CubeIDE, OpenOCD, probe-rs, st-flash",
        WindowsDriver = "ST's ST-LINK driver (STSW-LINK009, https://www.st.com/en/development-tools/stsw-link009.html) or " +
            "WinUSB through Zadig (https://zadig.akeo.ie: Options > List All Devices, the ST-LINK, WinUSB)",
    };

    private readonly IUsbHost _host;
    private readonly Action<int> _sleep;

    public StLinkFlasher()
        : this(UsbHost.System, Thread.Sleep)
    {
    }

    /// <summary>For proofs: the ST-LINKs of <paramref name="host"/>, and <paramref name="sleep"/> for each wait (so many milliseconds).</summary>
    internal StLinkFlasher(IUsbHost host, Action<int> sleep)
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

        // everything about the target and the program before the ST-LINK is looked for
        var settings = StLinkSettings.Read(target);
        var image = FlashImage.Read(Path.GetFullPath(imagePath), target, settings);
        using var link = Programmer.Open(_host, options.Port);
        new StLinkSession(link, _sleep, settings, image, target, Path.GetFileName(imagePath), progress, cancellationToken).Run();
    }
}
