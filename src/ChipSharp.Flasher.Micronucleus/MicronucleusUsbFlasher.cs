using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.Micronucleus;

/// <summary>
/// The flasher "micronucleus-usb": ChipSharp's own client of the micronucleus bootloader, protocol 2 (its firmware 2.x),
/// for the Digispark (an ATtiny85 with micronucleus), with no micronucleus tool and no libusb. It talks to the bootloader
/// through ChipSharp's own USB access (<see cref="UsbHost"/>: usbfs on Linux, WinUSB on Windows), control requests only,
/// the ones micronucleus's own tool sends (<see cref="MicronucleusProtocol"/>), and does what <c>micronucleus --run
/// --timeout 60 Blink.hex</c> does (<see cref="MicronucleusFlasher"/>, which stays registered as "micronucleus", the
/// fallback):
/// <list type="number">
/// <item>It reads the .hex (Intel HEX, the target's "image") and checks it starts with a jump (<see cref="MicronucleusProgram"/>).</item>
/// <item>It waits for the bootloader, USB 16d0:0753, which is there only for some seconds after the board is plugged in
/// (6 s on a board with a program; one without stays in it): it looks every 250 ms until the target's
/// "micronucleus.timeout" (60 s unless it says another), as the tool does with --timeout, and tells the user to plug the
/// board in. Each look lists the USB devices; one that is there but does not answer yet (it may be resetting) is tried
/// again at the next look, as the library does.</item>
/// <item>It reads the bootloader's version from its device descriptor and refuses one that is not 2.x (firmware 1.x
/// speaks protocol 1: --flasher micronucleus writes it), then its info: the room for the program, the page size, the
/// times, the chip's signature, which must be the target's chip.</item>
/// <item>It refuses a program bigger than the room the bootloader leaves (nothing is written), waits 250 ms as the tool
/// does after it finds the bootloader (CONNECT_WAIT), erases the flash and waits for the erase. A computer that loses the
/// bootloader during the erase (it stops for the whole erase, half a second: "Under Linux, the erase process is often
/// aborted") finds it again and goes on, as the tool does.</item>
/// <item>It writes the pages (<see cref="MicronucleusProgram.Pages"/>: page 0 with the jump to the bootloader, the
/// program, the last page with the program's reset vector), waiting the bootloader's write time after each, then sends
/// the run request: the program starts.</item>
/// </list>
/// Sources: micronucleus's host library and tool (https://github.com/micronucleus/micronucleus, commandline/library/
/// micronucleus_lib.c and micronucleus_lib.h, commandline/micronucleus.c; MIT licence, each file's header), which this
/// follows; its Readme (V2.6); and for facts only (GPL) its firmware: firmware/main.c, firmware/usbconfig.h and the
/// Digispark's configuration firmware/configuration/t85_default (BOOTLOADER_ADDRESS 0x1A00, MICRONUCLEUS_WRITE_SLEEP 5,
/// AUTO_EXIT_MS 6000, OSCCAL_SAVE_CALIB 1). The chips' signatures are avr-libc's (include/avr/io*.h, SIGNATURE_1 and
/// SIGNATURE_2; BSD licence).
/// <para>
/// On Windows the bootloader must have WinUSB (Zadig installs it), not the libusb-win32 (libusb0) driver that Digistump's
/// driver package and the micronucleus tool use; "micronucleus" works with that one. On Linux it needs a udev rule, or
/// root. <see cref="FlashOptions.Port"/>, when given, picks among several bootloaders by their USB path (they have no
/// serial number).
/// </para>
/// </summary>
public sealed class MicronucleusUsbFlasher : IFlasher
{
    /// <summary>The flasher's name, a target's "flasher".</summary>
    public const string FlasherName = "micronucleus-usb";

    /// <summary>How often ChipSharp looks for the bootloader while it waits, in milliseconds.</summary>
    internal const int PollMilliseconds = 250;

    /// <summary>How long it waits after it finds the bootloader, in milliseconds: the tool's CONNECT_WAIT (micronucleus.c).</summary>
    internal const int SettleMilliseconds = 250;

    /// <summary>How long it waits for a bootloader lost during the erase to come back, in milliseconds.</summary>
    internal const int ReconnectMilliseconds = 10000;

    /// <summary>
    /// On Windows, the driver the bootloader needs for ChipSharp: WinUSB, for messages. Without it UsbProgrammer's message
    /// adds "Or flash with --flasher micronucleus", which works with the libusb-win32 driver.
    /// </summary>
    internal const string WindowsDriver =
        "WinUSB on it, which Zadig installs (https://zadig.akeo.ie: plug the board in and, within its 6 s, Options > List " +
        $"All Devices, pick \"Digispark Bootloader\" or \"Unknown Device\", USB {MicronucleusFlasher.UsbIds}, then WinUSB, " +
        "Replace Driver or Install Driver). Digistump's driver package and Zadig's libusb-win32 give it the libusb0 driver, " +
        "which the micronucleus tool uses and ChipSharp cannot";

