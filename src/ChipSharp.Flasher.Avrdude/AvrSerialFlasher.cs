using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude.Serial;
using ChipSharp.Flasher.Shared;
using ChipSharp.Flasher.UsbAsp;

namespace ChipSharp.Flasher.Avrdude;

/// <summary>
/// The flasher "avr-serial": ChipSharp's own clients of what avrdude talks to on a serial port, in place of avrdude (the
/// flasher "avrdude", which stays: <c>chipsharp flash --flasher avrdude</c>). From the same target settings ("avrdude":
/// the programmer, the speed, "touch1200", "isp"; the chip's "mmcu") it writes what avrdude's
/// <c>-U flash:w:Name.hex:i</c> writes, and reads every page back to check it:
/// <list type="bullet">
/// <item>"arduino" (the Uno, the Nano; Optiboot, or ATmegaBOOT on an older Nano): STK500 version 1 to the bootloader
/// (<see cref="Stk500Client"/>), after resetting the board into it through DTR and RTS; the bootloader erases each page
/// as it writes it (avrdude's <c>-D</c>), and starts the program when it is left;</item>
/// <item>"stk500v1" with "isp" (the ATtiny85, the ATmega328P on its own): STK500 version 1 to an Arduino running
/// ArduinoISP, on the port given, which programs the chip through ISP: the chip erased first, as ISP needs, never a
/// fuse;</item>
/// <item>"avr109" with "touch1200" (the Pro Micro): the program's port touched at 1200 baud, as avrdude's flasher does
/// (<see cref="CaterinaPorts"/>), then AVR109 to Caterina on the port that comes (<see cref="Avr109Client"/>).</item>
/// </list>
/// A USBASP (<c>--programmer usbasp</c>, a USB device) this flasher hands to ChipSharp's own USBASP client, the flasher
/// "usbasp" (<c>--flasher avrdude --programmer usbasp</c> runs avrdude's).
/// <c>--port socket://host:port</c> talks to a board over TCP (a simulated one), with no reset lines and no touch.
/// </summary>
public sealed class AvrSerialFlasher : IFlasher
{
    /// <summary>The flasher's name, which a target's "flasher" gives.</summary>
    public const string FlasherName = "avr-serial";

    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly CaterinaPorts _caterina;

    public AvrSerialFlasher()
        : this(SerialPorts.List, new CaterinaPorts())
    {
    }

    internal AvrSerialFlasher(Func<IReadOnlyList<SerialPortInfo>> ports, CaterinaPorts caterina)
    {
        _ports = ports;
        _caterina = caterina;
    }

    public string Name => FlasherName;

