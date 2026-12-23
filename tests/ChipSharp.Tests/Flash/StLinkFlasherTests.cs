using ChipSharp.Abstractions;
using ChipSharp.Flasher.StLink;
using ChipSharp.Flasher.Usb;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 2, "stlink": ChipSharp's own ST-LINK client (src/ChipSharp.Flasher.StLink), with no ST-LINK and no USB: the
/// command blocks and replies (<see cref="StLinkClient"/> over <see cref="ScriptedUsbLink"/>: the endpoints of each model,
/// the version of a V2 and a V3, the SWD clock's divisor or frequency, a wait retried, a short reply, the 1 KB pieces), each
/// status's words; and whole flashes of the Blue Pill through <see cref="FakeStLink"/> (an ST-LINK with an STM32F103 behind
/// it, its FPEC as PM0075 has it) and <see cref="FakeUsbHost"/>: the pages the program touches erased, written half-word by
/// half-word, locked, read back, the chip reset to run it; connected under reset when the target says; a clone taken as an
/// STM32F1; and every refusal: no ST-LINK, a V1, old firmware, no SWD, a mode not known, no chip on the wires, another chip,
/// read-out and write protection, a byte that reads back wrong, a USB timeout in the middle, a mode held by another program.
/// </summary>
public sealed class StLinkFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly UsbFound V2 = new(new UsbId(0x0483, 0x3748), "/dev/bus/usb/001/007")
    {
        SerialNumber = "066DFF", Product = "STM32 STLink",
    };

    private const string Where = "STM32 STLink (USB 0483:3748, serial 066DFF), firmware V2J37S7";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the client ----

    [Fact]
    public void A_V2_takes_commands_on_OUT_2_a_V2_1_and_a_V3_on_OUT_1_and_each_command_is_a_16_byte_block()
    {
        Assert.Equal((2, 1), StLinkClient.Endpoints(0x3748));
        Assert.Equal((1, 1), StLinkClient.Endpoints(0x374B));
        Assert.Equal((1, 1), StLinkClient.Endpoints(0x374F));

        var link = new ScriptedUsbLink(V2,
        [
            new UsbWrite(2, Block(0xF1)),
            new UsbRead(1, [0x29, 0x47, 0x83, 0x04, 0x48, 0x37]),   // (2 << 12) | (37 << 6) | 7, then 0483 and 3748
            new UsbWrite(2, Block(0xF5)), new UsbRead(1, [1, 0]),
            new UsbWrite(2, Block(0xF7)), new UsbRead(1, [0xB0, 0x04, 0, 0, 0x72, 0x06, 0, 0]),   // 1200 and 1650: 3.3 V
            new UsbWrite(2, Block(0xF2, 0x43, 3, 0)), new UsbRead(1, [0x80, 0]),                   // 950 kHz: divisor 3
            new UsbWrite(2, Block(0xF2, 0x30, 0xA3)), new UsbRead(1, [0x80, 0]),
            new UsbWrite(2, Block(0xF2, 0x31)), new UsbRead(1, [0x80, 0, 0, 0, 0x77, 0x14, 0xA0, 0x1B, 0, 0, 0, 0]),
            new UsbWrite(2, Block(0xF2, 0x3C, 0)), new UsbRead(1, [0x80, 0]),
            new UsbWrite(2, Block(0xF2, 0x21)),
        ]);
        var client = new StLinkClient(link, _ => { });

        Assert.Equal("V2J37S7", client.ReadVersion().ToString());
        Assert.Equal(0x3748, client.Version.ProductId);
        Assert.Equal(StLinkClient.MassStorageMode, client.Mode());
        Assert.Equal(3.3, client.TargetVoltage()!.Value, 3);
        Assert.Equal(950, client.Speed(StLinkClient.SwdKilohertz));
        client.Enter();
        Assert.Equal(0x1BA01477u, client.DebugPortId());
        client.Reset(hold: true);
        client.Exit();
        Assert.True(link.Done);
    }

    [Fact]
    public void A_V3_gives_its_versions_whole_and_picks_the_fastest_listed_clock_not_above_1_MHz()
    {
        var v3 = new UsbFound(new UsbId(0x0483, 0x374F), "x") { Product = "STLINK-V3" };
        var list = new byte[52];
        list[0] = 0x80;
        list[8] = 3;
        BitConverter.GetBytes(24000u).CopyTo(list, 12);
        BitConverter.GetBytes(1000u).CopyTo(list, 16);
        BitConverter.GetBytes(200u).CopyTo(list, 20);
        var link = new ScriptedUsbLink(v3,
        [
            new UsbWrite(1, Block(0xF1)), new UsbRead(1, [0x30, 0x00, 0x83, 0x04, 0x4F, 0x37]),
            new UsbWrite(1, Block(0xFB)), new UsbRead(1, [3, 1, 7, 0, 0, 0, 0, 0, 0x83, 0x04, 0x4F, 0x37]),
            new UsbWrite(1, Block(0xF2, 0x62, 0)), new UsbRead(1, list),
            new UsbWrite(1, Block(0xF2, 0x61, 0, 0, 0xE8, 0x03, 0, 0)), new UsbRead(1, [0x80, 0, 0, 0, 0, 0, 0, 0]),
        ]);
        var client = new StLinkClient(link, _ => { });

        Assert.Equal("V3J7S1", client.ReadVersion().ToString());
        Assert.Equal(1000, client.Speed(1000));
        Assert.True(link.Done);
    }

    [Fact]
    public void A_wait_is_retried_after_1_2_and_4_ms_and_a_write_is_never_tried_twice()
    {
        var sleeps = new List<int>();
        var read = Block(0xF2, 0x36, 0x00, 0x20, 0x04, 0xE0);
        var link = new ScriptedUsbLink(V2,
        [
            new UsbWrite(2, read), new UsbRead(1, [0x10, 0, 0, 0, 0, 0, 0, 0]),
            new UsbWrite(2, read), new UsbRead(1, [0x14, 0, 0, 0, 0, 0, 0, 0]),
            new UsbWrite(2, read), new UsbRead(1, [0x80, 0, 0, 0, 0x10, 0x64, 0x03, 0x20]),
            new UsbWrite(2, read), new UsbRead(1, [0x10, 0, 0, 0, 0, 0, 0, 0]),
            new UsbWrite(2, read), new UsbRead(1, [0x10, 0, 0, 0, 0, 0, 0, 0]),
            new UsbWrite(2, read), new UsbRead(1, [0x10, 0, 0, 0, 0, 0, 0, 0]),
            new UsbWrite(2, read), new UsbRead(1, [0x10, 0, 0, 0, 0, 0, 0, 0]),
            new UsbWrite(2, Block(0xF2, 0x48, 0, 0, 0, 0x08, 4, 0)), new UsbWrite(2, [1, 2, 3, 4]),
            new UsbWrite(2, Block(0xF2, 0x3E)), new UsbRead(1, [0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ]);
        var client = new StLinkClient(link, sleeps.Add);

        Assert.Equal(0x20036410u, client.ReadWord(0xE0042000));
        Assert.Equal([1, 2], sleeps);
        var gave = Assert.Throws<StLinkException>(() => client.ReadWord(0xE0042000));
        Assert.Equal("the ST-LINK answered READDEBUGREG with status 16 (access port wait)", gave.Message);
        Assert.Equal([1, 2, 1, 2, 4], sleeps);
        var write = Assert.Throws<StLinkException>(() => client.Write16(0x08000000, [1, 2, 3, 4]));
        Assert.Equal(("WRITEMEM_16BIT", true), (write.Command, write.IsWait));
        Assert.True(link.Done);
    }

    [Fact]
    public void Memory_goes_in_pieces_of_at_most_1_KB_none_across_a_1_KB_boundary_aligned_to_its_access()
    {
        Assert.Equal([(0, 1024), (1024, 1024), (2048, 100)], StLinkClient.Pieces(0x08000000, 2148, 1024));
        Assert.Equal([(0, 24), (24, 64), (88, 12)], StLinkClient.Pieces(0x080003E8, 100, 64));
        Assert.Equal([(0, 64), (64, 36)], StLinkClient.Pieces(0x08000000, 100, 64));

        var client = new StLinkClient(new ScriptedUsbLink(V2, []), _ => { });
        Assert.Equal("A 32-bit transfer must start at, and be, a multiple of 4 bytes (6 at 134217728).",
            Assert.Throws<ArgumentException>(() => client.Write32(0x08000000, new byte[6])).Message);
        Assert.Equal("A 16-bit transfer must start at, and be, a multiple of 2 bytes (2 at 134217729).",
            Assert.Throws<ArgumentException>(() => client.Write16(0x08000001, new byte[2])).Message);

        var cut = new StLinkClient(new ScriptedUsbLink(V2, [new UsbWrite(2, Block(0xF5)), new UsbRead(1, [1]), new UsbRead(1, [])]), _ => { });
        var error = Assert.Throws<UsbException>(() => cut.Mode());
        Assert.Equal((UsbFailure.Other, "the ST-LINK's reply was cut short (1 of 2 bytes)"), (error.Failure, error.Message));
    }

    [Theory]
    [InlineData(0x09, "the debug port's id could not be read", false, true, false, false)]
    [InlineData(0x05, "no device connected", false, true, false, false)]
    [InlineData(0x04, "unknown JTAG chain", false, true, false, false)]
    [InlineData(0x07, "wait", true, false, false, false)]
    [InlineData(0x14, "debug port wait", true, false, false, false)]
    [InlineData(0x11, "access port fault", false, false, true, false)]
    [InlineData(0x12, "access port error", false, false, true, false)]
    [InlineData(0x15, "debug port fault", false, false, true, false)]
    [InlineData(0x81, "fault", false, false, true, false)]
    [InlineData(0x42, "unknown command", false, false, false, true)]
    [InlineData(0x0E, "already opened in another mode", false, false, false, false)]
    [InlineData(0x99, "unknown status", false, false, false, false)]
    public void Each_status_says_what_it_is(byte status, string text, bool wait, bool noTarget, bool fault, bool unknown)
    {
        var error = new StLinkException(status, "ENTER_SWD");

        Assert.Equal($"the ST-LINK answered ENTER_SWD with status {status} ({text})", error.Message);
        Assert.Equal((wait, noTarget, fault, unknown), (error.IsWait, error.NoTarget, error.Fault, error.Unknown));
    }

    // ---- whole flashes ----

    [Fact]
    public void The_Blue_Pill_gets_the_pages_the_program_touches_erased_written_locked_read_back_and_restarted()
    {
        var stLink = new FakeStLink(V2);
        Array.Fill(stLink.Flash, (byte)0x00, 0, 4096);   // an old program in pages 0 to 3
        var program = Bytes(1500, 1);
        var stages = new List<FlashProgress>();

        Flash(stLink, Bin(program), "bluepill", stages);

        Assert.Equal(program, stLink.Flash[..1500]);
        Assert.All(stLink.Flash[1500..2048], b => Assert.Equal(0xFF, b));      // page 1 erased, the program's end padded
        Assert.All(stLink.Flash[2048..4096], b => Assert.Equal(0x00, b));      // pages 2 and 3 untouched
        Assert.True(stLink.FlashLocked);
        Assert.False(stLink.Halted);                                            // reset to run it
        Assert.True(stLink.Closed);
        Assert.Equal(3, stLink.Clock);                                          // 950 kHz on a V2
        Assert.Equal(["GET_CURRENT_MODE", "GET_VERSION", "GET_TARGET_VOLTAGE", "SWD_SET_FREQ", "ENTER_SWD", "READ_IDCODES"],
            stLink.Commands.Take(6));
        Assert.Equal("DEBUG_EXIT", stLink.Commands[^1]);
        Assert.Contains("WRITEMEM_16BIT", stLink.Commands);
        Assert.DoesNotContain("WRITEMEM_32BIT", stLink.Commands);
        Assert.Equal([
            $"{Where}: connecting to the STM32F103C8 over SWD at 950 kHz",
            $"{Where}: the chip is an STM32F10x of medium density (64 or 128 KB of flash, the Blue Pill's STM32F103C8), with a " +
            "Cortex-M3 core; erasing 2 pages (2 KB)",
            $"{Where}: writing 1500 bytes",
            $"{Where}: written; reading 1500 bytes back",
            $"{Where}: written and read back, and the STM32F103C8 restarted; the bluepill runs it",
        ], stages.Select(stage => stage.Stage));
        Assert.Equal([0, 0.05, 0.25, 0.8, 1], stages.Select(stage => stage.Fraction));
    }

    [Fact]
    public void A_target_that_says_connect_under_reset_holds_the_reset_pin_and_stops_the_core_as_it_lets_go()
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("bluepill-reset", """{ "name": "bluepill-reset", "inherits": "bluepill", "stlink": { "connectUnderReset": true } }"""));
        var stLink = new FakeStLink(V2);
        var stages = new List<FlashProgress>();

        new StLinkFlasher(Host(stLink), _ => { }).Flash(Bin(Bytes(100, 2)), new TargetLoader(folder).Load("bluepill-reset"),
            new FlashOptions(), new Stages(stages));

        Assert.Equal([true, false], stLink.Resets);
        Assert.True(stLink.Commands.IndexOf("DRIVE_NRST") < stLink.Commands.IndexOf("SWD_SET_FREQ"));
        Assert.Equal($"{Where}: connecting to the STM32F103C8 over SWD at 950 kHz, its reset pin held", stages[0].Stage);
        Assert.Equal(Bytes(100, 2), stLink.Flash[..100]);
    }

    [Fact]
    public void A_Cortex_M3_that_names_no_STM32_is_written_as_a_clone_of_the_STM32F1()
    {
        var stLink = new FakeStLink(V2) { DeviceIdCode = 0 };
        var stages = new List<FlashProgress>();

        Flash(stLink, Bin(Bytes(64, 3)), "bluepill", stages);

        Assert.Equal(Bytes(64, 3), stLink.Flash[..64]);
        Assert.StartsWith($"{Where}: the chip's debug unit names no STM32 (device id unreadable), but its core is a Cortex-M3: a " +
            "clone of the STM32F103C8 (a GD32F103, a CKS32F103), written as an STM32F1; erasing 1 page (1 KB)", stages[1].Stage,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Each_refusal_before_anything_is_written_says_what_to_do()
    {
        Assert.Equal($"The ST-LINK, {V2}, is a first ST-LINK (V1), which ChipSharp's ST-LINK client does not talk to: use an " +
            "ST-LINK V2, V2-1 or V3, or flash with --flasher probe-rs.", Refused(new FakeStLink(V2, hardware: 1)));
        Assert.Equal("The ST-LINK's firmware is V2J25S7, too old for ChipSharp's ST-LINK client: it needs V2J26 or later (the 16-bit " +
            $"writes an STM32F1's flash takes). Update it with {StLinkFlasher.Upgrade}, then flash again.", Refused(new FakeStLink(V2, jtag: 25)));
        Assert.Equal("The ST-LINK's firmware (V2J0S7) has no SWD, which an STM32 is written through (an ST-LINK for STM8 only?): " +
            $"update it with {StLinkFlasher.Upgrade}, then flash again.", Refused(new FakeStLink(V2, jtag: 0)));
        Assert.Equal($"The ST-LINK, {V2}, says it is in a mode ChipSharp does not know (mode 7): unplug it, plug it in again and " +
            $"flash again; if it stays so, update its firmware with {StLinkFlasher.Upgrade}.", Refused(new FakeStLink(V2) { Mode = 7 }));

        // no chip on the wires: what the target voltage pin reads says where to look
        var underReset = " A program that turns the SWD pins to other uses, or sleeps in a way the ST-LINK cannot wake, keeps the chip " +
            "from answering: wire the ST-LINK's RST to the board's R (NRST) pin and set \"stlink\": { \"connectUnderReset\": true } in " +
            "the target, or hold the board's reset button, start chipsharp flash, and let go of it.";
        Assert.Equal($"The ST-LINK, {V2}, found no chip on its SWD pins: wire {StLinkFlasher.SwdWiring}; check the wires (the ST-LINK " +
            $"reads 3.3 V on its 3.3V pin, so the board has power: check that SWDIO and SWCLK are not swapped).{underReset}",
            Refused(new FakeStLink(V2) { EnterStatus = 0x09 }));
        Assert.Equal($"The ST-LINK, {V2}, found no chip on its SWD pins: wire {StLinkFlasher.SwdWiring}; check the wires and the board's " +
            "power: the ST-LINK reads 0.2 V on its 3.3V pin, so the board has no power or the pin is not wired (power the board " +
            $"through its USB port, or wire the ST-LINK's 3.3V to it).{underReset} The ST-LINK said no device is connected, which its " +
            "firmware also says of a chip that is not ST's (a CKS32F103 sold as an STM32F103C8): with such a chip, flash with " +
            "--flasher probe-rs through another probe.", Refused(new FakeStLink(V2) { EnterStatus = 0x05, Voltage = (1200, 100) }));
        Assert.Equal($"The ST-LINK, {V2}, found no chip on its SWD pins: wire {StLinkFlasher.SwdWiring}; check the wires and that the " +
            $"board has power.{underReset}", Refused(new FakeStLink(V2) { DebugPortIdCode = 0, Voltage = (0, 0) }));

        // another chip than the target's
        Assert.Equal("The chip on the ST-LINK's wires is not an STM32F1, as the target's STM32F103C8 is: it is an STM32F411 (the Black " +
            "Pill's STM32F411CE), device 1073, with a Cortex-M4 core. Wire the ST-LINK to the board the program is for, or build the " +
            "program for the board that is wired (chipsharp flash -t <its board>).",
            Refused(new FakeStLink(V2) { DeviceIdCode = 0x10006431, CoreId = 0x410FC241 }));

        // read-out protection, which ChipSharp does not take off unasked
        var protectedChip = new FakeStLink(V2) { ReadProtected = true };
        Assert.Equal("The STM32F103C8's flash is read-protected (read-out protection, RDP, level 1): no debugger may read, erase or write " +
            "it. Taking the protection off erases the whole flash, which ChipSharp does not do unasked: set Read Out Protection to " +
            "level 0 with ST's STM32CubeProgrammer (connect through the ST-LINK, Option bytes, Read Out Protection, Apply), then " +
            "flash again.", Refused(protectedChip));
        Assert.DoesNotContain(protectedChip.Commands, command => command.StartsWith("WRITEMEM", StringComparison.Ordinal));
        Assert.Equal("DEBUG_EXIT", protectedChip.Commands[^1]);   // let go of after the failure

        // a mode another program holds
        var held = new FakeStLink(V2);
        held.Statuses["READ_IDCODES"] = 0x0E;
        Assert.Equal("The ST-LINK is held in another mode (by another program, such as STM32CubeProgrammer or an STM8 tool): close it, " +
            "unplug the ST-LINK and plug it in again, then flash again.", Refused(held));

        // no ST-LINK at all
        Assert.Equal("No ST-LINK is plugged in (no USB device has its ids, 0483:3748 or 0483:374b or 0483:3752 or 0483:374e or " +
            $"0483:374f or 0483:3753 or 0483:3754): plug it in by USB, and wire it to the board: {StLinkFlasher.SwdWiring}. A CMSIS-DAP " +
            "probe (a Raspberry Pi Debug Probe, a WCH-LinkE in its ARM mode, a DAPLink) is flashed with --flasher cmsis-dap; a probe " +
            "of another kind (a J-Link, a CMSIS-DAP probe with v1 only) with --flasher probe-rs.",
            Assert.Throws<ChipSharpException>(() => new StLinkFlasher(new FakeUsbHost(), _ => { }).Flash(Bin([1, 2]),
                Shipped.Load("bluepill"), new FlashOptions(), null)).Message);
    }

    [Fact]
    public void Each_failure_once_the_flash_is_erased_says_it_is_only_partly_written()
    {
        const string Partly = " The STM32F103C8's flash is only partly written now: it runs no program until it is flashed again.";

        var guarded = new FakeStLink(V2) { WriteProtected = true };
        Assert.Equal("Writing 'Blink.bin' into the STM32F103C8 failed: the erase of page 0 (1 KB from byte 0 of the flash) was refused: " +
            "that part of the flash is write-protected (the option bytes' write protection, WRP); take the protection off with ST's " +
            $"STM32CubeProgrammer (Option bytes, Write protection), then flash again.{Partly}", Refused(guarded));
        Assert.True(guarded.FlashLocked);   // locked again after the failure

        var worn = new FakeStLink(V2) { StuckByte = 70 };
        Assert.Equal("What was read back from the STM32F103C8 is not what was written: 1 byte differs, at byte 70 of the flash (written " +
            $"{Bytes(200, 9)[70]}, read {Bytes(200, 9)[70] ^ 1}). Flash it again; if it differs again, the flash may be worn, or the " +
            "chip a clone whose flash ST's sequences do not write (a GD32F103 or CKS32F103 sold as an STM32F103C8): try --flasher " +
            "probe-rs with the target's \"probeRs.chip\" set to the clone.", Refused(worn, Bytes(200, 9)));

        // the ST-LINK stops answering in the middle of the write: nothing more is asked of it
        var probe = new FakeStLink(V2);
        Refused(probe);   // a run to count its commands
        var stopped = new FakeStLink(V2) { TimeoutAt = probe.Commands.IndexOf("WRITEMEM_16BIT") + 1 };
        Assert.Equal("The ST-LINK stopped answering while writing the flash (a USB timeout); the STM32F103C8's flash is only partly " +
            "written now, and it runs no program until it is flashed again. Unplug it and plug it in again, check the wires to the " +
            "board (short ones, GND too), and flash again.", Refused(stopped));
        Assert.Equal("WRITEMEM_16BIT", stopped.Commands[^1]);
    }

    // ---- helpers ----

    private static byte[] Block(params byte[] command)
    {
        var block = new byte[16];
        command.CopyTo(block, 0);
        return block;
    }

    private static FakeUsbHost Host(FakeStLink stLink) => new FakeUsbHost().Add(stLink.Device, _ => stLink);

    private static void Flash(FakeStLink stLink, string program, string board, List<FlashProgress>? stages = null) =>
        new StLinkFlasher(Host(stLink), _ => { }).Flash(program, Shipped.Load(board), new FlashOptions(),
            stages is null ? null : new Stages(stages));

    /// <summary>The message of a flash of <paramref name="program"/> (200 bytes by default) onto the Blue Pill that fails, if it does.</summary>
    private string Refused(FakeStLink stLink, byte[]? program = null)
    {
        try
        {
            Flash(stLink, Bin(program ?? Bytes(200, 9)), "bluepill");
            return "";
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }
    }

    private string Bin(byte[] bytes)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "Blink.bin");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Bytes(int count, int seed)
    {
        var bytes = new byte[count];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
