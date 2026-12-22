using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Esptool.Loader;

/// <summary>How the chip is put into its ROM's download mode before the loader is talked to.</summary>
public enum EspReset
{
    /// <summary>Not at all: it is in download mode already (a TCP serial port: QEMU started in it; or the buttons).</summary>
    None,

    /// <summary>
    /// A USB-UART bridge's DTR and RTS lines, wired to IO0 and EN as on Espressif's devkits: RTS holds the chip in reset
    /// with IO0 high, then DTR takes IO0 low as RTS lets it out of reset, so the ROM starts its download mode.
    /// </summary>
    Classic,

    /// <summary>The chip's own USB Serial/JTAG (USB 303a:1001: the S3's, the C3's, the C6's, the C5's), its own sequence.</summary>
    UsbSerialJtag,
}

/// <summary>
/// An error the ROM loader answered a command with, or none in time; the flasher says it with the board's hints (a
/// <see cref="ChipSharpException"/>).
/// </summary>
public sealed class EspLoaderException(string message, bool noAnswer = false) : Exception(message)
{
    /// <summary>True when the loader did not answer at all (the chip is not in download mode, or the port is not its).</summary>
    public bool NoAnswer { get; } = noAnswer;
}

/// <summary>
/// The ESP ROM's serial loader, talked to over SLIP (<see cref="Slip"/>), as Espressif documents its serial protocol (the
/// esptool documentation's "Serial Protocol"): ChipSharp's own client of it, in place of esptool, for the chips
/// ChipSharp flashes (<see cref="EspLoaderChip"/>). Only the ROM's commands are used, no flasher stub (esptool uploads
/// one into RAM to write faster; ChipSharp writes through the ROM, compressed where the ROM takes it):
/// <list type="bullet">
/// <item>a request is a 0x00 byte, the command, the data's length (16 bits), a checksum (32 bits: of a write's data, 0xEF
/// with each byte xored in; 0 otherwise) and the data; the answer a 0x01 byte, the command, the data's length, a value
/// (32 bits) and the data, which ends with the status bytes (<see cref="EspLoaderChip.StatusLength"/>): the status (0
/// for success) and the error;</item>
/// <item>SYNC (0x08: 0x07 0x07 0x12 0x20 and 32 times 0x55) until the loader answers (it answers each with 8 answers);
/// READ_REG (0x0A) of a register; GET_SECURITY_INFO (0x14), whose answer has the chip id; SPI_ATTACH (0x0D) and
/// SPI_SET_PARAMS (0x0B: the flash's size, 64 KB blocks, 4 KB sectors, 256-byte pages); CHANGE_BAUDRATE (0x0F);</item>
/// <item>FLASH_BEGIN (0x02: the bytes to erase, the blocks, the block's size, the offset, and on the S2 and later a word
/// "encrypted", 0) and FLASH_DATA (0x03: the block's length, its number, 0, 0, then the block, padded with 0xFF to the
/// block's size), in blocks of 1 KB (the ROM's FLASH_WRITE_SIZE); or, compressed, FLASH_DEFL_BEGIN (0x10: the bytes the
/// blocks write when inflated, rounded up to whole blocks) and FLASH_DEFL_DATA (0x11) with the zlib stream in 1 KB
/// blocks; then SPI_FLASH_MD5 (0x13) of the region, compared with the data's (the ROM answers 32 hex digits).</item>
/// </list>
/// No FLASH_END is sent (the ROM would leave its loader and run the flash at once); the chip is reset afterwards
/// (<see cref="HardReset"/>). The ESP8266's ROM erases less than FLASH_BEGIN asks (a bug esptool works round, as here:
/// <see cref="Esp8266EraseSize"/>), and has neither compression, MD5, SPI_ATTACH nor CHANGE_BAUDRATE.
/// </summary>
public sealed class EspRomLoader
{
    /// <summary>The ROM loader's speed at start-up, which the sync is made at.</summary>
    public const int RomBaud = 115200;

