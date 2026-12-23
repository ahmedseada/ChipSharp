using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Esptool.Loader;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6a, "esp-rom": ChipSharp's own client of the ESP ROM loader (src/ChipSharp.Flasher.Esptool/Loader and EspRomFlasher),
/// against a ROM loader in a test (<see cref="FakeEspRom"/>, the serial protocol as Espressif documents it), never a port
/// or a board: the SLIP framing both ways; each chip's facts and how it is found (GET_SECURITY_INFO's chip id, or the
/// ESP32's and the ESP8266's magic word); the sync, the resets through DTR and RTS (a USB-UART bridge's and the USB
/// Serial/JTAG's), and none through a TCP port; each command's bytes and checksum, the plain and the compressed writes, the
/// ESP8266's erase size, the MD5 in both forms; every refusal and silence word for word; and whole flashes through
/// <c>socket://127.0.0.1:port</c>, as chipsharp flash runs them, of a ROM-direct image, an ESP-IDF app's three files, the
/// S3's and the ESP8266's, with what each refusal says.
/// </summary>
public sealed class EspRomLoaderTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- SLIP ----

    [Fact]
    public void A_SLIP_frame_is_the_packet_between_two_C0s_with_C0_and_DB_escaped()
    {
        Assert.Equal([0xC0, 0x01, 0xDB, 0xDC, 0x02, 0xDB, 0xDD, 0x03, 0xC0], Slip.Encode([0x01, 0xC0, 0x02, 0xDB, 0x03]));
        Assert.Equal([0xC0, 0xC0], Slip.Encode([]));
    }

    [Fact]
    public void The_reader_skips_what_comes_outside_frames_drops_a_bad_escape_and_says_null_when_nothing_comes()
    {
        var device = new Echo();
        var link = new FakeSerialLink(device);
        var reader = new SlipReader(link);

        // the ROM's boot text, then a frame; a frame with an escape of neither DC nor DD, which is dropped; two C0s, then a frame
        device.Next = [.. "rst:0x1 (POWERON_RESET)\r\n"u8, .. Slip.Encode([0x01, 0xC0, 0xDB]), 0xC0, 0x05, 0xDB, 0x41, 0xC0,
            0xC0, 0xC0, 0x07, 0xC0];
        link.Write([0]);

        Assert.Equal([0x01, 0xC0, 0xDB], reader.ReadFrame(TimeSpan.FromSeconds(1)));
        Assert.Equal([0x07], reader.ReadFrame(TimeSpan.FromSeconds(1)));
        Assert.Null(reader.ReadFrame(TimeSpan.FromSeconds(1)));

        // a frame half read is forgotten by Discard
        device.Next = [0xC0, 0x01, 0x02];
        link.Write([0]);
        Assert.Null(reader.ReadFrame(TimeSpan.FromSeconds(1)));
        reader.Discard();
        device.Next = [0x03, 0xC0, 0xC0, 0x09, 0xC0];
        link.Write([0]);
        Assert.Equal([0x09], reader.ReadFrame(TimeSpan.FromSeconds(1)));
    }

    // ---- the chips ----

    [Fact]
    public void Each_chip_is_found_by_its_chip_id_or_the_ESP32s_and_ESP8266s_magic_word()
    {
        Assert.Equal(["esp8266", "esp32", "esp32s3", "esp32c3", "esp32c6", "esp32c5"], EspLoaderChip.All.Select(chip => chip.Esptool));
        Assert.Equal(0x40001000u, EspLoaderChip.MagicAddress);
        Assert.Same(EspLoaderChip.Esp32, EspLoaderChip.ByMagic(0x00F01D83));
        Assert.Same(EspLoaderChip.Esp8266, EspLoaderChip.ByMagic(0xFFF0C101));
        Assert.Null(EspLoaderChip.ByMagic(0x12345678));
        Assert.Same(EspLoaderChip.Esp32s3, EspLoaderChip.ById(9));
        Assert.Same(EspLoaderChip.Esp32c3, EspLoaderChip.ById(5));
        Assert.Same(EspLoaderChip.Esp32c6, EspLoaderChip.ById(13));
        Assert.Same(EspLoaderChip.Esp32c5, EspLoaderChip.ById(23));
        Assert.Null(EspLoaderChip.ById(0));    // the ESP32's id is in its images; its ROM is found by its magic word
        Assert.Null(EspLoaderChip.ById(2));    // the ESP32-S2, which ChipSharp does not flash
        Assert.Same(EspLoaderChip.Esp32s3, EspLoaderChip.Named("ESP32S3"));
        Assert.Null(EspLoaderChip.Named("esp32s2"));

        // the ESP8266's ROM: 2 status bytes, no compression, no MD5, no SPI_ATTACH, no CHANGE_BAUDRATE; the S2 and later
        // take FLASH_BEGIN's fifth word
        var esp8266 = EspLoaderChip.Esp8266;
        Assert.Equal((2, false, false, false, false, false),
            (esp8266.StatusLength, esp8266.Compressed, esp8266.Md5, esp8266.EncryptedFlag, esp8266.SpiAttach, esp8266.ChangesBaud));
        Assert.All(EspLoaderChip.All.Skip(1), chip => Assert.Equal((4, true, true, true, true),
            (chip.StatusLength, chip.Compressed, chip.Md5, chip.SpiAttach, chip.ChangesBaud)));
        Assert.False(EspLoaderChip.Esp32.EncryptedFlag);
        Assert.All(EspLoaderChip.All.Skip(2), chip => Assert.True(chip.EncryptedFlag));
    }

    public static TheoryData<string, string> Chips() => new()
    {
        { "esp8266", "SYNC GET_SECURITY_INFO READ_REG" },
        { "esp32", "SYNC GET_SECURITY_INFO READ_REG" },
        { "esp32s3", "SYNC GET_SECURITY_INFO" },
        { "esp32c3", "SYNC GET_SECURITY_INFO" },
        { "esp32c6", "SYNC GET_SECURITY_INFO" },
        { "esp32c5", "SYNC GET_SECURITY_INFO" },
    };

    [Theory]
    [MemberData(nameof(Chips))]
    public void The_client_syncs_and_finds_each_chip(string esptool, string commands)
    {
        var chip = EspLoaderChip.Named(esptool)!;
        var rom = new FakeEspRom(chip) { BootText = "ets Jun  8 2016 00:22:57\r\nwaiting for download\r\n"u8.ToArray() };
        var loader = new EspRomLoader(new FakeSerialLink(rom, hasResetLines: false));

        loader.Connect(EspReset.None);
        var found = loader.Detect();

        Assert.Same(chip, found);
        Assert.Same(chip, loader.Chip);
        Assert.Equal(commands, rom.Commands);
        // SYNC: 07 07 12 20 and 32 times 55, checksum 0; READ_REG of the magic word
        var sync = rom.Requests[0];
        Assert.Equal(0u, sync.Checksum);
        Assert.Equal([0x07, 0x07, 0x12, 0x20, .. Enumerable.Repeat((byte)0x55, 32)], sync.Data);
        if (chip.Magic is not null)
        {
            Assert.Equal(BitConverter.GetBytes(EspLoaderChip.MagicAddress), rom.Requests[2].Data);
        }
    }

    [Fact]
    public void A_classic_reset_holds_EN_then_takes_IO0_low_and_the_USB_Serial_JTAG_has_its_own_sequence()
    {
        var classic = new FakeEspRom(EspLoaderChip.Esp32);
        var link = new FakeSerialLink(classic);
        var loader = new EspRomLoader(link);
        loader.Connect(EspReset.Classic);
        // IO0 high and EN low (in reset), IO0 low and EN high (out of reset, into download mode), IO0 high again
        Assert.Equal([(false, true), (true, false), (false, (bool?)null)], link.LineChanges);
        Assert.True(link.Discards >= 1);

        loader.Detect();
        link.LineChanges.Clear();
        loader.HardReset(EspReset.Classic);
        Assert.Equal([(false, true), (false, false)], link.LineChanges);

        var usb = new FakeEspRom(EspLoaderChip.Esp32s3);
        var jtagLink = new FakeSerialLink(usb);
        var jtag = new EspRomLoader(jtagLink);
        jtag.Connect(EspReset.UsbSerialJtag);
        Assert.Equal([(false, false), (true, false), (false, true), (null, true), (false, false)], jtagLink.LineChanges);

        // nothing through a link without the lines, and nothing when told not to reset
        var socket = new FakeSerialLink(new FakeEspRom(EspLoaderChip.Esp32), hasResetLines: false);
        var noLines = new EspRomLoader(socket);
        noLines.Connect(EspReset.Classic);
        noLines.HardReset(EspReset.Classic);
        Assert.Empty(socket.LineChanges);
        jtagLink.LineChanges.Clear();
        jtag.HardReset(EspReset.None);
        Assert.Empty(jtagLink.LineChanges);
    }

    [Fact]
    public void A_chip_not_in_download_mode_is_tried_four_times_with_the_reset_and_once_without_the_lines()
    {
        var silent = new FakeEspRom(EspLoaderChip.Esp32) { Listening = false };
        var link = new FakeSerialLink(silent, "COM9");

        var error = Assert.Throws<EspLoaderException>(() => new EspRomLoader(link).Connect(EspReset.Classic));

        Assert.True(error.NoAnswer);
        Assert.Equal("COM9: the chip's ROM loader did not answer.", error.Message);
        Assert.Equal(12, link.LineChanges.Count);           // 4 resets of 3 changes each
        Assert.Equal(28, Frames(link.Written));             // 7 SYNCs after each

        var socket = new FakeSerialLink(new FakeEspRom(EspLoaderChip.Esp32) { Listening = false }, "socket://127.0.0.1:5555",
            hasResetLines: false);
        Assert.True(Assert.Throws<EspLoaderException>(() => new EspRomLoader(socket).Connect(EspReset.Classic)).NoAnswer);
        Assert.Equal(7, Frames(socket.Written));
    }

    [Fact]
    public void A_chip_ChipSharp_does_not_flash_is_named_by_its_id_or_magic_word()
    {
        var s2 = new FakeEspRom(new EspLoaderChip("esp32s2", "ESP32-S2", 2, null, 4, true, true, true, true, true));
        var loader = new EspRomLoader(new FakeSerialLink(s2, hasResetLines: false));
        loader.Connect(EspReset.None);
        Assert.Equal("COM7: the chip's ROM says it is chip id 2, which ChipSharp does not flash.",
            Assert.Throws<EspLoaderException>(loader.Detect).Message);

        var odd = new FakeEspRom(new EspLoaderChip("odd", "Odd", null, 0x12345678, 4, true, true, false, true, true));
        var other = new EspRomLoader(new FakeSerialLink(odd, hasResetLines: false));
        other.Connect(EspReset.None);
        Assert.Equal("COM7: the chip's ROM magic word is 0x12345678, which is none of the chips ChipSharp flashes.",
            Assert.Throws<EspLoaderException>(other.Detect).Message);
    }

    // ---- the commands ----

    [Fact]
    public void Attach_gives_the_flashs_size_and_the_ESP8266_attaches_nothing()
    {
        var (rom, loader, _) = Ready(EspLoaderChip.Esp32);
        loader.AttachFlash(8 * 1024 * 1024);

        Assert.Equal("SPI_ATTACH SPI_SET_PARAMS", Last(rom, 2));
        Assert.Equal(new byte[8], rom.Requests[^2].Data);
        Assert.Equal(Words(0, 8 * 1024 * 1024, 64 * 1024, 4 * 1024, 256, 0xFFFF), rom.Requests[^1].Data);

        var (esp8266, old, _) = Ready(EspLoaderChip.Esp8266);
        var before = esp8266.Requests.Count;
        old.AttachFlash(4 * 1024 * 1024);
        Assert.Equal(before, esp8266.Requests.Count);
    }

    [Fact]
    public void The_speed_changes_on_a_port_with_lines_and_a_ROM_that_can_and_nowhere_else()
    {
        var (rom, loader, link) = Ready(EspLoaderChip.Esp32);
        Assert.True(loader.ChangeBaud(460800));
        Assert.Equal("CHANGE_BAUDRATE", Last(rom, 1));
        Assert.Equal(Words(460800, 0), rom.Requests[^1].Data);
        Assert.Equal([460800], link.Bauds);

        Assert.False(loader.ChangeBaud(EspRomLoader.RomBaud));
        var (_, esp8266, _) = Ready(EspLoaderChip.Esp8266);
        Assert.False(esp8266.ChangeBaud(460800));
        var (socketRom, socket, socketLink) = Ready(EspLoaderChip.Esp32, hasResetLines: false);
        Assert.False(socket.ChangeBaud(460800));
        Assert.Empty(socketLink.Bauds);
        Assert.DoesNotContain("CHANGE_BAUDRATE", socketRom.Commands, StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => new EspRomLoader(new FakeSerialLink(rom)).ChangeBaud(460800));
    }

    [Fact]
    public void A_plain_write_is_FLASH_BEGIN_then_1_KB_blocks_padded_with_FF_each_with_its_checksum()
    {
        var (rom, loader, _) = Ready(EspLoaderChip.Esp32);
        var data = Bytes(2500, seed: 1);   // 2.4 blocks; padded to a whole word (2500 is one)
        var progress = new List<(int Done, int Total)>();

        var sent = loader.WriteFlash(0x1000, data, compress: false, (done, total) => progress.Add((done, total)));

        Assert.Equal(2500, sent);
        Assert.Equal("FLASH_BEGIN FLASH_DATA FLASH_DATA FLASH_DATA", Last(rom, 4));
        Assert.Equal([2500u, 3u, 0x400u, 0x1000u], rom.Begins.Single());   // the ESP32's FLASH_BEGIN has four words
        for (var i = 0; i < 3; i++)
        {
            var (_, checksum, request) = rom.Requests[^(3 - i)];
            Assert.Equal(Words(0x400, (uint)i, 0, 0), request[..16]);
            var block = request.AsSpan(16).ToArray();
            Assert.Equal(1024, block.Length);
            Assert.Equal(FakeEspRom.Sum(block), checksum);
            if (i == 2)
            {
                Assert.All(block[(2500 - 2048)..], b => Assert.Equal(0xFF, b));
            }
        }

        Assert.Equal(data, rom.Flash[0x1000..(0x1000 + 2500)]);
        Assert.Equal([(1024, 2500), (2048, 2500), (2500, 2500)], progress);
    }

    [Fact]
    public void A_compressed_write_is_the_zlib_stream_in_1_KB_blocks_then_a_read_and_the_S3s_begin_has_five_words()
    {
        var (rom, loader, _) = Ready(EspLoaderChip.Esp32s3);
        var data = new byte[10_001];      // compresses well; padded to 10,004 bytes, whole words of 0xFF
        Array.Fill(data, (byte)0x5A);
        data[100] = 1;

        var sent = loader.WriteFlash(0x10000, data, compress: true);

        Assert.True(sent < 1024, $"{sent} bytes sent");
        Assert.StartsWith("FLASH_DEFL_BEGIN FLASH_DEFL_DATA", Last(rom, 3), StringComparison.Ordinal);
        Assert.Equal("READ_REG", Last(rom, 1));     // the last block may still be being written: a read waits for it
        // the inflated bytes rounded up to whole blocks, one compressed block, the block size, the offset, "encrypted" 0
        Assert.Equal([10 * 1024u, 1u, 0x400u, 0x10000u, 0u], rom.Begins.Single());
        Assert.Equal(data, rom.Flash[0x10000..(0x10000 + data.Length)]);
        Assert.Equal([0xFF, 0xFF, 0xFF], rom.Flash[(0x10000 + 10_001)..(0x10000 + 10_004)]);

        // the ESP8266's ROM takes no compressed write: it is written plain, its erase size esptool's
        var (esp8266, old, _) = Ready(EspLoaderChip.Esp8266);
        Assert.Equal(10_004, old.WriteFlash(0x0, data, compress: true));
        Assert.DoesNotContain("DEFL", esp8266.Commands, StringComparison.Ordinal);
        Assert.Equal([EspRomLoader.Esp8266EraseSize(0, 10_004), 10u, 0x400u, 0u], esp8266.Begins.Single());
    }

    [Theory]
    [InlineData(0x0u, 0x1000u, 0x1000u)]        // one sector: half of it, rounded up to a sector
    [InlineData(0x0u, 0x10000u, 0x8000u)]       // a whole 64 KB block: the ROM erases its head twice over
    [InlineData(0x1000u, 0x20000u, 0x11000u)]   // 32 sectors from sector 1: all but the 15 of the first block's head
    [InlineData(0x0u, 0x40000u, 0x30000u)]      // 64 sectors: all but the first block's 16
    [InlineData(0xF000u, 0x2000u, 0x1000u)]     // 2 sectors, 1 left in the block: (2 + 1) / 2 sectors
    public void The_ESP8266s_erase_size_is_esptools_work_round_of_its_ROMs_bug(uint offset, uint size, uint erase)
    {
        Assert.Equal(erase, EspRomLoader.Esp8266EraseSize(offset, size));
    }

    [Fact]
    public void The_MD5_comes_as_32_hex_digits_or_16_bytes_and_covers_the_data_padded_to_a_word()
    {
        var (rom, loader, _) = Ready(EspLoaderChip.Esp32);
        loader.WriteFlash(0x1000, [1, 2, 3, 4, 5], compress: false);

        var (md5, length) = EspRomLoader.ExpectedMd5([1, 2, 3, 4, 5]);
        Assert.Equal(8u, length);
        Assert.Equal(Convert.ToHexStringLower(MD5.HashData((byte[])[1, 2, 3, 4, 5, 0xFF, 0xFF, 0xFF])), md5);
        Assert.Equal(md5, loader.FlashMd5(0x1000, length));
        Assert.Equal(Words(0x1000, 8, 0, 0), rom.Requests[^1].Data);

        rom.Md5 = md5.ToUpperInvariant();
        Assert.Equal(md5, loader.FlashMd5(0x1000, length));
        rom.Md5Raw = Convert.FromHexString(md5);
        Assert.Equal(md5, loader.FlashMd5(0x1000, length));
        rom.Md5Raw = [1, 2, 3];
        Assert.Equal("COM7: the ROM's MD5 answer is 3 bytes, neither 32 hex digits nor 16 bytes.",
            Assert.Throws<EspLoaderException>(() => loader.FlashMd5(0x1000, length)).Message);
    }

    [Theory]
    [InlineData(0x05, "the message was not valid")]
    [InlineData(0x06, "it could not act on the message")]
    [InlineData(0x07, "the data's checksum is wrong")]
    [InlineData(0x08, "the flash could not be written")]
    [InlineData(0x09, "the flash could not be read")]
    [InlineData(0x0A, "the flash read was too long")]
    [InlineData(0x0B, "the compressed data could not be inflated")]
    [InlineData(0x42, "an error it did not name")]
    public void A_refusal_names_the_command_and_its_error(byte error, string text)
    {
        var (rom, loader, _) = Ready(EspLoaderChip.Esp32);
        rom.Refuse[FakeEspRom.SpiAttach] = error;

        var refusal = Assert.Throws<EspLoaderException>(() => loader.AttachFlash(4 * 1024 * 1024));

        Assert.False(refusal.NoAnswer);
        Assert.Equal($"COM7: the ROM loader refused SPI_ATTACH: {text} (error 0x{error:X2}).", refusal.Message);
    }

    [Fact]
    public void A_command_with_no_answer_says_how_long_it_waited()
    {
        var (rom, loader, _) = Ready(EspLoaderChip.Esp32);
        rom.Listening = false;

        var silence = Assert.Throws<EspLoaderException>(() => loader.WriteFlash(0x1000, new byte[16], compress: false));

        Assert.True(silence.NoAnswer);
        Assert.Equal("COM7: the ROM loader did not answer FLASH_BEGIN in 3 s.", silence.Message);
        Assert.Equal("COM7: the ROM loader did not answer READ_REG in 3 s.",
            Assert.Throws<EspLoaderException>(() => loader.ReadRegister(0x3FF00000)).Message);
    }

    // ---- whole flashes, over a TCP serial port ----

    [Fact]
    public async Task The_ESP32s_ROM_direct_image_is_written_compressed_at_0x1000_verified_and_left_to_run()
    {
        var rom = new FakeEspRom(EspLoaderChip.Esp32);
        using var port = new LoopbackSerialPort(rom);
        var image = Write("Blink.rom.bin", RomImage(0, 0x3FFB0000, 0x40080000));
        var stages = new List<FlashProgress>();

        await new EspRomFlasher(() => []).FlashAsync(image, Shipped.Load("esp32-devkitc"), new FlashOptions { Port = port.Name },
            new Stages(stages), CancellationToken.None);

        Assert.Null(port.Failure);
        var bytes = File.ReadAllBytes(image);
        Assert.Equal(bytes, rom.Flash[0x1000..(0x1000 + bytes.Length)]);
        // no CHANGE_BAUDRATE and no reset through a TCP port, which has no lines
        Assert.Matches(@"^SYNC GET_SECURITY_INFO READ_REG SPI_ATTACH SPI_SET_PARAMS FLASH_DEFL_BEGIN( FLASH_DEFL_DATA)+ READ_REG SPI_FLASH_MD5$",
            rom.Commands);
        Assert.Equal(Words(0, 4 * 1024 * 1024, 64 * 1024, 4 * 1024, 256, 0xFFFF), rom.Requests[4].Data);
        Assert.Equal(0x1000u, rom.Begins.Single()[3]);
        Assert.Equal($"{port.Name}: connecting to the ESP32's ROM loader (esp-rom: ChipSharp's own; --flasher esptool runs esptool)",
            stages[0].Stage);
        Assert.Equal($"{port.Name}: writing Blink.rom.bin at 0x1000", stages[1].Stage);
        Assert.Matches($@"^{port.Name}: Blink.rom.bin at 0x1000: [\d.]+ KB \(\d+ bytes sent compressed\), verified \(MD5\)$", stages[2].Stage);
        Assert.Equal($"{port.Name}: written and verified; the chip runs it when it starts from its flash", stages[^1].Stage);
        Assert.Equal(1, stages[^1].Fraction);
    }

    [Fact]
    public async Task An_ESP_IDF_apps_three_files_go_to_the_bootloaders_the_partition_tables_and_the_apps_offsets()
    {
        var rom = new FakeEspRom(EspLoaderChip.Esp32);
        using var port = new LoopbackSerialPort(rom);
        var app = Write("Web.bin", new EspImage
        {
            ChipId = 0, Entry = 0x40080000,
            Segments = [new(0x3FFB0000, Bytes(300, 2)), new(0x400D0020, Bytes(5000, 3)), new(0x40080000, Bytes(64, 4))],
        }.Write());
        var bootloader = Write("Web.bootloader.bin", Bytes(4000, 5));
        var partitions = Write("Web.partitions.bin", Bytes(3072, 6));

        await new EspRomFlasher(() => []).FlashAsync(app, Shipped.Load("esp32-devkitc"), new FlashOptions { Port = port.Name }, null,
            CancellationToken.None);

        Assert.Equal([0x1000u, 0x8000u, 0x10000u], rom.Begins.Select(begin => begin[3]));
        foreach (var (offset, path) in (ValueTuple<int, string>[])[(0x1000, bootloader), (0x8000, partitions), (0x10000, app)])
        {
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(bytes, rom.Flash[offset..(offset + bytes.Length)]);
        }

        Assert.Equal(3, rom.Commands.Split(' ').Count(command => command == "SPI_FLASH_MD5"));
    }

    [Fact]
    public async Task The_S3_is_found_by_its_chip_id_its_8_MB_attached_and_its_image_written_at_0x0()
    {
        var rom = new FakeEspRom(EspLoaderChip.Esp32s3);
        using var port = new LoopbackSerialPort(rom);
        var image = Write("Blink.rom.bin", RomImage(9, 0x3FC88000, 0x40378000));

        await new EspRomFlasher(() => []).FlashAsync(image, Shipped.Load("esp32s3-devkitc"), new FlashOptions { Port = port.Name },
            null, CancellationToken.None);

        Assert.StartsWith("SYNC GET_SECURITY_INFO SPI_ATTACH SPI_SET_PARAMS FLASH_DEFL_BEGIN", rom.Commands, StringComparison.Ordinal);
        Assert.Equal(Words(0, 8 * 1024 * 1024, 64 * 1024, 4 * 1024, 256, 0xFFFF), rom.Requests[3].Data);
        Assert.Equal(5, rom.Begins.Single().Length);
        var bytes = File.ReadAllBytes(image);
        Assert.Equal(bytes, rom.Flash[..bytes.Length]);
    }

    [Fact]
    public async Task The_ESP8266_is_written_plain_with_its_erase_size_and_nothing_to_verify_it_with()
    {
        var rom = new FakeEspRom(EspLoaderChip.Esp8266);
        using var port = new LoopbackSerialPort(rom);
        var image = Write("Blink.bin", new Esp8266Image { Entry = 0x40100004, Segments = [new(0x40100000, Bytes(3000, 7))] }.Write());
        var stages = new List<FlashProgress>();

        await new EspRomFlasher(() => []).FlashAsync(image, Shipped.Load("d1-mini"), new FlashOptions { Port = port.Name },
            new Stages(stages), CancellationToken.None);

        var bytes = File.ReadAllBytes(image);
        Assert.Matches("^SYNC GET_SECURITY_INFO READ_REG FLASH_BEGIN( FLASH_DATA)+$", rom.Commands);
        var padded = (uint)((bytes.Length + 3) & ~3);
        Assert.Equal([EspRomLoader.Esp8266EraseSize(0, padded), (padded + 1023) / 1024, 0x400u, 0u], rom.Begins.Single());
        Assert.Equal(bytes, rom.Flash[..bytes.Length]);
        Assert.Contains(stages, stage => stage.Stage.EndsWith(
            "Blink.bin at 0x0: 3 KB written (the ESP8266's ROM gives no MD5 to verify it with)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Each_refusal_of_a_whole_flash_says_what_to_do()
    {
        var target = Shipped.Load("esp32-devkitc");
        var image = Write("Blink.rom.bin", RomImage(0, 0x3FFB0000, 0x40080000));

        // another chip on the port
        var s3 = new FakeEspRom(EspLoaderChip.Esp32s3);
        using (var port = new LoopbackSerialPort(s3))
        {
            Assert.Equal($"The chip on {port.Name} is an ESP32-S3, not the ESP32 the esp32-devkitc has: flash it with its own " +
                "board's target (-t).", await Refused(image, target, port.Name));
            Assert.DoesNotContain("FLASH", s3.Commands, StringComparison.Ordinal);
        }

        // what the flash holds afterwards differs
        var wrong = new FakeEspRom(EspLoaderChip.Esp32) { Md5 = new string('0', 32) };
        using (var port = new LoopbackSerialPort(wrong))
        {
            var (md5, _) = EspRomLoader.ExpectedMd5(File.ReadAllBytes(image));
            Assert.Equal($"What the flash at 0x1000 holds after writing Blink.rom.bin differs from the file (its MD5 {wrong.Md5}, " +
                $"the file's {md5}): flash again (another USB cable or port).", await Refused(image, target, port.Name));
        }

        // a refusal of the loader's
        var refusing = new FakeEspRom(EspLoaderChip.Esp32);
        refusing.Refuse[FakeEspRom.FlashDeflBegin] = 0x06;
        using (var port = new LoopbackSerialPort(refusing))
        {
            Assert.Equal($"The board on {port.Name} could not be flashed: {port.Name}: the ROM loader refused FLASH_DEFL_BEGIN: it " +
                "could not act on the message (error 0x06). Flash again, or with --flasher esptool.", await Refused(image, target, port.Name));
        }

        // a chip that is not in download mode
        using (var port = new LoopbackSerialPort(new FakeEspRom(EspLoaderChip.Esp32) { Listening = false }))
        {
            Assert.Equal($"The chip on {port.Name} is not in download mode: {EspBoard.For(target).DownloadMode}, and flash again " +
                "(ChipSharp normally does this by itself through the USB port's reset lines); check that it is the board's port " +
                $"and the cable carries data. ({port.Name}: the chip's ROM loader did not answer.)", await Refused(image, target, port.Name));
        }

        // an image for another chip is refused before any port is opened, as esptool's
        var s3Image = Write("S3.rom.bin", RomImage(9, 0x3FC88000, 0x40378000));
        var silent = new FakeEspRom(EspLoaderChip.Esp32);
        using (var port = new LoopbackSerialPort(silent))
        {
            Assert.StartsWith("'S3.rom.bin' is an image for the ESP32-S3 (chip id 9 in its header), not for the ESP32 (chip id 0)",
                await Refused(s3Image, target, port.Name), StringComparison.Ordinal);
            Assert.Equal(0, port.Connections);
        }
    }

    [Fact]
    public void The_reset_follows_the_port_the_flash_size_the_target_and_an_offset_is_hex_or_decimal()
    {
        var flasher = new EspRomFlasher(() =>
        [
            new SerialPortInfo("COM3", "USB JTAG/serial debug unit", 0x303A, 0x1001),
            new SerialPortInfo("COM4", "Silicon Labs CP210x", 0x10C4, 0xEA60),
        ]);
        Assert.Equal(EspReset.UsbSerialJtag, flasher.ResetFor("com3"));
        Assert.Equal(EspReset.Classic, flasher.ResetFor("COM4"));
        Assert.Equal(EspReset.Classic, flasher.ResetFor("COM8"));
        Assert.Equal(EspReset.None, flasher.ResetFor("socket://127.0.0.1:5555"));

        Assert.Equal(4u * 1024 * 1024, EspRomFlasher.FlashSize(Shipped.Load("esp32-devkitc")));
        Assert.Equal(8u * 1024 * 1024, EspRomFlasher.FlashSize(Shipped.Load("esp32s3-devkitc")));
        Assert.Equal(16u * 1024 * 1024, EspRomFlasher.FlashSize(Shipped.Load("esp32s3-n16r8")));
        Assert.Equal(4u * 1024 * 1024, EspRomFlasher.FlashSize(Shipped.Load("d1-mini")));   // "esp8266.flashSize", not "esp"

        Assert.Equal(0x10000u, EspRomFlasher.ParseOffset("0x10000"));
        Assert.Equal(0x1000u, EspRomFlasher.ParseOffset(" 0X1000 "));
        Assert.Equal(4096u, EspRomFlasher.ParseOffset("4096"));
        Assert.Equal("'0xZZ' is not a flash offset, e.g. 0x10000.",
            Assert.Throws<ChipSharpException>(() => EspRomFlasher.ParseOffset("0xZZ")).Message);
        Assert.Equal("'-1' is not a flash offset, e.g. 0x10000.",
            Assert.Throws<ChipSharpException>(() => EspRomFlasher.ParseOffset("-1")).Message);
    }

    [Theory]
    [InlineData("socket://127.0.0.1")]
    [InlineData("socket://127.0.0.1:0")]
    [InlineData("socket://127.0.0.1:70000")]
    [InlineData("socket://:5555")]
    public void A_TCP_serial_port_must_name_a_host_and_a_port(string port)
    {
        Assert.Equal($"'{port}' is not a TCP serial port: write it socket://host:port, e.g. socket://127.0.0.1:5555.",
            Assert.Throws<ChipSharpException>(() => SerialLink.Open(port, 115200)).Message);
    }

    [Fact]
    public void A_TCP_serial_port_with_nothing_there_says_it_could_not_be_connected_to_and_one_that_is_has_no_lines()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var number = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var name = $"socket://127.0.0.1:{number}";
        Assert.StartsWith($"{name} could not be connected to: ",
            Assert.Throws<ChipSharpException>(() => SerialLink.Open(name, 115200)).Message, StringComparison.Ordinal);

        using var port = new LoopbackSerialPort(new FakeEspRom(EspLoaderChip.Esp32));
        using var link = SerialLink.Open(port.Name + "/", 115200);
        Assert.Equal(port.Name + "/", link.Name);
        Assert.False(link.HasResetLines);
        link.SetLines(true, true);   // nothing happens: a TCP connection has no lines and no speed
        link.SetBaudRate(9600);
    }

    // ---- helpers ----

    /// <summary>A loader synced with <paramref name="chip"/> and its chip found, on a link with the reset lines unless said.</summary>
    private static (FakeEspRom Rom, EspRomLoader Loader, FakeSerialLink Link) Ready(EspLoaderChip chip, bool hasResetLines = true)
    {
        var rom = new FakeEspRom(chip);
        var link = new FakeSerialLink(rom, hasResetLines: hasResetLines);
        var loader = new EspRomLoader(link);
        loader.Connect(EspReset.None);
        loader.Detect();
        return (rom, loader, link);
    }

    private static string Last(FakeEspRom rom, int count) =>
        string.Join(' ', rom.Requests.TakeLast(count).Select(request => FakeEspRom.Name(request.Command)));

    private static int Frames(IEnumerable<byte> written) => written.Count(b => b == Slip.End) / 2;

    private static byte[] Words(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4 * i), words[i]);
        }

        return bytes;
    }

    private static byte[] Bytes(int count, int seed)
    {
        var bytes = new byte[count];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>A ROM-direct image: a DRAM and an IRAM segment of bytes that compress (as a program's do).</summary>
    private static byte[] RomImage(ushort chipId, uint dram, uint iram) => new EspImage
    {
        ChipId = chipId, Entry = iram,
        Segments = [new(dram, [.. Enumerable.Range(0, 700).Select(i => (byte)(i % 7))]),
            new(iram, [.. Enumerable.Range(0, 2000).Select(i => (byte)(i % 13 + chipId))])],
    }.Write();

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_scratch, "program", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static async Task<string> Refused(string image, TargetDescription target, string port) =>
        (await Assert.ThrowsAsync<ChipSharpException>(() => new EspRomFlasher(() => []).FlashAsync(image, target,
            new FlashOptions { Port = port }, null, CancellationToken.None))).Message;

    /// <summary>A device that sends <see cref="Next"/> whatever it is sent.</summary>
    private sealed class Echo : ISerialDevice
    {
        public byte[] Next { get; set; } = [];

        public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
        {
            send(Next);
            Next = [];
        }
    }

    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
