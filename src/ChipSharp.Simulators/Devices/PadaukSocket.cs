using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>A --padauk: the chip in the socket (null: empty), the programmer's pins and supplies, and its file.</summary>
public sealed record PadaukSocketOption(
    PadaukChip? Chip,
    string Pa3,
    string Pa6,
    string? Pa4,
    PadaukSupply Vdd,
    PadaukSupply Vpp,
    string? Boost,
    double RcMilliseconds,
    PadaukSense? VddSense,
    PadaukSense? VppSense,
    string? File)
{
    /// <summary>
    /// Whether vpp-sense came before vdd-sense in the option. padauk-socket.mjs keeps the senses in the order their keys
    /// first came in; where both measure on one input, the later one is what the input reads.
    /// </summary>
    public bool VppSenseFirst { get; init; }
}

/// <summary>What drives a supply: a pin (a DAC's, or a PWM's through the RC filters) times a stage's gain, or fixed volts.</summary>
public sealed record PadaukSupply(string? Pin, double Gain, double? Volts);

/// <summary>
/// Where a programmer measures a supply: an analog input of the chip (<paramref name="Pin"/>), or an ADS1115's channel
/// (<see cref="Ads1115"/>, and <paramref name="Pin"/> its text as given: "0x48:A0"); the supply / the divider, less an
/// offset.
/// </summary>
public sealed record PadaukSense(string Pin, double Divider, double Offset)
{
    /// <summary>The ADS1115 the supply is measured on: its I2C address and its channel (0 to 3); null for an analog input of the chip.</summary>
    public (int Address, int Channel)? Ads1115 { get; init; }
}

/// <summary>
/// A supply measured on an ADS1115's channel: the device's I2C address, the channel, and what the channel reads now
/// (padauk-socket.mjs's <c>{ kind: 'analog-source' }</c> entries, which ads1115.mjs takes).
/// </summary>
public sealed record PadaukAnalogSource(int Address, int Channel, Func<double> Volts);

/// <summary>
/// A chip of tools/rp2040-sim/devices/padauk-chips.json, as a programmer meets it: its programming algorithm, its id, the
/// bits of an address and of a word, its words, the excluded words (from the first to before the second), the factory's
/// words, VDD and VPP for each operation (by name: "read", "write", "erase"), and the write's block; and, for a chip that
/// keeps its words scrambled (the PMS150G), how (<see cref="Scramble"/>).
/// </summary>
public sealed record PadaukChip(
    string Name,
    string Kind,
    int Id,
    int AddressBits,
    int DataBits,
    int Words,
    int ExcludedStart,
    int ExcludedEnd,
    IReadOnlyDictionary<int, int> FactoryWords,
    IReadOnlyDictionary<string, (double Vdd, double Vpp)> Volts,
    int BlockWords,
    int BlockGroups,
    int BlockPulses)
{
    /// <summary>How the chip keeps its words scrambled, or null (every chip but the PMS150G).</summary>
    public PadaukScrambling? Scramble { get; init; }
}

/// <summary>
/// How a Padauk chip keeps its words (padauk-chips.json's "scramble"; the PMS150G's, from free-pdk's development table):
/// in each run of <paramref name="Period"/> words from word 0, the first <paramref name="Length"/> have their bits moved;
/// <paramref name="ProgramBit"/>[n] is the program word's bit that the chip's bit n holds. The socket keeps the program's
/// words (what the chip runs) and moves them on the lines: a read sends the chip's word, a write's word is the chip's.
/// </summary>
public sealed record PadaukScrambling(int Length, int Period, IReadOnlyList<int> ProgramBit)
{
    /// <summary>The scrambling of a "bits" text: 16 hex digits, MSB first, digit p naming the program bit of the chip's bit (15 - p).</summary>
    public static PadaukScrambling Parse(int length, int period, string bits)
    {
        var programBit = new int[16];
        for (var p = 0; p < 16; p++)
        {
            programBit[15 - p] = 15 - Convert.ToInt32(bits.Substring(p, 1), 16);
        }

        return new PadaukScrambling(length, period, programBit);
    }

    /// <summary>The chip's word at <paramref name="address"/> for the program's <paramref name="word"/>.</summary>
    public int ToChip(int address, int word)
    {
        if (address % Period >= Length)
        {
            return word;
        }

        var chip = word & ~0xFFFF;
        for (var bit = 0; bit < 16; bit++)
        {
            chip |= ((word >> ProgramBit[bit]) & 1) << bit;
        }

        return chip;
    }

    /// <summary>The program's word at <paramref name="address"/> for the chip's <paramref name="word"/>.</summary>
    public int FromChip(int address, int word)
    {
        if (address % Period >= Length)
        {
            return word;
        }

        var program = word & ~0xFFFF;
        for (var bit = 0; bit < 16; bit++)
        {
            program |= ((word >> bit) & 1) << ProgramBit[bit];
        }

        return program;
    }
}

/// <summary>
/// A Padauk chip in a programmer's socket, in programming mode, on chipsim's pins: tools/rp2040-sim/devices/padauk-socket.mjs
/// in C#, with the same option, the same chips (padauk-chips.json, which this assembly carries) and the same lines, for
/// the ESP32 that runs PdkSharp's firmware (its DACs on GPIO25 and GPIO26 the supplies' controls):
/// <code>
/// --padauk &lt;chip&gt;,pa3=&lt;pin&gt;,pa6=&lt;pin&gt;[,pa4=&lt;pin&gt;],vdd=&lt;source&gt;,vpp=&lt;source&gt;[,boost=&lt;pin&gt;][,rc=&lt;ms&gt;]
///          [,vdd-sense=&lt;input&gt;/&lt;divider&gt;[-&lt;volts&gt;]][,vpp-sense=...][,file=&lt;file&gt;]
/// </code>
/// A source is <c>GPIO26x2</c> (a PWM pin's level through two RC stages of <c>rc</c> milliseconds, or on the ESP32 alone
/// the DAC's output of GPIO25 or GPIO26, times the stage's gain) or <c>5V</c>; a sense is an analog input
/// (<c>GPIO34/6-0.142</c>: a sixth of the supply, less the 0.142 V the ESP32's ADC1 reads low, which chipsim's ADC does
/// not) or an ADS1115's channel (<c>0x48:A0/6</c>, with <c>--i2c 0:0x48=ads1115</c>); padauk-socket.mjs says what the
/// chip does. As its attachPadaukRp2 puts the socket on the RP2 chips' pins: the socket drives PA6 at once, from inside
/// the edge that makes it answer; it reads an input pin by its level from outside (what drives it there, or its pull);
/// and it takes a watched pin's change only when the pin's level is not the one it last took (low at first).
/// Written from the protocol as easypdkprog 1.3's firmware runs it (fpdk.c), as facts: no code of it or of PdkSharp
/// (both GPL-3.0) is here.
/// </summary>
public sealed partial class PadaukSocket
{
    private const double PowerOnVolts = 1.5, PowerOffVolts = 1.4, ProgrammingVppVolts = 3.5;
    private const double Tolerance = 0.05, ToleranceVolts = 0.2;
    private const double ErasePulseNanoseconds = 1e6, PwmHighVolts = 3.3, DefaultRcMilliseconds = 0.47;
    private const int OverwritesShown = 8;

