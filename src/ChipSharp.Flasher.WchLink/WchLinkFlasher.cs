using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.WchLink;

/// <summary>
/// The flasher "wch-link": ChipSharp's own client of the WCH-LinkE, with no wlink or minichlink. It writes a raw .bin into
/// a CH32V003 through a WCH-LinkE in its RISC-V mode (USB 1a86:8010, interface 0) wired to the chip's single-wire debug pin
/// (SWIO, the CH32V003's PD1), talking to it over USB itself (<see cref="UsbHost"/>), and writes the flash through the
/// chip's own debug module and flash controller: WCH's flash programs, which wlink sends the WCH-LinkE, are not used.
/// <list type="number">
/// <item>The WCH-LinkE (<see cref="WchLinkProbe"/>): its firmware and which WCH-Link it is (a plain WCH-Link cannot reach
/// the CH32V003); the attach at the fastest speed, which must find a CH32V003; its read protection, which is removed when
/// set (that erases the chip's whole flash), as wlink does before writing.</item>
/// <item>The chip's debug module (<see cref="RiscvDebugModule"/>): the core halted straight out of a reset.</item>
/// <item>The flash (<see cref="Ch32v003Flash"/>): unlocked; each 64-byte page the .bin covers erased, then written by
/// fast programming (the last page filled with 255s), and nothing else; locked again; then read back and compared with
/// the file.</item>
/// <item>The chip reset to run the program, and the WCH-LinkE detached; where the console is, as wlink's flasher says
/// (<see cref="WchLinks.ConsoleNote"/>).</item>
/// </list>
/// The .bin goes at the start of the flash (the target's "link.code" region, which must be the CH32V003's flash), or at
/// its "wlink.address", a page boundary in the flash; the target's "wlink.chip", when it has one, must be the CH32V003.
/// <see cref="FlashOptions.Port"/> is the WCH-LinkE's USB serial number, when more than one is plugged in. On Windows the
/// WCH-LinkE's interface 0 needs WinUSB (WCH's own driver is not WinUSB); the flasher "wlink" does the same through wlink,
/// which also works with WCH's driver.
/// </summary>
public sealed class WchLinkFlasher : IFlasher
{
    /// <summary>The flasher's name, a target's "flasher".</summary>
    public const string FlasherName = "wch-link";

    /// <summary>The flasher that does the same through the outside tool (wlink), for messages.</summary>
    public const string FallbackName = "wlink";

    /// <summary>On Windows, what the WCH-LinkE's interface 0 needs for this flasher, for messages.</summary>
    internal const string WindowsDriver =
        "WinUSB on its interface 0, which Zadig installs (https://zadig.akeo.ie: Options > List All Devices, the WCH-Link's " +
        "Interface 0, WinUSB, Replace Driver); WCH's own driver, which WCH-LinkUtility and MounRiver Studio install, is not " +
        "WinUSB";

    /// <summary>The WCH-LinkE in its RISC-V mode, as ChipSharp's USB finds and opens it.</summary>
    internal static readonly UsbProgrammer Programmer =
        new("WCH-LinkE", [new UsbId(WchLinks.VendorId, WchLinks.RiscvProductId)], 0)
        {
            Fallback = FallbackName,
            Wiring = WchLinks.Wiring,
            Others = "WCH-LinkUtility, MounRiver Studio, wlink, minichlink",
            WindowsDriver = WindowsDriver,
        };

    private const string Chip = "CH32V003";

    private readonly Func<IUsbHost> _host;
    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly Action<int> _delay;

    public WchLinkFlasher()
        : this(() => UsbHost.System, SerialPorts.List, Thread.Sleep)
    {
    }

    /// <summary>
    /// For tests: finds and opens the WCH-LinkE through <paramref name="host"/> (a fake host, with a model of a WCH-LinkE
    /// and a CH32V003 behind it), lists the serial ports with <paramref name="ports"/>, and waits with
    /// <paramref name="delay"/> (milliseconds) instead of sleeping.
    /// </summary>
    internal WchLinkFlasher(IUsbHost host, Func<IReadOnlyList<SerialPortInfo>> ports, Action<int> delay)
        : this(() => host, ports, delay)
    {
    }

