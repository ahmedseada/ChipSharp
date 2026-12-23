using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.UsbAsp;

/// <summary>
/// An AVR chip reached through an ISP programmer and in programming mode, its signature checked: what chipsharp fuses
/// talks to (src/ChipSharp.Flasher.Avrdude/Fuses), through the USBASP (<see cref="UsbAspFlasher.OpenIsp"/>) or through
/// ArduinoISP. Disposing it lets go of the chip, which then runs.
/// </summary>
public interface IAvrIspSession : IDisposable
{
    /// <summary>The programmer, for messages: "the USBASP", "ArduinoISP on COM5".</summary>
    string Programmer { get; }

    /// <summary>The chip reached: "ATmega328P".</summary>
    string Chip { get; }

    /// <summary>
    /// Sends one AVR serial programming instruction (four bytes) and returns the byte the chip shifts back as the fourth
    /// goes out (a read's answer).
    /// </summary>
    byte Send(byte first, byte second, byte third, byte fourth);

    /// <summary>Waits <paramref name="milliseconds"/>: a fuse write's time before the chip takes the next instruction.</summary>
    void Wait(int milliseconds);
}

/// <summary>The USBASP's <see cref="IAvrIspSession"/>: the same steps as its flash up to the chip's signature, then instructions one by one.</summary>
internal sealed class UsbAspIspSession(UsbAspDevice device, IUsbLink link, AvrIspChip chip, string wiring,
    IProgress<FlashProgress>? progress, Action<int, CancellationToken> delay, CancellationToken cancellationToken) : IAvrIspSession
{
    private string _doing = "asking it what it is";
    private bool _connected;
    private bool _usable = true;
    private bool _slow = true;

    public string Programmer => "the USBASP";

    public string Chip => chip.Name;

    /// <summary>Checks it is a USBASP, slows its ISP clock, puts the chip into programming mode and checks its signature.</summary>
    public void Open() => Guard(() =>
    {
        var (manufacturer, product) = device.Names();
        if (manufacturer != UsbAspDevice.ManufacturerName || product != UsbAspDevice.ProductName)
        {
            throw new ChipSharpException($"The USB device {link.Device.Id} plugged in is not a USBASP: it says it is " +
                $"\"{product}\" by \"{manufacturer}\", where a USBASP says \"{UsbAspDevice.ProductName}\" by " +
                $"\"{UsbAspDevice.ManufacturerName}\". Plug the USBASP in and unplug the other device. Nothing was written.");
        }

        _doing = "choosing its ISP clock";
        _slow = device.Clock(UsbAspDevice.SlowClock);
        progress?.Report(new FlashProgress(_slow
            ? $"USBASP: found {link.Device}; ISP clock 93.75 kHz"
            : $"USBASP: found {link.Device}, whose firmware is older than version 1.3: its ISP clock stays at 375 kHz", 0.05));
        _doing = $"reaching the {chip.Name}";
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            device.Connect();
            _connected = true;
            delay(UsbAspFlasher.ConnectMilliseconds, cancellationToken);
            if (device.EnterProgramming())
            {
                break;
            }

            if (attempt == UsbAspFlasher.EnterTries)
            {
                throw new ChipSharpException($"The USBASP did not reach the {chip.Name}: it does not answer the instruction " +
                    $"that starts programming. Check the wiring: {wiring}. Check that the chip has 5 V, the grounds joined. " +
                    (_slow ? "" : "This USBASP cannot slow its ISP clock (firmware older than 1.3): put its slow-clock jumper " +
                        "on. ") +
                    "A chip whose fuses pick a crystal answers only with the crystal in place. Nothing was written.");
            }

            device.Disconnect();
            _connected = false;
            delay(UsbAspFlasher.ResetMilliseconds, cancellationToken);
        }

        var signature = new byte[3];
        for (var index = 0; index < 3; index++)
        {
            signature[index] = device.Send(AvrIsp.ReadSignature(index))[3];
        }

        if (!signature.AsSpan().SequenceEqual(chip.Signature))
        {
            var unreached = signature.All(b => b == 0xFF) || signature.All(b => b == 0);
            throw new ChipSharpException(unreached
                ? $"The USBASP reached no {chip.Name}: its signature reads {AvrIspChip.Show(signature)}, as a MISO line " +
                  $"not wired reads. Check the wiring, above all MISO: {wiring}. Nothing was written."
                : $"The chip on the USBASP is {(AvrIspChip.NameOf(signature) is { } name ? $"an {name}" : $"a chip with the signature {AvrIspChip.Show(signature)}")}, " +
                  $"not the {chip.Name}: use its own board's target (-t). Nothing was written.");
        }

        _doing = $"talking to the {chip.Name}";
    });

    public byte Send(byte first, byte second, byte third, byte fourth) =>
        Guard(() => device.Send([first, second, third, fourth])[3]);

    public void Wait(int milliseconds) => delay(milliseconds, cancellationToken);

    public void Dispose()
    {
        if (_connected && _usable)
        {
            try
            {
                device.Disconnect();
            }
            catch (UsbException)
            {
                // what failed before is what counts
            }
        }

        _connected = false;
        link.Dispose();
    }

    private void Guard(Action act) => Guard(() =>
    {
        act();
        return 0;
    });

    private T Guard<T>(Func<T> act)
    {
        try
        {
            return act();
        }
        catch (UsbException e)
        {
            _usable = e.Failure is not (UsbFailure.Disconnected or UsbFailure.Timeout);
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The USBASP failed while {_doing} ({e.Message}): unplug it and plug it in again, then run chipsharp fuses again, " +
                $"--read first to see what the chip holds."), e);
        }
        catch (UsbAspException e)
        {
            throw new ChipSharpException($"The USBASP answered what ChipSharp does not expect while {_doing}: {e.Message}. " +
                "Unplug it and plug it in again, then run chipsharp fuses again, --read first.", e);
        }
    }
}