    /// <summary>The chips by lower-case name, from padauk-chips.json ('like' resolved).</summary>
    public static IReadOnlyDictionary<string, PadaukChip> Chips { get; } = LoadChips();

    private readonly SimulatedChip _chip;
    private readonly PadaukSocketOption _option;
    private readonly PadaukChip? _model;
    private readonly Kind? _kind;
    private readonly string _name;
    private readonly int _blank;
    private readonly int[] _memory = [];
    private readonly (GpioPort Port, int Bit) _pa3, _pa6;
    private readonly (GpioPort Port, int Bit)? _pa4, _boost, _vddPin, _vppPin;
    private readonly Dictionary<(GpioPort Port, int Bit), bool> _watched = []; // each watched pin's level, as last taken
    private readonly RcFilter _vddFilter, _vppFilter;
    private readonly double?[] _dac = [null, null];
    private readonly bool _dacs; // the chip is chipsim's ESP32, whose DACs are on GPIO25 and GPIO26
    private readonly DeviceAlarm _settle;
    private bool _settling;
    private bool _boostOn;
    private bool _clockHigh;
    private bool _powered;
    private Session? _session;

    private PadaukSocket(SimulatedChip chip, PadaukSocketOption option, Func<string, (GpioPort Port, int Bit)> pin)
    {
        _chip = chip;
        _option = option;
        _model = option.Chip;
        _kind = _model is null ? null : Kinds[_model.Kind];
        _name = _model?.Name ?? "empty";
        _pa3 = pin(option.Pa3);
        _pa6 = pin(option.Pa6);
        _pa4 = option.Pa4 is null ? null : pin(option.Pa4);
        _boost = option.Boost is null ? null : pin(option.Boost);
        _vddPin = option.Vdd.Pin is null ? null : pin(option.Vdd.Pin);
        _vppPin = option.Vpp.Pin is null ? null : pin(option.Vpp.Pin);
        _boostOn = _boost is null;
        // the pins whose changes the socket takes (padauk-socket.mjs's watched), each low until it takes a change
        foreach (var watched in new[] { _pa3, _pa4, _vddPin, _vppPin, _boost }.OfType<(GpioPort, int)>())
        {
            _watched[watched] = false;
        }

        // chipsim's ESP32 (EspXtensaChip with the ESP32's map, its EspDac): the one chip named so
        _dacs = chip.Name == "ESP32";
        var tau = option.RcMilliseconds * 1e6;
        _vddFilter = new RcFilter(option.Vdd.Pin is null ? 0 : tau);
        _vppFilter = new RcFilter(option.Vpp.Pin is null ? 0 : tau);
        // a signal's alarm (pin-waves.mjs): it does not keep a program that has finished running
        _settle = chip.CreateAlarm(SettleCheck);
        _settle.Signal = true;
        if (_model is not null)
        {
            _blank = (1 << _model.DataBits) - 1;
            _memory = option.File is { } file && System.IO.File.Exists(file)
                ? ReadWords(file, _model.Words, _blank)
                : [.. Enumerable.Repeat(_blank, _model.Words)];
            if (option.File is null || !System.IO.File.Exists(option.File))
            {
                foreach (var (word, value) in _model.FactoryWords)
                {
                    _memory[word] = value;
                }
            }
        }
    }

    /// <summary>
    /// The supplies measured on an ADS1115's channel, as attachPadaukRp2 returns them to go with the bus options.
    /// <see cref="Attach"/> has given them to the ADS1115s already on the chip's I2C buses; a chip that puts its devices on
    /// the buses after the socket gives them there (<see cref="Ads1115.Source"/>).
    /// </summary>
    public IReadOnlyList<PadaukAnalogSource> Sources { get; private set; } = [];

    /// <summary>
    /// Puts the socket on <paramref name="chip"/>'s pins (<paramref name="pin"/> finds each), its measurements on the
    /// chip's analog inputs or on the ADS1115s of its I2C buses; null without an option. A pin, or an analog input, the
    /// chip does not have is a <see cref="UsageException"/>; an ADS1115 that is not there measures nothing, as in
    /// padauk-socket.mjs.
    /// </summary>
    public static PadaukSocket? Attach(SimulatedChip chip, PadaukSocketOption? option, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(pin);
        if (option is null)
        {
            return null;
        }

        var socket = new PadaukSocket(chip, option, pin);
        var sources = new List<PadaukAnalogSource>();
        // in the option's order (padauk-socket.mjs's senses): where both measure on one input, the later one is read
        var senses = option.VppSenseFirst
            ? new[] { (option.VppSense, "vpp"), (option.VddSense, "vdd") }
            : new[] { (option.VddSense, "vdd"), (option.VppSense, "vpp") };
        foreach (var (sense, supply) in senses)
        {
            if (sense is null)
            {
                continue;
            }

            if (sense.Ads1115 is { } converter)
            {
                // padauk-socket.mjs's { kind: 'analog-source' } entry
                sources.Add(new PadaukAnalogSource(converter.Address, converter.Channel, () => socket.Sense(supply)));
                continue;
            }

            var inputs = chip.Analog ?? throw new UsageException($"the {chip.Name} has no analog inputs for --padauk's {supply}-sense.");
            if (!inputs.Pins.Contains(sense.Pin))
            {
                throw new UsageException($"the {chip.Name} has no analog input on {sense.Pin} for --padauk's {supply}-sense; " +
                    $"it has {string.Join(", ", inputs.Pins)}.");
            }

            inputs.Follow(sense.Pin, () => socket.Sense(supply));
        }

        // the ADS1115s at those addresses read them, on every bus (ads1115.mjs takes the entries that go with run.mjs's
        // bus options, whatever the bus); DeviceCatalog has put the devices there already
        socket.Sources = sources;
        foreach (var source in sources)
        {
            foreach (var bus in chip.I2cBuses)
            {
                if (bus.Devices.GetValueOrDefault(source.Address) is Ads1115 converter)
                {
                    converter.Source(source.Channel, source.Volts);
                }
            }
        }

        chip.PinLevelChanged += socket.PinLevelChanged;
        chip.AnalogOutputChanged += socket.AnalogOutputChanged;
        socket.CheckPower();
        return socket;
    }

