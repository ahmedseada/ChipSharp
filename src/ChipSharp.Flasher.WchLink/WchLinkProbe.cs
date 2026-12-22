using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.WchLink;

/// <summary>What went wrong with the WCH-LinkE or the chip behind it: what a <see cref="WchLinkException"/> carries, for
/// the flasher to say it in words the user can act on.</summary>
internal enum WchLinkFault
{
    /// <summary>The WCH-LinkE found no chip on its debug wire: it refused to attach (its error reply 0x55).</summary>
    NoChip,

    /// <summary>The WCH-LinkE refused a command other than the attach (an error reply).</summary>
    Refused,

    /// <summary>A reply that is not the one the command asks for.</summary>
    BadReply,

    /// <summary>An access to the chip's debug module failed on the wire: the chip stopped answering.</summary>
    WireFailed,

    /// <summary>The chip's debug module stayed busy.</summary>
    Busy,

    /// <summary>The chip's core did not halt when its debug module asked it to.</summary>
    NotHalted,

    /// <summary>An abstract command of the debug module failed (its cmderr).</summary>
    CommandFailed,

    /// <summary>The flash controller stayed locked after its keys were written.</summary>
    FlashLocked,

    /// <summary>The flash controller stayed busy.</summary>
    FlashTimeout,

    /// <summary>The flash controller refused to erase or write a page that is write-protected (its WRPRTERR).</summary>
    WriteProtected,
}

/// <summary>A failure of the WCH-LinkE, the chip's debug module or its flash, and what it was (<see cref="Fault"/>); the
/// message is the technical detail, which the flasher puts into its own words.</summary>
internal sealed class WchLinkException(WchLinkFault fault, string detail) : Exception(detail)
{
    public WchLinkFault Fault { get; } = fault;
}

/// <summary>What a WCH-Link says of itself (<see cref="WchLinkProbe.Info"/>): its firmware's version bytes, and which
/// WCH-Link it is (null when its firmware is too old to say).</summary>
/// <param name="Major">The firmware's first version byte.</param>
/// <param name="Minor">The firmware's second version byte.</param>
/// <param name="Variant">Which WCH-Link it is: 1 the plain WCH-Link (a CH549), 2 or 18 the WCH-LinkE (a CH32V305), 3 the
/// WCH-LinkS (a CH32V203), 5 or 133 the WCH-LinkW (a CH32V208); null when the firmware does not say.</param>
internal sealed record WchLinkInfo(byte Major, byte Minor, byte? Variant)
{
    /// <summary>The variant byte of the plain WCH-Link, on a CH549, which has no single-wire debug for the CH32V003.</summary>
    public const byte PlainVariant = 1;

    /// <summary>
    /// The firmware's version as WCH numbers it: the two bytes are a packed version, 16 * the first + the second, whose
    /// nibbles are the version ("2.8" stays 2.8; the bytes 2 and 22 are 3.6). wlink's <c>ProbeInfo::display_version</c>.
    /// </summary>
    public string Version
    {
        get
        {
            var packed = (16 * Major) + Minor;
            return string.Create(CultureInfo.InvariantCulture, $"{packed >> 4}.{packed & 15}");
        }
    }

    /// <summary>What it is called: "WCH-LinkE", "WCH-Link", "WCH-LinkS", "WCH-LinkW", or "WCH-Link" when it does not say.</summary>
    public string Name => Variant switch
    {
        2 or 18 => "WCH-LinkE",
        3 => "WCH-LinkS",
        5 or 133 => "WCH-LinkW",
        _ => "WCH-Link",
    };
}

