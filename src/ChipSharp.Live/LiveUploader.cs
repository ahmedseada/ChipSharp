using System.Diagnostics;
using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Live;

/// <summary>What an upload did: sent the image (and how long it took), or found it running already.</summary>
public sealed record LiveUploadResult(bool Sent, TimeSpan Took);

/// <summary>
/// An upload, as <see cref="LiveProtocol"/> has it: hello (what the loader takes), begin, the writes in order, verify,
/// run. The program before runs on until run, and stays on the board when anything fails. Every failure is a
/// <see cref="ChipSharpException"/> that says what happened and what to do (when the firmware cannot run the
/// program, re-flashing the interpreter firmware, which the message says how).
/// </summary>
public static class LiveUploader
{
    /// <summary>
    /// Uploads <paramref name="image"/> over <paramref name="connection"/>, to the loader whose hello answered
    /// <paramref name="info"/>, and runs it. An image the board runs already (the same length and CRC) is not sent again
    /// unless <paramref name="always"/>: it is started again instead. <paramref name="board"/> names the target in
    /// messages (e.g. "pico").
    /// </summary>
    public static LiveUploadResult Upload(LiveConnection connection, LiveInfo info, LiveImage image, string board,
        bool always = false, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(image);
        var clock = Stopwatch.StartNew();

        if (info.Protocol != LiveProtocol.Version)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The live loader on {connection.Name} speaks protocol version {info.Protocol}, and this chipsharp {LiveProtocol.Version}: " +
                $"flash the interpreter firmware this chipsharp makes (chipsharp flash --engine interpreter --live-loader -t {board} <program.dll>)."));
        }

        if ((uint)image.Length > info.Capacity)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The program is {image.Length} bytes of bytecode, and the board keeps {info.Capacity} at most (in its " +
                $"{info.StoreName}): make it smaller."));
        }

        // (the stable lists only grow: a firmware runs an image of its own ABI or an earlier one)
        if (info.Abi != 0 && image.Abi is { } abi && abi > info.Abi)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The program was compiled for ABI version {abi}, and the firmware on the board runs version {info.Abi}: " +
                $"{Reflash(board)}"));
        }

        if (!always && info.State != LiveState.NoProgram && info.ProgramLength == (uint)image.Length && info.ProgramCrc == image.Crc)
        {
            Expect(connection, LiveProtocol.Run, [], "run", board, cancellationToken);
            return new LiveUploadResult(false, clock.Elapsed);
        }

        Expect(connection, LiveProtocol.Begin, LiveProtocol.Number((uint)image.Length), "begin", board, cancellationToken);
        var chunk = Math.Max(1, info.MaxWrite);
        for (var offset = 0; offset < image.Length;)
        {
            var count = Math.Min(chunk, image.Length - offset);
            var answer = Answer(connection, LiveProtocol.Write,
                LiveProtocol.WritePayload((uint)offset, image.Bytes.AsSpan(offset, count)), "write", cancellationToken);
            if (answer.Type == LiveProtocol.Nak)
            {
                var nak = LiveNak.Parse(answer.Payload) ?? new LiveNak(0, 0);
                if (nak.Reason == LiveNak.Offset && nak.Number < (uint)offset)
                {
                    offset = (int)nak.Number; // a write the chip lost: from where it is
                    continue;
                }

                throw Failed("write", nak, board);
            }

            offset += count;
            progress?.Report(string.Create(CultureInfo.InvariantCulture, $"{offset} of {image.Length} bytes"));
        }

        Expect(connection, LiveProtocol.Verify, [], "verify", board, cancellationToken);
        Expect(connection, LiveProtocol.Run, [], "run", board, cancellationToken);
        return new LiveUploadResult(true, clock.Elapsed);
    }

    /// <summary>"Re-flash the interpreter firmware: chipsharp flash --engine interpreter --live-loader -t pico &lt;program.dll&gt;."</summary>
    public static string Reflash(string board) =>
        $"re-flash the interpreter firmware (chipsharp flash --engine interpreter --live-loader -t {board} <program.dll>), then run " +
        "chipsharp run --live again. The program before goes on running.";

    private static LiveFrame Answer(LiveConnection connection, byte type, ReadOnlySpan<byte> payload, string what,
        CancellationToken cancellationToken) =>
        connection.Request(type, payload, cancellationToken: cancellationToken)
        ?? throw new ChipSharpException(
            $"The board on {connection.Name} stopped answering (no answer to {what} after {connection.Attempts} tries): " +
            "was it reset or unplugged? The program before goes on running.");

    private static void Expect(LiveConnection connection, byte type, ReadOnlySpan<byte> payload, string what, string board,
        CancellationToken cancellationToken)
    {
        var answer = Answer(connection, type, payload, what, cancellationToken);
        if (answer.Type != LiveProtocol.Ack)
        {
            throw Failed(what, LiveNak.Parse(answer.Payload) ?? new LiveNak(0, 0), board);
        }
    }

    private static ChipSharpException Failed(string what, LiveNak nak, string board) => nak.IsRefusal
        ? new ChipSharpException($"The firmware on the board cannot run this program: {nak.Describe()}. To run it, {Reflash(board)}")
        : new ChipSharpException($"The upload failed at {what}: {nak.Describe()}. The program before goes on running.");

}
