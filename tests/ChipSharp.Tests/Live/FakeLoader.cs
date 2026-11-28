using System.Buffers.Binary;
using System.Text;
using ChipSharp.Live;

namespace ChipSharp.Tests.Live;

/// <summary>
/// A link to a board in C#, for the host's tests: the live loader's protocol as chipsharp_live.c answers it (hello,
/// begin, the writes in order, verify, run, stop), on a store of <see cref="Capacity"/> bytes, with the program's console
/// text among the answers; and what a real line does wrong when asked: answers lost, frames damaged on the way.
/// </summary>
internal sealed class FakeLoader : ILiveLink
{
    private readonly LiveStreamParser _parser = new();
    private readonly Queue<byte> _toHost = new();
    private readonly object _gate = new();
    private byte[]? _upload;
    private int _received;
    private bool _verified;

    public string Name => "COM99";

    public uint Capacity { get; init; } = 4096;

    public uint Abi { get; init; } = 1;

    public int MaxWrite { get; init; } = 64;

    /// <summary>The program that runs (its bytes), and how many times one was started.</summary>
    public byte[]? Program { get; private set; }

    public int Starts { get; private set; }

    /// <summary>What verify refuses with (a refusal's number), or 0.</summary>
    public uint Refuse { get; set; }

    /// <summary>The answers to drop, by the command they answer: the nth of that type (from 1).</summary>
    public HashSet<(byte Type, int Nth)> LoseAnswer { get; } = [];

    /// <summary>The commands that arrive damaged (a nak for a bad frame), the nth of that type.</summary>
    public HashSet<(byte Type, int Nth)> Damage { get; } = [];

    /// <summary>Whether the board answers at all (false: firmware without the loader).</summary>
    public bool Answers { get; init; } = true;

    /// <summary>Every command that came, in order.</summary>
    public List<LiveFrame> Commands { get; } = [];

    private readonly Dictionary<byte, int> _counts = [];

    /// <summary>Text the program writes, sent to the host from now on.</summary>
    public void Print(string text)
    {
        lock (_gate)
        {
            foreach (var b in Encoding.UTF8.GetBytes(text))
            {
                _toHost.Enqueue(b);
            }

            Monitor.PulseAll(_gate);
        }
    }

    public void Write(ReadOnlySpan<byte> bytes)
    {
        _parser.Feed(bytes, _ => { }, Handle);
    }

    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        lock (_gate)
        {
            if (_toHost.Count == 0)
            {
                Monitor.Wait(_gate, timeout);
            }

            var count = 0;
            while (count < buffer.Length && _toHost.TryDequeue(out var b))
            {
                buffer[count++] = b;
            }

            return count;
        }
    }

    public void Dispose()
    {
    }

    private void Handle(LiveFrame command)
    {
        Commands.Add(command);
        var nth = _counts[command.Type] = _counts.GetValueOrDefault(command.Type) + 1;
        if (!Answers)
        {
            return;
        }

        if (Damage.Remove((command.Type, nth)))
        {
            Answer(LiveProtocol.Nak, command.Seq, Nak(LiveNak.Frame, 0));
            return;
        }

        var (type, payload) = command.Type switch
        {
            LiveProtocol.Hello => (LiveProtocol.Info, Info()),
            LiveProtocol.Begin => Begin(BinaryPrimitives.ReadUInt32LittleEndian(command.Payload)),
            LiveProtocol.Write => Written(command.Number(), command.Payload[4..]),
            LiveProtocol.Verify => Verify(),
            LiveProtocol.Run => Run(),
            LiveProtocol.Stop => (LiveProtocol.Ack, []),
            _ => (LiveProtocol.Nak, Nak(LiveNak.Command, command.Type)),
        };
        if (!LoseAnswer.Contains((command.Type, nth)))
        {
            Answer(type, command.Seq, payload);
        }
    }

    private byte[] Info()
    {
        var info = new byte[24];
        info[0] = LiveProtocol.Version;
        info[1] = (byte)LiveStoreKind.Flash;
        BinaryPrimitives.WriteUInt16LittleEndian(info.AsSpan(2), (ushort)MaxWrite);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(4), Capacity);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(8), Abi);
        if (Program is { } program)
        {
            info[12] = (byte)LiveState.Running;
            info[13] = (byte)LiveProgramSource.Uploaded;
            BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(16), (uint)program.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(20), BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(12)));
        }

        return info;
    }

    private (byte, byte[]) Begin(uint length)
    {
        _verified = false;
        if (length > Capacity)
        {
            return (LiveProtocol.Nak, Nak(LiveNak.TooBig, Capacity));
        }

        _upload = new byte[length];
        _received = 0;
        return (LiveProtocol.Ack, []);
    }

    private (byte, byte[]) Written(uint offset, byte[] bytes)
    {
        if (_upload is null)
        {
            return (LiveProtocol.Nak, Nak(LiveNak.Order, 0));
        }

        if (offset + bytes.Length == _received && offset < _received)
        {
            return (LiveProtocol.Ack, LiveProtocol.Number((uint)_received)); // the write before, again
        }

        if (offset != _received || offset + bytes.Length > _upload.Length)
        {
            return (LiveProtocol.Nak, Nak(LiveNak.Offset, (uint)_received));
        }

        bytes.CopyTo(_upload, offset);
        _received += bytes.Length;
        return (LiveProtocol.Ack, LiveProtocol.Number((uint)_received));
    }

    private (byte, byte[]) Verify()
    {
        if (_upload is null || _received != _upload.Length)
        {
            return (LiveProtocol.Nak, Nak(LiveNak.Order, (uint)_received));
        }

        if (Crc32.Of(_upload.AsSpan(BytecodeImage.HeaderSize)) != BinaryPrimitives.ReadUInt32LittleEndian(_upload.AsSpan(12)))
        {
            return (LiveProtocol.Nak, Nak(LiveNak.Crc, 0));
        }

        if (Refuse != 0)
        {
            return (LiveProtocol.Nak, Nak(LiveNak.Refused, Refuse));
        }

        _verified = true;
        return (LiveProtocol.Ack, []);
    }

    private (byte, byte[]) Run()
    {
        if (_verified)
        {
            Program = _upload;
            _verified = false;
            _upload = null;
        }

        if (Program is null)
        {
            return (LiveProtocol.Nak, Nak(LiveNak.Nothing, 0));
        }

        Starts++;
        return (LiveProtocol.Ack, []);
    }

    private static byte[] Nak(byte reason, uint number)
    {
        var payload = new byte[5];
        payload[0] = reason;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(1), number);
        return payload;
    }

    private void Answer(byte type, byte seq, byte[] payload)
    {
        lock (_gate)
        {
            foreach (var b in LiveProtocol.Encode(type, seq, payload))
            {
                _toHost.Enqueue(b);
            }

            Monitor.PulseAll(_gate);
        }
    }
}