    /// <summary>The run ends: a session still open says what it did; the memory goes to its file.</summary>
    public void Finish()
    {
        if (_session is not null)
        {
            Leave();
        }

        if (_model is not null && _option.File is { } file)
        {
            WriteWords(file, _memory);
        }
    }

    /// <summary>What a measurement input reads now: the supply / the divider, less the input's offset, never below 0.</summary>
    public double Sense(string supply)
    {
        var sense = supply == "vdd" ? _option.VddSense : _option.VppSense;
        return sense is null ? 0 : Math.Max(0, Supply(supply) / sense.Divider - sense.Offset);
    }

    // ---- the supplies ----

    private double Supply(string supply)
    {
        var source = supply == "vdd" ? _option.Vdd : _option.Vpp;
        if (source.Volts is { } fixedVolts)
        {
            return fixedVolts;
        }

        if (!_boostOn)
        {
            return 0;
        }

        var dac = DacChannel(source.Pin!);
        return (dac is { } channel ? _dac[channel] ?? 0 : (supply == "vdd" ? _vddFilter : _vppFilter).Output(_chip.Nanoseconds))
            * source.Gain;
    }

    // The ESP32's DAC channels: GPIO25 (0) and GPIO26 (1). On every other chip (the ESP32-S3 and the others have no DAC
    // there; padauk-socket.mjs's RP2 chips have none), and for another pin, a supply's pin is a PWM pin's level.
    private int? DacChannel(string pin) => !_dacs ? null : pin switch
    {
        "GPIO25" => 0,
        "GPIO26" => 1,
        _ => null,
    };

    private (double Vdd, double Vpp) Supplies() => (Supply("vdd"), Supply("vpp"));

    private void AnalogOutputChanged(string pin, double? volts)
    {
        if (DacChannel(pin) is { } channel && (pin == _option.Vdd.Pin || pin == _option.Vpp.Pin))
        {
            _dac[channel] = volts;
            CheckPower();
        }
    }

    private void SettleCheck()
    {
        _settling = false;
        CheckPower();
        var now = _chip.Nanoseconds;
        if (!_vddFilter.Settled(now) || !_vppFilter.Settled(now))
        {
            _settling = true;
            _settle.Schedule(_option.RcMilliseconds * 1e6);
        }
    }

    // VDD's comings and goings: programming mode, the chip's own program, or out.
    private void CheckPower()
    {
        var (vdd, vpp) = Supplies();
        if (!_powered && vdd >= PowerOnVolts)
        {
            _powered = true;
            if (_model is null)
            {
                Report($"VDD up with VPP {Volts(vpp)}: nothing in the socket");
            }
            else if (vpp >= ProgrammingVppVolts)
            {
                Report($"programming mode (VPP {Volts(vpp)} when VDD came up)");
                _session = new Session();
            }
            else
            {
                Report($"VDD up without VPP (VPP {Volts(vpp)}): runs its program (not modelled), no programming mode");
            }
        }
        else if (_powered && vdd < PowerOffVolts)
        {
            _powered = false;
            Leave();
        }
    }

    private void Report(string text) => _chip.Print($"socket {_name} {text}");

    // value.toFixed(2): JavaScript's rounding, an exact half up (.NET's "F2" takes it to the even digit)
    private static string Volts(double volts) => $"{JsText.Fixed(volts, 2)} V";

    private static string Hex(int value, int digits) => "0x" + value.ToString($"x{digits}", CultureInfo.InvariantCulture);

    // ---- the pins ----

    // A pin's level changed: a watched pin's level, as attachPadaukRp2's listener takes it (Level), goes to the socket
    // when it is not the one the socket last took, as that listener's does; other pins' changes are not the socket's.
    private void PinLevelChanged(GpioPort port, int bit, bool _)
    {
        var at = (port, bit);
        if (_watched.TryGetValue(at, out var before) && Level(at) is var high && high != before)
        {
            _watched[at] = high;
            PinChanged(at, high);
        }
    }

    private void PinChanged((GpioPort Port, int Bit) at, bool high)
    {
        var now = _chip.Nanoseconds;
        if (at == _boost || at == _vddPin || at == _vppPin)
        {
            if (at == _boost)
            {
                _boostOn = high;
            }

            if (at == _vddPin && DacChannel(_option.Vdd.Pin!) is null)
            {
                _vddFilter.Set(now, high ? PwmHighVolts : 0);
            }

            if (at == _vppPin && DacChannel(_option.Vpp.Pin!) is null)
            {
                _vppFilter.Set(now, high ? PwmHighVolts : 0);
            }

            CheckPower();
            if (!_settling && _option.RcMilliseconds > 0)
            {
                _settling = true;
                _settle.Schedule(_option.RcMilliseconds * 1e6);
            }
        }

        if (at == _pa3 && high != _clockHigh)
        {
            _clockHigh = high;
            CheckPower();
            if (_session is not null)
            {
                if (high)
                {
                    Rise(now);
                }
                else
                {
                    Fall(now);
                }
            }
        }
        else if (at == _pa4 && _session is { Phase: Phase.Trailer })
        {
            Pa4Changed(now, high);
        }
    }

    // ---- programming mode ----

    // The line the chip takes its bits from: PA6 on a flash chip, PA4 on an OTP chip.
    private int Input() => Level(_kind!.Flash ? _pa6 : _pa4!.Value) ? 1 : 0;

    // A pin's level as attachPadaukRp2's host takes it: high or low while the chip drives it, else (an input) its level
    // from outside, rp2040js's rawInputValue: what drives it there, or its pull. On a port with registers of its own that
    // is the port's level (an --input's, the socket's own drive, or the pull-up); on a port of the chip's own model
    // (IExternalPins), the level the model gives an input.
    private static bool Level((GpioPort Port, int Bit) pin)
    {
        var (port, bit) = pin;
        return port.State(bit) switch
        {
            PinState.High => true,
            PinState.Low => false,
            _ => (port.Levels & (1 << bit)) != 0,
        };
    }

