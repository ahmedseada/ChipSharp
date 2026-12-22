using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// What <see cref="HttpClient{TNet}"/> and <see cref="Sntp"/> check of the text a program gives them before any of it is
/// sent, and the time a call has left.
/// </summary>
internal static class NetText
{
    /// <summary>
    /// Whether <paramref name="host"/> is a host's name or a dotted address that may be handed to a network: 1 to 253
    /// characters (RFC 1035, 2.3.4: 255 octets in the form a name server is sent), each a letter, a digit, <c>-</c>,
    /// <c>.</c> or <c>_</c>. So no line end, quote or space of a host reaches a request's Host line or a modem's command.
    /// </summary>
    public static bool IsHost(string? host)
    {
        if (host is null || host.Length == 0 || host.Length > 253)
        {
            return false;
        }

        for (var i = 0; i < host.Length; i++)
        {
            if (!IsLetterOrDigit(host[i]) && host[i] is not ('-' or '.' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="c"/> is an ASCII letter or digit.</summary>
    public static bool IsLetterOrDigit(int c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';

    /// <summary>The milliseconds left of <paramref name="timeout"/> since <paramref name="start"/>, an Environment.TickCount; 0 once it has passed.</summary>
    /// <remarks>
    /// TickCount is 32 bits of a count of milliseconds, so it wraps round (after 24.9 days it is negative, after 49.7 it
    /// starts again); the difference of two is right across that, as an unsigned number.
    /// </remarks>
    public static int Left(int start, int timeout)
    {
        var waited = (uint)(Environment.TickCount - start);
        return timeout <= 0 || waited >= (uint)timeout ? 0 : timeout - (int)waited;
    }
}

/// <summary>
/// Sends a request made of many small pieces in few: it gathers them in 128 bytes on the stack, and hands
/// those to the network when they are full and at the end. Each piece on its own would be a segment of TCP's of its own,
/// which waits for the other end's acknowledgement of the one before (RFC 9293, 3.7.4, Nagle's algorithm), and on a
/// modem a command of its own.
/// </summary>
/// <remarks>
/// All of it in one time: once <c>timeout</c> milliseconds have passed since <c>start</c>, or the connection has ended,
/// the pieces after go nowhere, and <see cref="Error"/> says why. It holds its bytes, so it is passed by <c>ref</c> and
/// never copied: a copy of 140 bytes is more than 1 KB of code on an AVR.
/// </remarks>
internal struct NetWriter
{
    private readonly int _socket;
    private readonly int _start;
    private readonly int _timeout;
    private Bytes128 _bytes;
    private int _count;
    private NetError _error;

    /// <summary>A writer to <paramref name="socket"/>, for <paramref name="timeout"/> milliseconds from <paramref name="start"/>.</summary>
    public NetWriter(int socket, int start, int timeout)
    {
        _socket = socket;
        _start = start;
        _timeout = timeout;
    }

    /// <summary>Why it stopped sending; <see cref="NetError.None"/> while it has not.</summary>
    public readonly NetError Error => _error;

    /// <summary>One byte.</summary>
    public void Put<TNet>(ref TNet network, byte value) where TNet : struct, INetwork
    {
        if (_count == Bytes128.Length)
        {
            Flush(ref network);
        }

        _bytes[_count++] = value;
    }

    /// <summary>Bytes: gathered when they fit, else sent as they are after those gathered before them.</summary>
    public void Put<TNet>(ref TNet network, ReadOnlySpan<byte> bytes) where TNet : struct, INetwork
    {
        if (bytes.Length > Bytes128.Length - _count)
        {
            Flush(ref network);
            if (bytes.Length > Bytes128.Length)
            {
                Send(ref network, bytes);
                return;
            }
        }

        Span<byte> room = _bytes;
        bytes.CopyTo(room[_count..]);
        _count += bytes.Length;
    }

    /// <summary><paramref name="text"/>, whose characters are ASCII (checked before), a byte each.</summary>
    public void PutAscii<TNet>(ref TNet network, string text) where TNet : struct, INetwork
    {
        for (var i = 0; i < text.Length; i++)
        {
            Put(ref network, (byte)text[i]);
        }
    }

    /// <summary><paramref name="value"/>, 0 or more, in decimal digits.</summary>
    public void PutNumber<TNet>(ref TNet network, int value) where TNet : struct, INetwork
    {
        var unit = 1;
        while (value / unit >= 10)
        {
            unit *= 10;
        }

        for (; unit > 0; unit /= 10)
        {
            Put(ref network, (byte)('0' + value / unit % 10));
        }
    }

    /// <summary>Hands the network the bytes gathered so far.</summary>
    public void Flush<TNet>(ref TNet network) where TNet : struct, INetwork
    {
        if (_count > 0)
        {
            Span<byte> bytes = _bytes;
            Send(ref network, bytes[.._count]);
            _count = 0;
        }
    }

    private void Send<TNet>(ref TNet network, ReadOnlySpan<byte> bytes) where TNet : struct, INetwork
    {
        if (_error != NetError.None)
        {
            return;
        }

        var left = NetText.Left(_start, _timeout);
        if (left == 0)
        {
            _error = NetError.Timeout;
        }
        else if (network.Write(_socket, bytes, left) != bytes.Length)
        {
            _error = network.Error == NetError.None ? NetError.Failed : network.Error;
        }
    }
}
