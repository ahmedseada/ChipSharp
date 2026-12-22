using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Esptool.Loader;

/// <summary>
/// SLIP framing (RFC 1055), as the ESP ROM loader frames its packets: each between two 0xC0 bytes, a 0xC0 inside written
/// 0xDB 0xDC and a 0xDB written 0xDB 0xDD. What comes outside frames (the ROM's boot text before its download mode) is
/// skipped; a frame with a bad escape is dropped.
/// </summary>
public static class Slip
{
    /// <summary>A frame's start and end.</summary>
    public const byte End = 0xC0;

    /// <summary>The escape byte.</summary>
    public const byte Escape = 0xDB;

    /// <summary>What follows <see cref="Escape"/> for a 0xC0 in the packet.</summary>
    public const byte EscapedEnd = 0xDC;

    /// <summary>What follows <see cref="Escape"/> for a 0xDB in the packet.</summary>
    public const byte EscapedEscape = 0xDD;

    /// <summary><paramref name="packet"/> as one frame.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> packet)
    {
        var frame = new List<byte>(packet.Length + 8) { End };
        foreach (var b in packet)
        {
            switch (b)
            {
                case End:
                    frame.Add(Escape);
                    frame.Add(EscapedEnd);
                    break;
                case Escape:
                    frame.Add(Escape);
                    frame.Add(EscapedEscape);
                    break;
                default:
                    frame.Add(b);
                    break;
            }
        }

        frame.Add(End);
        return [.. frame];
    }
}

/// <summary>Reads SLIP frames from a link, as they come.</summary>
public sealed class SlipReader(ISerialLink link)
{
    private readonly byte[] _buffer = new byte[4096];
    private int _at;
    private int _count;
    private bool _inFrame;
    private readonly List<byte> _frame = [];
    private bool _escaped;
    private bool _bad;

    /// <summary>The next whole frame's packet, decoded; null when none came within <paramref name="timeout"/>.</summary>
    public byte[]? ReadFrame(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (_at == _count)
            {
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    return null;
                }

                _count = link.Read(_buffer, left);
                _at = 0;
                if (_count == 0)
                {
                    return null;
                }
            }

            var b = _buffer[_at++];
            if (!_inFrame)
            {
                // outside a frame: the ROM's boot text, a frame's echo, noise; a 0xC0 starts one
                if (b == Slip.End)
                {
                    StartFrame();
                }

                continue;
            }

            if (b == Slip.End)
            {
                if (_frame.Count == 0 && !_bad)
                {
                    continue; // two 0xC0s together: the first ended nothing, the second starts the frame
                }

                var good = !_bad && !_escaped;
                var packet = _frame.ToArray();
                StartFrame();
                if (good)
                {
                    return packet;
                }

                continue;
            }

            if (_escaped)
            {
                _escaped = false;
                if (b == Slip.EscapedEnd)
                {
                    _frame.Add(Slip.End);
                }
                else if (b == Slip.EscapedEscape)
                {
                    _frame.Add(Slip.Escape);
                }
                else
                {
                    _bad = true;
                }
            }
            else if (b == Slip.Escape)
            {
                _escaped = true;
            }
            else
            {
                _frame.Add(b);
            }
        }
    }

    /// <summary>Forgets a frame half read and what has come (after a reset or a change of speed).</summary>
    public void Discard()
    {
        _at = _count = 0;
        _inFrame = false;
        _frame.Clear();
        _escaped = _bad = false;
    }

    private void StartFrame()
    {
        _inFrame = true;
        _frame.Clear();
        _escaped = _bad = false;
    }
}