    // The chip drives PA6 at once, from inside the edge that makes it answer, as padauk-socket.mjs's host.drive does
    // (rp2040js's setInputValue, called from the pin's listener).
    private void Out(int bit)
    {
        _session!.Driving = true;
        var (port, pin) = _pa6;
        port.DriveFromOutside(pin, bit != 0);
    }

    private void Release()
    {
        if (_session!.Driving)
        {
            _session.Driving = false;
            var (port, pin) = _pa6;
            port.DriveFromOutside(pin, false);
        }
    }

    private void Rise(double now)
    {
        var s = _session!;
        var model = _model!;
        s.Rise = now;
        s.Pa4Pulses = 0;
        switch (s.Phase)
        {
            case Phase.Key:
                s.Key = (s.Key << 1) | (uint)Input();
                if (++s.Count == 32)
                {
                    Key();
                }

                break;
            case Phase.Answer:
                Out((s.Value >> (_kind!.AnswerBits - 1 - s.Count)) & 1);
                if (++s.Count == _kind.AnswerBits)
                {
                    s.Phase = Phase.Answered;
                }

                break;
            case Phase.Answered:
                Release(); // the one more clock after the answer: the programmer drives PA6 again
                StartCommand();
                break;
            case Phase.Address:
                Release();
                s.Address = (s.Address << 1) | Input();
                if (++s.Count == model.AddressBits)
                {
                    s.Phase = Phase.Data;
                    s.Count = 0;
                    s.Value = Read(s.Address);
                }

                break;
            case Phase.Data:
                Out((s.Value >> (model.DataBits - 1 - s.Count)) & 1);
                if (++s.Count == model.DataBits)
                {
                    s.Phase = _kind!.Flash ? Phase.DataEnd : Phase.Address;
                    s.Count = 0;
                    s.Address = 0;
                }

                break;
            case Phase.DataEnd:
                Release();
                s.Phase = Phase.Address;
                break;
            case Phase.Frame:
                FrameBit();
                break;
            case Phase.Pulses:
                FlashPulse();
                break;
            case Phase.Trailer:
                Release();
                break;
        }
    }

    private void Fall(double now)
    {
        var s = _session!;
        var high = now - s.Rise;
        if (s.Phase == Phase.Pulses && s.LongPulse)
        {
            s.PulseWidths.Add(high);
        }
        else if (s.Phase == Phase.Erase && high >= ErasePulseNanoseconds)
        {
            ErasePulse(high);
        }
        else if (s.Phase == Phase.Trailer)
        {
            OtpGroupEnd();
        }
    }

    // The 32 bits of the key are in.
    private void Key()
    {
        var s = _session!;
        var (vdd, vpp) = Supplies();
        var at = $"at VDD {Volts(vdd)}, VPP {Volts(vpp)}";
        if ((s.Key & 0xFFFFFFF0) != _kind!.Preamble)
        {
            if (s.Key != 0)
            {
                Report($"key {Hex((int)s.Key, 8)} {at}: not its own, ignored until VDD goes");
            }

            s.Phase = Phase.Ignore;
            return;
        }

        var code = (int)(s.Key & 0xF);
        s.Command = _kind.Commands.GetValueOrDefault(code);
        var what = s.Command is null ? $"command {Hex(code, 1)}" : $"{s.Command} command";
        if (_kind.Flash)
        {
            s.Value = _model!.Id; // the answer: the id in the low 12 of the 16 or 17 bits
            s.Phase = Phase.Answer;
            s.Count = 0;
            Report($"{what} {at}; answered {Hex(s.Value, 4)}");
        }
        else
        {
            Report($"{what} {at}");
            StartCommand();
        }
    }

    private void StartCommand()
    {
        var s = _session!;
        s.Count = 0;
        s.Address = 0;
        s.Frame.Clear();
        s.Phase = s.Command switch
        {
            "read" => Phase.Address,
            "write" => Phase.Frame,
            "erase" => Phase.Erase,
            _ => Phase.Ignore,
        };
    }

    private int Read(int address)
    {
        var s = _session!;
        if (s.Reads == 0)
        {
            s.ReadVolts = Supplies();
        }

        s.Reads++;
        s.ReadLow = Math.Min(s.ReadLow, address);
        s.ReadHigh = Math.Max(s.ReadHigh, address);
        if (address >= _model!.Words)
        {
            if (!s.PastEnd)
            {
                Report($"read of {Hex(address, 3)}, past its {_model.Words} words: a blank word");
                s.PastEnd = true;
            }

            return _blank;
        }

        // a chip that scrambles its words sends them as it keeps them
        return _model.Scramble?.ToChip(address, _memory[address]) ?? _memory[address];
    }

    // A bit of a write's frame: a block of words and its address (FLASH_2: the address first). An OTP chip puts its id
    // on PA6 while the address comes in.
    private void FrameBit()
    {
        var s = _session!;
        var model = _model!;
        var wordBits = model.BlockWords * model.DataBits;
        var addressStart = _kind!.AddressFirst ? 0 : wordBits;
        if (!_kind.Flash)
        {
            var index = s.Count - addressStart;
            if (index is >= 0 and < 12)
            {
                Out((model.Id >> (11 - index)) & 1);
            }
        }

        s.Frame.Add(Input());
        if (++s.Count == wordBits + model.AddressBits)
        {
            int Field(int from, int bits)
            {
                var value = 0;
                for (var i = from; i < from + bits; i++)
                {
                    value = (value << 1) | s.Frame[i];
                }

                return value;
            }

            var wordsStart = _kind.AddressFirst ? model.AddressBits : 0;
            s.Address = Field(addressStart, model.AddressBits);
            s.Words = [.. Enumerable.Range(0, model.BlockWords).Select(i => Field(wordsStart + i * model.DataBits, model.DataBits))];
            s.Frame.Clear();
            s.Count = 0;
            s.Edges = 0;
            s.Groups = 0;
            s.PulseVolts = null;
            s.Phase = _kind.Flash ? Phase.Pulses : Phase.Trailer;
        }
    }

