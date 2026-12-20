using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A serial Bluetooth module on the other end of a serial port and two pins, for the modules' logic tests
/// (<see cref="Hm10LogicTests"/>, <see cref="Hc05LogicTests"/>, <see cref="Hc06LogicTests"/>). Its clock is the driver's
/// waits (<see cref="IModulePins.Wait"/>), so nothing here depends on the PC's own time: a pause of the line is the
/// driver waiting. It gathers what it is sent into commands, ended by CR LF or (<see cref="Pause"/>) by a pause, as each
/// kind of module does, and answers each with what <see cref="Answer"/> says; while a phone is connected what it is
/// sent goes to the phone (<see cref="ToPhone"/>), and <see cref="Say"/> is the phone's bytes or the module's own.
/// </summary>
internal abstract class SerialModuleModel
{
    private readonly Queue<byte> _sending = new();
    private readonly List<byte> _input = [];
    private readonly List<(int At, byte[] Bytes)> _later = [];
    private int _first;
    private int _last;

    /// <summary>The milliseconds the driver has waited.</summary>
    public int Now { get; private set; }

    /// <summary>A pause of this many ms ends a command with no line end; 0: commands end with CR LF.</summary>
    public int Pause { get; protected init; }

    /// <summary>The commands it took (without their line end), and when each one's first byte came.</summary>
    public List<string> Commands { get; } = [];

    public List<int> Times { get; } = [];

    /// <summary>What went to the phone while one was connected.</summary>
    public List<byte> ToPhone { get; } = [];

    /// <summary>Bytes it dropped: sent while it took neither commands nor data (an HC-05 in data mode with no phone).</summary>
    public List<byte> Dropped { get; } = [];

    /// <summary>Whether a phone is connected.</summary>
    public bool Connected { get; set; }

    /// <summary>Whether the STATE pin is wired to the driver, and the KEY pin.</summary>
    public bool StateWired { get; set; }

    public bool KeyWired { get; set; }

    /// <summary>The KEY pin's level, and every level the driver set it to, in order.</summary>
    public bool Key { get; private set; }

    public List<bool> Keys { get; } = [];

    /// <summary>A test's own answer to a command, before the model's (null: the model's).</summary>
    public Func<string, string?>? Override { get; set; }

    /// <summary>It answers nothing until <see cref="Now"/> reaches this (starting, or starting again).</summary>
    public int QuietUntil { get; set; }

    public int ReadByte() => _sending.Count > 0 ? _sending.Dequeue() : -1;

    public void WriteByte(byte value)
    {
        if (Swallow(value))
        {
            return;
        }

        if (Connected && !TakesCommands)
        {
            ToPhone.Add(value);
            if (!WatchesWhileConnected)
            {
                return;
            }
        }
        else if (!TakesCommands && !Connected)
        {
            Dropped.Add(value);
            return;
        }

        if (_input.Count == 0)
        {
            _first = Now;
        }

        _input.Add(value);
        _last = Now;
        if (Pause == 0 && _input.Count >= 2 && _input[^2] == '\r' && _input[^1] == '\n')
        {
            var line = _input.ToArray()[..^2];
            _input.Clear();
            Take(Encoding.ASCII.GetString(line));
        }
    }

    /// <summary>The STATE pin as the driver reads it: 1, 0, or -1 when it is not wired.</summary>
    public virtual int State() => StateWired ? Connected ? 1 : 0 : -1;

    /// <summary>The driver sets KEY: false when it is not wired.</summary>
    public bool SetKey(bool high)
    {
        if (!KeyWired)
        {
            return false;
        }

        Key = high;
        Keys.Add(high);
        return true;
    }

    /// <summary>The driver waits <paramref name="milliseconds"/>: the clock moves, what was to be said then is said, and a pause ends a command.</summary>
    public void Wait(int milliseconds)
    {
        for (var i = 0; i < milliseconds; i++)
        {
            Now++;
            for (var j = 0; j < _later.Count; j++)
            {
                if (_later[j].At <= Now)
                {
                    Enqueue(_later[j].Bytes);
                    _later.RemoveAt(j--);
                }
            }

            if (Pause > 0 && _input.Count > 0 && Now - _last >= Pause)
            {
                var burst = Encoding.ASCII.GetString(_input.ToArray());
                _input.Clear();
                Take(burst);
            }
        }
    }