    public async Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrWhiteSpace(options.Programmer))
        {
            // a USBASP is a USB device: ChipSharp's own USBASP client (src/ChipSharp.Flasher.UsbAsp) writes it, and
            // --flasher avrdude --programmer usbasp still runs avrdude -c usbasp
            await new UsbAspFlasher().FlashAsync(imagePath, target, options, progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        var settings = AvrdudeSettings.Read(target);
        var chip = AvrChip.Named(settings.Part) ?? throw new ChipSharpException(
            $"Target '{target.Name}': the flasher {FlasherName} does not know the chip \"{settings.Part}\" (it knows " +
            $"{string.Join(", ", AvrChip.All.Select(known => known.Part))}): flash it with --flasher avrdude.");
        var protocol = settings.Programmer.ToLowerInvariant() switch
        {
            "arduino" when !settings.Isp => Protocol.Bootloader,
            "stk500v1" when settings.Isp => Protocol.ArduinoIsp,
            "avr109" or "butterfly" when !settings.Isp => Protocol.Caterina,
            _ => throw new ChipSharpException($"Target '{target.Name}': the flasher {FlasherName} talks to an Arduino's " +
                "bootloader (\"programmer\": \"arduino\"), to ArduinoISP (\"stk500v1\" with \"isp\": true) and to Caterina " +
                $"(\"avr109\"), not to \"{settings.Programmer}\": flash it with --flasher avrdude."),
        };
        var image = AvrFlashImage.Read(Path.GetFullPath(imagePath), chip);
        var given = string.IsNullOrWhiteSpace(options.Port) ? null : options.Port.Trim();
        var socket = given?.StartsWith(SerialLink.SocketPrefix, StringComparison.OrdinalIgnoreCase) == true;
        var port = socket ? given!
            : protocol == Protocol.Caterina ? await _caterina.FindAsync(target, given, progress, cancellationToken).ConfigureAwait(false)
            : given ?? (protocol == Protocol.ArduinoIsp
                ? throw new ChipSharpException(IspPortMissing(settings, target))
                : ArduinoPorts.Choose(_ports()));
        await Task.Run(() => Flash(protocol, settings, chip, image, target, port, progress), cancellationToken).ConfigureAwait(false);
    }

    private enum Protocol
    {
        Bootloader,
        ArduinoIsp,
        Caterina,
    }

    private static void Flash(Protocol protocol, AvrdudeSettings settings, AvrChip chip, AvrFlashImage image,
        TargetDescription target, string port, IProgress<FlashProgress>? progress)
    {
        var who = protocol switch
        {
            Protocol.Bootloader => "the bootloader (STK500)",
            Protocol.ArduinoIsp => "ArduinoISP (STK500)",
            _ => "Caterina (AVR109)",
        };
        try
        {
            using var link = SerialLink.Open(port, settings.Baud);
            progress?.Report(new FlashProgress(string.Create(CultureInfo.InvariantCulture,
                $"{port}: connecting to {who} at {settings.Baud} baud ({FlasherName}: ChipSharp's own; --flasher avrdude " +
                $"runs avrdude)"), 0));
            var pages = image.Pages;
            Action<int, ReadOnlySpan<byte>> write;
            Func<int, int, byte[]> read;
            Action leave;
            if (protocol == Protocol.Caterina)
            {
                var caterina = new Avr109Client(link);
                var name = caterina.Identify();
                var version = caterina.Version();
                var block = caterina.BlockSize();
                if (block < chip.PageBytes)
                {
                    throw new AvrSerialException(string.Create(CultureInfo.InvariantCulture,
                        $"{port}: {name.TrimEnd()} writes blocks of {block} bytes, fewer than the {chip.Part}'s page " +
                        $"({chip.PageBytes}): flash it with --flasher avrdude."));
                }

                caterina.SelectDevice();
                caterina.EnterProgramming();
                Check(caterina.Signature(), chip, port, protocol, target);
                progress?.Report(new FlashProgress($"{port}: {name} {version[..1]}.{version[1..]}, the {chip.Part}", 0.02));
                write = caterina.WriteBlock;
                read = caterina.ReadBlock;
                leave = caterina.Leave;
            }
            else
            {
                var stk500 = new Stk500Client(link);
                if (protocol == Protocol.Bootloader)
                {
                    stk500.ResetIntoBootloader();
                    stk500.Sync(10, TimeSpan.FromMilliseconds(300), resetBetween: true);
                }
                else
                {
                    // the Uno that runs ArduinoISP is not reset (a 10 uF capacitor on its RESET keeps it running)
                    stk500.Sync(10, TimeSpan.FromMilliseconds(300), resetBetween: false);
                }

                var software = string.Create(CultureInfo.InvariantCulture,
                    $"{stk500.Parameter(Stk500Client.SoftwareMajor)}.{stk500.Parameter(Stk500Client.SoftwareMinor)}");
                stk500.Describe(chip);
                stk500.EnterProgramming();
                Check(stk500.Signature(), chip, port, protocol, target);
                if (protocol == Protocol.ArduinoIsp)
                {
                    // ISP writes only into erased flash; avrdude then starts again, as stk500_chip_erase does
                    stk500.ChipErase(chip);
                    stk500.Describe(chip);
                    stk500.EnterProgramming();
                    progress?.Report(new FlashProgress($"{port}: ArduinoISP {software}, the {chip.Part} reached and erased", 0.02));
                }
                else
                {
                    progress?.Report(new FlashProgress($"{port}: the bootloader (STK500 {software}), the {chip.Part}", 0.02));
                }

                write = stk500.WritePage;
                read = stk500.ReadPage;
                leave = stk500.LeaveProgramming;
            }

            for (var i = 0; i < pages.Count; i++)
            {
                write(pages[i], image.Page(pages[i]));
                if (i % 16 == 15 || i == pages.Count - 1)
                {
                    progress?.Report(new FlashProgress(string.Create(CultureInfo.InvariantCulture,
                        $"{port}: writing, {i + 1} of {pages.Count} pages of {chip.PageBytes} bytes"), 0.02 + 0.6 * (i + 1) / pages.Count));
                }
            }

            for (var i = 0; i < pages.Count; i++)
            {
                var back = read(pages[i], chip.PageBytes);
                if (!back.AsSpan().SequenceEqual(image.Page(pages[i])))
                {
                    var at = back.AsSpan().CommonPrefixLength(image.Page(pages[i])) + pages[i];
                    throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                        $"What the flash holds after writing differs from the file at address {at}: flash again " +
                        $"(another USB cable or port)."));
                }
            }

            leave();
            progress?.Report(new FlashProgress(string.Create(CultureInfo.InvariantCulture,
                $"{port}: {image.Bytes} bytes written and verified ({pages.Count} pages); the {target.Name} runs it"), 1));
        }
        catch (AvrSerialException e) when (e.NoAnswer)
        {
            throw new ChipSharpException(NoAnswer(protocol, settings, target, port) + $" ({e.Message})", e);
        }
        catch (AvrSerialException e)
        {
            throw new ChipSharpException($"The board on {port} could not be flashed: {e.Message} Flash again, or with " +
                "--flasher avrdude.", e);
        }
        catch (IOException e)
        {
            throw new ChipSharpException($"The connection to the board on {port} broke off: {e.Message}", e);
        }
    }

    /// <summary>The signature against the chip's; through ArduinoISP, all 0 or all FF is a chip not reached.</summary>
    private static void Check(byte[] signature, AvrChip chip, string port, Protocol protocol, TargetDescription target)
    {
        if (signature.AsSpan().SequenceEqual(chip.Signature))
        {
            return;
        }

        if (protocol == Protocol.ArduinoIsp && (signature.All(b => b == 0) || signature.All(b => b == 0xFF)))
        {
            var pins = IspPins.Read(target);
            throw new ChipSharpException($"The programmer on {port} did not reach the chip (its signature reads " +
                $"{AvrChip.Show(signature)}): check the ISP wiring ({pins?.Uno ?? "the Uno's D10 to the chip's RESET, D11 to " +
                "MOSI, D12 to MISO, D13 to SCK, 5 V and GND"}), and that the chip has power.");
        }

        throw new ChipSharpException($"The chip on {port} has the signature {AvrChip.Show(signature)}, not the {chip.Part}'s " +
            $"({AvrChip.Show(chip.Signature)}): flash it with its own board's target (-t).");
    }

    private static string NoAnswer(Protocol protocol, AvrdudeSettings settings, TargetDescription target, string port) =>
        protocol switch
        {
            Protocol.Bootloader => $"The board on {port} did not answer as its bootloader should: check that it is the " +
                "target's board on that port (another board's bootloader may need another speed than " +
                string.Create(CultureInfo.InvariantCulture, $"{settings.Baud} baud: an older Nano's is -t nano-old-bootloader), ") +
                "close any serial monitor that has the port, and unplug the board and plug it in again.",
            Protocol.ArduinoIsp => $"Nothing answered on {port} as ArduinoISP should: check that the Uno runs the ArduinoISP " +
                "sketch (its heartbeat LED on D9 breathes), that it is the Uno's port, and that a 10 uF capacitor joins the " +
                "Uno's RESET and GND (minus to GND), so that opening the port does not reset it.",
            _ => $"The bootloader on {port} did not answer as Caterina should: it waits about 8 s after a reset, then runs " +
                "the program again. Flash again (it resets the board through the program's port), or double-tap RST to GND " +
                $"right before it, and close any serial monitor that has a port of the {target.Name}.",
        };

    private static string IspPortMissing(AvrdudeSettings settings, TargetDescription target) =>
        $"chipsharp flash -t {target.Name} writes the chip through an ISP programmer (an Arduino Uno running the " +
        string.Create(CultureInfo.InvariantCulture, $"ArduinoISP sketch, at {settings.Baud} baud), ") +
        "whose serial port it must be given: add --port with the Uno's port (COM5, or /dev/ttyACM0), as the Arduino IDE " +
        "shows it under Tools > Port. Through a USBASP instead: add --programmer usbasp, and no port.";
}