    // A flash chip's clock after a frame: FLASH_1, each group <pulses> clocks then one more; FLASH_2, one, <pulses>, then
    // 4. The block is written with the last.
    private void FlashPulse()
    {
        var s = _session!;
        var model = _model!;
        var perGroup = _kind!.LeadClocks + model.BlockPulses + _kind.TrailClocks;
        var inGroup = s.Edges % perGroup;
        s.LongPulse = inGroup >= _kind.LeadClocks && inGroup < _kind.LeadClocks + model.BlockPulses;
        if (s.LongPulse && s.PulseVolts is null)
        {
            s.PulseVolts = Supplies();
        }

        if (++s.Edges == model.BlockGroups * perGroup)
        {
            WriteBlock(s.PulseVolts ?? Supplies());
            s.Phase = Phase.Frame;
        }
    }

    private void Pa4Changed(double now, bool high)
    {
        var s = _session!;
        if (high && _clockHigh)
        {
            if (s.Pa4Pulses == 0 && s.Groups == 0)
            {
                s.PulseVolts = Supplies();
            }

            s.Pa4Pulses++;
            s.Pa4Rise = now;
        }
        else if (!high && s.Pa4Rise > 0)
        {
            s.PulseWidths.Add(now - s.Pa4Rise);
            s.Pa4Rise = 0;
        }
    }

    // PA3 falls after a frame on an OTP chip: a high with PA4's pulses is a group (the block written with the first); one
    // without, after the groups, ends the block.
    private void OtpGroupEnd()
    {
        var s = _session!;
        if (s.Pa4Pulses > 0)
        {
            if (s.Groups == 0)
            {
                WriteBlock(s.PulseVolts ?? Supplies());
            }

            s.Groups++;
        }
        else if (s.Groups >= Math.Max(_model!.BlockGroups, 1))
        {
            s.Phase = Phase.Frame;
            s.Count = 0;
        }
    }

    // Each voltage near the chip's for the operation: within 5 % or 0.2 V.
    private static bool Near(double actual, double wanted) => Math.Abs(actual - wanted) <= Math.Max(Tolerance * wanted, ToleranceVolts);

    private void WriteBlock((double Vdd, double Vpp) at)
    {
        var s = _session!;
        var model = _model!;
        var range = $"{Hex(s.Address, 3)} to {Hex(s.Address + s.Words.Count - 1, 3)}";
        if (!model.Volts.TryGetValue("write", out var wanted))
        {
            Report($"write of {range}, which easypdkprog 1.3 does not have for this chip: not modelled, nothing written");
            return;
        }

        if (!Near(at.Vdd, wanted.Vdd) || !Near(at.Vpp, wanted.Vpp))
        {
            Report($"write of {range} at VDD {Volts(at.Vdd)}, VPP {Volts(at.Vpp)}, not its {Volts(wanted.Vdd)} and " +
                $"{Volts(wanted.Vpp)}: not written");
            return;
        }

        s.WriteVolts ??= at;
        s.Blocks++;
        for (var i = 0; i < s.Words.Count; i++)
        {
            var where = s.Address + i;
            var word = s.Words[i];
            if (where >= model.Words || word == _blank)
            {
                continue;
            }

            // the word as the chip keeps it, scrambled on a chip that scrambles (a blank word stays blank): the program's here
            word = model.Scramble?.FromChip(where, word) ?? word;

            s.WrittenWords++;
            s.WriteLow = Math.Min(s.WriteLow, where);
            s.WriteHigh = Math.Max(s.WriteHigh, where);
            var old = _memory[where];
            var now = old & word;
            if (old != _blank && word != old && ++s.Overwrites <= OverwritesShown)
            {
                Report($"word {Hex(where, 3)} written again: {Hex(word, 4)} over {Hex(old, 4)}; " +
                    $"{(_kind!.Flash ? "a flash bit only goes from 1 to 0 until an erase" : "an OTP bit only goes from 1 to 0, once")}; " +
                    $"it holds {Hex(now, 4)}");
            }

            _memory[where] = now;
        }
    }

    private void ErasePulse(double high)
    {
        var s = _session!;
        var at = Supplies();
        var wanted = _model!.Volts["erase"];
        if (!Near(at.Vdd, wanted.Vdd) || !Near(at.Vpp, wanted.Vpp))
        {
            if (!s.EraseRefused)
            {
                Report($"erase pulse at VDD {Volts(at.Vdd)}, VPP {Volts(at.Vpp)}, not its {Volts(wanted.Vdd)} and " +
                    $"{Volts(wanted.Vpp)}: not erased");
                s.EraseRefused = true;
            }

            return;
        }

        s.ErasePulses++;
        s.EraseNanoseconds += high;
        s.EraseVolts ??= at;
    }

    // VDD has gone: what the session did, and the erase carried out.
    private void Leave()
    {
        var s = _session;
        _session = null;
        if (s is null)
        {
            return;
        }

        if (s.Driving)
        {
            var (port, pin) = _pa6;
            port.DriveFromOutside(pin, false);
        }

        var model = _model!;
        if (s.Reads > 0)
        {
            Report($"read {s.Reads} word{(s.Reads == 1 ? "" : "s")}, {Hex(s.ReadLow, 3)} to {Hex(s.ReadHigh, 3)}, " +
                $"at VDD {Volts(s.ReadVolts.Vdd)}, VPP {Volts(s.ReadVolts.Vpp)}");
        }

        if (s.Blocks > 0)
        {
            var span = s.PulseWidths.Count == 0 ? ""
                : $"; pulses {JsText.Fixed(s.PulseWidths.Min() / 1000, 1)} to {JsText.Fixed(s.PulseWidths.Max() / 1000, 1)} us";
            var range = s.WrittenWords == 0 ? "no word but blank ones"
                : $"{s.WrittenWords} word{(s.WrittenWords == 1 ? "" : "s")} from {Hex(s.WriteLow, 3)} to {Hex(s.WriteHigh, 3)}";
            Report($"wrote {s.Blocks} block{(s.Blocks == 1 ? "" : "s")}, {range}, at VDD {Volts(s.WriteVolts!.Value.Vdd)}, " +
                $"VPP {Volts(s.WriteVolts.Value.Vpp)}{span}" +
                (s.Overwrites > OverwritesShown ? $"; {s.Overwrites} words over ones not blank" : ""));
        }

        if (s.ErasePulses > 0)
        {
            for (var word = 0; word < model.Words; word++)
            {
                if (word < model.ExcludedStart || word >= model.ExcludedEnd)
                {
                    _memory[word] = _blank;
                }
            }

            Report($"erased: {s.ErasePulses} pulse{(s.ErasePulses == 1 ? "" : "s")} of " +
                $"{JsText.Fixed(s.EraseNanoseconds / s.ErasePulses / 1e6, 1)} ms " +
                $"at VDD {Volts(s.EraseVolts!.Value.Vdd)}, VPP {Volts(s.EraseVolts.Value.Vpp)}");
        }
    }

