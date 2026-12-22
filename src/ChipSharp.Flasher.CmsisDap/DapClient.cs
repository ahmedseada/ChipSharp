using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.CmsisDap;

/// <summary>
/// Where a probe's CMSIS-DAP v2 interface is: its number, its bulk OUT and IN endpoints (their numbers, 1 to 15), and the
/// most bytes of one USB packet on each (wMaxPacketSize).
/// </summary>
internal sealed record DapEndpoints(int Interface, int Out, int In, int OutPacket, int InPacket);

/// <summary>
/// ChipSharp's own client of the CMSIS-DAP protocol, version 2: each command is one packet written to the probe's bulk
/// OUT endpoint, and its response one packet read from its bulk IN endpoint, which starts with the command's number
/// (0xFF for a command the probe does not know). The commands here: DAP_Info (the probe's protocol version, its
/// capabilities, its packet size), DAP_Connect and DAP_Disconnect (SWD), DAP_SWJ_Clock, DAP_SWJ_Sequence (the line reset
/// and the JTAG-to-SWD switch), DAP_SWJ_Pins (the reset pin), DAP_TransferConfigure, DAP_Transfer and DAP_TransferBlock
/// (the debug port's and access port's registers), DAP_WriteABORT. A transfer the chip does not acknowledge, or answers
/// with a WAIT the probe gave up retrying or a FAULT, throws a <see cref="DapException"/>; the USB layer's own failures
/// come through as <see cref="UsbException"/>.
/// <para>
/// The protocol is Arm's CMSIS-DAP (ARM-software/CMSIS-DAP, Apache-2.0): its documentation's command reference
/// (arm-software.github.io/CMSIS-DAP, "CMSIS-DAP Commands": DAP_Info, DAP_Connect, DAP_Disconnect, DAP_TransferConfigure,
/// DAP_Transfer with its response's transfer count and value, the acknowledge in bits 2-0 and a protocol error in bit 3,
/// DAP_TransferBlock, DAP_WriteABORT, DAP_SWJ_Pins, DAP_SWJ_Clock, DAP_SWJ_Sequence), and its reference firmware, read for
/// the commands' numbers and the layouts of requests and responses (Firmware/Include/DAP.h; Firmware/Source/DAP.c: the
/// transfer count is of the transfers done; a read of an access port is posted, and the probe reads RDBUFF itself; after
/// the last write it reads RDBUFF to check it; a command it does not know is answered with the one byte 0xFF). The
/// zero-length packet after a command that fills whole USB packets but not the probe's packet is pyOCD's
/// (pyocd/probe/pydapaccess/interface/pyusb_v2_backend.py, Apache-2.0).
/// </para>
/// </summary>
internal sealed class DapClient
{
    // command numbers (DAP.h: ID_DAP_*)
    internal const byte InfoCommand = 0x00, ConnectCommand = 0x02, DisconnectCommand = 0x03, TransferConfigureCommand = 0x04;
    internal const byte TransferCommand = 0x05, TransferBlockCommand = 0x06, WriteAbortCommand = 0x08;
    internal const byte SwjPinsCommand = 0x10, SwjClockCommand = 0x11, SwjSequenceCommand = 0x12;

    /// <summary>A response's first byte when the probe does not know the command (ID_DAP_Invalid).</summary>
    internal const byte Invalid = 0xFF;

    /// <summary>A command's status when it went well (DAP_OK); DAP_ERROR is 0xFF.</summary>
    internal const byte Ok = 0x00;

    // DAP_Info's ids (DAP.h: DAP_ID_*)
    internal const byte ProtocolVersionId = 0x04, CapabilitiesId = 0xF0, PacketSizeId = 0xFF;

    /// <summary>DAP_Info's capabilities, byte 0, bit 0: the probe does SWD.</summary>
    internal const byte SwdCapability = 1;

    /// <summary>DAP_Connect's port for SWD (DAP_PORT_SWD); its response is the port connected, 0 for none.</summary>
    internal const byte SwdPort = 1;

    // a transfer request's bits (DAP_TRANSFER_APnDP, DAP_TRANSFER_RnW; A[3:2] in bits 3-2)
    internal const byte AccessPort = 1, ReadRequest = 2;

    // a transfer response's value: the acknowledge in bits 2-0, bit 3 a protocol error (DAP_TRANSFER_OK, _WAIT, _FAULT, _ERROR)
    internal const byte AckOk = 1, AckWait = 2, AckFault = 4, ProtocolError = 8;

    /// <summary>DAP_SWJ_Pins' bit for the reset pin, nRESET (DAP_SWJ_nRESET, bit 7).</summary>
    internal const byte ResetPin = 0x80;

