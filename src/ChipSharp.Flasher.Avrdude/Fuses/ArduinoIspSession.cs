using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude.Serial;
using ChipSharp.Flasher.Shared;
using ChipSharp.Flasher.UsbAsp;

namespace ChipSharp.Flasher.Avrdude.Fuses;

/// <summary>
/// ArduinoISP's <see cref="IAvrIspSession"/>: an Arduino Uno running Arduino's ArduinoISP sketch on a serial port, which
/// speaks STK500 version 1 and passes each four-byte instruction to the chip as STK_UNIVERSAL (the sketch's universal(),
/// which answers the byte the chip shifts back as the fourth goes out). The same steps as avr-serial's flash up to the
/// chip's signature: no reset of the Uno (its 10 uF capacitor), the chip described, programming mode entered.
/// </summary>
internal sealed class ArduinoIspSession : IAvrIspSession
{
    private readonly ISerialLink _link;
    private readonly Stk500Client _stk500;
    private readonly string _port;
    private readonly Action<int> _wait;
    private bool _programming;

    private ArduinoIspSession(ISerialLink link, string port, AvrChip chip, Action<int> wait)
    {
        _link = link;
        _stk500 = new Stk500Client(link);
        _port = port;
        Chip = chip.Part switch
        {
            "atmega328p" => "ATmega328P",
            "atmega32u4" => "ATmega32U4",
            "attiny85" => "ATtiny85",
            var part => part,
        };
        _wait = wait;
    }

    public string Programmer => $"ArduinoISP on {_port}";

    public string Chip { get; }

    /// <summary>Opens <paramref name="port"/> at the board's baud rate and reaches its chip, its signature checked.</summary>
    /// <exception cref="ChipSharpException">Nothing answered as ArduinoISP, or the chip not reached, or not the target's.</exception>
    public static ArduinoIspSession Open(TargetDescription target, string port, Action<int> wait)
    {
        var settings = AvrdudeSettings.Read(target);
        var chip = AvrChip.Named(settings.Part) ?? throw new ChipSharpException(
            $"chipsharp fuses -t {target.Name}: ArduinoISP is driven by ChipSharp's own STK500 client, which does not know " +
            $"the {settings.Part}. Nothing was written.");
        var link = SerialLink.Open(port, settings.Baud);
        var session = new ArduinoIspSession(link, port, chip, wait);
        try
        {
            session.Guard(() =>
            {
                session._stk500.Sync(10, TimeSpan.FromMilliseconds(300), resetBetween: false);
                session._stk500.Describe(chip);
                session._stk500.EnterProgramming();
                session._programming = true;
                var signature = session._stk500.Signature();
                if (signature.AsSpan().SequenceEqual(chip.Signature))
                {
                    return 0;
                }

                if (signature.All(b => b == 0) || signature.All(b => b == 0xFF))
                {
                    var pins = IspPins.Read(target);
                    throw new ChipSharpException($"The programmer on {port} did not reach the chip (its signature reads " +
                        $"{AvrChip.Show(signature)}): check the ISP wiring ({pins?.Uno ?? "the Uno's D10 to the chip's RESET, " +
                        "D11 to MOSI, D12 to MISO, D13 to SCK, 5 V and GND"}), and that the chip has power. A chip whose " +
                        "fuses pick a crystal answers only with the crystal in place. Nothing was written.");
                }

                throw new ChipSharpException($"The chip on {port} has the signature {AvrChip.Show(signature)}, not the " +
                    $"{chip.Part}'s ({AvrChip.Show(chip.Signature)}): use its own board's target (-t). Nothing was written.");
            }, "reaching the chip", settings.Baud);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public byte Send(byte first, byte second, byte third, byte fourth) =>
        Guard(() => _stk500.Universal(first, second, third, fourth), "talking to the chip", 0);

    public void Wait(int milliseconds) => _wait(milliseconds);

    public void Dispose()
    {
        if (_programming)
        {
            _programming = false;
            try
            {
                _stk500.LeaveProgramming();
            }
            catch (Exception e) when (e is AvrSerialException or IOException)
            {
                // what failed before is what counts
            }
        }

        _link.Dispose();
    }

    private T Guard<T>(Func<T> act, string doing, int baud)
    {
        try
        {
            return act();
        }
        catch (AvrSerialException e) when (e.NoAnswer)
        {
            throw new ChipSharpException($"Nothing answered on {_port} as ArduinoISP should" +
                (baud > 0 ? string.Create(CultureInfo.InvariantCulture, $" at {baud} baud") : "") +
                ": check that the Uno runs the ArduinoISP sketch (its heartbeat LED on D9 breathes), that it is the Uno's " +
                "port, and that a 10 uF capacitor joins the Uno's RESET and GND (minus to GND), so that opening the port " +
                $"does not reset it. Nothing was written. ({e.Message})", e);
        }
        catch (AvrSerialException e)
        {
            throw new ChipSharpException($"ArduinoISP on {_port} failed while {doing}: {e.Message} Run chipsharp fuses again, " +
                "--read first to see what the chip holds.", e);
        }
        catch (IOException e)
        {
            throw new ChipSharpException($"The connection to ArduinoISP on {_port} broke off while {doing}: {e.Message} Run " +
                "chipsharp fuses again, --read first to see what the chip holds.", e);
        }
    }
}
