using System.Collections.Concurrent;
using System.Text;

namespace ChipSharp.Live;

/// <summary>
/// The host's end of the live loader's protocol on a link: a reader (a thread of its own) splits what the chip sends
/// into frames and the program's console output (<see cref="LiveStreamParser"/>), which goes to the output given, as
/// text (UTF-8, a char split between reads kept for the next); <see cref="Request"/> sends a command and waits for its
/// answer, sending it again when none comes in time or the chip says it arrived damaged.
/// </summary>
public sealed class LiveConnection : IDisposable
{
    private readonly ILiveLink _link;
    private readonly Action<string> _output;
    private readonly BlockingCollection<LiveFrame> _frames = [];
    private readonly LiveStreamParser _parser = new();
    private readonly Decoder _text = Encoding.UTF8.GetDecoder();
    private readonly Thread _reader;
    private readonly CancellationTokenSource _stop = new();
    private volatile Exception? _failure;
    private byte _seq;

    /// <summary>Starts reading <paramref name="link"/>; the program's console output goes to <paramref name="output"/>.</summary>
    public LiveConnection(ILiveLink link, Action<string> output)
    {
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _reader = new Thread(Read) { IsBackground = true, Name = "chipsharp live reader" };
        _reader.Start();
    }

    /// <summary>How long an answer may take before the command is sent again: long enough for a slow store (an AVR's
    /// EEPROM writes a 64-byte chunk in a quarter of a second).</summary>
    public TimeSpan AnswerTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How many times a command is sent before the host gives up.</summary>
    public int Attempts { get; init; } = 4;

    /// <summary>The link's name, e.g. COM5.</summary>
    public string Name => _link.Name;

    /// <summary>How many damaged frames the chip sent (dropped).</summary>
    public int Damaged => _parser.Damaged;

    /// <summary>
    /// Sends the command and returns its answer (an ack, a nak, or info): the frame with the command's seq. Sent again
    /// after <paramref name="timeout"/> (or <see cref="AnswerTimeout"/>) with no answer, or a nak for a damaged frame,
    /// <paramref name="attempts"/> times in all (or <see cref="Attempts"/>); null when no answer came.
    /// </summary>
    public LiveFrame? Request(byte type, ReadOnlySpan<byte> payload, TimeSpan? timeout = null, int? attempts = null,
        CancellationToken cancellationToken = default)
    {
        var seq = ++_seq;
        var frame = LiveProtocol.Encode(type, seq, payload);
        var wait = timeout ?? AnswerTimeout;
        LiveFrame? damaged = null;
        for (var attempt = 0; attempt < (attempts ?? Attempts); attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailed();
            _link.Write(frame);
            var deadline = DateTime.UtcNow + wait;
            while (true)
            {
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || !_frames.TryTake(out var answer, (int)Math.Ceiling(left.TotalMilliseconds), cancellationToken))
                {
                    break;
                }

                if (answer.Seq != seq || answer.Type is not (LiveProtocol.Ack or LiveProtocol.Nak or LiveProtocol.Info))
                {
                    continue; // an answer to a command sent before, which came too late
                }

                if (answer.Type == LiveProtocol.Nak && LiveNak.Parse(answer.Payload)?.Reason == LiveNak.Frame)
                {
                    damaged = answer;
                    break; // the command arrived damaged: again
                }

                return answer;
            }
        }

        ThrowIfFailed();
        return damaged;
    }

    /// <summary>Hello: the loader's info, or null when nothing answered (no loader on the board, or no board).</summary>
    public LiveInfo? Hello(TimeSpan? timeout = null, int? attempts = null, CancellationToken cancellationToken = default)
    {
        var answer = Request(LiveProtocol.Hello, [], timeout, attempts, cancellationToken);
        return answer?.Type == LiveProtocol.Info ? LiveInfo.Parse(answer.Payload) : null;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _reader.Join(TimeSpan.FromSeconds(2));
        _frames.Dispose();
        _stop.Dispose();
    }

    private void ThrowIfFailed()
    {
        if (_failure is { } failure)
        {
            throw failure is ChipSharp.Abstractions.ChipSharpException
                ? new ChipSharp.Abstractions.ChipSharpException(failure.Message, failure)
                : new InvalidOperationException(failure.Message, failure);
        }
    }

    private void Read()
    {
        var buffer = new byte[512];
        var chars = new char[1024];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var count = _link.Read(buffer, TimeSpan.FromMilliseconds(50));
                if (count == 0)
                {
                    continue;
                }

                _parser.Feed(buffer.AsSpan(0, count), text =>
                {
                    var length = _text.GetChars(text, chars, flush: false);
                    if (length > 0)
                    {
                        _output(new string(chars, 0, length));
                    }
                }, frame => _frames.Add(frame));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _failure = e;
        }
    }
}