    // ---- the option ----

    /// <summary>The socket a --padauk value describes, e.g. "pfs154,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static PadaukSocketOption Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var parts = value.Split(',');
        var name = parts[0].ToLowerInvariant();
        UsageException Error(string why) => new($"--padauk {why}, e.g. pfs154,pa3=GPIO18,pa6=GPIO19,pa4=GPIO21,vdd=GPIO26x2," +
            $"vpp=GPIO25x3.941,boost=GPIO27,vdd-sense=GPIO34/6-0.142,vpp-sense=GPIO35/6-0.142 (the chips: " +
            $"{string.Join(", ", Chips.Keys.Append("empty"))}), not '{value}'.");
        if (name != "empty" && !Chips.ContainsKey(name))
        {
            throw Error("takes a chip first");
        }

        string? pa3 = null, pa6 = null, pa4 = null, boost = null, file = null;
        PadaukSupply? vdd = null, vpp = null;
        PadaukSense? vddSense = null, vppSense = null;
        bool? vppSenseFirst = null;
        var rc = DefaultRcMilliseconds;
        foreach (var part in parts.Skip(1))
        {
            var match = KeyPattern().Match(part);
            if (!match.Success)
            {
                throw Error($"takes key=value after the chip ('{part}')");
            }

            var (key, text) = (match.Groups[1].Value, match.Groups[2].Value);
            switch (key)
            {
                case "pa3" or "pa6" or "pa4" or "boost":
                    if (!PinPattern().IsMatch(text))
                    {
                        throw Error($"has no pin '{text}' for {key}");
                    }

                    var upper = text.ToUpperInvariant();
                    _ = key switch { "pa3" => pa3 = upper, "pa6" => pa6 = upper, "pa4" => pa4 = upper, _ => boost = upper };
                    break;
                case "vdd" or "vpp":
                    var fixedVolts = FixedPattern().Match(text);
                    var driven = DrivenPattern().Match(text);
                    var supply = fixedVolts.Success ? new PadaukSupply(null, 1, Number(fixedVolts.Groups[1].Value))
                        : driven.Success && PinPattern().IsMatch(driven.Groups[1].Value) ? new PadaukSupply(driven.Groups[1].Value.ToUpperInvariant(), Number(driven.Groups[2].Value), null)
                        : throw Error($"takes {key}=<pin>x<gain> or {key}=<volts>V ('{text}')");
                    _ = key == "vdd" ? vdd = supply : vpp = supply;
                    break;
                case "rc":
                    rc = JsNumber(text);
                    if (!(rc >= 0 && rc <= 100))
                    {
                        throw Error($"takes rc=<milliseconds> from 0 to 100 ('{text}')");
                    }

                    break;
                case "vdd-sense" or "vpp-sense":
                    // an ADS1115's channel (0x48:A0) or an analog input of the chip
                    var sense = SensePattern().Match(text);
                    var input = sense.Success ? sense.Groups[1].Value : "";
                    var device = DevicePattern().Match(input);
                    if (!sense.Success || (!device.Success && !PinPattern().IsMatch(input)) || !(Number(sense.Groups[2].Value) > 0))
                    {
                        throw Error($"takes {key}=<analog input, e.g. GPIO34>/<divider>[-<volts>] ('{text}')");
                    }

                    var measured = new PadaukSense(device.Success ? input : input.ToUpperInvariant(), Number(sense.Groups[2].Value),
                        sense.Groups[3].Success ? Number(sense.Groups[3].Value) : 0)
                    {
                        Ads1115 = device.Success ? (Address(device.Groups[1].Value), device.Groups[2].Value[0] - '0') : null,
                    };
                    _ = key == "vdd-sense" ? vddSense = measured : vppSense = measured;
                    vppSenseFirst ??= key == "vpp-sense"; // a key given again keeps its first place, as an object's does
                    break;
                case "file":
                    file = text;
                    break;
                default:
                    throw Error($"has no key '{key}'");
            }
        }

        if (pa3 is null || pa6 is null || vdd is null || vpp is null)
        {
            throw Error("needs pa3, pa6, vdd and vpp");
        }

        var chip = name == "empty" ? null : Chips[name];
        if (chip is not null && !Kinds[chip.Kind].Flash && pa4 is null)
        {
            throw Error($"needs pa4 for an OTP chip ({chip.Name})");
        }