    /// <summary>Sends <paramref name="text"/> (the module's words, or the phone's bytes).</summary>
    public void Say(string text) => Enqueue(Encoding.ASCII.GetBytes(text));

    /// <summary>Sends <paramref name="text"/> once the clock has moved <paramref name="milliseconds"/> on.</summary>
    public void SayLater(int milliseconds, string text) => _later.Add((Now + milliseconds, Encoding.ASCII.GetBytes(text)));

    /// <summary>Whether what it is sent now is commands (an HC-05 with KEY high; the others while no phone is connected).</summary>
    protected virtual bool TakesCommands => !Connected;

    /// <summary>Whether it watches what goes to a connected phone for commands too (the HM-10's bare AT).</summary>
    protected virtual bool WatchesWhileConnected => false;

    /// <summary>A byte it takes before anything else (a byte that wakes it): true when it took it.</summary>
    protected virtual bool Swallow(byte value) => false;

    /// <summary>What it answers <paramref name="command"/> (null: nothing).</summary>
    protected abstract string? Answer(string command);

    private void Take(string command)
    {
        if (Connected && !TakesCommands)
        {
            WhileConnected(command);
            return;
        }

        Commands.Add(command);
        Times.Add(_first);
        if (Now < QuietUntil)
        {
            return;
        }

        if ((Override?.Invoke(command) ?? Answer(command)) is { } reply)
        {
            Say(reply);
        }
    }

    /// <summary>A burst that went to a connected phone, which a model may also read as a command.</summary>
    protected virtual void WhileConnected(string burst)
    {
    }

    private void Enqueue(byte[] bytes)
    {
        foreach (var b in bytes)
        {
            _sending.Enqueue(b);
        }
    }
}

/// <summary>The <see cref="ISerialPort"/> a module's core runs over on .NET: a struct over the model, which every copy shares.</summary>
internal readonly struct ModelPort(SerialModuleModel model) : ISerialPort
{
    public int ReadByte() => model.ReadByte();

    public void WriteByte(byte value) => model.WriteByte(value);
}

/// <summary>The <see cref="IModulePins"/> a module's core runs over on .NET: the model's STATE and KEY, and its clock.</summary>
internal readonly struct ModelPins(SerialModuleModel model) : IModulePins
{
    public int State() => model.State();

    public bool Key(bool high) => model.SetKey(high);

    public void Wait(int milliseconds) => model.Wait(milliseconds);
}

/// <summary>
/// An HM-10, a JDY-08 or a CC41-A as their papers have them (see <see cref="Hm10"/>): the HM-10's and JDY-08's commands
/// ended by a pause of 10 ms, the CC41-A's by CR LF; the HM-10's notices; a bare AT to a connected HM-10 ends the
/// connection; sleep and wake; a restart that leaves it silent for 500 ms.
/// </summary>
internal sealed class BleModuleModel : SerialModuleModel
{
    private int _wakeBytes;

    public BleModuleModel(Hm10Variant kind)
    {
        Kind = kind;
        Pause = kind == Hm10Variant.Cc41 ? 0 : 10;
    }

    public Hm10Variant Kind { get; }

    /// <summary>The HM-10's AT+NOTI (V6xx and V7xx come with it on), AT+NOTP and AT+PIO1 settings.</summary>
    public bool Noti { get; set; }

    public bool Notp { get; set; }

    public bool Pio11 { get; set; }

    public string Name { get; private set; } = "HMSoft";

    /// <summary>The last speed code it took (a digit), and how often it started again.</summary>
    public char Code { get; private set; }

    public int Restarts { get; private set; }

    /// <summary>A JDY-08 that answers a bare AT with OK rather than +OK.</summary>
    public bool PlainOk { get; set; }

    public bool Asleep { get; private set; }

    /// <summary>Firmware before V607: woken by more than 1024 bytes rather than 1 to 3.</summary>
    public bool OldWake { get; set; }

    /// <summary>A phone connects: the HM-10 says OK+CONN when its notices are on.</summary>
    public void Connect()
    {
        Connected = true;
        if (Kind == Hm10Variant.Hm10 && Noti)
        {
            Say(Notp ? "OK+CONN:A1B2C3D4E5F6" : "OK+CONN");
        }
    }