    /// <summary>The bootloader as a USB programmer: its ids (micronucleus_lib.h: 0x16D0, 0x0753), interface 0, the fallback.</summary>
    internal static readonly UsbProgrammer Bootloader = new("Digispark bootloader", [new UsbId(0x16d0, 0x0753)], 0)
    {
        Fallback = "micronucleus",
        WindowsDriver = WindowsDriver,
        Others = "micronucleus, or the Arduino IDE running it",
    };

    /// <summary>
    /// The chips micronucleus runs on, by their names as a target's "mmcu" gives them, with their signature bytes 1 and 2
    /// (avr-libc's io headers: SIGNATURE_1, SIGNATURE_2; byte 0 is 0x1E, Atmel's, on all), which the info reply has: the
    /// board's chip must be the target's.
    /// </summary>
    internal static readonly IReadOnlyList<(string Mmcu, string Name, byte First, byte Second)> Chips =
    [
        ("attiny85", "ATtiny85", 0x93, 0x0B), ("attiny45", "ATtiny45", 0x92, 0x06), ("attiny25", "ATtiny25", 0x91, 0x08),
        ("attiny167", "ATtiny167", 0x94, 0x87), ("attiny84", "ATtiny84", 0x93, 0x0C), ("attiny841", "ATtiny841", 0x93, 0x15),
        ("attiny88", "ATtiny88", 0x93, 0x11), ("attiny861", "ATtiny861", 0x93, 0x0D), ("attiny1634", "ATtiny1634", 0x94, 0x12),
        ("atmega328p", "ATmega328P", 0x95, 0x0F),
    ];

    private readonly IUsbHost? _host;
    private readonly Func<long> _milliseconds;
    private readonly Action<int, CancellationToken> _delay;

    /// <summary>The flasher on this computer's USB (<see cref="UsbHost.System"/>, taken when a flash starts), its clock and sleeps.</summary>
    public MicronucleusUsbFlasher()
        : this(null, () => Environment.TickCount64, Sleep)
    {
    }

