using System.Globalization;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A DFPlayer Mini on a UART (--serial 1=dfplayer), as Flyron's "FN-M16P Embedded MP3 Audio Module Datasheet" V1.0
/// describes it, as tools/rp2040-sim/devices/dfplayer.mjs models it:
/// <list type="bullet">
/// <item>every message is ten bytes: 7E, FF, 06, a command, whether an answer is wanted, a 16-bit parameter (high byte
/// first), a 16-bit checksum that makes FF to the parameter add up to 0, EF (3.1, 3.2)</item>
/// <item>it answers 41 to a command that asked for an answer (3.5.3), 40 with a number when something is wrong (3.5.4),
/// and a question with the same number and the value (3.7)</item>
/// <item>after power-up it reads its card, then says what it can play from (3F, 3.5.1); commands before that are ignored
/// (it says 40 1: busy) and disturb it: here each one starts the reading over</item>
/// <item>a track's end is 3D and its number (3.5.2)</item>
/// </list>
/// What the datasheet leaves open is a choice made there: it answers 15 ms after a message; a file that is not there is
/// 41 first, then 40 6 (or 40 5 above the last of the top folder) 40 ms later. Its card has five tracks of 300 ms in its
/// top folder, the same five in the folder MP3, three in 01 and none in the others; two folders in all.
/// <code>
/// --serial 1=dfplayer          on for long: it says nothing until it is asked
/// --serial 1=dfplayer@boot     its power comes with the board's: ready 900 ms later
/// --serial 1=dfplayer@nocard   without a card
/// --serial 1=dfplayer@silent   a board whose chip never answers
/// </code>
/// It prints each message it takes and what it plays ("DFPlayer ready, sources 2", "DFPlayer command 6, 15 (answer
/// wanted)", "DFPlayer plays track 1 (folder MP3) at volume 30", "DFPlayer track 1 ended").
/// </summary>
public sealed class DfPlayer : ISerialDevice
{
    /// <summary>The options (dfplayer.mjs's DFPLAYER_OPTIONS).</summary>
    public static readonly string[] Options = ["boot", "nocard", "silent"];

    private const double MS = 1e6;
    private const double ANSWER = 15 * MS;
    private const double TRACK = 300 * MS;
    private const int TRACKS = 5;

    // dfplayer.mjs's ERRORS
    private const int BUSY = 1, ASLEEP = 2, CUT = 3, CHECKSUM = 4, RANGE = 5, MISSING = 6, INSERTION = 7;

    private readonly SerialWire _wire;
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly bool _silent;
    private readonly int _sources;
    private readonly DeviceAlarm _ends;
    private readonly DeviceAlarm _booted;
    private List<int> _bytes = [];
    private int _volume = 30;
    private int _equalizer;
    private int _playing; // 0 stopped, 1 playing, 2 paused
    private bool _asleep;
    private int _track = 1;
    private bool _repeat;
    private double _left;
    private double _from;
    private bool _ready;

