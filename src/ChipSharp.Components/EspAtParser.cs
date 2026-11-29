using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>What a line from an ESP-AT modem was, as <see cref="EspAtParser.Feed"/> tells it.</summary>
public enum EspAtReply : byte
{
    /// <summary>Nothing: the byte did not end a line, the line was empty, or it is not one the parser knows (an echo of a command, a MAC address, ...).</summary>
    None = 0,

    /// <summary><c>OK</c>: the command is done.</summary>
    Ok,

    /// <summary><c>ERROR</c>: the command was wrong, or failed.</summary>
    Error,

    /// <summary><c>FAIL</c>: the command failed (a join: after its <see cref="JoinFailed"/> line).</summary>
    Fail,

    /// <summary><c>busy p...</c> or <c>busy s...</c>: the modem was still busy with the command before, and dropped this one.</summary>
    Busy,

    /// <summary><c>ready</c>: the modem has started (after power-up or a reset).</summary>
    Ready,

    /// <summary><c>WIFI CONNECTED</c>: it joined a network.</summary>
    Connected,

    /// <summary><c>WIFI GOT IP</c>: the network gave it an address.</summary>
    GotIp,

    /// <summary><c>WIFI DISCONNECT</c>: it is on no network now (it left, or lost it).</summary>
    Disconnected,

    /// <summary><c>+CWJAP:&lt;n&gt;</c>: why a join failed, in <see cref="EspAtParser.Reason"/>.</summary>
    JoinFailed,

    /// <summary><c>+CIFSR:STAIP,"192.168.1.42"</c>: the station's address, in <see cref="EspAtParser.Address"/>.</summary>
    Address,
}

/// <summary>
/// What an ESP-AT modem (an ESP-01, or any ESP8266 or ESP32 with Espressif's AT firmware) sends back, parsed byte by
/// byte into <see cref="EspAtReply"/>s with no line buffer: <see cref="EspAtCore{TPort}"/> runs one, and so can a test.
/// <code>
/// var parser = new EspAtParser();
/// foreach (var b in "+CIFSR:STAIP,\"192.168.1.42\"\r\n"u8)
///     if (parser.Feed(b) == EspAtReply.Address) Console.WriteLine(parser.Address);   // 192.168.1.42
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The lines as Espressif's ESP-AT user guide has them (Basic AT Commands, Wi-Fi AT Commands): each ends in CR LF (a CR
/// or an LF ends a line here; an empty one is nothing); a command ends in <c>OK</c>, <c>ERROR</c> or <c>FAIL</c>;
/// <c>busy p...</c> (or <c>busy s...</c>) says the modem dropped a command while still on the one before; the modem
/// says on its own <c>ready</c>, <c>WIFI CONNECTED</c>, <c>WIFI GOT IP</c> and <c>WIFI DISCONNECT</c>; a join that
/// fails says <c>+CWJAP:&lt;n&gt;</c> before its <c>FAIL</c> (1 a timeout, 2 a wrong password, 3 no such network, 4
/// another failure); <c>AT+CIFSR</c> says <c>+CIFSR:STAIP,"&lt;address&gt;"</c> among its lines. The old ESP8266 AT
/// firmware 1.x of many ESP-01s says the same for these. An echo of a command (before <c>ATE0</c>) begins with
/// <c>AT</c>, which no word here does, so it is nothing.
/// </para>
/// <para>
/// No line is kept: the parser holds which of its words the line still matches, a bit each, and the place in the line
/// (as Gps does for NMEA). A line that is a whole word gives that word's reply; the words <c>busy </c>, <c>+CWJAP:</c>
/// and <c>+CIFSR:STAIP,</c> begin a line, and what follows them is taken as it comes: nothing, a number
/// (<see cref="Reason"/>) or an address of four numbers 0 to 255 between dots, in quotes or not
/// (<see cref="Address"/>); a line whose tail is not that is nothing. The words are a constant table, so a reply to
/// come (a data connection's <c>SEND OK</c>, <c>CLOSED</c>, <c>+IPD,</c>) is one more entry and one more
/// <see cref="EspAtReply"/>.
/// </para>
/// <para>
/// A struct of 24 bytes with no constructor of its own: <c>new EspAtParser()</c> and <c>default</c> are the same,
/// at the start of a line. No heap, nothing allocates, nothing stops the program; <see cref="Feed"/> never waits, and
/// it runs on .NET as on a chip.
/// </para>
/// </remarks>
public struct EspAtParser
{
    // the words' kinds: the reply in bits 4 to 0, and what may follow
    private const int ReplyBits = 0x1F;
    private const int Prefix = 0x20;           // the line begins with the word, and goes on
    private const int Number = 0x40;           // a number follows it
    private const int Dotted = 0x80;           // an address follows it

