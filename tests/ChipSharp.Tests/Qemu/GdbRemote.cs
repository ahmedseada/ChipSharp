using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// A client of QEMU's gdbstub, GDB's remote serial protocol over a socket, with what the QEMU runner needs of it: no-ack
/// mode, software breakpoints (Z0), continue and interrupt, and reads of a register (p) or of memory (m). The CPU stops are
/// GDB's stop replies, "T05thread:p01.01;" (a breakpoint) or "T02..." (the interrupt), as QEMU sends them.
/// </summary>
internal sealed class GdbRemote : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly Channel<string> _packets = Channel.CreateUnbounded<string>();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Task _reader;
    private bool _acks = true;

    public GdbRemote(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
        _reader = Task.Run(ReadAsync);
    }

    /// <summary>The stub's features, then no-ack mode (a socket loses nothing).</summary>
    public async Task StartAsync(TimeSpan timeout)
    {
        await CommandAsync("qSupported:multiprocess+", timeout);
        if (await CommandAsync("QStartNoAckMode", timeout) == "OK")
        {
            _acks = false;
        }
    }

    /// <summary>Sends <paramref name="packet"/> and waits for the reply; null when the stub went away first.</summary>
    public async Task<string?> CommandAsync(string packet, TimeSpan timeout)
    {
        await SendAsync(packet);
        return await ReceiveAsync(timeout);
    }

    /// <summary>Sends <paramref name="packet"/> as $packet#checksum.</summary>
    public async Task SendAsync(string packet)
    {
        var checksum = packet.Aggregate(0, (sum, c) => (sum + c) & 0xFF);
        await WriteAsync(Encoding.ASCII.GetBytes($"${packet}#{checksum:x2}"));
    }

    /// <summary>The next packet the stub sends (a reply, or a stop reply after "c"); null when it went away.</summary>
    public async Task<string?> ReceiveAsync(TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            return await _packets.Reader.ReadAsync(cancel.Token);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"QEMU's gdbstub sent nothing for {timeout.TotalSeconds} s.");
        }
    }

    /// <summary>The next packet if one is there already or comes within <paramref name="wait"/>; else null.</summary>
    public async Task<(bool Got, string? Packet)> TryReceiveAsync(TimeSpan wait)
    {
        if (_packets.Reader.TryRead(out var ready))
        {
            return (true, ready);
        }

        using var cancel = new CancellationTokenSource(wait);
        try
        {
            return (true, await _packets.Reader.ReadAsync(cancel.Token));
        }
        catch (ChannelClosedException)
        {
            return (true, null);
        }
        catch (OperationCanceledException)
        {
            return (false, null);
        }
    }

    /// <summary>Stops the running CPUs (GDB's Ctrl-C); the stub answers with a stop reply.</summary>
    public Task InterruptAsync() => WriteAsync([0x03]);

    /// <summary>Puts a breakpoint at <paramref name="address"/> (QEMU's own, not a BREAK written to memory).</summary>
    public async Task BreakAtAsync(uint address, TimeSpan timeout) =>
        Expect("OK", await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"Z0,{address:x},3"), timeout), "Z0");

    public async Task ClearBreakAsync(uint address, TimeSpan timeout) =>
        Expect("OK", await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"z0,{address:x},3"), timeout), "z0");

    /// <summary>Register <paramref name="number"/> of the CPU that stopped (the core's GDB numbering: 0 is PC).</summary>
    public async Task<uint> ReadRegisterAsync(int number, TimeSpan timeout)
    {
        var reply = await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"p{number:x}"), timeout);
        return reply is { Length: 8 }
            ? BinaryPrimitives.ReadUInt32LittleEndian(Convert.FromHexString(reply))
            : throw new InvalidOperationException($"QEMU's gdbstub answered 'p{number:x}' with '{reply}'.");
    }

    /// <summary>The CPUs, as the stub names its threads ("p01.01", "p01.02": one per CPU, the PRO CPU first).</summary>
    public async Task<IReadOnlyList<string>> ThreadsAsync(TimeSpan timeout)
    {
        var threads = new List<string>();
        for (var reply = await CommandAsync("qfThreadInfo", timeout); reply is ['m', ..]; reply = await CommandAsync("qsThreadInfo", timeout))
        {
            threads.AddRange(reply[1..].Split(',', StringSplitOptions.RemoveEmptyEntries));
        }

        return threads;
    }

    /// <summary>Makes <paramref name="thread"/> (a CPU) the one the register and memory packets are about.</summary>
    public async Task SelectAsync(string thread, TimeSpan timeout) => Expect("OK", await CommandAsync("Hg" + thread, timeout), "Hg");

    public async Task WriteRegisterAsync(int number, uint value, TimeSpan timeout)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        Expect("OK", await CommandAsync(string.Create(CultureInfo.InvariantCulture,
            $"P{number:x}={Convert.ToHexString(bytes).ToLowerInvariant()}"), timeout), "P");
    }

    /// <summary>Writes memory as the CPU sees it (ROM too: QEMU's debug writes reach it).</summary>
    public async Task WriteMemoryAsync(uint address, byte[] bytes, TimeSpan timeout) =>
        Expect("OK", await CommandAsync(string.Create(CultureInfo.InvariantCulture,
            $"M{address:x},{bytes.Length:x}:{Convert.ToHexString(bytes).ToLowerInvariant()}"), timeout), "M");

    public async Task<byte[]> ReadMemoryAsync(uint address, int length, TimeSpan timeout)
    {
        var reply = await CommandAsync(string.Create(CultureInfo.InvariantCulture, $"m{address:x},{length:x}"), timeout);
        return reply is not null && reply.Length == 2 * length && !reply.StartsWith('E')
            ? Convert.FromHexString(reply)
            : throw new InvalidOperationException($"QEMU's gdbstub answered 'm{address:x},{length:x}' with '{reply}'.");
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        await _stream.DisposeAsync();
        try
        {
            await _reader;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
        }

        _writing.Dispose();
    }

    private static void Expect(string expected, string? reply, string what)
    {
        if (reply != expected)
        {
            throw new InvalidOperationException($"QEMU's gdbstub answered '{what}' with '{reply}'.");
        }
    }

    private async Task WriteAsync(byte[] bytes)
    {
        await _writing.WaitAsync();
        try
        {
            await _stream.WriteAsync(bytes);
        }
        finally
        {
            _writing.Release();
        }
    }

    // $data#xx packets; the stub's '+' and '-' between them are acks, of no use here
    private async Task ReadAsync()
    {
        var buffer = new byte[4096];
        var packet = new StringBuilder();
        var state = 0; // 0: between packets, 1: in a packet, 2 and 3: the checksum's two digits
        try
        {
            while (true)
            {
                var count = await _stream.ReadAsync(buffer);
                if (count == 0)
                {
                    break;
                }

                for (var i = 0; i < count; i++)
                {
                    var c = (char)buffer[i];
                    switch (state)
                    {
                        case 0 when c == '$':
                            packet.Clear();
                            state = 1;
                            break;
                        case 1 when c == '#':
                            state = 2;
                            break;
                        case 1:
                            packet.Append(c);
                            break;
                        case 2:
                            state = 3;
                            break;
                        case 3:
                            state = 0;
                            if (_acks)
                            {
                                await WriteAsync("+"u8.ToArray());
                            }

                            _packets.Writer.TryWrite(packet.ToString());
                            break;
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
        }
        finally
        {
            _packets.Writer.TryComplete();
        }
    }
}