    public DfPlayer(SerialWire wire, SimulatedChip chip, Action<string> report, string? option)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _wire = wire;
        _chip = chip;
        _report = text => report($"DFPlayer {text}");
        _silent = option == "silent";
        _sources = option == "nocard" ? 0 : 2;
        _ends = chip.CreateAlarm(Ended);
        _booted = chip.CreateAlarm(Started);
        _ready = option != "boot";
        if (!_ready)
        {
            _booted.Schedule(900 * MS);
        }
    }

    public void Receive(byte value)
    {
        if (_bytes.Count == 0 && value != 0x7e)
        {
            _report($"a stray byte {Hex(value)}");
            return;
        }

        _bytes.Add(value);
        if (_bytes.Count == 10)
        {
            var bytes = _bytes;
            _bytes = [];
            Message(bytes);
        }
    }

    private static string Hex(int value) => value.ToString("x2", CultureInfo.InvariantCulture);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private void Started()
    {
        _ready = true;
        _asleep = false;
        _report($"ready, sources {Text(_sources)}");
        Say(0x3f, _sources, 0);
    }

    private void Say(int command, int value, double after = ANSWER)
    {
        if (_silent)
        {
            return;
        }

        int[] body = [0xff, 6, command, 0, (value >> 8) & 0xff, value & 0xff];
        var check = -body.Sum() & 0xffff;
        _wire.Send([0x7e, .. body.Select(b => (byte)b), (byte)(check >> 8), (byte)(check & 0xff), 0xef], after);
    }

    private void Message(List<int> bytes)
    {
        var shown = SerialDevices.Hex(bytes);
        if (bytes[1] != 0xff || bytes[2] != 6 || bytes[9] != 0xef)
        {
            _report($"not a message: {shown}");
            Say(0x40, CUT);
            return;
        }

        if ((bytes.GetRange(1, 6).Sum() + (bytes[7] << 8) + bytes[8]) % 65536 != 0)
        {
            _report($"a message with a wrong checksum: {shown}");
            Say(0x40, CHECKSUM);
            return;
        }

        var command = bytes[3];
        var value = (bytes[5] << 8) | bytes[6];
        _report($"command {Text(command)}, {Text(value)}{(bytes[4] == 1 ? " (answer wanted)" : "")}");
        if (!_ready)
        {
            _report("is still starting, and starts over");
            _booted.Schedule(900 * MS);
            Say(0x40, BUSY);
            return;
        }

        if (command >= 0x3f)
        {
            Question(command, value);
            return;
        }

        if (_asleep && command != 0x09 && command != 0x0c)
        {
            Say(0x40, ASLEEP);
            return;
        }

        if (command == 0x13 && _playing != 1)
        {
            Say(0x40, INSERTION);
            return;
        }

        if (bytes[4] == 1)
        {
            Say(0x41, 0);
        }

        Command(command, value);
    }

    private void Command(int command, int value)
    {
        switch (command)
        {
            case 0x01:
                Play((_track % TRACKS) + 1, "the top folder");
                break;
            case 0x02:
                Play(((_track + TRACKS - 2) % TRACKS) + 1, "the top folder");
                break;
            case 0x03:
            case 0x08:
                _repeat = command == 0x08;
                Play(value, "the top folder", value > TRACKS ? RANGE : 0);
                break;
            case 0x06:
                _volume = Math.Min(value, 30);
                break;
            case 0x07:
                _equalizer = value;
                break;
            case 0x09:
                _asleep = false;
                Stop();
                break;
            case 0x0a:
                Stop();
                _asleep = true;
                Say(0x40, 0x0a);
                break;
            case 0x0c:
                Stop();
                _ready = false;
                _booted.Schedule(900 * MS);
                break;
            case 0x0d:
                if (_playing == 2)
                {
                    _playing = 1;
                    _from = _chip.Nanoseconds;
                    _ends.Schedule(_left);
                }

                break;
            case 0x0e:
                if (_playing == 1)
                {
                    _playing = 2;
                    _ends.Cancel();
                    _left -= _chip.Nanoseconds - _from;
                }

                break;
            case 0x0f:
                Play(value & 0xff, $"folder {Text(value >> 8)}", value >> 8 == 1 && (value & 0xff) <= 3 ? 0 : MISSING);
                break;
            case 0x12:
                Play(value, "folder MP3", value > TRACKS ? MISSING : 0);
                break;
            case 0x14:
                Play(value & 0xfff, $"folder {Text(value >> 12)}", value >> 12 == 1 && (value & 0xfff) <= 3 ? 0 : MISSING);
                break;
            case 0x13:
                _report($"announces track {Text(value)} (folder ADVERT)");
                break;
            case 0x15:
                _report("ends the announcement");
                break;
            case 0x16:
                Stop();
                break;
            case 0x19:
                _repeat = value == 0;
                break;
            default:
                _report($"command {Text(command)} is not modelled");
                break;
        }
    }

    private void Question(int command, int value)
    {
        var status = _asleep ? 0x1000 : 0x200 | _playing;
        var files = value == 1 ? 3 : 0;
        int? answer = command switch
        {
            0x3f => _sources,
            0x42 => status,
            0x43 => _volume,
            0x44 => _equalizer,
            0x47 => 0,
            0x48 => TRACKS,
            0x4b => 0,
            0x4c => _track,
            0x4e => files,
            0x4f => 2,
            _ => null,
        };
        if (command == 0x4e && files == 0)
        {
            Say(0x40, MISSING); // an empty folder (3.7.3)
        }
        else if (answer is { } known)
        {
            Say(command, known);
        }
    }

    private void Play(int track, string where, int error = 0)
    {
        if (error != 0 || _sources == 0 || track == 0)
        {
            Say(0x40, error != 0 ? error : MISSING, ANSWER + 40 * MS);
            return;
        }

        _track = track;
        _playing = 1;
        _from = _chip.Nanoseconds;
        _left = TRACK;
        _report($"plays track {Text(track)} ({where}) at volume {Text(_volume)}");
        _ends.Schedule(TRACK);
    }

    private void Stop()
    {
        _playing = 0;
        _ends.Cancel();
    }

    private void Ended()
    {
        _report($"track {Text(_track)} ended");
        if (_repeat)
        {
            Play(_track, "again");
            return;
        }

        _playing = 0;
        Say(0x3d, _track, 0);
    }
}