    /// <summary>The ROM's block size for FLASH_DATA and FLASH_DEFL_DATA (esptool's FLASH_WRITE_SIZE for a ROM).</summary>
    public const int BlockSize = 0x400;

    private const byte FlashBegin = 0x02, FlashData = 0x03, Sync = 0x08, ReadReg = 0x0A, SpiSetParams = 0x0B,
        SpiAttach = 0x0D, ChangeBaudrate = 0x0F, FlashDeflBegin = 0x10, FlashDeflData = 0x11, SpiFlashMd5 = 0x13,
        GetSecurityInfo = 0x14;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    private readonly ISerialLink _link;
    private readonly SlipReader _reader;
    private readonly Action<string>? _log;
    private int _statusLength = 4;

    public EspRomLoader(ISerialLink link, Action<string>? log = null)
    {
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _reader = new SlipReader(link);
        _log = log;
    }

    /// <summary>The chip, once <see cref="Detect"/> has found it.</summary>
    public EspLoaderChip? Chip { get; private set; }

    /// <summary>
    /// Resets the chip into download mode (<paramref name="reset"/>) and syncs with its loader: up to four tries (a
    /// classic reset waits 50 ms, then 550 ms, before IO0 goes high again, as boards differ), each of up to 7 SYNCs.
    /// </summary>
    public void Connect(EspReset reset)
    {
        var delays = new[] { 50, 550, 50, 550 };
        for (var attempt = 0; attempt < delays.Length; attempt++)
        {
            if (_link.HasResetLines)
            {
                ResetIntoDownload(reset, delays[attempt]);
            }

            _link.DiscardInput();
            _reader.Discard();
            for (var tries = 0; tries < 7; tries++)
            {
                if (TrySync())
                {
                    return;
                }
            }

            if (!_link.HasResetLines || reset == EspReset.None)
            {
                break;
            }
        }

        throw new EspLoaderException($"{_link.Name}: the chip's ROM loader did not answer.", noAnswer: true);
    }

    /// <summary>Finds the chip: GET_SECURITY_INFO's chip id, else the ROM's magic word (the ESP32's, the ESP8266's).</summary>
    public EspLoaderChip Detect()
    {
        if (SecurityChipId() is { } id)
        {
            return Chip = EspLoaderChip.ById(id)
                ?? throw new EspLoaderException($"{_link.Name}: the chip's ROM says it is chip id {id}, which ChipSharp does not flash.");
        }

        var magic = ReadRegister(EspLoaderChip.MagicAddress);
        return Chip = EspLoaderChip.ByMagic(magic)
            ?? throw new EspLoaderException(string.Create(CultureInfo.InvariantCulture,
                $"{_link.Name}: the chip's ROM magic word is 0x{magic:X8}, which is none of the chips ChipSharp flashes."));
    }

    /// <summary>The 32-bit register at <paramref name="address"/>.</summary>
    public uint ReadRegister(uint address) => Command(ReadReg, Words(address)).Value;

    /// <summary>Attaches the SPI flash and gives its size (<paramref name="flashBytes"/>), as the ROM needs before a write.</summary>
    public void AttachFlash(uint flashBytes)
    {
        var chip = RequireChip();
        if (!chip.SpiAttach)
        {
            return;
        }

        Command(SpiAttach, Words(0, 0));
        Command(SpiSetParams, Words(0, flashBytes, 64 * 1024, 4 * 1024, 256, 0xFFFF));
    }

    /// <summary>Has the loader talk at <paramref name="baud"/> from now on (a ROM that can: <see cref="EspLoaderChip.ChangesBaud"/>).</summary>
    public bool ChangeBaud(int baud)
    {
        if (!RequireChip().ChangesBaud || !_link.HasResetLines || baud == RomBaud)
        {
            return false;
        }

        Command(ChangeBaudrate, Words((uint)baud, 0));
        _link.SetBaudRate(baud);
        Thread.Sleep(50);
        _link.DiscardInput();
        _reader.Discard();
        return true;
    }

