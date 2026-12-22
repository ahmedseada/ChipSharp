using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// One flash of an STM32 through a debug probe, the steps that do not depend on the probe: the chip identified (its core
/// and device id, which must be the target's chip), its read-out protection checked, the core reset and stopped, the
/// pages or sectors erased and the program written (<see cref="StmFlash"/>), the flash read back and compared, the chip
/// reset to run it; and what each failure says. A probe's session (<see cref="StLinkSession"/>, the flasher
/// "cmsis-dap"'s) connects to the chip over SWD (<see cref="Connect"/>), lets go of it (<see cref="Leave"/>), and
/// gives the words its messages need.
/// </summary>
internal abstract class StmSession
{
    private readonly Action<int> _sleep;
    private string _doing = "connecting to it";
    private string _found = "";
    private StmFlash? _flash;
    private bool _partly;   // the flash erased or written, and not yet read back whole

    protected StmSession(IArmTarget target, Action<int> sleep, StLinkSettings settings, FlashImage image, TargetDescription board,
        string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        Target = target;
        _sleep = sleep;
        Settings = settings;
        Image = image;
        Board = board;
        File = file;
        Progress = progress;
        CancellationToken = cancellationToken;
        Core = new CortexM(target, sleep);
        Chip = settings.Chip;
    }

    /// <summary>The chip, through the probe.</summary>
    protected IArmTarget Target { get; }

    /// <summary>The chip's core.</summary>
    protected CortexM Core { get; }

    /// <summary>What the target says of its chip and flash.</summary>
    protected StLinkSettings Settings { get; }

    /// <summary>The program.</summary>
    protected FlashImage Image { get; }

    /// <summary>The target (the board) the program is for.</summary>
    protected TargetDescription Board { get; }

    /// <summary>The program's file name, for messages.</summary>
    protected string File { get; }

    protected IProgress<FlashProgress>? Progress { get; }

    protected CancellationToken CancellationToken { get; }

    /// <summary>The chip, as messages name it: "STM32F103C8".</summary>
    protected string Chip { get; }

    /// <summary>What the flash is doing, for a failure's message: "writing the flash".</summary>
    protected string Doing
    {
        get => _doing;
        set => _doing = value;
    }

    /// <summary>True once the core is stopped (by connecting under reset, or by a reset that caught it).</summary>
    protected bool Halted { get; set; }

    /// <summary>"STM32 STLink (USB 0483:3748, serial 066DFF...), firmware V2J37S7": what the progress lines start with.</summary>
    protected abstract string Where { get; }

    /// <summary>
    /// How the read-out protection is taken off with this probe, for the message that refuses it: "set Read Out Protection
    /// to level 0 with ST's STM32CubeProgrammer (connect through the ST-LINK, ...)".
    /// </summary>
    protected abstract string ProtectionRemoval { get; }

    /// <summary>The probe's reset pin, for messages: "the ST-LINK's RST".</summary>
    protected abstract string ResetPin { get; }

    /// <summary>What a USB failure that goes on calls for: "update its firmware with ...".</summary>
    protected abstract string UsbAdvice { get; }

    /// <summary>
    /// Connects to the chip over SWD (with the reset pin held, and the core stopped as it is let go, when the target says
    /// "connectUnderReset": then <see cref="Halted"/> is set); a chip that does not answer is a
    /// <see cref="ChipSharpException"/> that says what to check.
    /// </summary>
    protected abstract void Connect();

    /// <summary>The probe lets go of the chip's wires, and the chip runs on.</summary>
    protected abstract void Leave();

    /// <summary>What a failure of the probe's own says, when it needs words of its own (a command its firmware does not know); null for the shared ones.</summary>
    protected virtual string? ProbeFailure(Exception e) => null;

    public void Run()
    {
        try
        {
            Connect();
            var device = Identify();
            _flash = StmFlash.For(Settings.Family, Target, _sleep, Settings.Flash, device);
            Protection();
            Write();
            Verify();
            Restart();
            Report($"written and read back, and the {Chip} restarted; the {Board.Name} runs it", 1);
        }
        catch (UsbException e)
        {
            // the probe no longer answers: nothing more is asked of it
            throw new ChipSharpException(UsbStopped(e), e);
        }
        catch (Exception e) when (e is CoreException or FlashException or ChipSharpException or OperationCanceledException
                                      || Target.Failure(e) is not null)
        {
            CleanUp();
            if (e is ChipSharpException or OperationCanceledException)
            {
                throw;
            }

            throw new ChipSharpException(Failure(e), e);
        }
    }

