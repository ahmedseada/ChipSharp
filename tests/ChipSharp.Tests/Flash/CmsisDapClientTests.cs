using ChipSharp.Abstractions;
using ChipSharp.Flasher.CmsisDap;
using ChipSharp.Flasher.Usb;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 3, "cmsis-dap": ChipSharp's own CMSIS-DAP v2 client (src/ChipSharp.Flasher.CmsisDap), from Arm's documents,
/// with no probe and no USB: each command's packet and its response over <see cref="ScriptedUsbLink"/> (DAP_Info and the
/// packet size, DAP_Connect, DAP_Disconnect, DAP_SWJ_Clock, DAP_TransferConfigure, DAP_SWJ_Sequence, DAP_SWJ_Pins,
/// DAP_WriteABORT, DAP_Transfer, DAP_TransferBlock both ways), pyOCD's zero-length packet after a command that fills whole
/// USB packets, a zero-length response skipped, how many words one block takes; every failure as its kind and words (a
/// transfer's WAIT, FAULT, no acknowledge, a garbled answer, DAP_ERROR, a command the probe does not know, the response to
/// another command, one cut short); and what the flasher says when no probe is plugged in but a WCH-LinkE in its RISC-V mode
/// or an ST-LINK is.
/// </summary>
public sealed class CmsisDapClientTests : IDisposable
{
    private static readonly UsbFound Probe = new(new UsbId(0x2E8A, 0x000C), "/dev/bus/usb/001/020") { Product = "Debug Probe (CMSIS-DAP)" };

