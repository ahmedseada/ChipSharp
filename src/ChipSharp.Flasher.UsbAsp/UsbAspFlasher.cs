using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.UsbAsp;

/// <summary>
/// The flasher "usbasp": ChipSharp's own client of a USBASP (Thomas Fischl's USB programmer for AVR chips, and its many
/// clones), which writes a chip with no bootloader through ISP: the ATtiny85 and the ATmega328P on their own (targets
/// attiny85, atmega328p-bare and atmega328p-bare-16mhz, whose "avrdude" has "isp": true). It needs no avrdude and no
/// libusb: it talks to the USBASP through ChipSharp's own USB access (<see cref="UsbHost"/>: usbfs on Linux, WinUSB on
/// Windows), control requests only (<see cref="UsbAspDevice"/>), and writes what
/// <c>avrdude -c usbasp -p attiny85 -B 10 -U flash:w:Blink.hex:i</c> writes; the flasher "avrdude" stays the fallback
/// (<c>--flasher avrdude</c>):
/// <list type="number">
/// <item>It reads the .hex (Intel HEX, the target's "image") and lays it out in the chip's pages, before any USB.</item>
/// <item>It opens the USBASP, USB 16c0:05dc, and checks it is one by its names ("USBasp" by "www.fischl.de"): other hobby
/// devices share its ids.</item>
/// <item>It chooses the ISP clock 93.75 kHz (avrdude's <c>-B 10</c>), slow enough for a chip at 1 MHz, as a new one
/// runs; a firmware older than version 1.3 cannot, and clocks at its own 375 kHz (or 8 kHz with its slow-clock jumper
/// on), which a failure then names.</item>
/// <item>It holds the chip in reset (connect), waits 100 ms (avrdude's wait; the datasheets ask 20 ms at least) and has the
/// USBASP put it into programming mode, which itself sends Programming Enable up to 32 times with a pulse on RESET between;
/// when the chip still does not answer, ChipSharp lets go of it, waits, and tries twice more with a fresh reset, as the
/// datasheets say (Atmel-2586Q 20.5.1, DS40002061B 28.8.2, step 3).</item>
/// <item>It reads the signature and refuses a chip that is not the target's (nothing is written).</item>
/// <item>It erases the chip (Chip Erase), waits t_WD_ERASE, 9 ms, and polls RDY/BSY until the erase is done, then pulses
/// RESET to end the erase (AVR910, 1) and enters programming mode again, as avrdude does after an erase.</item>
/// <item>It writes the pages that hold the program, each in one write request (the USBASP loads the page buffer, writes
/// the page and waits for it), skipping a page all FF (which the erase left so), then reads every one back and compares
/// it with the file.</item>
/// <item>It lets go of the chip (disconnect): RESET goes high and the program runs. It does that on a failure too, unless
/// the USBASP is gone or stopped answering.</item>
/// </list>
/// The fuses and lock bits are never written. Sources: the USBASP's firmware and avrdude's client for the protocol's facts
/// (<see cref="UsbAspDevice"/>, GPL-2.0, facts only); the chips' datasheets, the ATtiny25/45/85's (Atmel-2586Q-AVR-08/2013,
/// 20.5 "Serial Downloading") and the ATmega328P's (Microchip DS40002061B, 28.8 "Serial Downloading"), and Atmel's
/// application note AVR910 for the ISP (<see cref="AvrIsp"/>).
/// <para>
/// On Windows the USBASP needs WinUSB (Zadig installs it); one set up for avrdude usually has libusb-win32 (libusb0),
/// which ChipSharp cannot use. On Linux it needs a udev rule, or root. <see cref="FlashOptions.Port"/>, when given, picks
/// among several USBASPs by serial number or USB path (the original firmware has no serial number).
/// </para>
/// </summary>
public sealed class UsbAspFlasher : IFlasher
{
    /// <summary>The flasher's name, a target's "flasher".</summary>
    public const string FlasherName = "usbasp";

