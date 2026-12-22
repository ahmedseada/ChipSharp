using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>One flash of an STM8 through an opened ST-LINK's SWIM: the steps <see cref="StLinkSwimFlasher"/> lists, and what each failure says.</summary>
internal sealed class StLinkSwimSession
{
    private readonly IUsbLink _link;
    private readonly StLinkSwimSettings _settings;
    private readonly Stm8Image _image;
    private readonly TargetDescription _target;
    private readonly string _file;
    private readonly IProgress<FlashProgress>? _progress;
    private readonly CancellationToken _cancellationToken;
    private readonly StLinkClient _stLink;
    private readonly Stm8Swim _swim;
    private readonly Stm8FlashController _flash;
    private readonly string _chip;
    private string _doing = "connecting to it";
    private double? _voltage;
    private bool _inSwim;      // the ST-LINK in its SWIM mode
    private bool _unlocked;    // the program memory unlocked
    private bool _partly;      // the flash written to, and not yet read back whole
    private bool _written;     // every block written and the flash locked, not yet read back whole

    public StLinkSwimSession(IUsbLink link, Action<int> sleep, StLinkSwimSettings settings, Stm8Image image, TargetDescription target,
        string file, IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        _link = link;
        _settings = settings;
        _image = image;
        _target = target;
        _file = file;
        _progress = progress;
        _cancellationToken = cancellationToken;
        _stLink = new StLinkClient(link, sleep);
        _swim = new Stm8Swim(_stLink, sleep);
        _flash = new Stm8FlashController(_swim, sleep);
        _chip = settings.Chip;
    }

    /// <summary>"STM32 STLink (USB 0483:3748, serial 066DFF...), firmware V2J37S7": what the progress lines start with.</summary>
    private string Where => $"{_link.Device}{(_stLink.Version.Hardware > 0 ? $", firmware {_stLink.SwimFirmwareName}" : "")}";

    /// <summary>A block as messages name it: "block 3 of the flash (64 bytes from byte 192 of the flash)".</summary>
    private string Block(uint address)
    {
        var offset = address - _settings.Flash.Origin;
        return string.Create(CultureInfo.InvariantCulture,
            $"block {offset / (ulong)_settings.BlockSize} of the flash ({_settings.BlockSize} bytes from byte {offset})");
    }

