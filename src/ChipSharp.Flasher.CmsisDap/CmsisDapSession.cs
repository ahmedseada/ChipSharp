using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.StLink;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.CmsisDap;

/// <summary>
/// One flash through an opened CMSIS-DAP probe: connecting is the probe's own (what it is, SWD, the clock, the chip's
/// debug port brought up: <see cref="SwdTarget.Attach"/>); the rest, and what each failure says, is
/// <see cref="StmSession"/>'s, the same as the flasher "stlink"'s, through the chip's MEM-AP (<see cref="SwdTarget"/>).
/// </summary>
internal sealed class CmsisDapSession : StmSession
{
    /// <summary>The SWD clock: 1 MHz, as the flasher "stlink" and probe-rs use; the probe takes the nearest it can.</summary>
    public const int SwdHertz = 1_000_000;

    private readonly IUsbLink _link;
    private readonly DapClient _dap;
    private readonly SwdTarget _swd;
    private string _version = "";

    public CmsisDapSession(IUsbLink link, DapEndpoints endpoints, Action<int> sleep, StLinkSettings settings, FlashImage image,
        TargetDescription target, string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
        : this(link, new DapClient(link, endpoints), sleep, settings, image, target, file, progress, cancellationToken)
    {
    }

    private CmsisDapSession(IUsbLink link, DapClient dap, Action<int> sleep, StLinkSettings settings, FlashImage image,
        TargetDescription target, string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
        : this(link, dap, new SwdTarget(dap, sleep), sleep, settings, image, target, file, progress, cancellationToken)
    {
    }

    private CmsisDapSession(IUsbLink link, DapClient dap, SwdTarget swd, Action<int> sleep, StLinkSettings settings,
        FlashImage image, TargetDescription target, string file, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken)
        : base(swd, sleep, settings, image, target, file, progress, cancellationToken)
    {
        _link = link;
        _dap = dap;
        _swd = swd;
    }

    /// <summary>"Debug Probe (CMSIS-DAP) (USB 2e8a:000c, serial E6616407E3646B29), CMSIS-DAP 2.1.0": what the progress lines start with.</summary>
    protected override string Where => $"{_link.Device}{(_version.Length > 0 ? $", CMSIS-DAP {_version}" : "")}";

    protected override string ProtectionRemoval =>
        "set Read Out Protection to level 0 with ST's STM32CubeProgrammer (Option bytes, Read Out Protection, Apply), which " +
        "does not talk to a CMSIS-DAP probe: connect it through an ST-LINK, or through the chip's own bootloader (BOOT0 held " +
        "high; over a USB-serial adapter on PA9 and PA10, or over USB on an STM32F4 or H7)";

    protected override string ResetPin => "the probe's reset pin (RST or nRESET; a Raspberry Pi Debug Probe has none)";

    protected override string UsbAdvice =>
        "update the probe's firmware (a Raspberry Pi Debug Probe's from Raspberry Pi's debugprobe releases, a WCH-LinkE's " +
        "with WCH-LinkUtility), or flash with --flasher probe-rs";

    /// <summary>
    /// What the probe is (DAP_Info: its protocol version, that it does SWD, its packet size), SWD connected, the clock set
    /// and WAITs retried, the reset pin held when the target says, then the chip's debug port brought up; a chip that
    /// does not answer is a message that says what to check.
    /// </summary>
    protected override void Connect()
    {
        _version = _dap.InfoText(DapClient.ProtocolVersionId);
        var capabilities = _dap.Info(DapClient.CapabilitiesId);
        if (capabilities.Length == 0 || (capabilities[0] & DapClient.SwdCapability) == 0)
        {
            throw new ChipSharpException($"The CMSIS-DAP probe, {_link.Device}, says it cannot do SWD (only JTAG), which " +
                "ChipSharp's CMSIS-DAP client writes an STM32 through: flash with --flasher probe-rs.");
        }

        _dap.ReadPacketSize();
        if (_dap.Connect(DapClient.SwdPort) != DapClient.SwdPort)
        {
            throw new ChipSharpException($"The CMSIS-DAP probe, {_link.Device}, would not connect its pins as SWD: unplug it, " +
                "plug it in again and flash again; if it goes on, flash with --flasher probe-rs.");
        }

        _dap.Clock(SwdHertz);
        _dap.Configure(0, SwdTarget.WaitRetries, 0);
        if (Settings.ConnectUnderReset)
        {
            _swd.Reset(hold: true);
        }

        Report(string.Create(CultureInfo.InvariantCulture,
            $"connecting to the {Chip} over SWD at {SwdHertz / 1000} kHz{(Settings.ConnectUnderReset ? ", its reset pin held" : "")}"), 0);
        try
        {
            _swd.Attach();
        }
        catch (DapException e) when (e.Failure is DapFailure.NoAnswer or DapFailure.Garbled or DapFailure.Fault or DapFailure.Wait
                                         or DapFailure.Other)
        {
            throw new ChipSharpException(NotFound(e), e);
        }

        if (Settings.ConnectUnderReset)
        {
            Doing = "stopping the chip as its reset pin was let go";
            Core.HaltOutOfReset();
            Halted = true;
        }
    }

    /// <summary>DAP_Disconnect: the probe lets go of the wires (and the reset pin), and the chip runs on.</summary>
    protected override void Leave() => _dap.Disconnect();

    /// <summary>A command the probe's firmware does not know.</summary>
    protected override string? ProbeFailure(Exception e) => e is DapException { Failure: DapFailure.Unknown } dap
        ? $"The CMSIS-DAP probe's firmware{(_version.Length > 0 ? $" ({_version})" : "")} does not know a command ChipSharp " +
          $"sends ({dap.Command}): update the probe's firmware, or flash with --flasher probe-rs."
        : null;

    /// <summary>No chip answered on the wires, or its answers were garbled: what to check.</summary>
    private string NotFound(DapException e)
    {
        var start = $"The CMSIS-DAP probe, {_link.Device}, ";
        return e.Failure switch
        {
            DapFailure.NoAnswer => start + $"found no chip on its SWD pins (nothing answered it): wire " +
                $"{CmsisDapFlasher.SwdWiring}; check the wires and that the board has power.{UnderResetHint()}",
            DapFailure.Other => start + $"found a chip on its SWD pins that it cannot reach the memory of ({e.Message}): " +
                $"check that the board is the target's, with an {Chip}.",
            DapFailure.Garbled => start + "got only garbled answers on its SWD pins (SWD parity or protocol errors): check that " +
                $"SWDIO and SWCLK are not swapped, that the wires are short and GND is wired too, and that the board has power." +
                UnderResetHint(),
            _ => start + $"got no clear answer from a chip on its SWD pins ({e.Message}): check the wires (short ones, GND " +
                $"too) and that the board has power.{UnderResetHint()}",
        };
    }
}