    /// <summary>The flasher that does the same through avrdude (<c>-c usbasp -B 10</c>).</summary>
    public const string FallbackName = "avrdude";

    /// <summary>What <c>--programmer</c> names a USBASP by: "usbasp", as avrdude does.</summary>
    public const string ProgrammerName = "usbasp";

    /// <summary>How long it waits after the connect request, in milliseconds (avrdude's 100; the datasheets' 20 at least).</summary>
    internal const int ConnectMilliseconds = 100;

    /// <summary>How long RESET is let go between two tries to reach the chip, in milliseconds.</summary>
    internal const int ResetMilliseconds = 20;

    /// <summary>How many times it tries to put the chip into programming mode, each a fresh connect.</summary>
    internal const int EnterTries = 3;

    /// <summary>How many times it polls RDY/BSY after the erase's wait, and how long between two polls, in milliseconds.</summary>
    internal const int ErasePolls = 50, PollMilliseconds = 2;

    /// <summary>
    /// On Windows, the driver the USBASP needs for ChipSharp: WinUSB, for messages. Without it UsbProgrammer's message
    /// adds "Or flash with --flasher avrdude", which works with libusb-win32.
    /// </summary>
    internal const string WindowsDriver =
        "WinUSB on it, which Zadig installs (https://zadig.akeo.ie: Options > List All Devices, pick \"USBasp\", USB " +
        "16c0:05dc, then WinUSB, Replace Driver). A USBASP set up for avrdude usually has libusb-win32 (libusb0), from " +
        "Zadig or its driver package, which ChipSharp cannot use; the avrdude chipsharp setup installs (8.3) works with " +
        "WinUSB too, the Arduino IDE's older one only with libusb-win32";

    /// <summary>The USBASP as a USB programmer: its ids (16c0:05dc), interface 0, the fallback.</summary>
    internal static readonly UsbProgrammer Programmer = new("USBASP", [new UsbId(0x16c0, 0x05dc)], 0)
    {
        Fallback = FallbackName,
        WindowsDriver = WindowsDriver,
        Others = "avrdude, or the Arduino IDE running it",
        OtherKinds = "An Arduino Uno running ArduinoISP is flashed through without --programmer usbasp, with --port and " +
            "its serial port.",
    };

    private readonly IUsbHost? _host;
    private readonly Action<int, CancellationToken> _delay;

    /// <summary>The flasher on this computer's USB (<see cref="UsbHost.System"/>, taken when a flash starts).</summary>
    public UsbAspFlasher()
        : this(null, Sleep)
    {
    }

