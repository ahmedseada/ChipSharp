using ChipSharp.Abstractions;
using ChipSharp.Flasher.Micronucleus;
using ChipSharp.Flasher.Usb;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 2, "micronucleus-usb": ChipSharp's own client of the Digispark's micronucleus 2.x bootloader
/// (src/ChipSharp.Flasher.Micronucleus), with no board and no USB: the info reply's facts; the program laid out as
/// micronucleus's host library lays it out (page 0's jump to the bootloader, the program's own reset vector moved to the
/// tiny table below the bootloader, as RJMP or JMP, the pages in their order); each vendor request's setup packet; and
/// whole flashes through <see cref="FakeMicronucleus"/> (the bootloader's requests over an ATtiny85's flash) and
/// <see cref="FakeUsbHost"/>, on a clock the test moves: written and started, a bootloader lost during the erase found
/// again, and every refusal (too big, another version, another chip, info it cannot write, none plugged in, a page that
/// fails, the start refused).
/// </summary>
public sealed class MicronucleusUsbFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly UsbFound Bootloader = new(new UsbId(0x16D0, 0x0753), "/dev/bus/usb/003/004");

    /// <summary>micronucleus 2.x on the Digispark: 6012 bytes for programs, pages of 64, a write sleep of 5 + 2 ms, the ATtiny85.</summary>
    private static readonly byte[] DigisparkInfo = [0x17, 0x7C, 64, 5, 0x93, 0x0B];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_info_reply_gives_the_room_the_pages_and_the_sleeps()
    {
        var info = MicronucleusInfo.Parse(2, 6, DigisparkInfo);

        Assert.Equal((6012, 64, 7, 7 * 94, 94, 6016, 6012, "2.6", true),
            (info.FlashSize, info.PageSize, info.WriteSleep, info.EraseSleep, info.Pages, info.BootloaderStart, info.Room, info.Version,
                info.IsUsable));
        Assert.Equal((byte)0x93, info.Signature1);
        // bit 7 of the sleep byte: the erase takes a quarter of the pages' time
        Assert.Equal(7 * 94 / 4, MicronucleusInfo.Parse(2, 6, [0x17, 0x7C, 64, 0x85, 0x93, 0x0B]).EraseSleep);
        // the room keeps the 4 bytes of the tiny table below the bootloader
        Assert.Equal(6012, MicronucleusInfo.Parse(2, 6, [0x17, 0x80, 64, 5, 0, 0]).Room);   // 6016 bytes, less the table's 4
        Assert.False(MicronucleusInfo.Parse(2, 6, [0x17, 0x7C, 0, 5, 0, 0]).IsUsable);    // no pages
        Assert.False(MicronucleusInfo.Parse(2, 6, [0x17, 0x7C, 48, 5, 0, 0]).IsUsable);   // pages not a power of two
        Assert.Throws<ArgumentException>(() => MicronucleusInfo.Parse(2, 6, [1, 2, 3]));
    }

    [Fact]
    public void Page_0_jumps_to_the_bootloader_and_the_tiny_table_back_to_the_programs_own_start()
    {
        var program = MicronucleusProgram.From(Hex((0, [0x12, 0xC0, .. Bytes(126, 1)])), "Blink.hex", "digispark");   // RJMP +0x12
        var info = MicronucleusInfo.Parse(2, 6, DigisparkInfo);

        Assert.Equal(0x13, program.ResetTarget);
        Assert.Equal(128, program.End);
        var pages = program.Pages(info);

        // page 0, page 1 (the program's), then the last page below the bootloader (5952), which holds the tiny table
        Assert.Equal([0, 64, 5952], pages.Select(page => page.Address));
        Assert.All(pages, page => Assert.Equal(64, page.Data.Length));
        // RJMP to the bootloader's word 3008: 0xC000 | (3008 - 0 - 1) & 0xFFF
        Assert.Equal([0xBF, 0xCB], pages[0].Data[..2]);
        Assert.Equal(Bytes(126, 1)[..62], pages[0].Data[2..]);
        // the tiny table at 6012: RJMP from word 3006 to word 0x13, (0x13 - 3006 - 1) & 0xFFF
        var rjmp = 0xC000 | ((0x13 - 3006 - 1) & 0xFFF);
        Assert.Equal([(byte)rjmp, (byte)(rjmp >> 8), 0xFF, 0xFF], pages[2].Data[60..]);
        Assert.All(pages[2].Data[..60], b => Assert.Equal(0xFF, b));

        // a program that starts with a JMP: its target is the JMP's second word
        var jmp = MicronucleusProgram.From(Hex((0, [0x0C, 0x94, 0x34, 0x00, 0, 0])), "Jmp.hex", "digispark");
        Assert.Equal(0x34, jmp.ResetTarget);

        // past 8 KB the jumps are JMPs: an ATtiny167's 16 KB, its bootloader at 14,848
        var big = MicronucleusInfo.Parse(2, 5, [0x39, 0xC0, 128, 5, 0x94, 0x87]);
        var far = program.Pages(big);
        Assert.Equal([0x0C, 0x94, (byte)(big.BootloaderStart / 2), (byte)(big.BootloaderStart / 2 >> 8)], far[0].Data[..4]);
        Assert.Equal([0x0C, 0x94, 0x13, 0x00], far[^1].Data[^4..]);
    }

    [Fact]
    public void A_program_that_does_not_start_with_a_jump_holds_nothing_or_reaches_past_64_KB_is_refused()
    {
        Assert.Equal("'Odd.hex' does not start with a jump (its reset vector, the instruction at address 0, is no RJMP or JMP), and " +
            "the bootloader needs one: it moves that jump to its own table and puts its own in its place. Give it the .hex chipsharp " +
            "build wrote for target 'digispark'.",
            Assert.Throws<ChipSharpException>(() => MicronucleusProgram.From(Hex((0, [0x00, 0x00, 1, 2])), "Odd.hex", "digispark")).Message);
        Assert.Equal("'Empty.hex' holds no program (it loads no bytes): give it the .hex chipsharp build wrote for target 'digispark'.",
            Assert.Throws<ChipSharpException>(() => MicronucleusProgram.From(Hex(), "Empty.hex", "digispark")).Message);
        Assert.Equal("'Big.hex' loads bytes up to address 65540, past the 64 KB a micronucleus bootloader writes: give it the .hex " +
            "chipsharp build wrote for target 'digispark'.", Assert.Throws<ChipSharpException>(() =>
                MicronucleusProgram.From(Hex((0, [0x12, 0xC0]), (65536, [1, 2, 3, 4])), "Big.hex", "digispark")).Message);
    }

    [Fact]
    public void Each_request_is_micronucleus_2s_vendor_request_and_the_version_is_bcdDevices()
    {
        var descriptor = new byte[18];
        descriptor[12] = 6;
        descriptor[13] = 2;
        var link = new ScriptedUsbLink(Bootloader,
        [
            new UsbControlIn(new UsbRequest(0x80, 6, 0x0100, 0), descriptor, Asked: 18),
            new UsbControlIn(new UsbRequest(0xC0, 0, 0, 0), DigisparkInfo, Asked: 8),
            new UsbControlOut(new UsbRequest(0x40, 2, 0, 0), []),
            new UsbControlOut(new UsbRequest(0x40, 1, 8, 0x40), []),
            new UsbControlOut(new UsbRequest(0x40, 3, 0x0201, 0x0403), []),
            new UsbControlOut(new UsbRequest(0x40, 3, 0x0605, 0x0807), []),
            new UsbControlOut(new UsbRequest(0x40, 4, 0, 0), []),
        ]);

        Assert.Equal((2, 6), MicronucleusProtocol.Version(link));
        Assert.Equal(6012, MicronucleusProtocol.Info(link, 2, 6).FlashSize);
        MicronucleusProtocol.Erase(link);
        MicronucleusProtocol.WritePage(link, 0x40, [1, 2, 3, 4, 5, 6, 7, 8]);
        MicronucleusProtocol.Run(link);
        Assert.True(link.Done);

        Assert.Equal("its device descriptor came with 12 bytes, too few to say its version", Assert.Throws<UsbException>(() =>
            MicronucleusProtocol.Version(new ScriptedUsbLink(Bootloader, [new UsbControlIn(MicronucleusProtocol.DeviceDescriptor, new byte[12])]))).Message);
        Assert.Equal("it answered the info request with 4 bytes, not 6 or 8, as one that no longer listens does", Assert.Throws<UsbException>(() =>
            MicronucleusProtocol.Info(new ScriptedUsbLink(Bootloader, [new UsbControlIn(UsbRequest.VendorIn(0), new byte[4])]), 2, 6)).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => MicronucleusProtocol.WritePage(link, 0, [1, 2, 3]));
    }

    // ---- whole flashes ----

    [Fact]
    public void The_Digispark_is_erased_written_page_0_first_and_started()
    {
        var digispark = new FakeMicronucleus(DigisparkInfo);
        var program = (byte[])[0x0E, 0xC0, .. Bytes(200, 2)];   // RJMP +0x0E
        var stages = new List<FlashProgress>();

        Flash(new FakeUsbHost().Add(Bootloader, _ => digispark), program, stages);

        Assert.True(digispark.Erased);
        Assert.True(digispark.Started);
        Assert.Equal([0, 64, 128, 192, 5952], digispark.Pages);
        Assert.Equal([0xBF, 0xCB], digispark.Flash[..2]);               // the jump into the bootloader
        Assert.Equal(program[2..], digispark.Flash[2..program.Length]);
        var rjmp = 0xC000 | ((0x0F - 3006 - 1) & 0xFFF);
        Assert.Equal([(byte)rjmp, (byte)(rjmp >> 8)], digispark.Flash[6012..6014]);
        Assert.Equal([
            "plug the digispark in now: ChipSharp waits 60 s for its bootloader (a board plugged in already runs its program: unplug " +
            "it and plug it in again)",
            "found the digispark's bootloader: micronucleus 2.6 on an ATtiny85, 6012 bytes for the program",
            "erasing its flash (94 pages)",
            "writing 202 bytes: 5 pages of 64 bytes",
            "written; the digispark runs it",
        ], stages.Select(stage => stage.Stage));
    }

    [Fact]
    public void A_bootloader_that_drops_off_the_USB_as_it_erases_is_waited_for_and_written_when_it_comes_back()
    {
        var digispark = new FakeMicronucleus(DigisparkInfo) { DropOnErase = true };
        var stages = new List<FlashProgress>();

        Flash(new FakeUsbHost().Add(Bootloader, _ => digispark), [0x0E, 0xC0, 1, 2], stages);

        Assert.True(digispark.Started);
        Assert.Contains(stages, stage => stage.Stage == "the bootloader dropped off the USB as it erased (some computers see that): " +
            "waiting for it to come back");
        Assert.Equal(2, digispark.Opens);
    }

    [Fact]
    public void Each_refusal_says_what_to_do_and_whether_anything_was_written()
    {
        Assert.Equal("'Blink.hex' is 6100 bytes, and the digispark's bootloader (micronucleus 2.6) leaves 6012 bytes below it: the " +
            "program is 88 bytes too big. Make it smaller; an older micronucleus leaves less room than a newer one. Nothing was " +
            "written: the board runs its old program in a few seconds.", Refused(new FakeMicronucleus(DigisparkInfo), [0x0E, 0xC0, .. new byte[6098]]));
        Assert.Equal("The digispark's bootloader is micronucleus 1.11, and ChipSharp's own flasher speaks only micronucleus 2's protocol " +
            "(its firmware 2.x). Flash with --flasher micronucleus, which runs micronucleus's own tool: it writes both. Nothing was " +
            "written.", Refused(new FakeMicronucleus(DigisparkInfo) { Version = (1, 11) }));
        Assert.Equal("The digispark's bootloader is micronucleus 3.0, newer than the micronucleus 2 ChipSharp's own flasher speaks. Flash " +
            "with --flasher micronucleus and a micronucleus tool as new as the bootloader. Nothing was written.",
            Refused(new FakeMicronucleus(DigisparkInfo) { Version = (3, 0) }));
        Assert.Equal("The bootloader is on an ATtiny45, not the ATtiny85 the target 'digispark' is for: flash the board with a program " +
            "built for its own chip. Nothing was written.", Refused(new FakeMicronucleus([0x0F, 0x7C, 64, 5, 0x92, 0x06])));
        Assert.Equal("The digispark's bootloader (micronucleus 2.6) says it has 6012 bytes for the program in pages of 48 bytes, which " +
            "ChipSharp's own flasher cannot write. Flash with --flasher micronucleus, which runs micronucleus's own tool. Nothing was " +
            "written.", Refused(new FakeMicronucleus([0x17, 0x7C, 48, 5, 0x93, 0x0B])));

        var failing = new FakeMicronucleus(DigisparkInfo) { FailPage = 2 };
        Assert.Equal("The USB transfer to the digispark's bootloader failed while page 2 of 3 (at byte 64) was written: the bootloader " +
            "stopped. The program is only partly written, and the bootloader starts no program until its last page is written, so " +
            "the board stays in its bootloader, which is safe: unplug it, run chipsharp flash again and plug it in then; a USB 2 port " +
            "or a hub is often surer than a USB 3 port.", Refused(failing, [0x0E, 0xC0, .. new byte[100]]));
        Assert.False(failing.Started);
        Assert.Equal("The program is written, but the digispark's bootloader did not take the request to start it (no start): unplug the " +
            "board and plug it in again, and its bootloader starts the program after a few seconds.",
            Refused(new FakeMicronucleus(DigisparkInfo) { RefuseStart = true }));
    }

    [Fact]
    public void No_bootloader_within_the_timeout_says_to_plug_it_in_after_flash_starts()
    {
        var time = 0L;
        var flasher = new MicronucleusUsbFlasher(new FakeUsbHost(), () => time, (milliseconds, _) => time += milliseconds);

        var error = Assert.Throws<ChipSharpException>(() =>
            flasher.Flash(HexFile([0x0E, 0xC0, 1, 2]), Shipped.Load("digispark"), new FlashOptions(), null));

        Assert.Equal("No Digispark bootloader came within 60 s (no USB device 16d0:0753). Plug the board in after chipsharp flash starts " +
            "(one plugged in already runs its program: unplug it and plug it in again), with a USB cable that carries data. A USB 3 " +
            "port can miss the bootloader's low-speed USB: try a USB 2 port or a hub.", error.Message);
        Assert.InRange(time, 60_000, 60_250);

        // one plugged in that Windows gives the wrong driver fails at once, naming WinUSB and the fallback
        var wrong = new MicronucleusUsbFlasher(new FakeUsbHost().Refuse(Bootloader with { Driver = "libusb0" }, UsbFailure.Driver),
            () => 0, (_, _) => { });
        Assert.StartsWith("The Digispark bootloader (USB 16d0:0753) has the driver libusb0, but ChipSharp talks to it through WinUSB: " +
            "install WinUSB on it, which Zadig installs", Assert.Throws<ChipSharpException>(() =>
                wrong.Flash(HexFile([0x0E, 0xC0, 1, 2]), Shipped.Load("digispark"), new FlashOptions(), null)).Message, StringComparison.Ordinal);
    }

    // ---- helpers ----

    private void Flash(FakeUsbHost host, byte[] program, List<FlashProgress>? stages = null)
    {
        var time = 0L;
        new MicronucleusUsbFlasher(host, () => time, (milliseconds, _) => time += milliseconds).Flash(HexFile(program),
            Shipped.Load("digispark"), new FlashOptions(), stages is null ? null : new Stages(stages));
    }

    private string Refused(FakeMicronucleus digispark, byte[]? program = null) =>
        Assert.Throws<ChipSharpException>(() => Flash(new FakeUsbHost().Add(Bootloader, _ => digispark), program ?? [0x0E, 0xC0, 1, 2])).Message;

    private static IntelHexFile Hex(params (uint Address, byte[] Data)[] blocks)
    {
        using var stream = new MemoryStream();
        IntelHexImageFormat.Write(blocks, 0, stream);
        return IntelHexFile.Parse(System.Text.Encoding.ASCII.GetString(stream.ToArray()), "test");
    }

    private string HexFile(byte[] program)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "Blink.hex");
        using var file = File.Create(path);
        IntelHexImageFormat.Write([(0u, program)], 0, file);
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

    /// <summary>
    /// micronucleus 2.x at the other end of the USB, as its firmware answers (the facts of firmware/main.c and the host
    /// library's micronucleus_lib.c): the device descriptor's bcdDevice, the info reply, the erase, a page's address and length
    /// then its bytes 4 at a time (the page written when full; the first page after an erase at address 0), and the start.
    /// </summary>
    private sealed class FakeMicronucleus(byte[] info) : IUsbLink
    {
        private int _page = -1;
        private int _filled;
        private bool _first;

        public UsbFound Device => Bootloader;

        public int Interface => 0;

        public (int Major, int Minor) Version { get; init; } = (2, 6);

        public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, 8192).ToArray();

        public bool Erased { get; private set; }

        public bool Started { get; private set; }

        /// <summary>The pages written, by address, in order.</summary>
        public List<int> Pages { get; } = [];

        /// <summary>The erase ends in a stall (the bootloader lost on the USB as it erases), the flash erased all the same.</summary>
        public bool DropOnErase { get; init; }

        /// <summary>The page (counted from 1) whose first request fails; 0 for none.</summary>
        public int FailPage { get; init; }

        public bool RefuseStart { get; init; }

        public int Opens { get; private set; }

        public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds)
        {
            if (request == MicronucleusProtocol.DeviceDescriptor)
            {
                Opens++;
                var descriptor = new byte[18];
                descriptor[12] = (byte)Version.Minor;
                descriptor[13] = (byte)Version.Major;
                descriptor.AsSpan(0, Math.Min(18, data.Length)).CopyTo(data);
                return Math.Min(18, data.Length);
            }

            Assert.Equal(UsbRequest.VendorIn(MicronucleusProtocol.InfoRequest), request);
            info.CopyTo(data);
            return info.Length;
        }

        public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds)
        {
            Assert.Equal(0x40, request.RequestType);
            Assert.True(data.IsEmpty);
            switch (request.Request)
            {
                case MicronucleusProtocol.EraseRequest:
                    Array.Fill(Flash, (byte)0xFF, 0, 6016);
                    Erased = true;
                    _first = true;
                    if (DropOnErase && Opens == 1)
                    {
                        throw new UsbException(UsbFailure.Stall, "the bootloader went quiet as it erased");
                    }

                    break;
                case MicronucleusProtocol.PageRequest:
                    if (FailPage == Pages.Count + 1)
                    {
                        throw new UsbException(UsbFailure.Other, "the bootloader stopped");
                    }

                    _page = _first ? 0 : request.Index;
                    _first = false;
                    _filled = 0;
                    Assert.Equal(64, request.Value);
                    break;
                case MicronucleusProtocol.WordsRequest:
                    Assert.True(_page >= 0);
                    BitConverter.GetBytes(request.Value).CopyTo(Flash, _page + _filled);
                    BitConverter.GetBytes(request.Index).CopyTo(Flash, _page + _filled + 2);
                    _filled += 4;
                    if (_filled == 64)
                    {
                        Pages.Add(_page);
                        _page = -1;
                    }

                    break;
                case MicronucleusProtocol.RunRequest:
                    if (RefuseStart)
                    {
                        throw new UsbException(UsbFailure.Stall, "no start");
                    }

                    Started = true;
                    break;
                default:
                    throw new UsbException(UsbFailure.Stall, $"request {request.Request}");
            }
        }

        public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "the bootloader has no bulk endpoint");

        public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "the bootloader has no bulk endpoint");

        public void Dispose()
        {
        }
    }
}