    public void Run()
    {
        try
        {
            Connect();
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
        catch (Exception e) when (e is SwimException or Stm8SwimException or Stm8FlashException or StLinkException
                                      or ChipSharpException or OperationCanceledException)
        {
            CleanUp();
            if (e is ChipSharpException or OperationCanceledException)
            {
                throw;
            }

            throw new ChipSharpException(Failure(e), e);
        }
    }

    /// <summary>Out of the ST-LINK's mode, its SWIM checked, the voltage read, into its SWIM mode, the chip reached and stalled.</summary>
    private void Connect()
    {
        var mode = _stLink.Mode();
        if (mode is < StLinkClient.DfuMode or > StLinkClient.SwimMode)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The ST-LINK, {_link.Device}, says it is in a mode ChipSharp does not know (mode {mode}): unplug it, plug it " +
                $"in again and flash again; if it stays so, update its firmware with {StLinkSwimFlasher.Upgrade}."));
        }

        _stLink.Leave(mode);
        _stLink.ReadVersion();
        Firmware();
        try
        {
            _voltage = _stLink.TargetVoltage();
        }
        catch (StLinkException)
        {
            _voltage = null;
        }

        _stLink.EnterSwim();
        _inSwim = true;
        if (_stLink.Mode() is var now and not StLinkClient.SwimMode)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The ST-LINK, {_link.Device}, did not switch to SWIM (it says it is in mode {now}): its firmware " +
                $"({_stLink.SwimFirmwareName}) may be too old for ChipSharp's SWIM client. Update it with " +
                $"{StLinkSwimFlasher.Upgrade}, unplug it and plug it in again, and flash again."));
        }

        Report($"connecting to the {_chip} over SWIM", 0);
        _doing = "reaching the chip on the SWIM pin";
        try
        {
            _swim.Connect(_settings.HighSpeed);
        }
        catch (Stm8SwimException e) when (e.NoAccess)
        {
            throw new ChipSharpException(ReadOutProtected(), e);
        }
        catch (Stm8SwimException e)
        {
            throw new ChipSharpException($"The {_chip} answered on its SWIM pin, but {e.Message}. Power the board off and on, " +
                "and flash again; if it goes on, check that the board's chip is the target's.", e);
        }
        catch (SwimException e)
        {
            throw new ChipSharpException(NotFound(e), e);
        }
    }

    /// <summary>The ST-LINK's firmware must have SWIM: an ST-LINK/V2-1, most STLINK-V3s and the ST-LINKs of STM32 boards have none (TN1235).</summary>
    private void Firmware()
    {
        var version = _stLink.Version;
        if (_stLink.SwimVersion > 0)
        {
            return;
        }

        var firmware = _stLink.SwimFirmwareName;
        const string Use = "use an ST-LINK V2 (a clone will do), or an STLINK-V3SET with its adapter board";
        throw new ChipSharpException(version switch
        {
            { Hardware: >= 3 } => $"The ST-LINK, {_link.Device}, is an STLINK-V3 whose firmware ({firmware}) has no SWIM, the " +
                "pin an STM8 is programmed through: of the STLINK-V3s only the V3SET has it, on its adapter board MB1440 " +
                $"(ST's TN1235). To flash the {_chip}, {Use}.",
            { ProductId: 0x374B or 0x3752 } => $"The ST-LINK, {_link.Device}, is an ST-LINK/V2-1 (firmware {firmware}), the " +
                "kind on Nucleo and Discovery boards for the STM32, which has no SWIM, the pin an STM8 is programmed through " +
                $"(ST's TN1235). To flash the {_chip}, {Use}.",
            _ => $"The ST-LINK, {_link.Device}, has a firmware with no SWIM ({firmware}: the ST-LINK of an STM32 board, whose " +
                $"firmware cannot be changed to one with SWIM, ST's TN1235). To flash the {_chip}, {Use}.",
        });
    }

    /// <summary>
    /// Read-out protection must be off (the option byte ROP), and the user boot code area (UBC) must not cover a block of the
    /// program: what each is, and how to take it off, when it is not. ChipSharp takes neither off unasked.
    /// </summary>
    private void Protection()
    {
        _doing = "reading the flash's protection";
        var (rop, ubc, notUbc) = _flash.OptionProtection();
        if (rop == Stm8FlashController.RopOn)
        {
            throw new ChipSharpException(ReadOutProtected());
        }

        // DS6120 Table 12: UBC 0 is no boot area; 1 to 127 that many pages (of 64 bytes, a block each) from the flash's
        // start; above, all 128. When UBC and its complement disagree, the chip takes the default, 0 (PM0051 4.5.2)
        if (!_settings.LowDensity || (ubc ^ notUbc) != 0xFF || ubc == 0)
        {
            return;
        }

        var pages = Math.Min(ubc, (int)(_settings.Flash.Size / (ulong)_settings.BlockSize));
        var end = _settings.Flash.Origin + (ulong)(pages * _settings.BlockSize);
        if (_image.Blocks.Any(block => block.Address < end))
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The first {pages * _settings.BlockSize} bytes of the {_chip}'s flash ({pages} pages of {_settings.BlockSize} " +
                $"bytes) are write-protected (the option byte UBC, its user boot code area), and '{_file}' has bytes there. " +
                $"Take the protection off with {_settings.UnlockCommand} (stm8flash writes the option bytes' factory values: no " +
                $"UBC; that erases the chip only when it is read-out protected), then flash again."));
        }
    }

    /// <summary>The program memory unlocked, every block of the program written, the memory locked again.</summary>
    private void Write()
    {
        var blocks = _image.Blocks;
        var found = $"the {_chip} answers on its SWIM pin, its CPU stalled" + (_swim.HighSpeed ? " (SWIM at high speed)" : "");
        Report(string.Create(CultureInfo.InvariantCulture,
            $"{found}; writing {blocks.Count} block{(blocks.Count == 1 ? "" : "s")} of {_settings.BlockSize} bytes " +
            $"({_image.Size} bytes of program)"), 0.05);
        _doing = "unlocking the flash";
        _cancellationToken.ThrowIfCancellationRequested();
        _unlocked = true;
        _flash.Unlock();
        foreach (var (address, data) in blocks)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _doing = $"writing {Block(address)}";
            var first = !_partly;
            _partly = true;
            try
            {
                _flash.WriteBlock(address, data, () => Block(address));
            }
            catch (Stm8FlashException e) when (e.Refused && first)
            {
                // a refused block is not written (RM0016 4.6.2: "the write procedure is not performed"): the flash is as it was
                _partly = false;
                throw;
            }
        }

        _doing = "locking the flash";
        _flash.Lock();
        _unlocked = false;
        _written = true;
    }

    /// <summary>The flash read back and compared with the program, byte for byte (the blocks' other bytes are not the program's).</summary>
    private void Verify()
    {
        Report(string.Create(CultureInfo.InvariantCulture, $"written; reading {_image.Size} bytes back"), 0.8);
        _doing = "reading the flash back";
        var (count, first, written, read) = (0, 0u, (byte)0, (byte)0);
        foreach (var (address, data) in _image.Parts)
        {
            var back = new byte[data.Length];
            for (var offset = 0; offset < data.Length; offset += StLinkClient.SwimReadPiece)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var length = Math.Min(StLinkClient.SwimReadPiece, data.Length - offset);
                _swim.Read(address + (uint)offset, back.AsSpan(offset, length));
            }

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
            var at = first - _settings.Flash.Origin;
            var differ = count == 1
                ? string.Create(CultureInfo.InvariantCulture, $"1 byte differs, at byte {at} of the flash")
                : string.Create(CultureInfo.InvariantCulture, $"{count} bytes differ, the first at byte {at} of the flash");
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"What was read back from the {_chip} is not what was written: {differ} (written {written}, read {read}). " +
                $"Flash it again; if it differs again, the flash may be worn, or the SWIM wires too long or loose.") +
                HighSpeedHint());
        }
    }

    /// <summary>
    /// The chip reset with its SWIM off, so that it runs the program, and the ST-LINK out of SWIM; a failure here leaves a
    /// good program, which the chip runs once its power has been off (its SWIM stays on through a reset of its NRST pin).
    /// </summary>
    private void Restart()
    {
        _partly = false;
        _doing = "restarting the chip";
        try
        {
            _swim.Restart();
            _stLink.ExitSwim();
            _inSwim = false;
        }
        catch (SwimException e)
        {
            throw new ChipSharpException($"'{_file}' was written into the {_chip} and read back, but the chip could not be " +
                $"restarted ({e.Message}): power the board off and on, and it runs the program.", e);
        }
    }

    /// <summary>
    /// After a failure the ST-LINK still answers: the flash locked when it was unlocked; the reset pin let go; the chip
    /// restarted to run its program, unless its flash is half written (it stays stalled); then the ST-LINK out of SWIM.
    /// Nothing here may hide the failure.
    /// </summary>
    private void CleanUp()
    {
        if (_unlocked)
        {
            Try(_flash.Lock);
        }

        if (_swim.ResetHeld)
        {
            Try(() => _stLink.SwimReset(hold: false));
        }

        if (_swim.Active && !_partly)
        {
            Try(_swim.Restart);
        }

        if (_inSwim)
        {
            Try(_stLink.ExitSwim);
        }

        static void Try(Action step)
        {
            try
            {
                step();
            }
            catch (IOException)
            {
                // the failure being reported is what matters
            }
        }
    }

    /// <summary>What a USB failure says: the ST-LINK stopped answering, went away, or refused a transfer, while doing what.</summary>
    private string UsbStopped(UsbException e)
    {
        var partly = !_partly ? ""
            : _written ? $"; the program is in the {_chip}'s flash, but was not read back whole (flash it again to check it)"
            : $"; the {_chip}'s flash is only partly written now, and it runs no program until it is flashed again";
        return e.Failure switch
        {
            UsbFailure.Timeout => $"The ST-LINK stopped answering while {_doing} (a USB timeout){partly}. Unplug it and plug " +
                "it in again, check the wires to the board (short ones, GND too), and flash again.",
            UsbFailure.Disconnected => $"The ST-LINK went away while {_doing} (unplugged, or it reset itself){partly}. Plug " +
                "it in again, and flash again.",
            _ => $"The ST-LINK failed a USB transfer while {_doing} ({e.Message}){partly}. Unplug it and plug it in again, " +
                $"and flash again; if it goes on, update its firmware with {StLinkSwimFlasher.Upgrade}.",
        };
    }

    /// <summary>What a SWIM status, the chip's or its flash controller's refusal says.</summary>
    private string Failure(Exception e)
    {
        var partly = !_partly ? ""
            : _written ? $" The program is in the {_chip}'s flash, but was not read back whole: flash it again to check it."
            : $" The {_chip}'s flash is only partly written now: it runs no program until it is flashed again.";
        return e switch
        {
            Stm8FlashException { Refused: true } => $"Writing '{_file}' into the {_chip} failed: {e.Message}. That part of its " +
                "flash is write-protected (the option byte UBC, its user boot code area), or the chip is read-out protected " +
                $"(ROP): unlock it with {_settings.UnlockCommand} (stm8flash writes the option bytes' factory values, which " +
                $"erases the chip when it is read-out protected), then flash again.{partly}",
            Stm8FlashException => $"Writing '{_file}' into the {_chip} failed: {e.Message}. Power the board off and on, and " +
                $"flash again.{partly}",
            StLinkException => $"The ST-LINK failed while {_doing}: {e.Message}. Unplug it and plug it in again, and flash " +
                $"again.{partly}",
            _ => $"The {_chip} stopped answering the ST-LINK on its SWIM pin while {_doing} ({e.Message}): check the wires to " +
                $"the board (short ones, GND too) and its power, and flash again.{HighSpeedHint()}{partly}",
        };
    }

    /// <summary>
    /// No chip answered on the SWIM pin (<paramref name="refusal"/> what the ST-LINK said): what to check, with what the
    /// ST-LINK reads on its target voltage pin.
    /// </summary>
    private string NotFound(Exception refusal)
    {
        var power = _voltage switch
        {
            null => " and that the board has power",
            < 1.5 => string.Create(CultureInfo.InvariantCulture,
                $" and the board's power: the ST-LINK reads {_voltage:0.0} V on its 3.3V pin, so the board has no power or the " +
                $"pin is not wired (power the board through its USB port, or wire the ST-LINK's 3.3V to it)"),
            _ => string.Create(CultureInfo.InvariantCulture,
                $" (the ST-LINK reads {_voltage:0.0} V on its 3.3V pin, so the board has power: check the SWIM wire)"),
        };
        var v3 = _stLink.Version.Hardware >= 3
            ? " An STLINK-V3SET has its SWIM on its adapter board MB1440, with the jumpers JP3, JP4 and JP6 on (ST's UM2448, " +
              "7.4.3)."
            : "";
        return $"The ST-LINK, {_link.Device}, got no answer from the {_chip} on its SWIM pin ({refusal.Message}): wire " +
            $"{StLinkSwimFlasher.SwimWiring}; check the wires{power}. A program that uses the SWIM pin (PD1) for something " +
            $"else, or keeps the chip asleep, lets the SWIM in only while the chip's reset pin is held: wire the ST-LINK's RST " +
            $"to the board's NRST.{v3}";
    }

    /// <summary>Read-out protection: what it is, and how to take it off, which erases the chip and ChipSharp does not do unasked.</summary>
    private string ReadOutProtected() =>
        $"The {_chip} is read-out protected (the option byte ROP), as many of these boards come from the factory: no " +
        "programmer may read or write its flash. Taking the protection off erases the whole chip (its flash, data EEPROM and " +
        $"option bytes), which ChipSharp does not do unasked: unlock it with {_settings.UnlockCommand} (chipsharp setup -t " +
        $"{_target.Name} --with-fallback installs stm8flash) or with ST Visual Programmer (its option bytes, ROP off), then " +
        "flash again.";

    /// <summary>When the SWIM ran at its high speed: the low one is more forgiving of long wires.</summary>
    private string HighSpeedHint() => _swim.HighSpeed
        ? " The SWIM ran at its high speed: with long wires, set \"stlinkSwim\": { \"highSpeed\": false } in the target."
        : "";

    private void Report(string stage, double fraction) => _progress?.Report(new FlashProgress($"{Where}: {stage}", fraction));
}