    /// <summary>
    /// The chip on the wires: its core and its device id, which must be the target's chip (<see cref="StmDevice.Expected"/>);
    /// for an STM32F1, a Cortex-M3 that gives no STM32's id is taken as a clone. Returns the device found (null for a clone).
    /// </summary>
    private StmDevice? Identify()
    {
        _doing = "reading which chip it is";
        var part = Core.PartNumber();
        var family = Settings.Family;
        var address = family == StmFamily.Stm32H7 ? StmDevice.H7IdCodeAddress : StmDevice.IdCodeAddress;
        var id = DeviceId(address);
        if (id is null && !Halted)
        {
            // a program may have put the debug unit's bus to sleep: after a reset it answers
            _doing = "resetting and stopping the chip to read which chip it is";
            Core.ResetAndHalt();
            Halted = true;
            id = DeviceId(address);
        }

        var device = id is { } known ? StmDevice.Of(known) : null;
        var core = CortexM.Name(part) ?? string.Create(CultureInfo.InvariantCulture, $"an Arm core with part number {part}");
        if (id is { } found && StmDevice.Expected(Chip, family).Contains(found))
        {
            _found = $"the chip is an {device?.Name ?? Chip}, with a {core} core";
            return device;
        }

        if (family == StmFamily.Stm32F1 && part == 0xC23 && device is null)
        {
            _found = string.Create(CultureInfo.InvariantCulture,
                $"the chip's debug unit names no STM32 (device id {id?.ToString(CultureInfo.InvariantCulture) ?? "unreadable"}), " +
                $"but its core is a Cortex-M3: a clone of the {Chip} (a GD32F103, a CKS32F103), written as an STM32F1");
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
        var wanted = family == StmFamily.Stm32F1 ? $"an STM32F1, as the target's {Chip} is" : $"the target's {Chip}";
        throw new ChipSharpException(
            $"The chip on the {Target.ProbeName}'s wires is not {wanted}: {what}. Wire the {Target.ProbeName} to the board the " +
            "program is for, or build the program for the board that is wired (chipsharp flash -t <its board>).");
    }

    /// <summary>The device id at <paramref name="address"/> (DBGMCU_IDCODE's bits 11-0); null when nothing answers there.</summary>
    private int? DeviceId(uint address)
    {
        try
        {
            return (int)(Target.ReadWord(address) & 0xFFF);
        }
        catch (Exception e) when (Target.Failure(e) == ArmFailure.Fault)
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
            ? $"The {Chip}'s flash is read-protected at level 2 (read-out protection, RDP), which turns its debug port off " +
              "for good: no debugger can read or write it again, and ChipSharp cannot flash it."
            : $"The {Chip}'s flash is read-protected (read-out protection, RDP, level 1): no debugger may read, erase or " +
              $"write it. Taking the protection off erases the whole flash, which ChipSharp does not do unasked: " +
              $"{ProtectionRemoval}, then flash again.");
    }

    /// <summary>The chip stopped at its first instruction, its watchdogs frozen, the pages or sectors erased, the program written, the flash locked.</summary>
    private void Write()
    {
        var flash = _flash!;
        if (!Halted)
        {
            _doing = "resetting and stopping the chip";
            Core.ResetAndHalt();
            Halted = true;
        }

        try
        {
            flash.FreezeWatchdogs();
        }
        catch (Exception e) when (Target.Failure(e) == ArmFailure.Fault)
        {
            // a chip whose debug unit is not where an STM32's is (a clone): its watchdogs run, as they do when not frozen
        }

        var units = Image.Touched(flash.Layout());
        Report(string.Create(CultureInfo.InvariantCulture,
            $"{_found}; erasing {units.Count} {flash.UnitName}{(units.Count == 1 ? "" : "s")} " +
            $"({StmFlash.Size((uint)units.Sum(unit => unit.Size))})"), 0.05);
        _partly = true;
        _doing = "erasing the flash";
        foreach (var unit in units)
        {
            CancellationToken.ThrowIfCancellationRequested();
            flash.Erase(unit);
        }

        var runs = Image.Runs(flash.WriteUnit, flash.SkipsErased);
        Report(string.Create(CultureInfo.InvariantCulture, $"writing {Image.Size} bytes"), 0.25);
        _doing = "writing the flash";
        foreach (var (address, data) in runs)
        {
            flash.Write(address, data, CancellationToken);
        }

        _doing = "locking the flash";
        flash.Lock();
    }