    /// <summary>The phone leaves: the HM-10 says OK+LOST when its notices are on.</summary>
    public void Disconnect()
    {
        Connected = false;
        if (Kind == Hm10Variant.Hm10 && Noti)
        {
            Say("OK+LOST");
        }
    }

    /// <summary>The STATE pin: the HM-10's PIO1 blinks (500 ms high, 500 ms low) while none is connected unless set AT+PIO11.</summary>
    public override int State() => !StateWired ? -1
        : Connected ? 1
        : Kind == Hm10Variant.Hm10 && !Pio11 && Now / 500 % 2 == 0 ? 1 : 0;

    protected override bool WatchesWhileConnected => Kind == Hm10Variant.Hm10;

    protected override void WhileConnected(string burst)
    {
        if (burst == "AT")
        {
            Disconnect();                          // the HM-10 takes a bare AT for an order to end the connection
        }
    }

    protected override bool Swallow(byte value)
    {
        if (!Asleep)
        {
            return false;
        }

        if (++_wakeBytes >= (OldWake ? 1025 : 2))
        {
            Asleep = false;
            Say("OK+WAKE");
        }

        return true;
    }

    protected override string? Answer(string command) => Kind switch
    {
        Hm10Variant.Hm10 => Hm10(command),
        Hm10Variant.Jdy08 => Jdy08(command),
        _ => Cc41(command),
    };

    private string? Hm10(string command)
    {
        switch (command)
        {
            case "AT":
                return "OK";
            case "AT+NOTI1" or "AT+NOTI0":
                Noti = command[^1] == '1';
                return "OK+Set:" + command[^1];
            case "AT+PIO11" or "AT+PIO10":
                Pio11 = command[^1] == '1';
                return "OK+Set:" + command[^1];
            case "AT+ADDR?":
                return "OK+ADDR:606405D138A3";
            case "AT+RESET":
                Restart();
                return "OK+RESET";
            case "AT+SLEEP":
                Asleep = true;
                _wakeBytes = 0;
                return "OK+SLEEP";
        }

        if (command.StartsWith("AT+NAME", StringComparison.Ordinal) && command.Length is > 7 and <= 19)
        {
            Name = command[7..];
            return "OK+Set:" + Name;
        }

        if (command.StartsWith("AT+BAUD", StringComparison.Ordinal) && command.Length == 8 && command[7] is >= '0' and <= '8')
        {
            Code = command[7];
            return "OK+Set:" + Code;
        }

        return null;
    }

    private string? Jdy08(string command)
    {
        switch (command)
        {
            case "AT":
                return PlainOk ? "OK" : "+OK";
            case "AT+MAC":
                return "+MAC:001830EA0662";
            case "AT+RST":
                Restart();
                return "+OK";
        }

        if (command.StartsWith("AT+NAME", StringComparison.Ordinal) && command.Length > 7)
        {
            Name = command[7..];
            return "+OK";
        }

        if (command.StartsWith("AT+BOUD", StringComparison.Ordinal) && command.Length == 8 && command[7] is >= '0' and <= '4')
        {
            Code = command[7];
            return "+OK";
        }

        return null;
    }

    private string? Cc41(string command)
    {
        switch (command)
        {
            case "AT":
                return "OK\r\n";
            case "AT+LADDR":
                return "+LADDR=00:18:30:EA:06:62\r\nOK\r\n";
            case "AT+RESET":
                Restart();
                return "OK\r\n";
        }

        if (command.StartsWith("AT+NAME", StringComparison.Ordinal) && command.Length > 7)
        {
            Name = command[7..];
            return $"+NAME={Name}\r\nOK\r\n";
        }

        if (command.StartsWith("AT+BAUD", StringComparison.Ordinal) && command.Length == 8 && command[7] is >= '1' and <= '9')
        {
            Code = command[7];
            return $"+BAUD={Code}\r\nOK\r\n";
        }

        return "ERROR=101\r\n";
    }

    private void Restart()
    {
        Restarts++;
        Connected = false;
        QuietUntil = Now + 500;
    }
}

/// <summary>
/// An HC-05 as HC's manual and ITead's data sheet have it, or an HC-06 with firmware 3 (no KEY, commands while no phone
/// is connected): commands ending in CR LF; the HC-05 takes them only while KEY is high, drops what it is sent in data
/// mode with no phone, and passes it to a connected phone with KEY low.
/// </summary>
internal sealed class Hc05Model : SerialModuleModel
{
    private bool _answered;

