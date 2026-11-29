using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// A client of QEMU's machine protocol (QMP: a line of JSON each way) with what the QEMU runner needs of it: the
/// instructions the CPUs have run (query-replay's icount, with -icount), the events (SHUTDOWN says why QEMU stopped:
/// "guest-reset" when the chip reset itself), and quit.
/// </summary>
internal sealed class QmpClient : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly ConcurrentQueue<JsonNode> _events = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly TaskCompletionSource _greeted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _reader;
    private int _id;

    private QmpClient(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
        _reader = Task.Run(ReadAsync);
    }

    /// <summary>The events QEMU sent, in order (each with "event", "data" and "timestamp").</summary>
    public IReadOnlyList<JsonNode> Events => [.. _events];

    /// <summary>Why QEMU shut down, as its SHUTDOWN event said ("guest-reset", "host-qmp-quit", ...); null before.</summary>
    public string? ShutdownReason =>
        Events.LastOrDefault(e => (string?)e["event"] == "SHUTDOWN")?["data"]?["reason"]?.GetValue<string>();

    /// <summary>Waits for QEMU's greeting and leaves the negotiation mode.</summary>
    public static async Task<QmpClient> ConnectAsync(Socket socket, TimeSpan timeout)
    {
        var client = new QmpClient(socket);
        await client._greeted.Task.WaitAsync(timeout);
        await client.ExecuteAsync("qmp_capabilities", timeout);
        return client;
    }

    /// <summary>Runs a command and returns its "return"; QEMU's "error" becomes an exception.</summary>
    public async Task<JsonNode?> ExecuteAsync(string command, TimeSpan timeout, JsonObject? arguments = null)
    {
        var id = Interlocked.Increment(ref _id);
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        var request = new JsonObject { ["execute"] = command, ["id"] = id };
        if (arguments is not null)
        {
            request["arguments"] = arguments;
        }

        await _writing.WaitAsync();
        try
        {
            await _stream.WriteAsync(Encoding.UTF8.GetBytes(request.ToJsonString() + "\n"));
        }
        finally
        {
            _writing.Release();
        }

        try
        {
            return await answer.Task.WaitAsync(timeout);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>The instructions the CPUs have run since QEMU started (with -icount; 0 without).</summary>
    public async Task<long> IcountAsync(TimeSpan timeout) =>
        (await ExecuteAsync("query-replay", timeout))?["icount"]?.GetValue<long>() ?? 0;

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

    private async Task ReadAsync()
    {
        try
        {
            using var reader = new StreamReader(_stream, Encoding.UTF8, leaveOpen: true);
            while (await reader.ReadLineAsync() is { } line)
            {
                JsonNode? message;
                try
                {
                    message = JsonNode.Parse(line);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (message is null)
                {
                    continue;
                }

                if (message["QMP"] is not null)
                {
                    _greeted.TrySetResult();
                }
                else if (message["event"] is not null)
                {
                    _events.Enqueue(message);
                }
                else if (message["id"]?.GetValue<int>() is { } id && _pending.TryGetValue(id, out var answer))
                {
                    if (message["error"] is { } error)
                    {
                        answer.TrySetException(new InvalidOperationException($"QMP: {error.ToJsonString()}"));
                    }
                    else
                    {
                        answer.TrySetResult(message["return"]);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
        }
        finally
        {
            _greeted.TrySetException(new IOException("QEMU closed its QMP socket."));
            foreach (var answer in _pending.Values)
            {
                answer.TrySetException(new IOException("QEMU closed its QMP socket."));
            }
        }
    }
}
