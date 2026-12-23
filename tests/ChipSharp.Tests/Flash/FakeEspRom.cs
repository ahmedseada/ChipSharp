using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Flasher.Esptool.Loader;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// An Espressif chip's ROM loader in its download mode, as the esptool documentation's "Serial Protocol" chapter describes
/// it, at the other end of ChipSharp's own client (<see cref="EspRomLoader"/>): SLIP frames (0xC0 ... 0xC0, 0xDB 0xDC for a
/// 0xC0 inside, 0xDB 0xDD for a 0xDB), each request a 0x00, the command, the data's length, a checksum and the data; each
/// answer a 0x01, the command, the length, a value and the data, which ends with the status bytes (4; 2 on the ESP8266).
/// It answers SYNC eight times, READ_REG of the magic word, GET_SECURITY_INFO with its chip id (the ESP32's and the
/// ESP8266's ROMs refuse it, error 0x05), SPI_ATTACH, SPI_SET_PARAMS, CHANGE_BAUDRATE, FLASH_BEGIN and FLASH_DATA (each
/// block's checksum checked: 0xEF with each byte xored in), FLASH_DEFL_BEGIN and FLASH_DEFL_DATA (the zlib stream inflated
/// into the flash once it is whole), SPI_FLASH_MD5 (32 hex digits, as the ROM gives them); every other command it refuses
/// (error 0x05). It keeps every request, the flash (4 MB of 0xFF), and what each FLASH_BEGIN asked.
/// </summary>
internal sealed class FakeEspRom(EspLoaderChip chip) : ISerialDevice
{
    public const byte FlashBegin = 0x02, FlashData = 0x03, Sync = 0x08, ReadReg = 0x0A, SpiSetParams = 0x0B, SpiAttach = 0x0D,
        ChangeBaudrate = 0x0F, FlashDeflBegin = 0x10, FlashDeflData = 0x11, SpiFlashMd5 = 0x13, GetSecurityInfo = 0x14;

    private readonly List<byte> _frame = [];
    private bool _inFrame;
    private bool _escaped;
    private List<byte>? _deflate;
    private int _deflateBlocks;
    private uint _offset;

    public EspLoaderChip Chip { get; } = chip;