    private int _dead;                         // the words the line does not match: a bit each
    private byte _at;                          // the chars of the line so far (up to 255)
    private bool _bad;                         // the tail after a word is not what the word wants
    private byte _digits;                      // in the number the tail is at
    private byte _dots;
    private int _number;
    private uint _dotted;                      // the address's numbers so far
    private int _reason;
    private IpAddress _address;

    /// <summary>The number of the last <see cref="EspAtReply.JoinFailed"/> line: 1 a timeout, 2 a wrong password, 3 no such network, 4 another failure; 0 before one.</summary>
    public readonly int Reason => _reason;

    /// <summary>The address of the last <see cref="EspAtReply.Address"/> line; <see cref="IpAddress.None"/> before one.</summary>
    public readonly IpAddress Address => _address;

    /// <summary>
    /// Takes the next byte from the modem: the reply when it ended a line the parser knows, else
    /// <see cref="EspAtReply.None"/>. It never waits.
    /// </summary>
    public EspAtReply Feed(byte c)
    {
        if (c is (byte)'\r' or (byte)'\n')
        {
            var reply = _at == 0 ? EspAtReply.None : End();
            _dead = 0;
            _at = 0;
            _bad = false;
            _digits = 0;
            _dots = 0;
            _number = 0;
            _dotted = 0;
            return reply;
        }

        // no word begins another, so at most one has its tail here
        for (var word = 0; word < Ends.Length; word++)
        {
            if ((_dead & (1 << word)) != 0)
            {
                continue;
            }

            var start = word == 0 ? 0 : Ends[word - 1];
            if (_at < Ends[word] - start)
            {
                if (Words[start + _at] != c)
                {
                    _dead |= 1 << word;
                }
            }
            else if ((Kinds[word] & Prefix) == 0)
            {
                _dead |= 1 << word;            // a whole word, and the line goes on
            }
            else
            {
                Tail(Kinds[word], c);
            }
        }

        if (_at < 255)
        {
            _at++;
        }

        return EspAtReply.None;
    }

    /// <summary>A char after a word that begins a line: a digit, a dot or a quote of what the word wants, or the tail is bad.</summary>
    private void Tail(int kind, byte c)
    {
        if ((kind & (Number | Dotted)) == 0)
        {
            return;                            // anything may follow
        }

        if (c is >= (byte)'0' and <= (byte)'9')
        {
            _number = _number * 10 + (c - '0');
            if (++_digits > 5 || ((kind & Dotted) != 0 && _number > 255))
            {
                _bad = true;
            }
        }
        else if (c == '.' && (kind & Dotted) != 0 && _digits > 0 && _dots < 3)
        {
            _dotted = _dotted << 8 | (uint)_number;
            _dots++;
            _number = 0;
            _digits = 0;
        }
        else if (c != '"' || (kind & Dotted) == 0)
        {
            _bad = true;
        }
    }

    /// <summary>The line ended: the reply of the word it is, or that it begins with a right tail; else nothing.</summary>
    private EspAtReply End()
    {
        for (var word = 0; word < Ends.Length; word++)
        {
            var length = Ends[word] - (word == 0 ? 0 : Ends[word - 1]);
            int kind = Kinds[word];
            if ((_dead & (1 << word)) != 0 || _at < length || ((kind & Prefix) == 0 && _at != length))
            {
                continue;
            }

            if ((kind & Number) != 0)
            {
                if (_bad || _digits == 0)
                {
                    return EspAtReply.None;
                }

                _reason = _number;
            }
            else if ((kind & Dotted) != 0)
            {
                if (_bad || _digits == 0 || _dots != 3)
                {
                    return EspAtReply.None;
                }

                _address = new IpAddress(_dotted << 8 | (uint)_number);
            }

            return (EspAtReply)(kind & ReplyBits);
        }

        return EspAtReply.None;
    }

    /// <summary>The words, one after another: constant data, in flash.</summary>
    private static ReadOnlySpan<byte> Words => "OKERRORFAILbusy readyWIFI CONNECTEDWIFI GOT IPWIFI DISCONNECT+CWJAP:+CIFSR:STAIP,"u8;

    /// <summary>Where each word of <see cref="Words"/> ends.</summary>
    private static ReadOnlySpan<byte> Ends => [2, 7, 11, 16, 21, 35, 46, 61, 68, 81];

    /// <summary>Each word's reply, and what may follow it.</summary>
    private static ReadOnlySpan<byte> Kinds =>
    [
        (byte)EspAtReply.Ok, (byte)EspAtReply.Error, (byte)EspAtReply.Fail, (byte)EspAtReply.Busy | Prefix,
        (byte)EspAtReply.Ready, (byte)EspAtReply.Connected, (byte)EspAtReply.GotIp, (byte)EspAtReply.Disconnected,
        (byte)EspAtReply.JoinFailed | Prefix | Number, (byte)EspAtReply.Address | Prefix | Dotted,
    ];
}
