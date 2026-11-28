using System.Buffers.Binary;

namespace ChipSharp.Live;

/// <summary>
/// Splits what the chip sends into the loader's frames and the program's console output (<see cref="LiveProtocol"/>):
/// bytes are fed as they come, in pieces of any size; each frame whole and with a good CRC comes out as a frame, the
/// rest as text bytes, in the order they came. A start (0xFF "CSL") whose frame is damaged (its CRC wrong, its length
/// past what an answer has) is dropped and counted (<see cref="Damaged"/>); a 0xFF not followed by "CSL" is text.
/// </summary>
public sealed class LiveStreamParser
{
    private readonly List<byte> _pending = [];
    private int _matched;

    /// <summary>How many damaged frames were dropped.</summary>
    public int Damaged { get; private set; }

    /// <summary>
    /// Feeds <paramref name="bytes"/>; calls <paramref name="text"/> with each run of console bytes and
    /// <paramref name="frame"/> with each frame, in order.
    /// </summary>
    public void Feed(ReadOnlySpan<byte> bytes, Action<ReadOnlySpan<byte>> text, Action<LiveFrame> frame)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(frame);

        var start = LiveProtocol.Start;
        var runStart = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            if (_matched < 4)
            {
                if (b == start[_matched])
                {
                    if (_matched == 0 && i > runStart)
                    {
                        text(bytes[runStart..i]);
                    }

                    _matched++;
                    if (_matched == 4)
                    {
                        _pending.Clear();
                    }

                    runStart = i + 1;
                    continue;
                }

                if (_matched > 0)
                {
                    // not a frame: the bytes matched were text, and this byte starts a new match or is text too
                    text(start[.._matched]);
                    _matched = 0;
                    if (b == start[0])
                    {
                        _matched = 1;
                        runStart = i + 1;
                        continue;
                    }

                    runStart = i;
                }

                continue;
            }

            // inside a frame: its type, seq, length, payload and CRC
            _pending.Add(b);
            runStart = i + 1;
            if (_pending.Count == 4 && Length > LiveProtocol.MaxAnswerPayload)
            {
                Damaged++;
                _matched = 0;
                continue;
            }

            if (_pending.Count >= 4 && _pending.Count == 4 + Length + 4)
            {
                _matched = 0;
                var whole = _pending.ToArray();
                var crc = BinaryPrimitives.ReadUInt32LittleEndian(whole.AsSpan(4 + Length));
                if (crc != Crc32.Of(whole.AsSpan(0, 4 + Length)))
                {
                    Damaged++;
                    continue;
                }

                frame(new LiveFrame(whole[0], whole[1], whole[4..(4 + Length)]));
            }
        }

        if (_matched == 0 && runStart < bytes.Length)
        {
            text(bytes[runStart..]);
        }
    }

    private int Length => _pending[2] | (_pending[3] << 8);
}