/// <summary>
/// ChipSharp's client of the WCH-Link's own USB protocol, in its RISC-V mode (USB 1a86:8010, interface 0, the probe's).
/// A command goes to the bulk endpoint 1 (OUT, 0x01) as 0x81, the command's number, the payload's length and the payload;
/// its reply comes from the bulk endpoint 1 (IN, 0x81) as 0x82, the same number, the length and the reply's payload, or,
/// when the probe refuses it, as 0x81, a reason, a length and its bytes. The other pair of bulk endpoints (2, OUT 0x02 and
/// IN 0x82) carries WCH's own flash programs and the probe's memory read-outs, which ChipSharp does not use: it writes the
/// chip through the chip's debug module (<see cref="RiscvDebugModule"/>) with the debug-module access command alone.
/// <para>The commands it sends:</para>
/// <list type="bullet">
/// <item>13 1 (0x0d 0x01), the probe's information: its firmware's version bytes and which WCH-Link it is.</item>
/// <item>12 (0x0c), the debug wire's speed: the chip's family (9, the CH32V003) and the speed (1 the fastest, 6000 kHz;
/// 2 4000 kHz; 3 400 kHz); the reply is 1 when it took it.</item>
/// <item>13 2 (0x0d 0x02), attach: the probe reaches the chip on its single-wire debug (SWIO) and replies with the chip's
/// family and its 32-bit id (big-endian; 0x00300500 is the CH32V003F4P6), or refuses with 0x55 when no chip answers.</item>
/// <item>13 255 (0x0d 0xff), detach: the end of a session (a probe left attached may refuse the next attach).</item>
/// <item>8 (0x08), an access to the chip's debug module (DMI): the register's address, 4 bytes of data (big-endian) and
/// the operation (1 read, 2 write); the reply has the same layout, its last byte the status (0 done, 2 failed, 3 busy).</item>
/// <item>6 1 (0x06 0x01), the flash's read protection: the reply is 1 when protected, 2 when not; 6 2 (0x06 0x02) removes
/// it, which erases the chip's whole flash.</item>
/// </list>
/// Learnt from ch32-rs' wlink (https://github.com/ch32-rs/wlink, MIT OR Apache-2.0: src/probe.rs, the endpoints;
/// src/commands/mod.rs and src/commands/control.rs, the commands and their replies; src/operations.rs, the attach's
/// retries, the detach after a session and the unprotect's order; src/dmi.rs, the debug-module access's statuses) and from
/// ch32v003fun's minichlink (https://github.com/cnlohr/ch32v003fun, MIT: minichlink/pgm-wch-linke.c, the same commands,
/// the probe's replies, the refusal when nothing is attached); written here from those facts, not from their code.
/// </summary>
internal sealed class WchLinkProbe(IUsbLink link, Action<int> delay)
{
    /// <summary>The bulk endpoints the commands go to and their replies come from (0x01 and 0x81).</summary>
    public const int CommandOut = 1, CommandIn = 1;

    /// <summary>How long a command or its reply may take, in milliseconds (wlink's and minichlink's 5 seconds).</summary>
    public const int TimeoutMilliseconds = 5000;

    /// <summary>The chip family the CH32V003 is in the WCH-Link's commands (wlink's <c>RiscvChip::CH32V003</c>).</summary>
    public const byte Ch32v003Family = 9;

    /// <summary>The fastest speed of the debug wire, 6000 kHz (wlink's default, and minichlink's for the CH32V003).</summary>
    public const byte HighSpeed = 1;

    /// <summary>How many times an attach is tried, 100 milliseconds apart, before the probe is taken at its word (wlink's).</summary>
    public const int AttachTries = 4;

    private const byte Request = 0x81, Reply = 0x82;
    private const byte Control = 0x0d, Speed = 0x0c, Dmi = 0x08, Protection = 0x06;
    private const byte NotAttached = 0x55;
    private const byte DmiRead = 1, DmiWrite = 2;
    private const byte DmiDone = 0, DmiBusy = 3;

    /// <summary>How many times a debug-module access the chip answers "busy" is tried again, 1 millisecond apart.</summary>
    private const int BusyTries = 50;

    private readonly byte[] _reply = new byte[64];

    /// <summary>The probe's information (13 1).</summary>
    public WchLinkInfo Info()
    {
        var payload = Command(Control, [1]);
        if (payload.Length < 2)
        {
            throw BadReply("its information", payload);
        }

        return new WchLinkInfo(payload[0], payload[1], payload.Length >= 4 ? payload[2] : null);
    }

