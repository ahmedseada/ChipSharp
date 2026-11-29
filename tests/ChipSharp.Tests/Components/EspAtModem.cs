using System.Text;
using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// A model of an ESP-AT modem on the other end of a serial port, for <see cref="EspAtLogicTests"/>: it collects what it
/// is sent into lines (each ending in CR LF), echoes each until <c>ATE0</c> as the firmware does, and answers each line
/// with what <see cref="Answer"/> says, <see cref="Standard"/> unless a test says otherwise: Espressif's ESP-AT user
/// guide's replies (OK, ERROR; AT+CWJAP's WIFI CONNECTED, WIFI GOT IP and OK, or +CWJAP:2 and FAIL; AT+CIFSR's
/// +CIFSR:STAIP and +CIFSR:STAMAC lines). <see cref="Say"/> puts lines of its own in what it sends.
/// </summary>
internal sealed class EspAtModem
{
    private readonly Queue<byte> _sending = new();
    private readonly List<byte> _line = [];
    private bool _echo = true;

    public EspAtModem() => Answer = Standard;

    /// <summary>The network it joins, and its password.</summary>
    public string Network { get; set; } = "lab";

    public string Password { get; set; } = "secret";

    /// <summary>The address the network gives it.</summary>
    public string Ip { get; set; } = "192.168.1.42";

    /// <summary>Whether it is on the network.</summary>
    public bool Joined { get; set; }

    /// <summary>What it answers a line (without its CR LF); null: nothing.</summary>
    public Func<string, string?> Answer { get; set; }

    /// <summary>The lines it was sent, without their CR LF, as text and as bytes.</summary>
    public List<string> Commands { get; } = [];

    public List<byte[]> Bytes { get; } = [];

    public int ReadByte() => _sending.Count > 0 ? _sending.Dequeue() : -1;

    public void WriteByte(byte value)
    {
        _line.Add(value);
        if (_line.Count < 2 || _line[^2] != '\r' || _line[^1] != '\n')
        {
            return;
        }

        var bytes = _line.ToArray()[..^2];
        _line.Clear();
        var command = Encoding.UTF8.GetString(bytes);
        Bytes.Add(bytes);
        Commands.Add(command);
        if (_echo)
        {
            Say(command + "\r\r\n");
        }

        if (Answer(command) is { } reply)
        {
            Say(reply);
        }
    }

    /// <summary>Sends <paramref name="text"/>.</summary>
    public void Say(string text)
    {
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            _sending.Enqueue(b);
        }
    }

    /// <summary>What an ESP-AT modem answers each command the driver sends.</summary>
    public string? Standard(string command)
    {
        switch (command)
        {
            case "AT":
            case "AT+CWMODE=1":
                return "\r\nOK\r\n";
            case "ATE0":
                _echo = false;
                return "\r\nOK\r\n";
            case "AT+CWQAP":
                var left = Joined ? "WIFI DISCONNECT\r\n" : "";
                Joined = false;
                return left + "\r\nOK\r\n";
            case "AT+CIFSR":
                return $"+CIFSR:STAIP,\"{(Joined ? Ip : "0.0.0.0")}\"\r\n+CIFSR:STAMAC,\"18:fe:34:a1:b2:c3\"\r\n\r\nOK\r\n";
        }

        if (command.StartsWith("AT+CWJAP=", StringComparison.Ordinal))
        {
            if (command == $"AT+CWJAP=\"{Escaped(Network)}\",\"{Escaped(Password)}\"")
            {
                Joined = true;
                return "WIFI CONNECTED\r\nWIFI GOT IP\r\n\r\nOK\r\n";
            }

            return "+CWJAP:2\r\n\r\nFAIL\r\n";
        }

        return "\r\nERROR\r\n";
    }

    /// <summary><paramref name="text"/> with a backslash before each '"', ',' and '\', as AT+CWJAP takes it.</summary>
    public static string Escaped(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal);
}

/// <summary>The <see cref="ISerialPort"/> the modem's core runs over on .NET: a struct over the model, which every copy shares.</summary>
internal readonly struct EspAtPort(EspAtModem modem) : ISerialPort
{
    public int ReadByte() => modem.ReadByte();

    public void WriteByte(byte value) => modem.WriteByte(value);
}