    /// <summary>A full-speed probe's interface: OUT 4 and IN 5, 64-byte packets.</summary>
    private static readonly DapEndpoints Endpoints = new(0, 4, 5, 64, 64);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void Each_command_is_one_packet_out_and_its_response_one_packet_in_starting_with_its_number()
    {
        var link = new ScriptedUsbLink(Probe,
        [
            new UsbWrite(4, [0x00, 0x04]), new UsbRead(5, [0x00, 0x06, .. "2.1.0"u8, 0x00]),
            new UsbWrite(4, [0x00, 0xF0]), new UsbRead(5, [0x00, 0x01, 0x13]),
            new UsbWrite(4, [0x02, 0x01]), new UsbRead(5, [0x02, 0x01]),
            new UsbWrite(4, [0x11, 0x40, 0x42, 0x0F, 0x00]), new UsbRead(5, [0x11, 0x00]),
            new UsbWrite(4, [0x04, 0x00, 0x64, 0x00, 0x00, 0x00]), new UsbRead(5, [0x04, 0x00]),
            new UsbWrite(4, [0x12, 0x33, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x07]), new UsbRead(5, [0x12, 0x00]),
            new UsbWrite(4, [0x10, 0x00, 0x80, 0x00, 0x00, 0x00, 0x00]), new UsbRead(5, [0x10, 0x7F]),
            new UsbWrite(4, [0x08, 0x00, 0x1E, 0x00, 0x00, 0x00]), new UsbRead(5, [0x08, 0x00]),
            // a read of the DP's IDCODE (request 0x02), then a write of the AP's CSW (0x01, its word): 2 done, OK, the word read
            new UsbWrite(4, [0x05, 0x00, 0x02, 0x02, 0x01, 0x12, 0x00, 0x00, 0x23]),
            new UsbRead(5, [0x05, 0x02, 0x01, 0x77, 0x14, 0xA0, 0x1B]),
            // DRW read three times (0x0F: AP, read, register 0xC), then written twice
            new UsbWrite(4, [0x06, 0x00, 0x03, 0x00, 0x0F]),
            new UsbRead(5, [0x06, 0x03, 0x00, 0x01, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0]),
            new UsbWrite(4, [0x06, 0x00, 0x02, 0x00, 0x0D, 9, 0, 0, 0, 8, 0, 0, 0]), new UsbRead(5, [0x06, 0x02, 0x00, 0x01]),
            new UsbWrite(4, [0x03]), new UsbRead(5, [0x03, 0x00]),
        ]);
        var dap = new DapClient(link, Endpoints);

        Assert.Equal("2.1.0", dap.InfoText(DapClient.ProtocolVersionId));
        Assert.Equal([0x13], dap.Info(DapClient.CapabilitiesId));
        Assert.Equal(DapClient.SwdPort, dap.Connect(DapClient.SwdPort));
        dap.Clock(1_000_000);
        dap.Configure(0, 100, 0);
        dap.Sequence(51, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x07]);   // the line reset: 51 ones, LSB first
        Assert.Equal(0x7F, dap.Pins(0, DapClient.ResetPin, 0));
        dap.WriteAbort(0x1E);
        Assert.Equal([0x1BA01477u], dap.Transfer([(0x02, 0), (0x01, 0x23000012)]));
        var words = new uint[3];
        dap.ReadBlock(0x0D, words);
        Assert.Equal([1u, 2u, 3u], words);
        dap.WriteBlock(0x0D, [9, 8]);
        dap.Disconnect();
        Assert.True(link.Done);
    }

    [Fact]
    public void The_packet_size_is_the_probes_and_a_command_that_fills_whole_USB_packets_gets_a_zero_length_packet_after()
    {
        var transfers = Enumerable.Range(0, 12).Select(i => ((byte)0x01, (uint)i)).Append(((byte)0x02, 0u)).ToList();   // 3 + 60 + 1
        var request = new byte[64];
        request[0] = 0x05;
        request[2] = 13;
        for (var i = 0; i < 12; i++)
        {
            request[3 + 5 * i] = 0x01;
            request[4 + 5 * i] = (byte)i;
        }

        request[63] = 0x02;
        var link = new ScriptedUsbLink(Probe,
        [
            new UsbWrite(4, [0x00, 0xFF]), new UsbRead(5, [0x00, 0x02, 0x00, 0x02]),     // 512 bytes
            new UsbWrite(4, request), new UsbWrite(4, []),                              // 64 bytes, short of 512: a ZLP
            new UsbRead(5, []), new UsbRead(5, [0x05, 13, 0x01, 5, 0, 0, 0]),             // a zero-length packet first, skipped
        ]);
        var dap = new DapClient(link, Endpoints);

        Assert.Equal(64, dap.PacketSize);
        Assert.Equal(512, dap.ReadPacketSize());
        Assert.Equal([5u], dap.Transfer(transfers));
        Assert.True(link.Done);

        Assert.Equal((127, 126), (dap.MostRead, dap.MostWritten));
        Assert.Equal(14, dap.ReadCount(15));     // 4 + 60 bytes would end on a USB packet short of the probe's: one fewer
        Assert.Equal(127, dap.ReadCount(500));   // a whole probe's packet
        Assert.Equal(1, dap.ReadCount(1));
        // a packet size below 64 is not believed
        var small = new DapClient(new ScriptedUsbLink(Probe, [new UsbWrite(4, [0x00, 0xFF]), new UsbRead(5, [0x00, 0x02, 0x20, 0x00])]), Endpoints);
        Assert.Equal(64, small.ReadPacketSize());
        Assert.Throws<ArgumentException>(() => small.WriteBlock(0x0D, new uint[20]));   // 85 bytes, past the packet
    }

    [Theory]
    [InlineData(0x02, "Wait", "only WAITs from the chip (its bus stayed busy)")]
    [InlineData(0x04, "Fault", "a FAULT from the chip (its bus refused the access)")]
    [InlineData(0x07, "NoAnswer", "no answer from the chip (no acknowledge on SWDIO)")]
    [InlineData(0x00, "NoAnswer", "no answer from the chip (no acknowledge on SWDIO)")]
    [InlineData(0x09, "Garbled", "a garbled answer from the chip (an SWD parity or protocol error)")]
    [InlineData(0x03, "Garbled", "a garbled answer from the chip (an SWD parity or protocol error)")]
    [InlineData(0x01, "Other", "1 of 2 transfers done")]
    public void A_transfer_the_chip_did_not_answer_well_says_how_and_how_many_were_done(byte value, string kind, string what)
    {
        var dap = new DapClient(new ScriptedUsbLink(Probe,
            [new UsbWrite(4, [0x05, 0x00, 0x02, 0x02, 0x02]), new UsbRead(5, [0x05, 0x01, value, 0, 0, 0, 0])]), Endpoints);

        var error = Assert.Throws<DapException>(() => dap.Transfer([(0x02, 0), (0x02, 0)]));

        var failure = Enum.Parse<DapFailure>(kind);
        Assert.Equal((failure, "DAP_Transfer", 1, $"the CMSIS-DAP probe's DAP_Transfer got {what}"),
            (error.Failure, error.Command, error.Done, error.Message));
    }

    [Fact]
    public void A_refusal_an_unknown_command_another_commands_response_and_a_short_one_each_say_so()
    {
        static Exception Fail(UsbStep[] steps, Action<DapClient> act) =>
            Assert.ThrowsAny<Exception>(() => act(new DapClient(new ScriptedUsbLink(Probe, steps), Endpoints)));

        var refused = Assert.IsType<DapException>(Fail([new UsbWrite(4, [0x03]), new UsbRead(5, [0x03, 0xFF])], dap => dap.Disconnect()));
        Assert.Equal((DapFailure.Refused, "the CMSIS-DAP probe refused DAP_Disconnect (DAP_ERROR)"), (refused.Failure, refused.Message));
        var unknown = Assert.IsType<DapException>(Fail([new UsbWrite(4, [0x00, 0x04]), new UsbRead(5, [0xFF])],
            dap => dap.Info(DapClient.ProtocolVersionId)));
        Assert.Equal((DapFailure.Unknown, "the CMSIS-DAP probe does not know the command DAP_Info"), (unknown.Failure, unknown.Message));
        var other = Assert.IsType<DapException>(Fail([new UsbWrite(4, [0x02, 0x01]), new UsbRead(5, [0x11, 0x00])],
            dap => dap.Connect(DapClient.SwdPort)));
        Assert.Equal((DapFailure.Other, "the CMSIS-DAP probe answered DAP_Connect with the response to another command (17)"),
            (other.Failure, other.Message));
        var cut = Assert.IsType<UsbException>(Fail([new UsbWrite(4, [0x05, 0x00, 0x01, 0x02]), new UsbRead(5, [0x05, 0x01, 0x01, 7])],
            dap => dap.Transfer([(0x02, 0)])));
        Assert.Equal((UsbFailure.Other, "the CMSIS-DAP probe's response to DAP_Transfer was cut short (4 of 7 bytes)"), (cut.Failure, cut.Message));
    }

    [Fact]
    public void No_probe_plugged_in_but_a_WCH_LinkE_in_RISC_V_mode_or_an_ST_LINK_says_what_to_do_instead()
    {
        var target = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("bluepill");
        var bin = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "Blink.bin");
        File.WriteAllBytes(bin, [1, 2, 3, 4]);
        string Refused(FakeUsbHost host) => Assert.Throws<ChipSharpException>(() =>
            new CmsisDapFlasher(host, _ => { }).Flash(bin, target, new FlashOptions(Flasher: "cmsis-dap"), null)).Message;

        Assert.Equal("The WCH-Link (USB 1a86:8010) is a WCH-LinkE in its RISC-V mode, in which it is no CMSIS-DAP probe: switch it to " +
            "its ARM mode (wlink mode-switch --dap, or WCH-LinkUtility's mode setting), then flash again.",
            Refused(new FakeUsbHost().Add(new UsbFound(new UsbId(0x1A86, 0x8010), "x") { Product = "WCH-Link" }, _ => null!)));
        Assert.StartsWith("No CMSIS-DAP probe is plugged in, but an ST-LINK is (STM32 STLink (USB 0483:3748)): flash through it with " +
            "--flasher stlink, or plug in a CMSIS-DAP probe (", Refused(new FakeUsbHost().Add(
                new UsbFound(new UsbId(0x0483, 0x3748), "y") { Product = "STM32 STLink" }, _ => null!)), StringComparison.Ordinal);
    }
}