    /// <summary>
    /// Writes <paramref name="data"/> (padded with 0xFF to whole words, as esptool pads an image) to the flash at
    /// <paramref name="offset"/>, compressed when <paramref name="compress"/> and the ROM takes it; returns the bytes sent
    /// (the zlib stream's, or the padded data's). <paramref name="progress"/> gets the data's bytes written so far.
    /// </summary>
    public int WriteFlash(uint offset, ReadOnlySpan<byte> data, bool compress, Action<int, int>? progress = null)
    {
        var chip = RequireChip();
        var padded = PadToWord(data);
        return compress && chip.Compressed ? WriteCompressed(chip, offset, padded, progress) : WritePlain(chip, offset, padded, progress);
    }

    /// <summary>The MD5 of the flash's <paramref name="size"/> bytes at <paramref name="offset"/>, 32 lower-case hex digits.</summary>
    public string FlashMd5(uint offset, uint size)
    {
        var timeout = PerMegabyte(TimeSpan.FromSeconds(8), size);
        var data = Command(SpiFlashMd5, Words(offset, size, 0, 0), timeout: timeout).Data;
        var digest = data.AsSpan(0, data.Length - _statusLength);
        return digest.Length switch
        {
            32 => System.Text.Encoding.ASCII.GetString(digest).ToLowerInvariant(),
            16 => Convert.ToHexStringLower(digest),
            _ => throw new EspLoaderException($"{_link.Name}: the ROM's MD5 answer is {digest.Length} bytes, neither 32 hex digits nor 16 bytes."),
        };
    }

    /// <summary>The MD5 the flash must have after <see cref="WriteFlash"/> of <paramref name="data"/>, and the length it covers.</summary>
    public static (string Md5, uint Length) ExpectedMd5(ReadOnlySpan<byte> data)
    {
        var padded = PadToWord(data);
        return (Convert.ToHexStringLower(MD5.HashData(padded)), (uint)padded.Length);
    }

    /// <summary>
    /// Resets the chip so that it runs what is in its flash: EN low through RTS for a moment, IO0 high (DTR off). Nothing
    /// for a link without the lines.
    /// </summary>
    public void HardReset(EspReset reset)
    {
        if (!_link.HasResetLines || reset == EspReset.None)
        {
            return;
        }

        _link.SetLines(false, true);
        Thread.Sleep(reset == EspReset.UsbSerialJtag ? 200 : 100);
        _link.SetLines(false, false);
        if (reset == EspReset.UsbSerialJtag)
        {
            Thread.Sleep(200);
        }
    }

    /// <summary>
    /// What the ESP8266's ROM must be told to erase for <paramref name="size"/> bytes at <paramref name="offset"/>: its
    /// FLASH_BEGIN erases the head of a 64 KB block twice over, so asking for the whole size erases too much, or too
    /// little; this is the size that makes it erase the region (esptool's ESP8266ROM.get_erase_size).
    /// </summary>
    public static uint Esp8266EraseSize(uint offset, uint size)
    {
        const uint sectorsPerBlock = 16, sectorSize = 0x1000;
        var sectors = (size + sectorSize - 1) / sectorSize;
        var start = offset / sectorSize;
        var head = Math.Min(sectorsPerBlock - start % sectorsPerBlock, sectors);
        return sectors < 2 * head ? (sectors + 1) / 2 * sectorSize : (sectors - head) * sectorSize;
    }

    private int WritePlain(EspLoaderChip chip, uint offset, byte[] data, Action<int, int>? progress)
    {
        var blocks = (data.Length + BlockSize - 1) / BlockSize;
        var erase = chip == EspLoaderChip.Esp8266 ? Esp8266EraseSize(offset, (uint)data.Length) : (uint)data.Length;
        Command(FlashBegin, Words(BeginWords(chip, erase, (uint)blocks, offset)), timeout: PerMegabyte(TimeSpan.FromSeconds(30), erase));
        for (var i = 0; i < blocks; i++)
        {
            var block = new byte[BlockSize];
            Array.Fill(block, (byte)0xFF);
            var length = Math.Min(BlockSize, data.Length - i * BlockSize);
            data.AsSpan(i * BlockSize, length).CopyTo(block);
            Command(FlashData, [.. Words((uint)block.Length, (uint)i, 0, 0), .. block], Checksum(block));
            progress?.Invoke(i * BlockSize + length, data.Length);
        }

        return data.Length;
    }

