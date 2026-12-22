using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>One flash through an opened ST-LINK: the steps <see cref="StLinkFlasher"/> lists, and what each failure says.</summary>
internal sealed class StLinkSession
{
    private readonly IUsbLink _link;
    private readonly Action<int> _sleep;
    private readonly StLinkSettings _settings;
    private readonly FlashImage _image;
    private readonly TargetDescription _target;
    private readonly string _file;
    private readonly IProgress<FlashProgress>? _progress;
    private readonly CancellationToken _cancellationToken;
    private readonly StLinkClient _stLink;
    private readonly CortexM _core;
    private readonly string _chip;
    private string _doing = "connecting to it";
    private string _found = "";
    private double? _voltage;
    private StmFlash? _flash;
    private bool _halted;
    private bool _partly;   // the flash erased or written, and not yet read back whole

    public StLinkSession(IUsbLink link, Action<int> sleep, StLinkSettings settings, FlashImage image, TargetDescription target,
        string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        _link = link;
        _sleep = sleep;
        _settings = settings;
        _image = image;
        _target = target;
        _file = file;
        _progress = progress;
        _cancellationToken = cancellationToken;
        _stLink = new StLinkClient(link, sleep);
        _core = new CortexM(_stLink, sleep);
        _chip = settings.Chip;
    }

    /// <summary>"STM32 STLink (USB 0483:3748, serial 066DFF...), firmware V2J37S7": what the progress lines start with.</summary>
    private string Where => $"{_link.Device}{(_stLink.Version.Hardware > 0 ? $", firmware {_stLink.Version}" : "")}";

    public void Run()
    {
        try
        {
            Connect();
            var device = Identify();
            _flash = StmFlash.For(_settings.Family, _stLink, _sleep, _settings.Flash, device);
            Protection();
            Write();
            Verify();
            Restart();
            Report($"written and read back, and the {_chip} restarted; the {_target.Name} runs it", 1);
        }
        catch (UsbException e)
        {
            // the ST-LINK no longer answers: nothing more is asked of it
            throw new ChipSharpException(UsbStopped(e), e);
        }
        catch (Exception e) when (e is StLinkException or CoreException or FlashException or ChipSharpException
                                      or OperationCanceledException)
        {
            CleanUp();
            if (e is ChipSharpException or OperationCanceledException)
            {
                throw;
            }

            throw new ChipSharpException(Failure(e), e);
        }
    }

    /// <summary>Out of the ST-LINK's mode, its firmware checked, the voltage read, the clock set, SWD entered (under reset when the target says).</summary>
    private void Connect()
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

        if (_settings.ConnectUnderReset)
        {
            _stLink.Reset(hold: true);
        }

        var khz = _stLink.Speed(StLinkClient.SwdKilohertz);
        Report(string.Create(CultureInfo.InvariantCulture,
            $"connecting to the {_chip} over SWD at {khz} kHz{(_settings.ConnectUnderReset ? ", its reset pin held" : "")}"), 0);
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