    /// <summary>
    /// For proofs and tests: the USB <paramref name="host"/> (null for this computer's), a clock in milliseconds
    /// (<paramref name="milliseconds"/>) and the sleep (<paramref name="delay"/>: milliseconds, then the cancellation), so
    /// that the waits for the board, the erase and each page take no real time.
    /// </summary>
    internal MicronucleusUsbFlasher(IUsbHost? host, Func<long> milliseconds, Action<int, CancellationToken> delay)
    {
        _host = host;
        _milliseconds = milliseconds;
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

        // the program and the target's settings before the user is asked to plug anything in
        var timeout = MicronucleusFlasher.Timeout(target);
        var program = MicronucleusProgram.Read(imagePath, target.Name);
        var file = Path.GetFileName(imagePath);
        var host = _host ?? UsbHost.System;
        var port = string.IsNullOrWhiteSpace(options.Port) ? null : options.Port.Trim();
        void Report(string text, double fraction) => progress?.Report(new FlashProgress(text, fraction));

        Report($"plug the {target.Name} in now: ChipSharp waits {Number(timeout)} s for its bootloader (a board plugged in " +
            "already runs its program: unplug it and plug it in again)", 0);
        string? trouble = null;
        var found = Wait(host, port, timeout * 1000L, target, ref trouble, cancellationToken)
            ?? throw new ChipSharpException(NeverCame(timeout, trouble));
        IUsbLink? link = found.Link;
        var info = found.Info;
        try
        {
            Check(info, target);
            Report($"found the {target.Name}'s bootloader: micronucleus {info.Version}" +
                (ChipOf(info) is { } chip ? $" on an {chip}" : "") + $", {Number(info.Room)} bytes for the program", 0.05);
            if (program.End > info.Room)
            {
                throw new ChipSharpException($"'{file}' is {Number(program.End)} bytes, and the {target.Name}'s bootloader " +
                    $"(micronucleus {info.Version}) leaves {Number(info.Room)} bytes below it: the program is " +
                    $"{Bytes(program.End - info.Room)} too big. Make it smaller; an older micronucleus leaves less room " +
                    "than a newer one. Nothing was written: the board runs its old program in a few seconds.");
            }

            _delay(SettleMilliseconds, cancellationToken);

            // the erase; the chip stops while it erases, and some computers lose it then: find it again
            Report($"erasing its flash ({Number(info.Pages)} pages)", 0.1);
            UsbException? dropped = null;
            try
            {
                MicronucleusProtocol.Erase(link);
            }
            catch (UsbException e) when (e.Failure is UsbFailure.Stall or UsbFailure.Other)
            {
                dropped = e;
            }
            catch (UsbException e)
            {
                throw new ChipSharpException($"The {target.Name}'s bootloader did not take the erase ({e.Message}). Unplug " +
                    "the board, run chipsharp flash again and plug it in then; a USB 2 port or a hub is often surer than a USB " +
                    "3 port. If its flash was erased, it stays in its bootloader until a program is written, which is safe.", e);
            }

            _delay(info.EraseSleep, cancellationToken);
            if (dropped is not null)
            {
                Report("the bootloader dropped off the USB as it erased (some computers see that): waiting for it to come back",
                    0.12);
                link.Dispose();
                link = null;
                trouble = null;
                (link, info) = Wait(host, port, ReconnectMilliseconds, target, ref trouble, cancellationToken)
                    ?? throw new ChipSharpException($"The {target.Name}'s bootloader dropped off the USB as it erased its " +
                        $"flash ({dropped.Message}), and did not come back within {Number(ReconnectMilliseconds / 1000)} s" +
                        (trouble is null ? "" : $" ({trouble})") + ". Its program is erased, so it stays in its bootloader " +
                        "until one is written, which is safe: unplug it, run chipsharp flash again and plug it in then; a " +
                        "USB 2 port or a hub is often surer than a USB 3 port.");
                Check(info, target);
                if (program.End > info.Room)
                {
                    throw new ChipSharpException($"The bootloader that came back after the erase leaves {Number(info.Room)} " +
                        $"bytes, too few for '{file}' ({Number(program.End)} bytes): flash again with the board alone on " +
                        "the USB.");
                }
            }

            // the pages, page 0 first and the one with the program's reset vector last
            var pages = program.Pages(info);
            Report($"writing {Number(program.End)} bytes: {Number(pages.Count)} pages of {Number(info.PageSize)} bytes", 0.15);
            for (var index = 0; index < pages.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (address, data) = pages[index];
                try
                {
                    MicronucleusProtocol.WritePage(link, address, data);
                }
                catch (UsbException e)
                {
                    throw new ChipSharpException(WriteFailed(target, e, index, pages.Count, address), e);
                }

                _delay(info.WriteSleep, cancellationToken);
            }

            try
            {
                MicronucleusProtocol.Run(link);
            }
            catch (UsbException e)
            {
                throw new ChipSharpException($"The program is written, but the {target.Name}'s bootloader did not take the " +
                    $"request to start it ({e.Message}): unplug the board and plug it in again, and its bootloader starts the " +
                    "program after a few seconds.", e);
            }
        }
        finally
        {
            link?.Dispose();
        }

        Report($"written; the {target.Name} runs it", 1);
    }

    /// <summary>
    /// The bootloader, opened, with its info: it looks every <see cref="PollMilliseconds"/> until <paramref name="milliseconds"/>
    /// have gone; null when none came (<paramref name="trouble"/> then says what went wrong with one that was seen, if any).
    /// </summary>
    private (IUsbLink Link, MicronucleusInfo Info)? Wait(IUsbHost host, string? port, long milliseconds,
        TargetDescription target, ref string? trouble, CancellationToken cancellationToken)
    {
        var deadline = _milliseconds() + milliseconds;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Connect(host, port, target, ref trouble) is { } found)
            {
                return found;
            }

            if (_milliseconds() >= deadline)
            {
                return null;
            }