    private int WriteCompressed(EspLoaderChip chip, uint offset, byte[] data, Action<int, int>? progress)
    {
        byte[] compressed;
        using (var stream = new MemoryStream())
        {
            using (var zlib = new ZLibStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                zlib.Write(data);
            }

            compressed = stream.ToArray();
        }

        // the ROM erases whole blocks of the inflated data at FLASH_DEFL_BEGIN
        var eraseBlocks = (data.Length + BlockSize - 1) / BlockSize;
        var writeSize = (uint)(eraseBlocks * BlockSize);
        var blocks = (compressed.Length + BlockSize - 1) / BlockSize;
        Command(FlashDeflBegin, Words(BeginWords(chip, writeSize, (uint)blocks, offset)),
            timeout: PerMegabyte(TimeSpan.FromSeconds(30), writeSize));
        for (var i = 0; i < blocks; i++)
        {
            var block = compressed.AsSpan(i * BlockSize, Math.Min(BlockSize, compressed.Length - i * BlockSize)).ToArray();
            // a block inflates to about the ratio's share of the data, which the ROM erases and writes as it goes
            var share = (long)data.Length * block.Length / compressed.Length;
            Command(FlashDeflData, [.. Words((uint)block.Length, (uint)i, 0, 0), .. block], Checksum(block),
                PerMegabyte(TimeSpan.FromSeconds(40), (uint)Math.Max(share, BlockSize)));
            progress?.Invoke((int)Math.Min(data.Length, (long)data.Length * ((long)i * BlockSize + block.Length) / compressed.Length),
                data.Length);
        }

        // the last block may still be written: an answer to a read says the loader has finished
        ReadRegister(EspLoaderChip.MagicAddress);
        return compressed.Length;
    }

    private static uint[] BeginWords(EspLoaderChip chip, uint size, uint blocks, uint offset) =>
        chip.EncryptedFlag ? [size, blocks, BlockSize, offset, 0] : [size, blocks, BlockSize, offset];