    /// <summary>An HC-05 (KEY), or an HC-06 with firmware 3 (<paramref name="hc06"/>).</summary>
    public Hc05Model(bool hc06 = false)
    {
        Hc06 = hc06;
        KeyWired = !hc06;
    }

    public bool Hc06 { get; }

    public int Role { get; set; }

    public string Name { get; private set; } = "HC-05";

    public string Password { get; private set; } = "1234";

    public int Baud { get; private set; } = 9600;

    public int Restarts { get; private set; }

    /// <summary>Firmware 3.0: the password only in quotes.</summary>
    public bool Quotes { get; set; }

    /// <summary>The first AT after KEY went high is answered ERROR:(0), as some modules do.</summary>
    public bool FirstError { get; set; }

    /// <summary>The address as AT+ADDR? gives it: NAP:UAP:LAP in hex, leading zeros left out.</summary>
    public string Address { get; set; } = "98d3:31:fd1234";

    protected override bool TakesCommands => Hc06 ? !Connected : Key;

    protected override string? Answer(string command)
    {
        if (command == "AT")
        {
            var first = !_answered;
            _answered = true;
            return FirstError && first ? "ERROR:(0)\r\n" : "OK\r\n";
        }

        if (command == "AT+ROLE?" && !Hc06)
        {
            return $"+ROLE:{Role}\r\nOK\r\n";
        }

        if (command is "AT+ROLE=0" or "AT+ROLE=1" && !Hc06)
        {
            Role = command[^1] - '0';
            return "OK\r\n";
        }

        if (command.StartsWith("AT+NAME=", StringComparison.Ordinal))
        {
            Name = command[8..];
            return "OK\r\n";
        }

        if (command.StartsWith("AT+PSWD=", StringComparison.Ordinal))
        {
            var value = command[8..];
            var quoted = value.Length == 6 && value[0] == '"' && value[^1] == '"';
            if (quoted != Quotes)
            {
                return "ERROR:(1D)\r\n";
            }

            Password = quoted ? value[1..^1] : value;
            return "OK\r\n";
        }

        if (command.StartsWith("AT+UART=", StringComparison.Ordinal) && command.EndsWith(",0,0", StringComparison.Ordinal))
        {
            Baud = int.Parse(command[8..^4], System.Globalization.CultureInfo.InvariantCulture);
            return "OK\r\n";
        }

        if (command == "AT+ADDR?")
        {
            return $"+ADDR:{Address}\r\nOK\r\n";
        }

        if (command == "AT+RESET")
        {
            Restarts++;
            _answered = false;
            return "OK\r\n";
        }

        return "ERROR:(0)\r\n";
    }
}

/// <summary>
/// An HC-06 with the old firmware (linvor, hc01.comV2.0) as HC's manual and Martyn Currey's pages have it: commands with
/// no line end, each ended by a pause of a second, replies with none; its STATE pin, when wired, is the LED pin: a square
/// wave of 102 ms until a phone has connected, then high.
/// </summary>
internal sealed class LinvorModel : SerialModuleModel
{
    public LinvorModel() => Pause = 1_000;

    public string Name { get; private set; } = "linvor";

    public string Password { get; private set; } = "1234";

    public int Baud { get; private set; } = 9600;

    public override int State() => !StateWired ? -1 : Connected ? 1 : Now % 102 < 51 ? 1 : 0;

    protected override string? Answer(string command)
    {
        if (command == "AT")
        {
            return "OK";
        }

        if (command.StartsWith("AT+NAME", StringComparison.Ordinal) && command.Length is > 7 and <= 27)
        {
            Name = command[7..];
            return "OKsetname";
        }

        if (command.StartsWith("AT+PIN", StringComparison.Ordinal) && command.Length == 10)
        {
            Password = command[6..];
            return "OKsetPIN";
        }

        if (command.StartsWith("AT+BAUD", StringComparison.Ordinal) && command.Length == 8)
        {
            var baud = command[7] switch
            {
                '1' => 1200, '2' => 2400, '3' => 4800, '4' => 9600, '5' => 19200, '6' => 38400, '7' => 57600,
                '8' => 115200, '9' => 230400, 'A' => 460800, 'B' => 921600, 'C' => 1382400, _ => 0,
            };
            if (baud == 0)
            {
                return null;
            }

            Baud = baud;
            return "OK" + baud.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return null;
    }
}