        if (_settings.ConnectUnderReset)
        {
            _doing = "stopping the chip as its reset pin was let go";
            _core.HaltOutOfReset();
            _halted = true;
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

    /// <summary>
    /// The chip on the wires: its core and its device id, which must be the target's chip (<see cref="StmDevice.Expected"/>);
    /// for an STM32F1, a Cortex-M3 that gives no STM32's id is taken as a clone. Returns the device found (null for a clone).
    /// </summary>
    private StmDevice? Identify()
    {
        _doing = "reading which chip it is";
        var part = _core.PartNumber();
        var family = _settings.Family;
        var address = family == StmFamily.Stm32H7 ? StmDevice.H7IdCodeAddress : StmDevice.IdCodeAddress;
        var id = DeviceId(address);
        if (id is null && !_halted)
        {
            // a program may have put the debug unit's bus to sleep: after a reset it answers
            _doing = "resetting and stopping the chip to read which chip it is";
            _core.ResetAndHalt();
            _halted = true;
            id = DeviceId(address);
        }

        var device = id is { } known ? StmDevice.Of(known) : null;
        var core = CortexM.Name(part) ?? string.Create(CultureInfo.InvariantCulture, $"an Arm core with part number {part}");
        if (id is { } found && StmDevice.Expected(_chip, family).Contains(found))
        {
            _found = $"the chip is an {device?.Name ?? _chip}, with a {core} core";
            return device;
        }

        if (family == StmFamily.Stm32F1 && part == 0xC23 && device is null)
        {
            _found = string.Create(CultureInfo.InvariantCulture,
                $"the chip's debug unit names no STM32 (device id {id?.ToString(CultureInfo.InvariantCulture) ?? "unreadable"}), " +
                $"but its core is a Cortex-M3: a clone of the {_chip} (a GD32F103, a CKS32F103), written as an STM32F1");
            return null;
        }

        // name what it is: its id where the other families keep it, when the target's family's address gave none known
        if (device is null)
        {
            var other = address == StmDevice.H7IdCodeAddress ? StmDevice.IdCodeAddress : StmDevice.H7IdCodeAddress;
            if (DeviceId(other) is { } otherId && StmDevice.Of(otherId) is { } named)
            {
                (id, device) = (otherId, named);
            }
        }

        var what = device is not null
            ? string.Create(CultureInfo.InvariantCulture, $"it is an {device.Name}, device {device.Id}, with a {core} core")
            : id is { } unknown
                ? string.Create(CultureInfo.InvariantCulture,
                    $"its debug unit gives the device id {unknown}, which ChipSharp does not know, and its core is a {core}")
                : $"its debug unit could not be read, and its core is a {core}";
        var wanted = family == StmFamily.Stm32F1 ? $"an STM32F1, as the target's {_chip} is" : $"the target's {_chip}";
        throw new ChipSharpException(
            $"The chip on the ST-LINK's wires is not {wanted}: {what}. Wire the ST-LINK to the board the program is for, or " +
            "build the program for the board that is wired (chipsharp flash -t <its board>).");
    }

    /// <summary>The device id at <paramref name="address"/> (DBGMCU_IDCODE's bits 11-0); null when nothing answers there.</summary>
    private int? DeviceId(uint address)
    {
        try
        {
            return (int)(_stLink.ReadWord(address) & 0xFFF);
        }
        catch (StLinkException e) when (e.Fault)
        {
            return null;
        }
    }

    /// <summary>Read-out protection must be off: what it is, and how to take it off (which erases the chip), when it is not.</summary>
    private void Protection()
    {
        _doing = "reading the flash's protection";
        var level = _flash!.ProtectionLevel();
        if (level == 0)
        {
            return;
        }

        throw new ChipSharpException(level == 2
            ? $"The {_chip}'s flash is read-protected at level 2 (read-out protection, RDP), which turns its debug port off " +
              "for good: no debugger can read or write it again, and ChipSharp cannot flash it."
            : $"The {_chip}'s flash is read-protected (read-out protection, RDP, level 1): no debugger may read, erase or " +
              "write it. Taking the protection off erases the whole flash, which ChipSharp does not do unasked: set Read Out " +
              "Protection to level 0 with ST's STM32CubeProgrammer (connect through the ST-LINK, Option bytes, Read Out " +
              "Protection, Apply), then flash again.");
    }

    /// <summary>The chip stopped at its first instruction, its watchdogs frozen, the pages or sectors erased, the program written, the flash locked.</summary>
    private void Write()
    {
        var flash = _flash!;
        if (!_halted)
        {
            _doing = "resetting and stopping the chip";
            _core.ResetAndHalt();
            _halted = true;
        }

        try
        {
            flash.FreezeWatchdogs();
        }
        catch (StLinkException e) when (e.Fault)
        {
            // a chip whose debug unit is not where an STM32's is (a clone): its watchdogs run, as they do when not frozen
        }

        var units = _image.Touched(flash.Layout());
        Report(string.Create(CultureInfo.InvariantCulture,
            $"{_found}; erasing {units.Count} {flash.UnitName}{(units.Count == 1 ? "" : "s")} " +
            $"({StmFlash.Size((uint)units.Sum(unit => unit.Size))})"), 0.05);
        _partly = true;
        _doing = "erasing the flash";
        foreach (var unit in units)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            flash.Erase(unit);
        }

        var runs = _image.Runs(flash.WriteUnit, flash.SkipsErased);
        Report(string.Create(CultureInfo.InvariantCulture, $"writing {_image.Size} bytes"), 0.25);
        _doing = "writing the flash";
        foreach (var (address, data) in runs)
        {
            flash.Write(address, data, _cancellationToken);
        }

        _doing = "locking the flash";
        flash.Lock();
    }

    /// <summary>The flash read back and compared with the program (its gaps, erased, read 0xFF).</summary>
    private void Verify()
    {
        Report(string.Create(CultureInfo.InvariantCulture, $"written; reading {_image.Size} bytes back"), 0.8);
        _doing = "reading the flash back";
        var (count, first, written, read) = (0, 0u, (byte)0, (byte)0);
        foreach (var (address, data) in _image.Runs(4, skipErased: false))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var back = new byte[data.Length];
            _stLink.Read(address, back);
            for (var i = 0; i < data.Length; i++)
            {
                if (back[i] != data[i] && count++ == 0)
                {
                    (first, written, read) = (address + (uint)i, data[i], back[i]);
                }
            }
        }