    /// <summary>The flash read back and compared with the program (its gaps, erased, read 0xFF).</summary>
    private void Verify()
    {
        Report(string.Create(CultureInfo.InvariantCulture, $"written; reading {Image.Size} bytes back"), 0.8);
        _doing = "reading the flash back";
        var (count, first, written, read) = (0, 0u, (byte)0, (byte)0);
        foreach (var (address, data) in Image.Runs(4, skipErased: false))
        {
            CancellationToken.ThrowIfCancellationRequested();
            var back = new byte[data.Length];
            Target.Read(address, back);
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
                $"What was read back from the {Chip} is not what was written: {differ} (written {written}, read {read}). " +
                $"Flash it again; if it differs again, the flash may be worn, or the chip a clone whose flash ST's sequences do " +
                $"not write (a GD32F103 or CKS32F103 sold as an STM32F103C8): try --flasher probe-rs with the target's " +
                $"\"probeRs.chip\" set to the clone."));
        }
    }

    /// <summary>The chip reset to run the program, and the probe let go; a failure here leaves a good program, which the reset button starts.</summary>
    private void Restart()
    {
        _partly = false;
        _doing = "restarting the chip";
        try
        {
            Core.ResetAndRun();
            Leave();
        }
        catch (Exception e) when (Target.Failure(e) is not null)
        {
            throw new ChipSharpException($"'{File}' was written into the {Chip} and read back, but the chip could not be " +
                $"reset to run it ({e.Message}): press the board's reset button, and it runs the program.", e);
        }
    }

    /// <summary>
    /// After a failure the probe still answers: the flash locked when it was written to (the core stays stopped: its
    /// program is half written), else the core let run on; then the probe lets go. Nothing here may hide the failure.
    /// </summary>
    private void CleanUp()
    {
        try
        {
            if (_partly)
            {
                _flash?.Lock();
            }
            else if (Halted)
            {
                Core.Resume();
            }

            Leave();
        }
        catch (Exception e) when (e is IOException)
        {
            // the failure being reported is what matters
        }
    }

    /// <summary>What a USB failure says: the probe stopped answering, went away, or refused a transfer, while doing what.</summary>
    private string UsbStopped(UsbException e)
    {
        var partly = _partly
            ? $"; the {Chip}'s flash is only partly written now, and it runs no program until it is flashed again"
            : "";
        return e.Failure switch
        {
            UsbFailure.Timeout => $"The {Target.ProbeName} stopped answering while {_doing} (a USB timeout){partly}. Unplug it " +
                "and plug it in again, check the wires to the board (short ones, GND too), and flash again.",
            UsbFailure.Disconnected => $"The {Target.ProbeName} went away while {_doing} (unplugged, or it reset itself)" +
                $"{partly}. Plug it in again, and flash again.",
            _ => $"The {Target.ProbeName} failed a USB transfer while {_doing} ({e.Message}){partly}. Unplug it and plug it in " +
                $"again, and flash again; if it goes on, {UsbAdvice}.",
        };
    }

    /// <summary>What a probe's refusal, a core that did not stop or a flash controller's refusal says.</summary>
    private string Failure(Exception e)
    {
        var partly = _partly
            ? $" The {Chip}'s flash is only partly written now: it runs no program until it is flashed again."
            : "";
        if (e is FlashException)
        {
            return $"Writing '{File}' into the {Chip} failed: {e.Message}.{partly}";
        }

        if (e is CoreException)
        {
            return $"{e.Message}, while {_doing}.{UnderResetHint()}{partly}";
        }

        if (ProbeFailure(e) is { } own)
        {
            return own;
        }

        return Target.Failure(e) is ArmFailure.Fault or ArmFailure.Wait
            ? $"The {Chip} stopped answering the {Target.ProbeName} while {_doing} ({e.Message}): check the wires to the " +
              $"board (short ones, GND too) and its power, and flash again.{UnderResetHint()}{partly}"
            : $"The {Target.ProbeName} failed while {_doing}: {e.Message}.{partly}";
    }

    /// <summary>When not connecting under reset: a program that keeps the chip from answering needs the reset pin.</summary>
    protected string UnderResetHint() => Settings.ConnectUnderReset
        ? ""
        : $" A program that turns the SWD pins to other uses, or sleeps in a way the {Target.ProbeName} cannot wake, keeps " +
          $"the chip from answering: wire {ResetPin} to the board's R (NRST) pin and set " +
          "\"stlink\": { \"connectUnderReset\": true } in the target, or hold the board's reset button, start chipsharp " +
          "flash, and let go of it.";

    protected void Report(string stage, double fraction) => Progress?.Report(new FlashProgress($"{Where}: {stage}", fraction));
}