    private WchLinkFlasher(Func<IUsbHost> host, Func<IReadOnlyList<SerialPortInfo>> ports, Action<int> delay)
    {
        _host = host;
        _ports = ports;
        _delay = delay;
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

        // everything about the target and the file before the WCH-LinkE is looked for
        var start = Start(target);
        var image = Image(imagePath, target, start);

        string where;
        using (var link = Open(_host(), options.Port))
        {
            where = "WCH-LinkE" + (link.Device.SerialNumber is { } serial ? $" {serial}" : "");
            new Session(link, _delay, target, Path.GetFileName(imagePath), where, progress, cancellationToken).Write(image, start);
        }

        if (WchLinks.ConsoleNote(target, _ports()) is { } console)
        {
            progress?.Report(new FlashProgress($"{where}: {console}", 1));
        }
    }

    /// <summary>
    /// Where the .bin goes: the target's "wlink.address" when it names one (a page boundary in the flash), else the start
    /// of the flash, which the target's "link.code" region must be. A target whose "wlink.chip" is another chip is refused.
    /// </summary>
    internal static uint Start(TargetDescription target)
    {
        string? address = null;
        if (target.Setting("wlink.chip") is { Length: > 0 })
        {
            var settings = WlinkSettings.Read(target);
            if (!string.Equals(settings.Chip, Chip, StringComparison.OrdinalIgnoreCase))
            {
                throw new ChipSharpException($"Target '{target.Name}' is a {settings.Chip} (its \"wlink.chip\"), and " +
                    $"{FlasherName} writes the {Chip} alone: flash it with --flasher {FallbackName}.");
            }

            address = settings.Address;
        }

        if (Number(WchLinks.FlashOrigin(target)) != Ch32v003Flash.Origin)
        {
            throw new ChipSharpException($"Target '{target.Name}': its flash (the memory region \"link.code\" names) does " +
                $"not start where the {Chip}'s does, so {FlasherName} would write the .bin in the wrong place: its " +
                $"\"origin\" must be the {Chip}'s flash's, as in targets/chip/ch32v003.json.");
        }

        if (address is null)
        {
            return Ch32v003Flash.Origin;
        }

        var start = Number(address);
        if (start < Ch32v003Flash.Origin || start >= Ch32v003Flash.Origin + Ch32v003Flash.Size
            || (start - Ch32v003Flash.Origin) % Ch32v003Flash.PageSize != 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': its \"wlink.address\" must be in the {Chip}'s flash, at a " +
                $"multiple of {Ch32v003Flash.PageSize} bytes (a page) from its start, for {FlasherName} to write the .bin there.");
        }