    /// <summary>
    /// Leaves out a reply a session before this one left unread (one stopped between a command and its reply), so that
    /// the first command's reply is its own: reads with a short timeout until nothing comes, as minichlink does on opening.
    /// </summary>
    public void Drain()
    {
        for (var i = 0; i < 4; i++)
        {
            try
            {
                link.Read(CommandIn, _reply, 10);
            }
            catch (UsbException e) when (e.Failure == UsbFailure.Timeout)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Attaches to the CH32V003 at the fastest speed (12, then 13 2), trying again 100 milliseconds apart as wlink does
    /// (the chip may be starting); returns the chip's family and id. Throws <see cref="WchLinkFault.NoChip"/> when it
    /// refuses each time.
    /// </summary>
    public (byte Family, uint ChipId) Attach()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Command(Speed, [Ch32v003Family, HighSpeed]);
                var payload = Command(Control, [2]);
                if (payload.Length != 5)
                {
                    throw BadReply("the attach", payload);
                }

                return (payload[0], BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(1)));
            }
            catch (WchLinkException e) when (e.Fault == WchLinkFault.NoChip && attempt < AttachTries)
            {
                delay(100);
            }
        }
    }

    /// <summary>Ends the session with the chip (13 255).</summary>
    public void Detach() => Command(Control, [0xff]);

    /// <summary>True when the chip's flash is read-protected (6 1 replies 1).</summary>
    public bool ReadProtected()
    {
        var payload = Command(Protection, [1]);
        return payload.Length >= 1 && payload[0] == 1;
    }

    /// <summary>Removes the flash's read protection (6 2), which erases the chip's whole flash.</summary>
    public void Unprotect() => Command(Protection, [2]);

    /// <summary>Reads the debug module's register <paramref name="address"/> (8, a read).</summary>
    public uint Read(byte address) => Access(address, 0, DmiRead);

    /// <summary>Writes <paramref name="value"/> into the debug module's register <paramref name="address"/> (8, a write).</summary>
    public void Write(byte address, uint value) => Access(address, value, DmiWrite);

    private uint Access(byte address, uint value, byte operation)
    {
        Span<byte> payload = [address, 0, 0, 0, 0, operation];
        BinaryPrimitives.WriteUInt32BigEndian(payload[1..], value);
        for (var attempt = 1; ; attempt++)
        {
            var reply = Command(Dmi, payload);
            if (reply.Length != 6)
            {
                throw BadReply("a debug-module access", reply);
            }

            var status = reply[5];
            var data = BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(1));
            if (status == DmiDone)
            {
                return data;
            }

            // wlink's "not attached": busy, all ones, from its register 125
            if (status == DmiBusy && !(data == uint.MaxValue && reply[0] == 0x7d) && attempt < BusyTries)
            {
                delay(1);
                continue;
            }

            throw new WchLinkException(status == DmiBusy && attempt >= BusyTries ? WchLinkFault.Busy : WchLinkFault.WireFailed,
                string.Create(CultureInfo.InvariantCulture,
                    $"the {(operation == DmiRead ? "read" : "write")} of debug register {address} ended in status {status}"));
        }
    }

    /// <summary>Sends the command <paramref name="command"/> with <paramref name="payload"/>, returns its reply's payload.</summary>
    private byte[] Command(byte command, ReadOnlySpan<byte> payload)
    {
        Span<byte> request = stackalloc byte[3 + payload.Length];
        request[0] = Request;
        request[1] = command;
        request[2] = (byte)payload.Length;
        payload.CopyTo(request[3..]);
        link.Write(CommandOut, request, TimeoutMilliseconds);

        var count = link.Read(CommandIn, _reply, TimeoutMilliseconds);
        var reply = _reply.AsSpan(0, count);
        if (count >= 3 && reply[0] == Request)
        {
            throw reply[1] == NotAttached
                ? new WchLinkException(WchLinkFault.NoChip, "the WCH-LinkE found no chip to attach to")
                : new WchLinkException(WchLinkFault.Refused, string.Create(CultureInfo.InvariantCulture,
                    $"it refused command {command} (reason {reply[1]})"));
        }

        if (count < 3 || reply[0] != Reply || reply[1] != command || reply[2] > count - 3)
        {
            throw BadReply(string.Create(CultureInfo.InvariantCulture, $"command {command}"), reply);
        }

        return reply.Slice(3, reply[2]).ToArray();
    }

    private static WchLinkException BadReply(string what, ReadOnlySpan<byte> reply)
    {
        var bytes = string.Join(" ", reply.ToArray().Select(b => b.ToString(CultureInfo.InvariantCulture)));
        return new WchLinkException(WchLinkFault.BadReply, string.Create(CultureInfo.InvariantCulture,
            $"its reply to {what} was {reply.Length} bytes: {bytes}"));
    }
}