    /// <summary>The chip's flash.</summary>
    public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, 4 * 1024 * 1024).ToArray();

    /// <summary>Every request, in order: its command, checksum and data.</summary>
    public List<(byte Command, uint Checksum, byte[] Data)> Requests { get; } = [];

    /// <summary>The words of each FLASH_BEGIN and FLASH_DEFL_BEGIN: erase size, blocks, block size, offset (and "encrypted").</summary>
    public List<uint[]> Begins { get; } = [];

    /// <summary>False while the chip is not in its download mode: it answers nothing.</summary>
    public bool Listening { get; set; } = true;

    /// <summary>Commands it answers with an error (the status 1 and this error code).</summary>
    public Dictionary<byte, byte> Refuse { get; } = [];

    /// <summary>The MD5 it gives instead of the flash's, when set (a write that went wrong).</summary>
    public string? Md5 { get; set; }

    /// <summary>The MD5 answer's bytes as they are, when set (a flasher stub's 16 raw bytes, or a wrong length).</summary>
    public byte[]? Md5Raw { get; set; }

    /// <summary>Bytes it sends before its first answer (the ROM's boot text, which the client skips).</summary>
    public byte[] BootText { get; set; } = [];

    /// <summary>The commands it got, by name, in order: "SYNC READ_REG ...".</summary>
    public string Commands => string.Join(' ', Requests.Select(request => Name(request.Command)));

    /// <summary>The DTR and RTS changes, as the reset sequences make them.</summary>
    public List<(bool? Dtr, bool? Rts)> LineChanges { get; } = [];

    /// <summary>The speeds the port was set to.</summary>
    public List<int> Bauds { get; } = [];

    public void Lines(bool? dtr, bool? rts) => LineChanges.Add((dtr, rts));

    public void Baud(int baud) => Bauds.Add(baud);

    public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
    {
        foreach (var b in bytes)
        {
            if (!_inFrame)
            {
                if (b == Slip.End)
                {
                    _inFrame = true;
                    _frame.Clear();
                }

                continue;
            }

            if (b == Slip.End)
            {
                if (_frame.Count == 0)
                {
                    continue;
                }

                _inFrame = false;
                Handle([.. _frame], send);
                continue;
            }

            if (_escaped)
            {
                _escaped = false;
                _frame.Add(b == Slip.EscapedEnd ? Slip.End : Slip.Escape);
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

    private void Handle(byte[] packet, Action<byte[]> send)
    {
        if (!Listening || packet.Length < 8 || packet[0] != 0x00)
        {
            return;
        }

        var command = packet[1];
        var length = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(2));
        var checksum = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4));
        var data = packet.AsSpan(8, Math.Min(length, packet.Length - 8)).ToArray();
        Requests.Add((command, checksum, data));
        if (BootText.Length > 0)
        {
            send(BootText);
            BootText = [];
        }

        if (Refuse.TryGetValue(command, out var refusal))
        {
            Answer(send, command, 0, [], status: 1, error: refusal);
            return;
        }

        switch (command)
        {
            case Sync:
                for (var i = 0; i < 8; i++)
                {
                    Answer(send, Sync, 0, []);
                }

                break;
            case ReadReg:
                var address = Word(data, 0);
                Answer(send, ReadReg, address == EspLoaderChip.MagicAddress ? Chip.Magic ?? 0x12345678u : 0, []);
                break;
            case GetSecurityInfo:
                if (Chip.ChipId is not { } id || Chip.Magic is not null)
                {
                    Answer(send, command, 0, [], status: 1, error: 0x05);
                    break;
                }

                var info = new byte[20];
                BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(12), (uint)id);
                Answer(send, command, 0, info);
                break;
            case SpiAttach or SpiSetParams or ChangeBaudrate:
                Answer(send, command, 0, []);
                break;
            case FlashBegin:
                Begins.Add(Words(data));
                _offset = Word(data, 12);
                Answer(send, command, 0, []);
                break;
            case FlashData:
                var block = data.AsSpan(16);
                if (Sum(block) != checksum)
                {
                    Answer(send, command, 0, [], status: 1, error: 0x07);
                    break;
                }

                var sequence = Word(data, 4);
                var size = (int)Word(data, 0);
                block[..size].CopyTo(Flash.AsSpan((int)(_offset + sequence * size)));
                Answer(send, command, 0, []);
                break;
            case FlashDeflBegin:
                Begins.Add(Words(data));
                _offset = Word(data, 12);
                _deflate = [];
                _deflateBlocks = (int)Word(data, 4);
                Answer(send, command, 0, []);
                break;
            case FlashDeflData:
                var compressed = data.AsSpan(16);
                if (Sum(compressed) != checksum || _deflate is null)
                {
                    Answer(send, command, 0, [], status: 1, error: 0x07);
                    break;
                }

                _deflate.AddRange(compressed[..(int)Word(data, 0)].ToArray());
                if (--_deflateBlocks == 0)
                {
                    using var zlib = new ZLibStream(new MemoryStream([.. _deflate]), CompressionMode.Decompress);
                    using var inflated = new MemoryStream();
                    zlib.CopyTo(inflated);
                    inflated.ToArray().CopyTo(Flash, (int)_offset);
                    _deflate = null;
                }

                Answer(send, command, 0, []);
                break;
            case SpiFlashMd5:
                var (from, count) = (Word(data, 0), Word(data, 4));
                var md5 = Md5 ?? Convert.ToHexStringLower(MD5.HashData(Flash.AsSpan((int)from, (int)count)));
                Answer(send, command, 0, Md5Raw ?? Encoding.ASCII.GetBytes(md5));
                break;
            default:
                Answer(send, command, 0, [], status: 1, error: 0x05);
                break;
        }
    }

    /// <summary>An answer: 0x01, the command, the data's length, the value, the data and the status bytes; one SLIP frame.</summary>
    private void Answer(Action<byte[]> send, byte command, uint value, byte[] data, byte status = 0, byte error = 0)
    {
        var statusBytes = new byte[Chip.StatusLength];
        statusBytes[0] = status;
        statusBytes[1] = error;
        var body = data.Concat(statusBytes).ToArray();
        var packet = new byte[8 + body.Length];
        packet[0] = 0x01;
        packet[1] = command;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), (ushort)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), value);
        body.CopyTo(packet, 8);
        send(Slip.Encode(packet));
    }

    public static uint Sum(ReadOnlySpan<byte> data)
    {
        uint sum = 0xEF;
        foreach (var b in data)
        {
            sum ^= b;
        }

        return sum;
    }

    private static uint Word(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));

    private static uint[] Words(byte[] data) => [.. Enumerable.Range(0, data.Length / 4).Select(i => Word(data, 4 * i))];

    public static string Name(byte command) => command switch
    {
        FlashBegin => "FLASH_BEGIN",
        FlashData => "FLASH_DATA",
        Sync => "SYNC",
        ReadReg => "READ_REG",
        SpiSetParams => "SPI_SET_PARAMS",
        SpiAttach => "SPI_ATTACH",
        ChangeBaudrate => "CHANGE_BAUDRATE",
        FlashDeflBegin => "FLASH_DEFL_BEGIN",
        FlashDeflData => "FLASH_DEFL_DATA",
        SpiFlashMd5 => "SPI_FLASH_MD5",
        GetSecurityInfo => "GET_SECURITY_INFO",
        _ => $"0x{command:X2}",
    };
}