        return (uint)start;
    }

    /// <summary>
    /// The .bin's bytes, filled up to a whole page with 255s (what erased flash reads); refused when it is not a .bin, is
    /// empty, or does not fit the flash from <paramref name="start"/>.
    /// </summary>
    internal static FlashImage Image(string imagePath, TargetDescription target, uint start)
    {
        var file = Path.GetFileName(imagePath);
        if (!string.Equals(Path.GetExtension(imagePath), ".bin", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException($"{FlasherName} writes a raw .bin alone, and '{file}' is not one: give it the .bin " +
                $"chipsharp build wrote (target '{target.Name}' must have \"image\": \"bin\").");
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(imagePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"'{imagePath}' could not be read: {e.Message}", e);
        }

        var room = (int)(Ch32v003Flash.Origin + Ch32v003Flash.Size - start);
        if (bytes.Length == 0)
        {
            throw new ChipSharpException($"'{file}' is empty: there is nothing to write. Give it the .bin chipsharp build wrote.");
        }

        if (bytes.Length > room)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{file}' is {bytes.Length} bytes, more than the {room} bytes of the {Chip}'s flash from where it goes " +
                $"({Ch32v003Flash.Size} in all): build the program for the target again, or make it smaller."));
        }

        var pages = (bytes.Length + Ch32v003Flash.PageSize - 1) / Ch32v003Flash.PageSize;
        var image = new byte[pages * Ch32v003Flash.PageSize];
        Array.Fill(image, (byte)0xff);
        bytes.CopyTo(image, 0);
        return new FlashImage(image, bytes.Length);
    }

    /// <summary>
    /// The WCH-LinkE to use, opened (<see cref="UsbProgrammer.Open"/>); when none is in its RISC-V mode but one is in its
    /// ARM mode (USB 1a86:8012), a message that says how to switch it.
    /// </summary>
    internal static IUsbLink Open(IUsbHost host, string? port)
    {
        IReadOnlyList<UsbFound>? riscv = null;
        try
        {
            riscv = Programmer.Find(host);
        }
        catch (UsbException)
        {
            // Open says why this computer's USB cannot be listed
        }

        if (riscv is { Count: 0 })
        {
            IReadOnlyList<UsbFound> arm = [];
            try
            {
                arm = host.Find(new UsbId(WchLinks.VendorId, WchLinks.DapProductId));
            }
            catch (UsbException)
            {
                // as above
            }

            if (arm.Count > 0)
            {
                var links = arm.Select(device => (new UsbDeviceInfo(device.Id.VendorId, device.Id.ProductId,
                    device.Product ?? "WCH-Link"), WchLinkMode.Dap)).ToList();
                throw new ChipSharpException(WchLinks.UsbHint("ChipSharp", links, WindowsDriver, MinichlinkFlasher.ModeSwitch));
            }
        }

        return Programmer.Open(host, port);
    }

    /// <summary>The number in "0x08000000" or "134217728".</summary>
    private static ulong Number(string text) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.Parse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : ulong.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>A .bin's bytes filled up to whole pages (<paramref name="Pages"/>), and how many of them are the file's.</summary>
    internal sealed record FlashImage(byte[] Pages, int Length);

    /// <summary>One flash, through an opened WCH-LinkE: its steps, and what each failure says.</summary>
    private sealed class Session(IUsbLink link, Action<int> delay, TargetDescription target, string file, string where,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        private readonly WchLinkProbe _probe = new(link, delay);

        /// <summary>What the flash is doing, for a failure's message: "writing page 3 of 28".</summary>
        private string _doing = "talking to the WCH-LinkE";

        /// <summary>True once the chip's flash was changed, so that a failure says it holds part of a program.</summary>
        private bool _changed;

        /// <summary>
        /// Writes <paramref name="image"/> at <paramref name="start"/>, checks it, restarts the chip. A failure is a
        /// <see cref="ChipSharpException"/> that says what happened and what to do.
        /// </summary>
        public void Write(FlashImage image, uint start)
        {
            var dm = new RiscvDebugModule(_probe, delay);
            var flash = new Ch32v003Flash(dm, delay);
            var attached = false;
            var usable = true;
            try
            {
                _probe.Drain();
                var info = _probe.Info();
                Refuse(info);

                _doing = "reaching the chip";
                var (family, chipId) = _probe.Attach();
                attached = true;
                if (family != WchLinkProbe.Ch32v003Family)
                {
                    throw new ChipSharpException(Family(family) is { } name
                        ? $"The chip the WCH-LinkE reached is a {name}, not the {Chip} the target '{target.Name}' is for: " +
                          "flash it with its own board's target (-t)."
                        : string.Create(CultureInfo.InvariantCulture,
                            $"The chip the WCH-LinkE reached is not a {Chip} (the WCH-LinkE says its family is {family}), " +
                            $"which the target '{target.Name}' is for: flash it with its own board's target (-t)."));
                }

                var probe = info.Name == "WCH-LinkE" ? "" : $"a {info.Name}, ";
                Report($"{probe}firmware {info.Version}; the {ChipName(chipId)} answers on its debug wire", 0.05);

                if (_probe.ReadProtected())
                {
                    _doing = "unprotecting the chip";
                    Report($"the {Chip}'s flash is read-protected: unprotecting it, which erases its whole flash", 0.06);
                    Unprotect();
                }

                cancellationToken.ThrowIfCancellationRequested();
                _doing = "halting the chip";
                dm.Halt();
                flash.Prepare();
                _doing = "unlocking the chip's flash";
                flash.Unlock();

                var pages = image.Pages.Length / Ch32v003Flash.PageSize;
                var at = start == Ch32v003Flash.Origin
                    ? "at its start"
                    : string.Create(CultureInfo.InvariantCulture, $"{start - Ch32v003Flash.Origin} bytes from its start");
                Report(string.Create(CultureInfo.InvariantCulture,
                    $"writing {image.Length} bytes into the {Chip}'s flash {at}: {pages} pages of {Ch32v003Flash.PageSize} " +
                    $"bytes, each erased first"), 0.1);
                for (var page = 0; page < pages; page++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var address = start + (uint)(page * Ch32v003Flash.PageSize);
                    var of = string.Create(CultureInfo.InvariantCulture, $"page {page + 1} of {pages}");
                    _doing = $"erasing {of}";
                    _changed = true;
                    flash.Erase(address);
                    _doing = $"writing {of}";
                    flash.Write(address, image.Pages.AsSpan(page * Ch32v003Flash.PageSize, Ch32v003Flash.PageSize));
                }

                _doing = "locking the chip's flash";
                flash.Relock();

                _doing = "reading the flash back";
                var back = new byte[(image.Length + 3) / 4 * 4];
                flash.Read(start, back);
                Compare(image, back);
                Report($"written, and read back the same as '{file}'", 0.9);

                _doing = "restarting the chip";
                var running = dm.ResetAndRun();
                _probe.Detach();
                attached = false;
                Report(running
                    ? $"the {Chip} restarted; the {target.Name} runs it"
                    : $"written, but the {Chip} did not say it runs again: press its reset button, or turn the board off " +
                      "and on", 1);
            }
            catch (WchLinkException e)
            {
                throw new ChipSharpException(Failure(e), e);
            }
            catch (UsbException e)
            {
                usable = false;
                throw new ChipSharpException(Failure(e), e);
            }
            finally
            {
                if (attached && usable)
                {
                    try
                    {
                        _probe.Detach();
                    }
                    catch (Exception e) when (e is WchLinkException or UsbException)
                    {
                        // the failure being reported is the one that counts
                    }
                }
            }
        }

        /// <summary>Refuses a WCH-Link that cannot write the CH32V003: the plain one, or one too old to say which it is.</summary>
        private static void Refuse(WchLinkInfo info)
        {
            if (info.Variant == WchLinkInfo.PlainVariant)
            {
                throw new ChipSharpException($"The WCH-Link plugged in is the plain WCH-Link (on a CH549, firmware " +
                    $"{info.Version}), which cannot write the {Chip}: that takes a WCH-LinkE, whose single-wire debug " +
                    "reaches the chip's SWIO pin.");
            }

            if (info.Variant is null)
            {
                throw new ChipSharpException($"The WCH-Link plugged in has firmware {info.Version}, too old to say which " +
                    "WCH-Link it is: update it with WCH-LinkUtility (https://www.wch-ic.com/downloads/WCH-LinkUtility_ZIP.html), " +
                    $"then flash again. The {Chip} takes a WCH-LinkE.");
            }
        }

        /// <summary>
        /// Removes the flash's read protection, which erases it, as wlink does: a fresh attach, the unprotect, a fresh
        /// attach again, and the protection read again.
        /// </summary>
        private void Unprotect()
        {
            _probe.Detach();
            _probe.Attach();
            _probe.Unprotect();
            _changed = true;
            _probe.Detach();
            _probe.Attach();
            if (_probe.ReadProtected())
            {
                throw new ChipSharpException($"The {Chip}'s flash is read-protected, and the WCH-LinkE could not unprotect " +
                    $"it (which erases it): turn the board off and on and flash again, or erase it with its power turned " +
                    $"off and on, {PowerOffErase} (the board powered from the WCH-LinkE's 3V3), then flash again.");
            }
        }

        /// <summary>Throws when the flash read back differs from what was written, naming the first byte that does.</summary>
        private void Compare(FlashImage image, byte[] back)
        {
            var differ = 0;
            var first = -1;
            for (var i = 0; i < image.Length; i++)
            {
                if (image.Pages[i] != back[i])
                {
                    differ++;
                    first = first < 0 ? i : first;
                }
            }

            if (differ > 0)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"The {Chip}'s flash does not hold what was written: byte {first} of '{file}' reads {back[first]} where " +
                    $"the file has {image.Pages[first]} ({differ} {(differ == 1 ? "byte differs" : "bytes differ")}). Flash " +
                    $"again; if it fails at the same byte, the chip's flash is worn out."));
            }
        }

        private void Report(string text, double fraction) => progress?.Report(new FlashProgress($"{where}: {text}", fraction));

        /// <summary>What a failure of the WCH-LinkE, the debug module or the flash says, and what to do.</summary>
        private string Failure(WchLinkException e)
        {
            var wires = $"wire {WchLinks.Wiring}";
            return e.Fault switch
            {
                WchLinkFault.NoChip =>
                    $"The WCH-LinkE did not reach the chip: {wires}; check that the board has power, and try again. A " +
                    "program that sleeps or turns the debug pin off at once keeps the chip from answering: erase it with " +
                    $"{PowerOffErase} (the board powered from the WCH-LinkE's 3V3), then flash again.",
                WchLinkFault.Refused or WchLinkFault.BadReply =>
                    $"The WCH-LinkE answered what ChipSharp does not expect while {_doing} ({e.Message}): update its " +
                    $"firmware with WCH-LinkUtility, or flash with --flasher {FallbackName}.{Changed}",
                WchLinkFault.WireFailed or WchLinkFault.Busy =>
                    $"The WCH-LinkE lost the {Chip} while {_doing} ({e.Message}): check the wires ({WchLinks.Wiring}) " +
                    $"and the board's power, then flash again.{Changed}",
                WchLinkFault.NotHalted =>
                    $"The {Chip} did not halt when its debug module asked it to: turn the board off and on, then flash " +
                    "again. A program that turns the debug pin off at once keeps it from halting: erase it first with " +
                    $"{PowerOffErase} (the board powered from the WCH-LinkE's 3V3).",
                WchLinkFault.CommandFailed =>
                    $"The {Chip}'s debug module failed a command while {_doing} ({e.Message}): turn the board off and on, " +
                    $"then flash again.{Changed}",
                WchLinkFault.FlashLocked =>
                    $"The {Chip}'s flash stayed locked after its keys were written (a wrong key locks it until the chip " +
                    "is reset): turn the board off and on, then flash again.",
                WchLinkFault.FlashTimeout =>
                    $"The {Chip}'s flash did not finish {_doing}: turn the board off and on, then flash again.{Changed}",
                WchLinkFault.WriteProtected =>
                    $"The {Chip}'s flash is write-protected where the program goes ({_doing}): unprotect it with wlink " +
                    $"{ProgrammerTool.CommandLine(WlinkFlasher.UnprotectArguments(Chip))}, or flash with --flasher " +
                    $"{FallbackName}, which unprotects it before writing (either erases it), then flash again.{Changed}",
                _ => $"The WCH-LinkE failed while {_doing}: {e.Message}.{Changed}",
            };
        }

        /// <summary>What a USB failure in the middle of the flash says.</summary>
        private string Failure(UsbException e) => e.Failure switch
        {
            UsbFailure.Timeout => $"The WCH-LinkE stopped answering while {_doing}: unplug it and plug it in again, then " +
                $"flash again.{Changed}",
            UsbFailure.Disconnected => $"The WCH-LinkE went away while {_doing}: plug it in again, then flash again.{Changed}",
            _ => $"USB failed while {_doing} ({e.Message}): unplug the WCH-LinkE and plug it in again, then flash again." +
                Changed,
        };

        /// <summary>What a failure adds once the flash was changed.</summary>
        private string Changed => _changed ? $" Until then the {Chip}'s flash holds part of a program." : "";

        /// <summary>wlink's erase with the chip's power turned off and on, for a chip that does not answer.</summary>
        private static string PowerOffErase => $"wlink {ProgrammerTool.CommandLine(WlinkFlasher.PowerOffEraseArguments(Chip))}";

        /// <summary>The chip's name from its id: the CH32V003's packages (wlink's src/chips.rs), else "CH32V003".</summary>
        private static string ChipName(uint chipId) => (chipId & 0xffffff00) switch
        {
            0x00300500 => "CH32V003F4P6",
            0x00310500 => "CH32V003F4U6",
            0x00320500 => "CH32V003A4M6",
            0x00330500 => "CH32V003J4M6",
            _ => Chip,
        };

        /// <summary>The chip families the WCH-LinkE names (wlink's <c>RiscvChip</c>), for a chip that is not a CH32V003.</summary>
        private static string? Family(byte family) => family switch
        {
            0x01 => "CH32V103",
            0x02 => "CH57x",
            0x03 => "CH56x",
            0x05 => "CH32V20x",
            0x06 => "CH32V30x",
            0x07 => "CH58x",
            0x0a => "CH8571",
            0x0b => "CH59x",
            0x0c => "CH643",
            0x0d => "CH32X035",
            0x0e => "CH32L103",
            0x0f => "CH564",
            0x46 => "CH645",
            0x49 => "CH641",
            0x4b => "CH585",
            0x4e => "CH32V00x (CH32V002 to CH32V007)",
            _ => null,
        };
    }
}