            _delay(PollMilliseconds, cancellationToken);
        }
    }

    /// <summary>
    /// One look: the bootloader opened, its version checked and its info read; null when none is plugged in, or one is but
    /// does not answer yet (<paramref name="trouble"/> says how). Fails at once on what waiting does not mend: no permission,
    /// the wrong driver, in use, a version this flasher does not speak.
    /// </summary>
    private static (IUsbLink Link, MicronucleusInfo Info)? Connect(IUsbHost host, string? port, TargetDescription target,
        ref string? trouble)
    {
        try
        {
            if (Bootloader.Find(host).Count == 0)
            {
                return null;
            }
        }
        catch (UsbException e) when (e.Failure != UsbFailure.Unsupported)
        {
            trouble = $"this computer's USB devices could not be listed ({e.Message})";
            return null;
        }
        catch (UsbException)
        {
            // a system ChipSharp does not talk to USB on: Open lists the devices again and fails with the programmer's message
        }

        IUsbLink link;
        try
        {
            link = Bootloader.Open(host, port);
        }
        catch (ChipSharpException e) when (e.InnerException is UsbException { Failure: UsbFailure.Disconnected })
        {
            trouble = "it went away as it was opened";
            return null;
        }

        try
        {
            var (major, minor) = MicronucleusProtocol.Version(link);
            if (major != 2)
            {
                throw new ChipSharpException(WrongVersion(target, major, minor));
            }

            return (link, MicronucleusProtocol.Info(link, major, minor));
        }
        catch (UsbException e)
        {
            link.Dispose();
            trouble = $"it was found, but did not answer ({e.Message})";
            return null;
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    /// <summary>Refuses a bootloader ChipSharp cannot write through, or one on another chip than the target's.</summary>
    private static void Check(MicronucleusInfo info, TargetDescription target)
    {
        if (!info.IsUsable)
        {
            throw new ChipSharpException($"The {target.Name}'s bootloader (micronucleus {info.Version}) says it has " +
                $"{Number(info.FlashSize)} bytes for the program in pages of {Number(info.PageSize)} bytes, which ChipSharp's " +
                $"own flasher cannot write. Flash with --flasher {Bootloader.Fallback}, which runs micronucleus's own tool. " +
                "Nothing was written.");
        }

        var mmcu = target.Setting("mmcu");
        var expected = Chips.FirstOrDefault(chip => string.Equals(chip.Mmcu, mmcu, StringComparison.OrdinalIgnoreCase));
        if (expected.Name is not null && (info.Signature1 != 0 || info.Signature2 != 0)
            && (info.Signature1 != expected.First || info.Signature2 != expected.Second))
        {
            throw new ChipSharpException($"The bootloader is on {(ChipOf(info) is { } chip ? $"an {chip}" : "a chip ChipSharp " +
                "does not know")}, not the {expected.Name} the target '{target.Name}' is for: flash the board with a program " +
                "built for its own chip. Nothing was written.");
        }
    }

    /// <summary>The chip whose signature the info reply has ("ATtiny85"); null for one not in <see cref="Chips"/>.</summary>
    private static string? ChipOf(MicronucleusInfo info) =>
        Chips.FirstOrDefault(chip => chip.First == info.Signature1 && chip.Second == info.Signature2).Name;

    private static string WrongVersion(TargetDescription target, int major, int minor) =>
        string.Create(CultureInfo.InvariantCulture, $"The {target.Name}'s bootloader is micronucleus {major}.{minor}") +
        (major < 2
            ? ", and ChipSharp's own flasher speaks only micronucleus 2's protocol (its firmware 2.x). Flash with " +
              $"--flasher {Bootloader.Fallback}, which runs micronucleus's own tool: it writes both. Nothing was written."
            : ", newer than the micronucleus 2 ChipSharp's own flasher speaks. Flash with " +
              $"--flasher {Bootloader.Fallback} and a micronucleus tool as new as the bootloader. Nothing was written.");

    /// <summary>What the wait says when no bootloader came, or one came that could not be used.</summary>
    private static string NeverCame(int timeout, string? trouble) => trouble is null
        ? $"No {Bootloader.Name} came within {Number(timeout)} s (no USB device {Bootloader.IdList}). Plug the board in " +
          "after chipsharp flash starts (one plugged in already runs its program: unplug it and plug it in again), with a " +
          "USB cable that carries data. A USB 3 port can miss the bootloader's low-speed USB: try a USB 2 port or a hub."
        : $"The {Bootloader.Name} could not be used within {Number(timeout)} s: {trouble.TrimEnd('.')}. Unplug the board, " +
          "run chipsharp flash again and plug it in then; a USB 2 port or a hub is often surer than a USB 3 port.";

    /// <summary>What a failed page write says: which page, and that the bootloader stays, safe.</summary>
    private static string WriteFailed(TargetDescription target, UsbException e, int index, int count, int address)
    {
        var where = $"page {Number(index + 1)} of {Number(count)} (at byte {Number(address)})";
        return (e.Failure == UsbFailure.Disconnected
                ? $"The {target.Name}'s bootloader went away (unplugged?) while {where} was written: {e.Message}."
                : $"The USB transfer to the {target.Name}'s bootloader failed while {where} was written: {e.Message}.") +
            " The program is only partly written, and the bootloader starts no program until its last page is written, so " +
            "the board stays in its bootloader, which is safe: unplug it, run chipsharp flash again and plug it in then; a " +
            "USB 2 port or a hub is often surer than a USB 3 port.";
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Bytes(long value) => value == 1 ? "1 byte" : $"{Number(value)} bytes";

    /// <summary>Waits <paramref name="milliseconds"/>, or less when the flash is cancelled (then throws).</summary>
    private static void Sleep(int milliseconds, CancellationToken cancellationToken)
    {
        if (milliseconds > 0 && cancellationToken.WaitHandle.WaitOne(milliseconds))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