        return new PadaukSocketOption(chip, pa3, pa6, pa4, vdd, vpp, boost, rc, vddSense, vppSense, file)
        {
            VppSenseFirst = vppSenseFirst == true,
        };
    }

    private static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    // Number(text), as padauk-socket.mjs reads rc: JavaScript's white space trimmed off, nothing left 0, a decimal number
    // (a sign, Infinity, digits with or without a point, an exponent) or 0x, 0o or 0b digits; anything else NaN.
    private static double JsNumber(string text)
    {
        var trimmed = JsTrim(text);
        if (trimmed.Length == 0)
        {
            return 0;
        }

        var radix = trimmed.Length > 2 && trimmed[0] == '0'
            ? char.ToLowerInvariant(trimmed[1]) switch { 'x' => 16, 'o' => 8, 'b' => 2, _ => 0 }
            : 0;
        if (radix != 0)
        {
            var value = 0.0;
            foreach (var c in trimmed.AsSpan(2))
            {
                var digit = char.IsAsciiHexDigit(c) ? Convert.ToInt32(c.ToString(), 16) : radix;
                if (digit >= radix)
                {
                    return double.NaN;
                }

                value = (value * radix) + digit; // exact up to 2^53, past any rc taken
            }

            return value;
        }

        if (!JsDecimalPattern().IsMatch(trimmed))
        {
            return double.NaN;
        }

        return trimmed.TrimStart('+', '-') == "Infinity"
            ? trimmed[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity
            : double.Parse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    // An ADS1115's address as Number(text) gives it (0x48 or 72); one too big for an int is too big for any bus.
    private static int Address(string text)
    {
        var hex = text.StartsWith("0x", StringComparison.Ordinal);
        var value = 0.0;
        foreach (var digit in hex ? text[2..] : text)
        {
            value = (value * (hex ? 16 : 10)) + Convert.ToInt32(digit.ToString(), 16);
        }

        return value > int.MaxValue ? int.MaxValue : (int)value;
    }

    // the regexes are padauk-socket.mjs's: ASCII digits ([0-9], JavaScript's \d; .NET's \d takes every script's digits,
    // which double.Parse refuses), JavaScript's '.' (no line terminator), its case
    [GeneratedRegex(@"^([a-z0-9-]+)=([^\n\r\u2028\u2029]+)\z")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^(?:P[A-Fa-f][0-7]|GPIO[0-9]{1,2})\z", RegexOptions.IgnoreCase)]
    private static partial Regex PinPattern();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)V\z")]
    private static partial Regex FixedPattern();

    // <pin>x<gain>, the x lower-case; the pin then a pin's name (PinPattern)
    [GeneratedRegex(@"^(.+)x([0-9]+(?:\.[0-9]+)?)\z")]
    private static partial Regex DrivenPattern();

    [GeneratedRegex(@"^(.+)/([0-9]+(?:\.[0-9]+)?)(?:-([0-9]+(?:\.[0-9]+)?))?\z")]
    private static partial Regex SensePattern();

    // a decimal number as JavaScript's Number takes one (StrDecimalLiteral)
    [GeneratedRegex(@"^[+-]?(?:Infinity|(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)\z")]
    private static partial Regex JsDecimalPattern();

    // an Intel HEX record, as padauk-socket.mjs's intelHex takes one
    [GeneratedRegex(@"^:([0-9a-fA-F]{2})([0-9a-fA-F]{4})([0-9a-fA-F]{2})([0-9a-fA-F]*)\z")]
    private static partial Regex HexRecordPattern();

    // padauk-socket.mjs's ADS1115 channel: its address, in hex or decimal, and A0 to A3
    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A([0-3])\z")]
    private static partial Regex DevicePattern();

    // ---- the chips and their kinds ----

    /// <summary>A kind, by fpdk.c: the key's preamble, the flash chips' answer, the commands, how a block's pulses go.</summary>
    private sealed record Kind(bool Flash, uint Preamble, int AnswerBits, IReadOnlyDictionary<int, string> Commands,
        bool AddressFirst = false, int LeadClocks = 0, int TrailClocks = 0);

    private static readonly IReadOnlyDictionary<string, Kind> Kinds = new Dictionary<string, Kind>
    {
        ["FLASH_1"] = new(true, 0xA5A5A5A0, 16, new Dictionary<int, string> { [6] = "read", [7] = "write", [3] = "erase" },
            AddressFirst: false, LeadClocks: 0, TrailClocks: 1),
        ["FLASH_2"] = new(true, 0xA5A5A5A0, 17, new Dictionary<int, string> { [12] = "read", [7] = "write", [5] = "erase" },
            AddressFirst: true, LeadClocks: 1, TrailClocks: 4),
        ["OTP1_2"] = new(false, 0xA5A5A5A0, 0, new Dictionary<int, string> { [6] = "read", [7] = "write" }),
        ["OTP2_1"] = new(false, 0x5A5A5A50, 0, new Dictionary<int, string> { [6] = "read", [7] = "write" }),
        ["OTP2_2"] = new(false, 0x5A5A5A50, 0, new Dictionary<int, string> { [6] = "read", [7] = "write" }),
    };

    private static Dictionary<string, PadaukChip> LoadChips()
    {
        using var stream = typeof(PadaukSocket).Assembly.GetManifestResourceStream("padauk-chips.json")
            ?? throw new InvalidOperationException("padauk-chips.json is not in chipsim's assembly.");
        using var document = JsonDocument.Parse(stream);
        var entries = document.RootElement.GetProperty("chips").EnumerateArray().ToList();
        var chips = new Dictionary<string, PadaukChip>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var name = entry.GetProperty("name").GetString()!;
            var facts = entry.TryGetProperty("like", out var like)
                ? entries.First(other => other.GetProperty("name").GetString() == like.GetString())
                : entry;
            var excluded = facts.GetProperty("excluded").EnumerateArray().Select(word => Hex(word.GetString()!)).ToArray();
            var block = facts.GetProperty("block");
            chips[name.ToLowerInvariant()] = new PadaukChip(
                name,
                facts.GetProperty("kind").GetString()!,
                Hex(facts.GetProperty("id").GetString()!),
                facts.GetProperty("addressBits").GetInt32(),
                facts.GetProperty("dataBits").GetInt32(),
                facts.GetProperty("words").GetInt32(),
                excluded[0],
                excluded[1],
                facts.TryGetProperty("factoryWords", out var factory)
                    ? factory.EnumerateObject().ToDictionary(word => Hex(word.Name), word => Hex(word.Value.GetString()!))
                    : new Dictionary<int, int>(),
                facts.GetProperty("volts").EnumerateObject().ToDictionary(operation => operation.Name,
                    operation => (operation.Value[0].GetDouble(), operation.Value[1].GetDouble())),
                block.GetProperty("words").GetInt32(),
                block.GetProperty("groups").GetInt32(),
                block.GetProperty("pulses").GetInt32())
            {
                Scramble = facts.TryGetProperty("scramble", out var scramble)
                    ? PadaukScrambling.Parse(scramble.GetProperty("length").GetInt32(), scramble.GetProperty("period").GetInt32(),
                        scramble.GetProperty("bits").GetString()!)
                    : null,
            };
        }

        return chips;

        static int Hex(string text) => int.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    // ---- the chip's program memory in a file: 2 bytes a word, low byte first, or Intel HEX (.hex, .ihx) ----

    private static int[] ReadWords(string file, int words, int blank)
    {
        var memory = Enumerable.Repeat(blank, words).ToArray();
        if (IsIntelHex(file))
        {
            var (given, length) = IntelHex(System.Text.Encoding.Latin1.GetString(System.IO.File.ReadAllBytes(file)), words * 2);
            for (var word = 0; word < words && 2 * word + 1 < length; word++)
            {
                memory[word] = ((given[2 * word] ?? 0xFF) | ((given[2 * word + 1] ?? 0xFF) << 8)) & blank;
            }

            return memory;
        }

        var bytes = System.IO.File.ReadAllBytes(file);
        for (var word = 0; word < words && 2 * word + 1 < bytes.Length; word++)
        {
            memory[word] = (bytes[2 * word] | (bytes[2 * word + 1] << 8)) & blank;
        }

        return memory;
    }

    // padauk-socket.mjs's intelHex: each line that is a record once trimmed (':', its count, address, type and data in
    // hex) is taken, any other left alone, with no checksum or end record looked at; a record's data is cut to its count
    // (and to whole bytes, as Buffer.from does); records 00 (data, at the base plus its address) and 04 (the base's upper
    // 16 bits, JavaScript's 32-bit shift) count, the others not. It gives the bytes below 'keep' the file gives (null for
    // one it does not, which is blank) and the JavaScript array's length: one past the highest address given.
    private static (byte?[] Bytes, long Length) IntelHex(string text, int keep)
    {
        var bytes = new byte?[keep];
        var length = 0L;
        var baseAddress = 0L;
        foreach (var line in text.Split('\n'))
        {
            var record = HexRecordPattern().Match(JsTrim(line));
            if (!record.Success)
            {
                continue;
            }

            var type = Convert.ToInt32(record.Groups[3].Value, 16);
            var digits = record.Groups[4].Value;
            var data = Convert.FromHexString(digits.AsSpan(0, digits.Length & ~1));
            data = data[..Math.Min(data.Length, Convert.ToInt32(record.Groups[1].Value, 16))];
            if (type == 0)
            {
                var at = baseAddress + Convert.ToInt32(record.Groups[2].Value, 16);
                for (var i = 0; i < data.Length; i++)
                {
                    // an array index of JavaScript's, from 0 to 2^32 - 2 (another address is no index)
                    if (at + i is >= 0 and < uint.MaxValue)
                    {
                        length = Math.Max(length, at + i + 1);
                        if (at + i < keep)
                        {
                            bytes[at + i] = data[i];
                        }
                    }
                }
            }
            else if (type == 4)
            {
                baseAddress = (((data.Length > 0 ? data[0] : 0) << 8) | (data.Length > 1 ? data[1] : 0)) << 16;
            }
        }

        return (bytes, length);
    }

    // String.prototype.trim: JavaScript's white space and line terminators off both ends
    private static string JsTrim(string text)
    {
        static bool Space(char c) => c is '\t' or '\n' or '\v' or '\f' or '\r' or '\uFEFF' or '\u2028' or '\u2029'
            || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;

        var start = 0;
        var end = text.Length;
        while (start < end && Space(text[start]))
        {
            start++;
        }

        while (end > start && Space(text[end - 1]))
        {
            end--;
        }

        return text[start..end];
    }

    private static bool IsIntelHex(string file) =>
        file.EndsWith(".hex", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".ihx", StringComparison.OrdinalIgnoreCase);

    private static void WriteWords(string file, int[] memory)
    {
        var bytes = new byte[memory.Length * 2];
        for (var i = 0; i < memory.Length; i++)
        {
            bytes[2 * i] = (byte)memory[i];
            bytes[2 * i + 1] = (byte)(memory[i] >> 8);
        }

        if (!IsIntelHex(file))
        {
            System.IO.File.WriteAllBytes(file, bytes);
            return;
        }

        var lines = new List<string>();
        for (var at = 0; at < bytes.Length; at += 16)
        {
            var count = Math.Min(16, bytes.Length - at);
            byte[] record = [(byte)count, (byte)(at >> 8), (byte)at, 0, .. bytes.AsSpan(at, count)];
            var sum = (byte)(0x100 - (record.Sum(b => b) & 0xFF));
            lines.Add(":" + Convert.ToHexString([.. record, sum]));
        }

        lines.Add(":00000001FF");
        System.IO.File.WriteAllText(file, string.Join('\n', lines) + "\n");
    }

    // ---- a session in programming mode, from VDD's coming up to its going ----

    private enum Phase
    {
        Key, Answer, Answered, Address, Data, DataEnd, Frame, Pulses, Trailer, Erase, Ignore,
    }

    private sealed class Session
    {
        public Phase Phase { get; set; }

        public int Count { get; set; }

        public uint Key { get; set; }

        public string? Command { get; set; }

        public int Value { get; set; }

        public int Address { get; set; }

        public IReadOnlyList<int> Words { get; set; } = [];

        public List<int> Frame { get; } = [];

        public double Rise { get; set; }

        public bool Driving { get; set; }

        public bool LongPulse { get; set; }

        public int Edges { get; set; }

        public int Groups { get; set; }

        public int Pa4Pulses { get; set; }

        public double Pa4Rise { get; set; }

        public (double Vdd, double Vpp)? PulseVolts { get; set; }

        public bool PastEnd { get; set; }

        public int Reads { get; set; }

        public int ReadLow { get; set; } = int.MaxValue;

        public int ReadHigh { get; set; } = int.MinValue;

        public (double Vdd, double Vpp) ReadVolts { get; set; }

        public int Blocks { get; set; }

        public int WrittenWords { get; set; }

        public int WriteLow { get; set; } = int.MaxValue;

        public int WriteHigh { get; set; } = int.MinValue;

        public (double Vdd, double Vpp)? WriteVolts { get; set; }

        public List<double> PulseWidths { get; } = [];

        public int Overwrites { get; set; }

        public int ErasePulses { get; set; }

        public double EraseNanoseconds { get; set; }

        public (double Vdd, double Vpp)? EraseVolts { get; set; }

        public bool EraseRefused { get; set; }
    }

    // Two equal RC stages in a row, fed a level that changes at instants, worked out exactly between them (padauk-socket.mjs's).
    private sealed class RcFilter(double tauNanoseconds)
    {
        private double _input, _first, _second, _at;

        public void Set(double now, double level)
        {
            Advance(now);
            _input = level;
            if (tauNanoseconds == 0)
            {
                _first = _second = level;
            }
        }

        public double Output(double now)
        {
            Advance(now);
            return _second;
        }

        public bool Settled(double now)
        {
            Advance(now);
            return Math.Abs(_first - _input) < 1e-4 && Math.Abs(_second - _input) < 1e-4;
        }

        private void Advance(double now)
        {
            var dt = now - _at;
            if (dt <= 0)
            {
                return;
            }

            _at = now;
            if (tauNanoseconds == 0)
            {
                _first = _second = _input;
                return;
            }

            var decay = Math.Exp(-dt / tauNanoseconds);
            var a = _first - _input;
            var b = _second - _input;
            _first = _input + a * decay;
            _second = _input + (b + a * dt / tauNanoseconds) * decay;
        }
    }
}
