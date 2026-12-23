using ChipSharp.Abstractions;
using ChipSharp.Flasher.StLink;
using ChipSharp.Flasher.Usb;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 3, "stlink-swim": ChipSharp's own ST-LINK client over SWIM for the STM8S103 (src/ChipSharp.Flasher.StLink),
/// written clean-room from PM0051's and the protocol's facts, with no ST-LINK and no USB: the SWIM commands' blocks over
/// <see cref="ScriptedUsbLink"/> (enter, the reset line, the entry sequence, the speed, SRST, WOTF with its first bytes in
/// the block and the rest after it, ROTF and FETCH in 1 KB pieces, the status polled while busy and given up after half a
/// second), each failure's words, the SWIM firmware's name of a V2-1; the program as blocks of the flash (the gaps 0, as an
/// erased STM8's flash reads) and each refusal of a file; and what the flasher says with no ST-LINK plugged in.
/// </summary>
public sealed class StLinkSwimClientTests : IDisposable
{
    private static readonly UsbFound V2 = new(new UsbId(0x0483, 0x3748), "/dev/bus/usb/001/007")
    {
        SerialNumber = "066DFF", Product = "STM32 STLink",
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private static byte[] Block(params byte[] command)
    {
        var block = new byte[16];
        command.CopyTo(block, 0);
        return block;
    }

    private static readonly UsbStep[] StatusOk = [new UsbWrite(2, Block(0xF4, 0x09)), new UsbRead(1, [0x00, 0, 0, 0])];

    [Fact]
    public void Each_SWIM_command_is_F4_its_number_then_its_status_polled_until_it_is_done()
    {
        var sleeps = new List<int>();
        var link = new ScriptedUsbLink(V2,
        [
            new UsbWrite(2, Block(0xF4, 0x00)),                                                  // enter SWIM: no status
            new UsbWrite(2, Block(0xF4, 0x07)), .. StatusOk,                                     // RST low
            new UsbWrite(2, Block(0xF4, 0x04)),                                                  // the entry sequence: busy twice
            new UsbWrite(2, Block(0xF4, 0x09)), new UsbRead(1, [0x01, 0, 0, 0]),
            new UsbWrite(2, Block(0xF4, 0x09)), new UsbRead(1, [0x01, 0, 0, 0]),
            .. StatusOk,
            new UsbWrite(2, Block(0xF4, 0x03, 0x01)), .. StatusOk,                               // high speed
            new UsbWrite(2, Block(0xF4, 0x05)), .. StatusOk,                                     // SRST
            new UsbWrite(2, Block(0xF4, 0x08)), .. StatusOk,                                     // RST high
            new UsbWrite(2, Block(0xF4, 0x06)), .. StatusOk,                                     // communication reset
            new UsbWrite(2, Block(0xF4, 0x01)),                                                  // exit SWIM
        ]);
        var client = new StLinkClient(link, sleeps.Add);

        client.EnterSwim();
        client.SwimReset(hold: true);
        client.SwimActivate();
        client.SwimHighSpeed(true);
        client.SwimSystemReset();
        client.SwimReset(hold: false);
        client.CommunicationReset();
        client.ExitSwim();

        Assert.True(link.Done);
        Assert.Equal([1, 1], sleeps);
    }

    [Fact]
    public void A_write_carries_its_first_8_bytes_in_the_block_and_a_read_fetches_in_1_KB_pieces()
    {
        var data = Enumerable.Range(0, 20).Select(i => (byte)(i + 1)).ToArray();
        var read = Enumerable.Range(0, 1030).Select(i => (byte)i).ToArray();
        var link = new ScriptedUsbLink(V2,
        [
            // WOTF: F4 0A, the length (big-endian), the address (big-endian), the first 8 bytes; the other 12 after the block
            new UsbWrite(2, [0xF4, 0x0A, 0x00, 0x14, 0x00, 0x00, 0x80, 0x00, 1, 2, 3, 4, 5, 6, 7, 8]),
            new UsbWrite(2, data[8..]), .. StatusOk,
            // ROTF of 1024 bytes, its status, FETCH; then the last 6
            new UsbWrite(2, Block(0xF4, 0x0B, 0x04, 0x00, 0x00, 0x00, 0x80, 0x00)), .. StatusOk,
            new UsbWrite(2, Block(0xF4, 0x0C)), new UsbRead(1, read[..1024]),
            new UsbWrite(2, Block(0xF4, 0x0B, 0x00, 0x06, 0x00, 0x00, 0x84, 0x00)), .. StatusOk,
            new UsbWrite(2, Block(0xF4, 0x0C)), new UsbRead(1, read[1024..]),
        ]);
        var client = new StLinkClient(link, _ => { });

        client.SwimWrite(0x8000, data);
        var back = new byte[1030];
        client.SwimRead(0x8000, back);

        Assert.Equal(read, back);
        Assert.True(link.Done);
    }

    [Fact]
    public void A_SWIM_command_that_fails_or_stays_busy_for_half_a_second_says_so()
    {
        var failed = new StLinkClient(new ScriptedUsbLink(V2, [new UsbWrite(2, Block(0xF4, 0x05)),
            new UsbWrite(2, Block(0xF4, 0x09)), new UsbRead(1, [0x04, 0, 0, 0])]), _ => { });
        var error = Assert.Throws<SwimException>(failed.SwimSystemReset);
        Assert.Equal(("the ST-LINK's SWIM SRST got no answer from the chip, status 4", (byte)4, false),
            (error.Message, error.Status, error.StillBusy));
        Assert.Equal("the ST-LINK's SWIM WOTF failed with status 9", new SwimException(9, "WOTF").Message);

        var busy = new List<UsbStep> { new UsbWrite(2, Block(0xF4, 0x04)) };
        for (var i = 0; i < 40; i++)
        {
            busy.Add(new UsbWrite(2, Block(0xF4, 0x09)));
            busy.Add(new UsbRead(1, [0x01, 0, 0, 0]));
        }

        var sleeps = new List<int>();
        var stuck = Assert.Throws<SwimException>(new StLinkClient(new ScriptedUsbLink(V2, busy), sleeps.Add).SwimActivate);
        Assert.Equal("the ST-LINK's SWIM entry sequence was still busy after half a second: the chip did not answer", stuck.Message);
        Assert.True(stuck.StillBusy);
        Assert.InRange(sleeps.Sum(), StLinkClient.SwimPatienceMilliseconds, StLinkClient.SwimPatienceMilliseconds + 64);
        Assert.Equal([1, 1, 1, 1, 1, 1, 1, 1, 2, 4, 8, 16, 32, 64, 64], sleeps.Take(15));
    }

    [Fact]
    public void A_programs_bytes_go_in_whole_blocks_of_the_flash_the_gaps_zero_and_a_file_that_is_not_the_flashs_is_refused()
    {
        var image = Stm8Image.Of([(0x8000u, (byte[])[1, 2, 3]), (0x8042u, (byte[])[4, 5]), (0x803Fu, (byte[])[9])], 64);

        Assert.Equal(6, image.Size);
        Assert.Equal([0x8000u, 0x8040u], image.Blocks.Select(block => block.Address));
        Assert.Equal([1, 2, 3, .. new byte[60], 9], image.Blocks[0].Data);
        Assert.Equal([0, 0, 4, 5, .. new byte[60]], image.Blocks[1].Data);

        var target = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("stm8s103-board");
        var settings = StLinkSwimSettings.Read(target);
        Assert.Equal("STM8S103 flash: 8 KB from 32768, blocks of 64", $"STM8S103 flash: {settings.Flash.Size / 1024} KB from " +
            $"{settings.Flash.Origin}, blocks of {settings.BlockSize}");
        Assert.Equal("'Outside.hex' has 4 bytes at address 40960, outside the target's flash (8 KB from address 32768): stlink-swim " +
            "writes the flash only. Give it the .hex chipsharp build -t stm8s103-board wrote.",
            Assert.Throws<ChipSharpException>(() => Stm8Image.Read(Hex("Outside.hex", (0xA000u, [1, 2, 3, 4])), target, settings)).Message);
        Assert.StartsWith("'Past.hex' has 4 bytes at address 40958, and runs 2 bytes past the end of the flash (8 KB from address 32768)",
            Assert.Throws<ChipSharpException>(() => Stm8Image.Read(Hex("Past.hex", (0x9FFEu, [1, 2, 3, 4])), target, settings)).Message,
            StringComparison.Ordinal);
        Assert.StartsWith("'Ram.hex' has 4 bytes at address 0, in the target's memory \"",
            Assert.Throws<ChipSharpException>(() => Stm8Image.Read(Hex("Ram.hex", (0u, [1, 2, 3, 4])), target, settings)).Message,
            StringComparison.Ordinal);
        // two records at one address: the .hex reader refuses the file before the flash's checks
        Assert.Contains("Twice.hex", Assert.Throws<ChipSharpException>(() =>
            Stm8Image.Read(Hex("Twice.hex", (0x8000u, [1, 2, 3, 4]), (0x8002u, [5])), target, settings)).Message, StringComparison.Ordinal);
        var bin = Path.Combine(_scratch, "Blink.bin");
        File.WriteAllBytes(bin, [1, 2]);
        Assert.Equal("'Blink.bin' is not an Intel HEX file: give stlink-swim the .hex chipsharp build -t stm8s103-board wrote.",
            Assert.Throws<ChipSharpException>(() => Stm8Image.Read(bin, target, settings)).Message);
        var good = Stm8Image.Read(Hex("Blink.hex", (0x8000u, [0x82, 0x00, 0x80, 0x80])), target, settings);
        Assert.Equal([0x8000u], good.Blocks.Select(block => block.Address));
    }

    [Fact]
    public void A_V2_1s_SWIM_firmware_is_named_as_ST_names_it_and_no_ST_LINK_plugged_in_says_how_to_wire_one()
    {
        var target = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("stm8s103-board");
        Assert.Equal("stlink-swim", target.Flasher);
        Assert.Equal("stm8flash", StLinkSwimFlasher.FallbackName);

        var message = Assert.Throws<ChipSharpException>(() => new StLinkSwimFlasher(new FakeUsbHost(), _ => { })
            .Flash(Hex("Blink.hex", (0x8000u, [0x82, 0x00, 0x80, 0x80])), target, new FlashOptions(), null)).Message;
        Assert.StartsWith("No ST-LINK is plugged in (no USB device has its ids, 0483:3748", message, StringComparison.Ordinal);
        Assert.Contains(StLinkSwimFlasher.SwimWiring, message, StringComparison.Ordinal);
    }

    private string Hex(string name, params (uint Address, byte[] Data)[] blocks)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        using var file = File.Create(path);
        IntelHexImageFormat.Write(blocks, 0, file);
        return path;
    }
}