    /// <summary>
    /// For proofs and tests: the USB <paramref name="host"/> (null for this computer's) and the sleep
    /// (<paramref name="delay"/>: milliseconds, then the cancellation), so that the waits take no real time.
    /// </summary>
    internal UsbAspFlasher(IUsbHost? host, Action<int, CancellationToken> delay)
    {
        _host = host;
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

        // the options, the target and the program before any USB
        if (!string.IsNullOrWhiteSpace(options.Programmer)
            && !string.Equals(options.Programmer.Trim(), ProgrammerName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException($"--programmer {options.Programmer.Trim()}: the flasher {FlasherName} writes the " +
                $"chip through a USBASP, so --programmer can only be {ProgrammerName}, or left out.");
        }

        var chip = ChipOf(target);
        var image = AvrIspImage.Read(Path.GetFullPath(imagePath), chip, target.Name);
        var wiring = UsbAspWiring.Of(target);
        var programmer = Programmer with { Wiring = wiring };
        var host = _host ?? UsbHost.System;
        cancellationToken.ThrowIfCancellationRequested();

        using var link = programmer.Open(host, options.Port);
        new Session(new UsbAspDevice(link), chip, image, target, Path.GetFileName(imagePath), wiring, progress, _delay,
            cancellationToken).Run();
    }

    /// <summary>
    /// Opens the USBASP on <paramref name="port"/> (or the only one plugged in) and puts <paramref name="target"/>'s chip
    /// into programming mode, its signature checked: for chipsharp fuses, which then sends its own instructions.
    /// </summary>
    /// <exception cref="ChipSharpException">No USBASP, not the target's chip, or the chip not reached, and what to check.</exception>
    public IAvrIspSession OpenIsp(TargetDescription target, string? port, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var chip = ChipOf(target);
        var wiring = UsbAspWiring.Of(target);
        var link = (Programmer with { Wiring = wiring }).Open(_host ?? UsbHost.System, port);
        var session = new UsbAspIspSession(new UsbAspDevice(link), link, chip, wiring, progress, _delay, cancellationToken);
        try
        {
            session.Open();
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The chip of <paramref name="target"/>, which must be written through ISP ("avrdude.isp": true) and be one the flasher
    /// writes: its "avrdude.part", else its "mmcu".
    /// </summary>
    internal static AvrIspChip ChipOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!string.Equals(target.Setting("avrdude.isp"), "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChipSharpException($"chipsharp flash -t {target.Name} writes the program through the board's " +
                $"bootloader, so the flasher {FlasherName} has nothing to do: it writes a chip with no bootloader through " +
                "ISP (a target whose \"avrdude\" has \"isp\": true, as attiny85 and atmega328p-bare), and would erase a " +
                $"bootloader. Flash the {target.Name} with its own flasher" +
                (string.IsNullOrWhiteSpace(target.Flasher) || target.Flasher == FlasherName ? "." : $", {target.Flasher}."));
        }

        var part = target.Setting("avrdude.part") is { Length: > 0 } named ? named
            : target.Setting("mmcu") is { Length: > 0 } mmcu ? mmcu
            : throw new ChipSharpException($"Target '{target.Name}' does not say which chip it is (\"mmcu\", or " +
                "\"avrdude\": { \"part\": \"attiny85\" }).");
        return AvrIspChip.Named(part) ?? throw new ChipSharpException($"Target '{target.Name}': the flasher {FlasherName} " +
            $"writes the {string.Join(" and the ", AvrIspChip.Writable.Select(chip => chip.Name))}, not the chip \"{part}\": " +
            $"flash it with --flasher {FallbackName}.");
    }

    /// <summary>Waits <paramref name="milliseconds"/>, or less when the flash is cancelled (then throws).</summary>
    private static void Sleep(int milliseconds, CancellationToken cancellationToken)
    {
        if (milliseconds > 0 && cancellationToken.WaitHandle.WaitOne(milliseconds))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>One flash through an opened USBASP, and what its failures say.</summary>
    private sealed class Session(UsbAspDevice device, AvrIspChip chip, AvrIspImage image, TargetDescription target,
        string file, string wiring, IProgress<FlashProgress>? progress, Action<int, CancellationToken> delay,
        CancellationToken cancellationToken)
    {
        /// <summary>What it is doing, for a failure's message.</summary>
        private string _doing = "asking it what it is";

        /// <summary>True while the USBASP holds the chip in reset, so that it is let go of at the end.</summary>
        private bool _connected;

        /// <summary>False once the USBASP went away or stopped answering: it is not asked to let go of the chip then.</summary>
        private bool _usable = true;

        /// <summary>False when the firmware could not choose the slow ISP clock (older than version 1.3).</summary>
        private bool _slow = true;

        /// <summary>True once the erase was sent, so that a failure says the flash holds at most part of the program.</summary>
        private bool _erased;

        public void Run()
        {
            try
            {
                var (manufacturer, product) = device.Names();
                if (manufacturer != UsbAspDevice.ManufacturerName || product != UsbAspDevice.ProductName)
                {
                    throw new ChipSharpException(NotUsbAsp(manufacturer, product));
                }

                cancellationToken.ThrowIfCancellationRequested();
                _doing = "choosing its ISP clock";
                _slow = device.Clock(UsbAspDevice.SlowClock);
                Report(_slow
                    ? $"found {device.Link.Device}; ISP clock 93.75 kHz"
                    : $"found {device.Link.Device}, whose firmware is older than version 1.3: it cannot slow its ISP clock " +
                      "for a chip at 1 MHz, and runs it at its own 375 kHz (8 kHz with its slow-clock jumper on)", 0.02);

                _doing = $"reaching the {chip.Name}";
                Enter();
                Check(Signature());
                Report($"reached the {chip.Name}; erasing its flash", 0.08);

                _doing = $"erasing the {chip.Name}'s flash";
                device.Send(AvrIsp.ChipErase);
                _erased = true;
                delay(AvrIsp.EraseMilliseconds, cancellationToken);
                WaitReady();
                _doing = $"reaching the {chip.Name} again after the erase";
                Enter();

                Write();
                Verify();

                _doing = $"letting go of the {chip.Name}";
                device.Disconnect();
                _connected = false;
                Report(string.Create(CultureInfo.InvariantCulture,
                    $"{image.Bytes} bytes written and verified ({image.Pages.Count} pages); the {target.Name} runs it"), 1);
            }
            catch (UsbException e)
            {
                _usable = e.Failure is not (UsbFailure.Disconnected or UsbFailure.Timeout);
                throw new ChipSharpException(Failure(e), e);
            }
            catch (UsbAspException e)
            {
                throw new ChipSharpException(Failure(e), e);
            }
            finally
            {
                if (_connected && _usable)
                {
                    try
                    {
                        device.Disconnect();
                    }
                    catch (UsbException)
                    {
                        // the failure being reported is the one that counts
                    }
                }
            }
        }

        /// <summary>
        /// Holds the chip in reset and puts it into programming mode: up to <see cref="EnterTries"/> times, RESET let go of
        /// for <see cref="ResetMilliseconds"/> between two (a positive pulse, as the datasheets ask when the chip did not
        /// echo Programming Enable). Throws, saying what to check, when the chip never answers.
        /// </summary>
        private void Enter()
        {
            for (var attempt = 1; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                device.Connect();
                _connected = true;
                delay(ConnectMilliseconds, cancellationToken);
                if (device.EnterProgramming())
                {
                    return;
                }

                if (attempt == EnterTries)
                {
                    throw new ChipSharpException(NotReached() + Changed);
                }

                device.Disconnect();
                _connected = false;
                delay(ResetMilliseconds, cancellationToken);
            }
        }

        /// <summary>The chip's three signature bytes.</summary>
        private byte[] Signature()
        {
            var signature = new byte[3];
            for (var index = 0; index < 3; index++)
            {
                signature[index] = device.Send(AvrIsp.ReadSignature(index))[3];
            }

            return signature;
        }

        /// <summary>Refuses a signature that is not the target's chip's: a chip not reached, or another chip.</summary>
        private void Check(byte[] signature)
        {
            if (signature.AsSpan().SequenceEqual(chip.Signature))
            {
                return;
            }

            if (signature.All(b => b == 0xFF) || signature.All(b => b == 0))
            {
                var ones = signature[0] == 0xFF;
                throw new ChipSharpException($"The USBASP reached no {chip.Name}: the chip took programming mode, but its " +
                    $"signature reads all {(ones ? "ones" : "zeros")}, as a MISO line {(ones ? "pulled high" : "held low")} " +
                    $"reads. Check the wiring, above all MISO: {wiring}. Check that nothing else on the board drives the ISP " +
                    "lines, then flash again. Nothing was written.");
            }

            var name = AvrIspChip.NameOf(signature);
            throw new ChipSharpException(name == "ATmega328" && chip == AvrIspChip.Atmega328p
                ? $"The chip on the USBASP is an ATmega328, not the ATmega328P the target '{target.Name}' is for (the two " +
                  "look alike: ATMEGA328-PU and ATMEGA328P-PU, and avrdude refuses one for the other too). Use an " +
                  "ATmega328P. Nothing was written."
                : name is not null
                ? $"The chip on the USBASP is an {name}, not the {chip.Name} the target '{target.Name}' is for: flash it with " +
                  "its own board's target (-t), or put the target's chip on the USBASP. Nothing was written."
                : $"The chip on the USBASP has the signature {AvrIspChip.Show(signature)}, not the {chip.Name}'s " +
                  $"({AvrIspChip.Show(chip.Signature)}) the target '{target.Name}' is for: flash it with its own board's " +
                  "target (-t). Nothing was written.");
        }

        /// <summary>Polls RDY/BSY until the erase is done; throws when it never is.</summary>
        private void WaitReady()
        {
            for (var poll = 0; poll < ErasePolls; poll++)
            {
                if (!AvrIsp.IsBusy(device.Send(AvrIsp.PollReady)))
                {
                    return;
                }

                delay(PollMilliseconds, cancellationToken);
            }

            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The {chip.Name} did not finish erasing its flash within {AvrIsp.EraseMilliseconds + ErasePolls * PollMilliseconds} " +
                $"ms (its datasheet gives {AvrIsp.EraseMilliseconds} ms): check that its power holds steady (a 100 nF capacitor " +
                $"across its VCC and GND, close to it, helps), then flash again. Its flash may be partly erased."));
        }

        /// <summary>Writes the program's pages, each but those all FF.</summary>
        private void Write()
        {
            var pages = image.Pages;
            Report(string.Create(CultureInfo.InvariantCulture,
                $"writing {image.Bytes} bytes: {pages.Count} pages of {image.PageBytes} bytes"), 0.1);
            for (var index = 0; index < pages.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var address = pages[index];
                var page = image.Page(address);
                if (page.ContainsAnyExcept((byte)0xFF))
                {
                    _doing = string.Create(CultureInfo.InvariantCulture,
                        $"writing page {index + 1} of {pages.Count} (at byte {address})");
                    device.WritePage(address, page);
                }

                if (index % 16 == 15 || index == pages.Count - 1)
                {
                    Report(string.Create(CultureInfo.InvariantCulture, $"written {index + 1} of {pages.Count} pages"),
                        0.1 + 0.5 * (index + 1) / pages.Count);
                }
            }
        }

        /// <summary>Reads every page written back, and throws when one differs from the file.</summary>
        private void Verify()
        {
            var pages = image.Pages;
            var back = new byte[image.PageBytes];
            var differ = 0;
            var first = -1;
            byte read = 0, wanted = 0;
            for (var index = 0; index < pages.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var address = pages[index];
                _doing = string.Create(CultureInfo.InvariantCulture,
                    $"reading page {index + 1} of {pages.Count} back (at byte {address})");
                device.ReadFlash(address, back);
                var page = image.Page(address);
                for (var i = 0; i < back.Length; i++)
                {
                    if (back[i] != page[i])
                    {
                        differ++;
                        if (first < 0)
                        {
                            (first, read, wanted) = (address + i, back[i], page[i]);
                        }
                    }
                }

                if (index % 16 == 15 || index == pages.Count - 1)
                {
                    Report(string.Create(CultureInfo.InvariantCulture, $"read back {index + 1} of {pages.Count} pages"),
                        0.6 + 0.35 * (index + 1) / pages.Count);
                }
            }

            if (differ > 0)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"The {chip.Name}'s flash does not hold what was written: byte {first} reads {read} where '{file}' has " +
                    $"{wanted} ({differ} {(differ == 1 ? "byte differs" : "bytes differ")}). Flash again, with short wires " +
                    $"to the chip and its power steady; if it fails at the same byte again, the chip's flash may be worn out."));
            }
        }

        private void Report(string text, double fraction) => progress?.Report(new FlashProgress($"USBASP: {text}", fraction));

        /// <summary>What a USB device with the USBASP's ids but not its names says.</summary>
        private string NotUsbAsp(string? manufacturer, string? product)
        {
            var says = (manufacturer, product) switch
            {
                (null, null) => "it gives no names",
                (null, { } p) => $"it says it is \"{p}\", by no one",
                ({ } m, null) => $"it says it is by \"{m}\", and gives no product name",
                ({ } m, { } p) => $"it says it is \"{p}\" by \"{m}\"",
            };
            var id = device.Link.Device.Id;
            return $"The USB device {id} plugged in is not a USBASP: {says}, where a USBASP says \"{UsbAspDevice.ProductName}\" " +
                $"by \"{UsbAspDevice.ManufacturerName}\". Many hobby USB devices share the ids {id}, so a USBASP is known by " +
                "its names, as avrdude knows it. Plug the USBASP in and unplug the other device. (A clone whose firmware " +
                "names itself otherwise is not one ChipSharp knows; avrdude's own -c usbasp-clone takes it.)";
        }

        /// <summary>What a chip that never answered Programming Enable says: the wiring, the power, the clock, the fuses.</summary>
        private string NotReached() =>
            $"The USBASP did not reach the {chip.Name}: it does not answer the instruction that starts programming. Check the " +
            $"wiring: {wiring}. Check that the chip has 5 V: the USBASP's own on its VCC pin with its supply jumper on, or the " +
            "breadboard's, the grounds joined. " +
            (_slow
                ? ""
                : "This USBASP's firmware is older than version 1.3 and cannot slow its ISP clock, which a chip at 1 MHz (a " +
                  "new one: its CKDIV8 fuse) needs: put the jumper on its slow-clock pins (JP3, \"Slow SCK\"), or update its " +
                  "firmware (https://www.fischl.de/usbasp/), then flash again. ") +
            "A chip whose fuses pick a crystal runs, and answers, only with the crystal in place (and its two 22 pF " +
            "capacitors). A chip whose reset pin was made an I/O pin (its RSTDISBL fuse programmed) answers no ISP programmer " +
            "again: only a high-voltage programmer brings it back.";

        /// <summary>What a USB failure in the middle of the flash says.</summary>
        private string Failure(UsbException e) => e.Failure switch
        {
            UsbFailure.Timeout => $"The USBASP stopped answering while {_doing}: unplug it and plug it in again, then flash " +
                $"again.{Changed}",
            UsbFailure.Disconnected => $"The USBASP went away (unplugged?) while {_doing}: plug it in again, then flash " +
                $"again.{Changed}",
            UsbFailure.Stall => $"The USBASP refused a request while {_doing} (a stall): unplug it and plug it in again, " +
                $"then flash again; if it refuses again, flash with --flasher {FallbackName}.{Changed}",
            _ => $"USB failed while {_doing} ({e.Message}): unplug the USBASP and plug it in again, then flash again.{Changed}",
        };

        /// <summary>What an answer the flasher does not expect says.</summary>
        private string Failure(UsbAspException e) => (e.MissingRequest
                ? $"The USBASP's firmware lacks a request ChipSharp needs: {e.Message}, while {_doing}. It is too old for " +
                  $"ChipSharp's own flasher: update its firmware (https://www.fischl.de/usbasp/), or flash with --flasher " +
                  $"{FallbackName}."
                : $"The USBASP answered what ChipSharp does not expect while {_doing}: {e.Message}. Unplug it and plug it in " +
                  $"again, then flash again; if it happens again, flash with --flasher {FallbackName}.") + Changed;

        /// <summary>What a failure adds once the flash was erased.</summary>
        private string Changed => _erased
            ? $" The {chip.Name}'s flash was erased, and holds at most part of the program until it is flashed again."
            : "";
    }
}
