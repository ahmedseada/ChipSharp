using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// One flash through an opened ST-LINK: the steps <see cref="StLinkFlasher"/> lists. Connecting is the ST-LINK's own
/// (its mode left, its firmware checked, the target voltage read, the clock set, SWD entered); the rest, and what each
/// failure says, is <see cref="StmSession"/>'s, through the ST-LINK's commands (<see cref="StLinkTarget"/>).
/// </summary>
internal sealed class StLinkSession : StmSession
{
    private readonly IUsbLink _link;
    private readonly StLinkClient _stLink;
    private double? _voltage;

    public StLinkSession(IUsbLink link, Action<int> sleep, StLinkSettings settings, FlashImage image, TargetDescription target,
        string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
        : this(link, new StLinkClient(link, sleep), sleep, settings, image, target, file, progress, cancellationToken)
    {
    }

    private StLinkSession(IUsbLink link, StLinkClient stLink, Action<int> sleep, StLinkSettings settings, FlashImage image,
        TargetDescription target, string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
        : base(new StLinkTarget(stLink), sleep, settings, image, target, file, progress, cancellationToken)
    {
        _link = link;
        _stLink = stLink;
    }

    /// <summary>"STM32 STLink (USB 0483:3748, serial 066DFF...), firmware V2J37S7": what the progress lines start with.</summary>
    protected override string Where => $"{_link.Device}{(_stLink.Version.Hardware > 0 ? $", firmware {_stLink.Version}" : "")}";

    protected override string ProtectionRemoval =>
        "set Read Out Protection to level 0 with ST's STM32CubeProgrammer (connect through the ST-LINK, Option bytes, Read " +
        "Out Protection, Apply)";

    protected override string ResetPin => "the ST-LINK's RST";

    protected override string UsbAdvice => $"update its firmware with {StLinkFlasher.Upgrade}";

    /// <summary>Out of the ST-LINK's mode, its firmware checked, the voltage read, the clock set, SWD entered (under reset when the target says).</summary>
    protected override void Connect()
    {
        var mode = _stLink.Mode();
        if (mode is < StLinkClient.DfuMode or > StLinkClient.SwimMode)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The ST-LINK, {_link.Device}, says it is in a mode ChipSharp does not know (mode {mode}): unplug it, plug it " +
                $"in again and flash again; if it stays so, update its firmware with {StLinkFlasher.Upgrade}."));
        }

        _stLink.Leave(mode);
        var version = _stLink.ReadVersion();
        Firmware(version);
        try
        {
            _voltage = _stLink.TargetVoltage();
        }
        catch (StLinkException)
        {
            _voltage = null;
        }

        if (Settings.ConnectUnderReset)
        {
            _stLink.Reset(hold: true);
        }

        var khz = _stLink.Speed(StLinkClient.SwdKilohertz);
        Report(string.Create(CultureInfo.InvariantCulture,
            $"connecting to the {Chip} over SWD at {khz} kHz{(Settings.ConnectUnderReset ? ", its reset pin held" : "")}"), 0);
        try
        {
            _stLink.Enter();
            if (_stLink.DebugPortId() is 0 or uint.MaxValue)
            {
                throw new ChipSharpException(NotFound(null));
            }
        }
        catch (StLinkException e) when (e.NoTarget || e.Fault || e.IsWait)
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

    /// <summary>The ST-LINK's firmware: a V2 needs SWD and V2J26 (16-bit writes, for an STM32F1's flash); every V3 has them.</summary>
    private void Firmware(StLinkVersion version)
    {
        if (version.Hardware < 2)
        {
            throw new ChipSharpException(
                $"The ST-LINK, {_link.Device}, is a first ST-LINK (V1), which ChipSharp's ST-LINK client does not talk to: use " +
                "an ST-LINK V2, V2-1 or V3, or flash with --flasher probe-rs.");
        }

        if (version.Jtag == 0)
        {
            throw new ChipSharpException(
                $"The ST-LINK's firmware ({version}) has no SWD, which an STM32 is written through (an ST-LINK for STM8 only?): " +
                $"update it with {StLinkFlasher.Upgrade}, then flash again.");
        }

        if (version.Hardware == 2 && version.Jtag < StLinkClient.OldestV2Firmware)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The ST-LINK's firmware is {version}, too old for ChipSharp's ST-LINK client: it needs V2J" +
                $"{StLinkClient.OldestV2Firmware} or later (the 16-bit writes an STM32F1's flash takes). Update it with " +
                $"{StLinkFlasher.Upgrade}, then flash again."));
        }
    }

    /// <summary>The ST-LINK leaves SWD (it lets go of the wires, and the chip runs on).</summary>
    protected override void Leave() => _stLink.Exit();

    /// <summary>An ST-LINK status the shared messages do not cover: held in another mode, a command its firmware does not know.</summary>
    protected override string? ProbeFailure(Exception e) => e switch
    {
        StLinkException { Status: 0x0E } => "The ST-LINK is held in another mode (by another program, such as " +
            "STM32CubeProgrammer or an STM8 tool): close it, unplug the ST-LINK and plug it in again, then flash again.",
        StLinkException { Unknown: true } stLink => $"The ST-LINK's firmware ({_stLink.Version}) does not know a " +
            $"command ChipSharp sends ({stLink.Command}): update it with {StLinkFlasher.Upgrade}, then flash again.",
        _ => null,
    };

    /// <summary>
    /// No chip answered on the wires (<paramref name="refusal"/> the ST-LINK's status, when it gave one): what to check, with
    /// what the ST-LINK reads on its target voltage pin. A genuine ST-LINK may refuse a chip that is not ST's ("no device
    /// connected": probe-rs's constants.rs says as much of its status 0x05).
    /// </summary>
    private string NotFound(StLinkException? refusal)
    {
        var power = _voltage switch
        {
            null => " and that the board has power",
            < 1.5 => string.Create(CultureInfo.InvariantCulture,
                $" and the board's power: the ST-LINK reads {_voltage:0.0} V on its 3.3V pin, so the board has no power or the " +
                $"pin is not wired (power the board through its USB port, or wire the ST-LINK's 3.3V to it)"),
            _ => string.Create(CultureInfo.InvariantCulture,
                $" (the ST-LINK reads {_voltage:0.0} V on its 3.3V pin, so the board has power: check that SWDIO and SWCLK " +
                $"are not swapped)"),
        };
        var clone = refusal?.Status == 0x05
            ? " The ST-LINK said no device is connected, which its firmware also says of a chip that is not ST's (a CKS32F103 " +
              "sold as an STM32F103C8): with such a chip, flash with --flasher probe-rs through another probe."
            : "";
        return $"The ST-LINK, {_link.Device}, found no chip on its SWD pins: wire {StLinkFlasher.SwdWiring}; check the wires" +
            $"{power}.{UnderResetHint()}{clone}";
    }
}