    /// <summary>How long one USB transfer may take.</summary>
    public const int TimeoutMilliseconds = 3000;

    private readonly IUsbLink _link;
    private readonly DapEndpoints _endpoints;

    /// <param name="link">The probe opened, its CMSIS-DAP v2 interface claimed.</param>
    /// <param name="endpoints">That interface's bulk endpoints.</param>
    public DapClient(IUsbLink link, DapEndpoints endpoints)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(endpoints);
        _link = link;
        _endpoints = endpoints;
        PacketSize = endpoints.InPacket;
    }

    /// <summary>
    /// The most bytes of one command or response: the IN endpoint's packet size until <see cref="ReadPacketSize"/> has
    /// asked the probe (64 on a full-speed probe, 512 or 1024 on a high-speed one).
    /// </summary>
    public int PacketSize { get; private set; }

    /// <summary>DAP_Info (0x00, the id; the response the id's length, then its bytes): what the probe says of itself.</summary>
    public byte[] Info(byte id)
    {
        var response = Command([InfoCommand, id], "DAP_Info");
        var length = Math.Min(response[1], response.Length - 2);
        return response[2..(2 + length)];
    }

    /// <summary>DAP_Info's text (the protocol version "2.1.0", the product), without its terminating zero; "" when the probe has none.</summary>
    public string InfoText(byte id) => Encoding.ASCII.GetString(Info(id)).TrimEnd('\0').Trim();

    /// <summary>DAP_Info 0xFF (2 bytes): the probe's packet size, which <see cref="PacketSize"/> becomes (one below 64 is not believed).</summary>
    public int ReadPacketSize()
    {
        var size = Info(PacketSizeId);
        if (size.Length >= 2 && BinaryPrimitives.ReadUInt16LittleEndian(size) is var bytes and >= 64)
        {
            PacketSize = bytes;
        }

        return PacketSize;
    }

    /// <summary>DAP_Connect (0x02, the port): connects the probe's pins as SWD; returns the port it connected (<see cref="SwdPort"/>, or 0 for none).</summary>
    public int Connect(byte port) => Command([ConnectCommand, port], "DAP_Connect")[1];

    /// <summary>DAP_Disconnect (0x03): the probe lets go of the pins.</summary>
    public void Disconnect() => Status(Command([DisconnectCommand], "DAP_Disconnect"), "DAP_Disconnect");

    /// <summary>DAP_SWJ_Clock (0x11, the clock in Hz, 4 bytes): the SWD clock, as near <paramref name="hertz"/> as the probe can.</summary>
    public void Clock(int hertz)
    {
        Span<byte> request = stackalloc byte[5];
        request[0] = SwjClockCommand;
        BinaryPrimitives.WriteInt32LittleEndian(request[1..], hertz);
        Status(Command(request, "DAP_SWJ_Clock"), "DAP_SWJ_Clock");
    }

    /// <summary>
    /// DAP_TransferConfigure (0x04: idle cycles after each transfer, how many times a WAIT is retried, how many times a
    /// value match is: 1, 2 and 2 bytes).
    /// </summary>
    public void Configure(byte idleCycles, ushort waitRetries, ushort matchRetries)
    {
        byte[] request = [TransferConfigureCommand, idleCycles, (byte)waitRetries, (byte)(waitRetries >> 8),
            (byte)matchRetries, (byte)(matchRetries >> 8)];
        Status(Command(request, "DAP_TransferConfigure"), "DAP_TransferConfigure");
    }

    /// <summary>DAP_SWJ_Sequence (0x12, the bit count, 0 for 256, then the bits, least significant first): bits clocked out on SWDIO.</summary>
    public void Sequence(int bits, ReadOnlySpan<byte> data)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bits, 256);
        var request = new byte[2 + (bits + 7) / 8];
        request[0] = SwjSequenceCommand;
        request[1] = (byte)bits;
        data[..(request.Length - 2)].CopyTo(request.AsSpan(2));
        Status(Command(request, "DAP_SWJ_Sequence"), "DAP_SWJ_Sequence");
    }

    /// <summary>
    /// DAP_SWJ_Pins (0x10: the pins' values, which of them to drive, how long to wait for them in microseconds): drives the
    /// pins <paramref name="select"/> names to <paramref name="output"/>'s values; returns what the pins read.
    /// </summary>
    public byte Pins(byte output, byte select, uint waitMicroseconds)
    {
        Span<byte> request = stackalloc byte[7];
        request[0] = SwjPinsCommand;
        request[1] = output;
        request[2] = select;
        BinaryPrimitives.WriteUInt32LittleEndian(request[3..], waitMicroseconds);
        return Command(request, "DAP_SWJ_Pins")[1];
    }

    /// <summary>DAP_WriteABORT (0x08, the DAP index 0, the word): writes the debug port's ABORT register.</summary>
    public void WriteAbort(uint value)
    {
        Span<byte> request = stackalloc byte[6];
        request[0] = WriteAbortCommand;
        BinaryPrimitives.WriteUInt32LittleEndian(request[2..], value);
        Status(Command(request, "DAP_WriteABORT"), "DAP_WriteABORT");
    }

    /// <summary>
    /// DAP_Transfer (0x05, the DAP index 0, the count, then each transfer: its request byte, and for a write its word):
    /// the transfers in order; returns the words read, in order. The response gives how many transfers were done and how
    /// the last went; one that did not go well throws a <see cref="DapException"/> (<see cref="DapException.Done"/> the
    /// transfers done before it).
    /// </summary>
    public uint[] Transfer(IReadOnlyList<(byte Request, uint Value)> transfers)
    {
        var reads = transfers.Count(transfer => (transfer.Request & ReadRequest) != 0);
        var request = new byte[3 + transfers.Sum(transfer => (transfer.Request & ReadRequest) != 0 ? 1 : 5)];
        request[0] = TransferCommand;
        request[2] = (byte)transfers.Count;
        var at = 3;
        foreach (var (kind, value) in transfers)
        {
            request[at++] = kind;
            if ((kind & ReadRequest) == 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(at), value);
                at += 4;
            }
        }

        var response = Command(request, "DAP_Transfer", 3);
        Check(response[1], response[2], transfers.Count, "DAP_Transfer");
        Need(response, 3 + 4 * reads, "DAP_Transfer");
        var words = new uint[reads];
        for (var i = 0; i < reads; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(3 + 4 * i));
        }

        return words;
    }

    /// <summary>
    /// DAP_TransferBlock (0x06, the DAP index 0, the count in 2 bytes, one request byte, then for a write the words): one
    /// register read <paramref name="data"/>'s length times into it (an access port's DRW, the address incrementing).
    /// </summary>
    public void ReadBlock(byte register, Span<uint> data)
    {
        byte[] request = [TransferBlockCommand, 0, (byte)data.Length, (byte)(data.Length >> 8), (byte)(register | ReadRequest)];
        var response = Command(request, "DAP_TransferBlock", 4);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(1)), response[3], data.Length, "DAP_TransferBlock");
        Need(response, 4 + 4 * data.Length, "DAP_TransferBlock");
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(4 + 4 * i));
        }
    }

    /// <summary>DAP_TransferBlock, writing: one register written with each of <paramref name="data"/>'s words, in order.</summary>
    public void WriteBlock(byte register, ReadOnlySpan<uint> data)
    {
        var request = new byte[5 + 4 * data.Length];
        request[0] = TransferBlockCommand;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(2), (ushort)data.Length);
        request[4] = (byte)(register & ~ReadRequest);
        for (var i = 0; i < data.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(5 + 4 * i), data[i]);
        }

        var response = Command(request, "DAP_TransferBlock", 4);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(1)), response[3], data.Length, "DAP_TransferBlock");
    }

    /// <summary>The most words one DAP_TransferBlock reads: its response (4 bytes, then the words) fills at most a packet.</summary>
    public int MostRead => (PacketSize - 4) / 4;

    /// <summary>The most words one DAP_TransferBlock writes: its request (5 bytes, then the words) fills at most a packet.</summary>
    public int MostWritten => (PacketSize - 5) / 4;

    /// <summary>
    /// The words to read in one DAP_TransferBlock, at most <paramref name="wanted"/>: as many as a packet holds, one fewer
    /// when the response would end on a USB packet's end short of the probe's packet (whose end the probe would have to
    /// mark with a zero-length packet, which not every probe sends).
    /// </summary>
    public int ReadCount(int wanted)
    {
        var count = Math.Min(wanted, MostRead);
        var bytes = 4 + 4 * count;
        return count > 1 && bytes < PacketSize && bytes % _endpoints.InPacket == 0 ? count - 1 : count;
    }

    /// <summary>
    /// One command and its response: the command written (followed by a zero-length packet when it fills whole USB packets
    /// but not the probe's packet: pyOCD's rule), the response read whole (a zero-length packet before it skipped); a
    /// response to another command is a <see cref="DapException"/>: one that starts with 0xFF a command the probe does not
    /// know.
    /// </summary>
    private byte[] Command(ReadOnlySpan<byte> request, string name, int least = 2)
    {
        if (request.Length > PacketSize)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"A CMSIS-DAP command of {request.Length} bytes is longer than the probe's packet ({PacketSize})."), nameof(request));
        }

        _link.Write(_endpoints.Out, request, TimeoutMilliseconds);
        if (request.Length < PacketSize && request.Length % _endpoints.OutPacket == 0)
        {
            _link.Write(_endpoints.Out, [], TimeoutMilliseconds);
        }

        var packet = _endpoints.InPacket;
        var buffer = new byte[(Math.Max(PacketSize, packet) + packet - 1) / packet * packet];
        var count = _link.Read(_endpoints.In, buffer, TimeoutMilliseconds);
        if (count == 0)
        {
            count = _link.Read(_endpoints.In, buffer, TimeoutMilliseconds);
        }

        if (count > 0 && buffer[0] != request[0])
        {
            // the reference firmware answers a command it does not know with the one byte 0xFF
            throw buffer[0] == Invalid
                ? new DapException(DapFailure.Unknown, name, $"the CMSIS-DAP probe does not know the command {name}")
                : new DapException(DapFailure.Other, name, string.Create(CultureInfo.InvariantCulture,
                    $"the CMSIS-DAP probe answered {name} with the response to another command ({buffer[0]})"));
        }

        var response = buffer[..count];
        Need(response, least, name);
        return response;
    }

    /// <summary>A response shorter than <paramref name="length"/> bytes was cut short: a USB failure, which ends the flash.</summary>
    private static void Need(byte[] response, int length, string name)
    {
        if (response.Length < length)
        {
            throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                $"the CMSIS-DAP probe's response to {name} was cut short ({response.Length} of {length} bytes)"));
        }
    }

    private static void Status(byte[] response, string name)
    {
        if (response[1] != Ok)
        {
            throw new DapException(DapFailure.Refused, name, $"the CMSIS-DAP probe refused {name} (DAP_ERROR)");
        }
    }

    /// <summary>A transfer's response: <paramref name="done"/> transfers done of <paramref name="wanted"/>, the last one's <paramref name="value"/>.</summary>
    private static void Check(int done, byte value, int wanted, string name)
    {
        if (done == wanted && value == AckOk)
        {
            return;
        }

        var failure = (value & ProtocolError) != 0 ? DapFailure.Garbled
            : (value & 7) switch
            {
                AckWait => DapFailure.Wait,
                AckFault => DapFailure.Fault,
                AckOk => DapFailure.Other,
                7 or 0 => DapFailure.NoAnswer,
                _ => DapFailure.Garbled,
            };
        var what = failure switch
        {
            DapFailure.Wait => "only WAITs from the chip (its bus stayed busy)",
            DapFailure.Fault => "a FAULT from the chip (its bus refused the access)",
            DapFailure.NoAnswer => "no answer from the chip (no acknowledge on SWDIO)",
            DapFailure.Garbled => "a garbled answer from the chip (an SWD parity or protocol error)",
            _ => string.Create(CultureInfo.InvariantCulture, $"{done} of {wanted} transfers done"),
        };
        throw new DapException(failure, name, $"the CMSIS-DAP probe's {name} got {what}", done);
    }
}