        if (count > 0)
        {
            var differ = count == 1
                ? $"1 byte differs, at {_flash!.Where(first)}"
                : string.Create(CultureInfo.InvariantCulture, $"{count} bytes differ, the first at {_flash!.Where(first)}");
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"What was read back from the {_chip} is not what was written: {differ} (written {written}, read {read}). " +
                $"Flash it again; if it differs again, the flash may be worn, or the chip a clone whose flash ST's sequences do " +
                $"not write (a GD32F103 or CKS32F103 sold as an STM32F103C8): try --flasher probe-rs with the target's " +
                $"\"probeRs.chip\" set to the clone."));
        }
    }

    /// <summary>The chip reset to run the program, and the ST-LINK out of SWD; a failure here leaves a good program, which the reset button starts.</summary>
    private void Restart()
    {
        _partly = false;
        _doing = "restarting the chip";
        try
        {
            _core.ResetAndRun();
            _stLink.Exit();
        }
        catch (StLinkException e)
        {
            throw new ChipSharpException($"'{_file}' was written into the {_chip} and read back, but the chip could not be " +
                $"reset to run it ({e.Message}): press the board's reset button, and it runs the program.", e);
        }
    }

    /// <summary>
    /// After a failure the ST-LINK still answers: the flash locked when it was written to (the core stays stopped: its
    /// program is half written), else the core let run on; then the ST-LINK leaves SWD. Nothing here may hide the failure.
    /// </summary>
    private void CleanUp()
    {
        try
        {
            if (_partly)
            {
                _flash?.Lock();
            }
            else if (_halted)
            {
                _core.Resume();
            }

            _stLink.Exit();
        }
        catch (Exception e) when (e is IOException)
        {
            // the failure being reported is what matters
        }
    }

    /// <summary>What a USB failure says: the ST-LINK stopped answering, went away, or refused a transfer, while doing what.</summary>
    private string UsbStopped(UsbException e)
    {
        var partly = _partly
            ? $"; the {_chip}'s flash is only partly written now, and it runs no program until it is flashed again"
            : "";
        return e.Failure switch
        {
            UsbFailure.Timeout => $"The ST-LINK stopped answering while {_doing} (a USB timeout){partly}. Unplug it and plug " +
                "it in again, check the wires to the board (short ones, GND too), and flash again.",
            UsbFailure.Disconnected => $"The ST-LINK went away while {_doing} (unplugged, or it reset itself){partly}. Plug " +
                "it in again, and flash again.",
            _ => $"The ST-LINK failed a USB transfer while {_doing} ({e.Message}){partly}. Unplug it and plug it in again, " +
                $"and flash again; if it goes on, update its firmware with {StLinkFlasher.Upgrade}.",
        };
    }

    /// <summary>What an ST-LINK status, a core that did not stop or a flash controller's refusal says.</summary>
    private string Failure(Exception e)
    {
        var partly = _partly
            ? $" The {_chip}'s flash is only partly written now: it runs no program until it is flashed again."
            : "";
        return e switch
        {
            FlashException => $"Writing '{_file}' into the {_chip} failed: {e.Message}.{partly}",
            CoreException => $"{e.Message}, while {_doing}.{UnderResetHint()}{partly}",
            StLinkException { Status: 0x0E } => "The ST-LINK is held in another mode (by another program, such as " +
                "STM32CubeProgrammer or an STM8 tool): close it, unplug the ST-LINK and plug it in again, then flash again.",
            StLinkException { Unknown: true } stLink => $"The ST-LINK's firmware ({_stLink.Version}) does not know a " +
                $"command ChipSharp sends ({stLink.Command}): update it with {StLinkFlasher.Upgrade}, then flash again.",
            StLinkException { Fault: true } or StLinkException { IsWait: true } => $"The {_chip} stopped answering the " +
                $"ST-LINK while {_doing} ({e.Message}): check the wires to the board (short ones, GND too) and its power, " +
                $"and flash again.{UnderResetHint()}{partly}",
            _ => $"The ST-LINK failed while {_doing}: {e.Message}.{partly}",
        };
    }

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

    /// <summary>When not connecting under reset: a program that keeps the chip from answering needs the reset pin.</summary>
    private string UnderResetHint() => _settings.ConnectUnderReset
        ? ""
        : " A program that turns the SWD pins to other uses, or sleeps in a way the ST-LINK cannot wake, keeps the chip from " +
          "answering: wire the ST-LINK's RST to the board's R (NRST) pin and set \"stlink\": { \"connectUnderReset\": true } " +
          "in the target, or hold the board's reset button, start chipsharp flash, and let go of it.";

    private void Report(string stage, double fraction) => _progress?.Report(new FlashProgress($"{Where}: {stage}", fraction));
}