    private int? SecurityChipId()
    {
        try
        {
            var data = Command(GetSecurityInfo, [], timeout: TimeSpan.FromMilliseconds(500)).Data;
            var body = data.Length - _statusLength;
            // flags (4), flash_crypt_cnt (1), key_purposes (7), chip_id (4), api_version (4): the chip id when it is there
            return body >= 16 ? (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)) : null;
        }
        catch (EspLoaderException)
        {
            // the ESP32's and the ESP8266's ROMs refuse it (or say nothing): their magic word says which they are
            _link.DiscardInput();
            _reader.Discard();
            return null;
        }
    }

    private bool TrySync()
    {
        var sync = new byte[36];
        sync[0] = 0x07;
        sync[1] = 0x07;
        sync[2] = 0x12;
        sync[3] = 0x20;
        Array.Fill(sync, (byte)0x55, 4, 32);
        Send(Sync, sync, 0);
        if (ReadAnswer(Sync, TimeSpan.FromMilliseconds(100)) is not { } first)
        {
            return false;
        }

        // the loader answers a SYNC 8 times: the status length is the first's data's (2 on the ESP8266, 4 on the others)
        _statusLength = first.Data.Length is 2 or 4 ? first.Data.Length : 4;
        while (ReadAnswer(Sync, TimeSpan.FromMilliseconds(100)) is not null)
        {
        }

        return true;
    }

    private (uint Value, byte[] Data) Command(byte command, byte[] data, uint checksum = 0, TimeSpan? timeout = null)
    {
        Send(command, data, checksum);
        var answer = ReadAnswer(command, timeout ?? DefaultTimeout)
            ?? throw new EspLoaderException(
                $"{_link.Name}: the ROM loader did not answer {Name(command)} in {(timeout ?? DefaultTimeout).TotalSeconds:0.#} s.",
                noAnswer: true);
        if (answer.Data.Length < _statusLength)
        {
            throw new EspLoaderException($"{_link.Name}: the ROM loader's answer to {Name(command)} has no status.");
        }

        var status = answer.Data[^_statusLength];
        var error = answer.Data[^(_statusLength - 1)];
        if (status != 0)
        {
            throw new EspLoaderException(string.Create(CultureInfo.InvariantCulture,
                $"{_link.Name}: the ROM loader refused {Name(command)}: {ErrorText(error)} (error 0x{error:X2})."));
        }

        return answer;
    }

    private void Send(byte command, byte[] data, uint checksum)
    {
        var packet = new byte[8 + data.Length];
        packet[0] = 0x00;
        packet[1] = command;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), (ushort)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), checksum);
        data.CopyTo(packet, 8);
        _link.Write(Slip.Encode(packet));
    }

    /// <summary>The next answer to <paramref name="command"/> (others, and echoes, are skipped); null when none came in time.</summary>
    private (uint Value, byte[] Data)? ReadAnswer(byte command, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (_reader.ReadFrame(deadline - DateTime.UtcNow) is not { } frame)
            {
                return null;
            }

            if (frame.Length < 8 || frame[0] != 0x01 || frame[1] != command)
            {
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(2));
            if (frame.Length < 8 + length)
            {
                continue;
            }

            return (BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(4)), frame.AsSpan(8, length).ToArray());
        }

        return null;
    }

    private void ResetIntoDownload(EspReset reset, int delay)
    {
        switch (reset)
        {
            case EspReset.Classic:
                _link.SetLines(false, true); // IO0 high, EN low: in reset
                Thread.Sleep(100);
                _link.SetLines(true, false); // IO0 low, EN high: out of reset, into download mode
                Thread.Sleep(delay);
                _link.SetLines(false, null); // IO0 high again
                break;
            case EspReset.UsbSerialJtag:
                _link.SetLines(false, false); // idle
                Thread.Sleep(100);
                _link.SetLines(true, false); // IO0 low
                Thread.Sleep(100);
                _link.SetLines(false, true); // reset, through (1, 1) rather than (0, 0); RTS set again for Windows
                _link.SetLines(null, true);
                Thread.Sleep(100);
                _link.SetLines(false, false); // out of reset
                break;
        }
    }

    private EspLoaderChip RequireChip() => Chip ?? throw new InvalidOperationException("Detect the chip first.");

    private static byte[] PadToWord(ReadOnlySpan<byte> data)
    {
        var padded = new byte[(data.Length + 3) & ~3];
        Array.Fill(padded, (byte)0xFF);
        data.CopyTo(padded);
        return padded;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0xEF;
        foreach (var b in data)
        {
            sum ^= b;
        }

        return sum;
    }

    private static byte[] Words(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        }

        return bytes;
    }

    private static TimeSpan PerMegabyte(TimeSpan perMegabyte, uint bytes)
    {
        var timeout = TimeSpan.FromSeconds(perMegabyte.TotalSeconds * bytes / (1024.0 * 1024.0));
        return timeout < DefaultTimeout ? DefaultTimeout : timeout;
    }

    private static string Name(byte command) => command switch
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
        _ => string.Create(CultureInfo.InvariantCulture, $"command 0x{command:X2}"),
    };

    /// <summary>The ROM loader's error codes (the serial protocol's "Status bytes").</summary>
    private static string ErrorText(byte error) => error switch
    {
        0x05 => "the message was not valid",
        0x06 => "it could not act on the message",
        0x07 => "the data's checksum is wrong",
        0x08 => "the flash could not be written",
        0x09 => "the flash could not be read",
        0x0A => "the flash read was too long",
        0x0B => "the compressed data could not be inflated",
        _ => "an error it did not name",
    };
}