/// <summary>How a CMSIS-DAP command or one of its SWD transfers failed (<see cref="DapException.Failure"/>).</summary>
internal enum DapFailure
{
    /// <summary>The chip answered WAIT more times than the probe retries (DAP_TransferConfigure).</summary>
    Wait,

    /// <summary>The chip answered FAULT: its bus refused the access (the debug port's sticky error flag is then set).</summary>
    Fault,

    /// <summary>Nothing acknowledged the transfer: no chip on the wires, or one that does not answer.</summary>
    NoAnswer,

    /// <summary>The answer was not a valid one: a parity error in the data, an acknowledge that is none of OK, WAIT and FAULT.</summary>
    Garbled,

    /// <summary>The probe answered the command with DAP_ERROR.</summary>
    Refused,

    /// <summary>The probe does not know the command (its response started with 0xFF).</summary>
    Unknown,

    /// <summary>Anything else: a response to another command, a short transfer count.</summary>
    Other,
}

/// <summary>A CMSIS-DAP command that failed, or an SWD transfer the chip did not answer well: <see cref="Failure"/> says how.</summary>
internal sealed class DapException(DapFailure failure, string command, string message, int done = 0) : IOException(message)
{
    public DapFailure Failure { get; } = failure;

    /// <summary>The command's name: "DAP_Transfer".</summary>
    public string Command { get; } = command;

    /// <summary>For a transfer: how many of its transfers were done before the one that failed.</summary>
    public int Done { get; } = done;
}
