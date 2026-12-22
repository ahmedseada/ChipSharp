using System.Buffers.Binary;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;
using ChipSharp.Flasher.WchLink;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 2, "wch-link": ChipSharp's own WCH-LinkE client for the CH32V003 (src/ChipSharp.Flasher.WchLink), with no
/// WCH-LinkE and no USB: the compressed instructions of the debug module's programs (against LLVM's own encodings), the
/// programs' words; the WCH-Link's commands and replies (its information, the attach and its retries, the debug-module
/// access with its statuses, the read protection), each wrong reply's words; and whole flashes through
/// <see cref="FakeWchLinkE"/>, a WCH-LinkE with a CH32V003 behind it whose RISC-V debug module runs the program buffer
/// (an interpreter of those instructions) against the chip's flash controller: every page erased and written through the
/// page buffer, read back, the chip restarted; a read-protected chip unprotected first; and each refusal (the plain
/// WCH-Link, old firmware, no chip, another family, write protection, a byte read back wrong, a WCH-LinkE in its ARM mode,
/// a file that is no .bin, empty or too big).
/// </summary>
public sealed class WchLinkFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly UsbFound WchLinkE = new(new UsbId(0x1A86, 0x8010), "/dev/bus/usb/001/015") { Product = "WCH-Link" };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_compressed_instructions_are_LLVMs_encodings_two_to_a_word_padded_with_c_ebreak()
    {
        // clang --target=riscv32 -march=rv32ec -c, then llvm-objdump -d: the integrated assembler's encodings
        Assert.Equal(0x4100, Rvc.Lw(8, 10, 0));      // c.lw s0, 0(a0)
        Assert.Equal(0x4144, Rvc.Lw(9, 10, 4));      // c.lw s1, 4(a0)
        Assert.Equal(0xC080, Rvc.Sw(8, 9, 0));       // c.sw s0, 0(s1)
        Assert.Equal(0xC100, Rvc.Sw(8, 10, 0));      // c.sw s0, 0(a0)
        Assert.Equal(0x0491, Rvc.Addi(9, 4));        // c.addi s1, 4
        Assert.Equal(0x8805, Rvc.Andi(8, 1));        // c.andi s0, 1
        Assert.Equal(0xFC7D, Rvc.Bnez(8, -2));       // c.bnez s0, -2
        Assert.Equal(0xFBF5, Rvc.Bnez(15, -12));     // c.bnez a5, -12
        Assert.Equal(0x9002, Rvc.Ebreak);            // c.ebreak

        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Lw(7, 10, 0));    // the compressed forms take x8 to x15
        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Lw(8, 10, 2));    // a multiple of 4
        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Lw(8, 10, 128));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Addi(9, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Addi(9, 32));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Bnez(8, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rvc.Bnez(8, -258));

        var program = new DebugProgram("three", 0x1111, 0x2222, 0x3333);
        Assert.Equal([0x22221111u, 0x90023333u], program.Words);
        Assert.Equal("three", program.ToString());
        Assert.Equal(5, Ch32v003Flash.LoadProgram.Words.Count);      // ten instructions
        Assert.Equal(2, RiscvDebugModule.WriteProgram.Words.Count);
    }

    [Fact]
    public void The_information_says_the_firmware_and_which_WCH_Link_it_is()
    {
        Assert.Equal(("2.8", "WCH-LinkE"), (new WchLinkInfo(2, 8, 18).Version, new WchLinkInfo(2, 8, 18).Name));
        Assert.Equal("3.6", new WchLinkInfo(2, 22, 2).Version);   // 16 * 2 + 22 = 0x36
        Assert.Equal("WCH-Link", new WchLinkInfo(2, 1, 1).Name);
        Assert.Equal("WCH-LinkS", new WchLinkInfo(2, 1, 3).Name);
        Assert.Equal("WCH-LinkW", new WchLinkInfo(2, 1, 133).Name);
        Assert.Equal("WCH-Link", new WchLinkInfo(2, 1, null).Name);
    }

    [Fact]
    public void Each_command_is_81_its_number_its_length_and_its_payload_answered_82_the_same()
    {
        var delays = new List<int>();
        var link = new ScriptedUsbLink(WchLinkE,
        [
            new UsbWrite(1, [0x81, 0x0D, 0x01, 0x01]), new UsbRead(1, [0x82, 0x0D, 0x04, 0x02, 0x08, 0x12, 0x00]),
            // the attach: the speed, then 13 2, refused twice (no chip yet), then the chip's family and id, big-endian
            new UsbWrite(1, [0x81, 0x0C, 0x02, 0x09, 0x01]), new UsbRead(1, [0x82, 0x0C, 0x01, 0x01]),
            new UsbWrite(1, [0x81, 0x0D, 0x01, 0x02]), new UsbRead(1, [0x81, 0x55, 0x01, 0x01]),
            new UsbWrite(1, [0x81, 0x0C, 0x02, 0x09, 0x01]), new UsbRead(1, [0x82, 0x0C, 0x01, 0x01]),
            new UsbWrite(1, [0x81, 0x0D, 0x01, 0x02]), new UsbRead(1, [0x81, 0x55, 0x01, 0x01]),
            new UsbWrite(1, [0x81, 0x0C, 0x02, 0x09, 0x01]), new UsbRead(1, [0x82, 0x0C, 0x01, 0x01]),
            new UsbWrite(1, [0x81, 0x0D, 0x01, 0x02]), new UsbRead(1, [0x82, 0x0D, 0x05, 0x09, 0x00, 0x30, 0x05, 0x00]),
            new UsbWrite(1, [0x81, 0x06, 0x01, 0x01]), new UsbRead(1, [0x82, 0x06, 0x01, 0x02]),
            // a debug-module access: the register, the data (big-endian), the operation; busy once, then done
            new UsbWrite(1, [0x81, 0x08, 0x06, 0x10, 0x80, 0x00, 0x00, 0x01, 0x02]), new UsbRead(1, [0x82, 0x08, 0x06, 0x10, 0, 0, 0, 0, 3]),
            new UsbWrite(1, [0x81, 0x08, 0x06, 0x10, 0x80, 0x00, 0x00, 0x01, 0x02]), new UsbRead(1, [0x82, 0x08, 0x06, 0x10, 0, 0, 0, 0, 0]),
            new UsbWrite(1, [0x81, 0x08, 0x06, 0x11, 0, 0, 0, 0, 0x01]), new UsbRead(1, [0x82, 0x08, 0x06, 0x11, 0x00, 0x03, 0x02, 0x00, 0]),
            new UsbWrite(1, [0x81, 0x0D, 0x01, 0xFF]), new UsbRead(1, [0x82, 0x0D, 0x00]),
        ]);
        var probe = new WchLinkProbe(link, delays.Add);

        Assert.Equal(new WchLinkInfo(2, 8, 18), probe.Info());
        Assert.Equal(((byte)9, 0x00300500u), probe.Attach());
        Assert.Equal([100, 100], delays);
        Assert.False(probe.ReadProtected());
        probe.Write(RiscvDebugModule.DmControl, RiscvDebugModule.HaltReq | RiscvDebugModule.DmActive);
        Assert.Equal(0x00030200u, probe.Read(RiscvDebugModule.DmStatus));
        probe.Detach();
        Assert.True(link.Done);
    }

    [Fact]
    public void Each_wrong_answer_is_a_fault_that_says_what_came()
    {
        Assert.Equal((WchLinkFault.NoChip, "the WCH-LinkE found no chip to attach to"),
            Fault(probe => probe.Attach(), Enumerable.Range(0, WchLinkProbe.AttachTries).SelectMany(_ => new UsbStep[]
            {
                new UsbWrite(1, [0x81, 0x0C, 0x02, 0x09, 0x01]), new UsbRead(1, [0x82, 0x0C, 0x01, 0x01]),
                new UsbWrite(1, [0x81, 0x0D, 0x01, 0x02]), new UsbRead(1, [0x81, 0x55, 0x01, 0x01]),
            }).ToArray()));
        Assert.Equal((WchLinkFault.Refused, "it refused command 6 (reason 7)"),
            Fault(probe => probe.ReadProtected(), new UsbWrite(1, [0x81, 0x06, 0x01, 0x01]), new UsbRead(1, [0x81, 0x07, 0x00])));
        Assert.Equal((WchLinkFault.BadReply, "its reply to command 13 was 3 bytes: 130 12 0"),
            Fault(probe => probe.Info(), new UsbWrite(1, [0x81, 0x0D, 0x01, 0x01]), new UsbRead(1, [0x82, 0x0C, 0x00])));
        Assert.Equal((WchLinkFault.BadReply, "its reply to its information was 1 bytes: 2"),
            Fault(probe => probe.Info(), new UsbWrite(1, [0x81, 0x0D, 0x01, 0x01]), new UsbRead(1, [0x82, 0x0D, 0x01, 0x02])));
        Assert.Equal((WchLinkFault.WireFailed, "the read of debug register 17 ended in status 2"),
            Fault(probe => probe.Read(0x11), new UsbWrite(1, [0x81, 0x08, 0x06, 0x11, 0, 0, 0, 0, 1]),
                new UsbRead(1, [0x82, 0x08, 0x06, 0x11, 0, 0, 0, 0, 2])));
        // wlink's "not attached": busy, all ones, from register 125, is not waited for
        Assert.Equal((WchLinkFault.WireFailed, "the write of debug register 16 ended in status 3"),
            Fault(probe => probe.Write(0x10, 1), new UsbWrite(1, [0x81, 0x08, 0x06, 0x10, 0, 0, 0, 1, 2]),
                new UsbRead(1, [0x82, 0x08, 0x06, 0x7D, 0xFF, 0xFF, 0xFF, 0xFF, 3])));
        // a reply left over from a session stopped in the middle is read away first, until nothing comes
        var drained = new ScriptedUsbLink(WchLinkE, [new UsbRead(1, [0x82, 0x08, 0x06]), new UsbRead(1, []) { Fails = UsbFailure.Timeout }]);
        new WchLinkProbe(drained, _ => { }).Drain();
        Assert.True(drained.Done);

        static (WchLinkFault, string) Fault(Action<WchLinkProbe> act, params UsbStep[] steps)
        {
            var error = Assert.Throws<WchLinkException>(() => act(new WchLinkProbe(new ScriptedUsbLink(WchLinkE, steps), _ => { })));
            return (error.Fault, error.Message);
        }
    }

    // ---- whole flashes ----

    [Fact]
    public void The_CH32V003_gets_each_page_erased_and_written_through_the_page_buffer_read_back_and_restarted()
    {
        var chip = new FakeWchLinkE();
        Array.Fill(chip.Flash, (byte)0x00, 0, 512);   // an old program
        var program = Bytes(200, 1);
        var stages = new List<FlashProgress>();

        Flash(chip, Bin(program), stages);

        Assert.Equal(program, chip.Flash[..200]);
        Assert.All(chip.Flash[200..256], b => Assert.Equal(0xFF, b));   // the last page filled with 255s
        Assert.All(chip.Flash[256..512], b => Assert.Equal(0x00, b));   // pages past the program untouched
        Assert.True(chip.FlashLocked);
        Assert.False(chip.Halted);
        Assert.False(chip.Attached);
        Assert.Equal(4, chip.PagesErased);
        Assert.Equal(4, chip.PagesWritten);
        Assert.Equal([
            "WCH-LinkE: firmware 2.8; the CH32V003F4P6 answers on its debug wire",
            "WCH-LinkE: writing 200 bytes into the CH32V003's flash at its start: 4 pages of 64 bytes, each erased first",
            "WCH-LinkE: written, and read back the same as 'Blink.bin'",
            "WCH-LinkE: the CH32V003 restarted; the ch32v003-evt runs it",
        ], stages.Take(4).Select(stage => stage.Stage));
    }

    [Fact]
    public void A_read_protected_chip_is_unprotected_first_which_erases_it_then_written()
    {
        var chip = new FakeWchLinkE { ReadProtected = true };
        Array.Fill(chip.Flash, (byte)0x12);
        var stages = new List<FlashProgress>();

        Flash(chip, Bin(Bytes(64, 2)), stages);

        Assert.False(chip.ReadProtected);
        Assert.Equal(Bytes(64, 2), chip.Flash[..64]);
        Assert.All(chip.Flash[64..], b => Assert.Equal(0xFF, b));   // the unprotect erased the rest
        Assert.Contains(stages, stage => stage.Stage == "WCH-LinkE: the CH32V003's flash is read-protected: unprotecting it, which " +
            "erases its whole flash");
    }

    [Fact]
    public void Each_refusal_says_what_to_do()
    {
        Assert.Equal("The WCH-Link plugged in is the plain WCH-Link (on a CH549, firmware 2.8), which cannot write the CH32V003: " +
            "that takes a WCH-LinkE, whose single-wire debug reaches the chip's SWIO pin.", Refused(new FakeWchLinkE { Variant = 1 }));
        Assert.Equal("The WCH-Link plugged in has firmware 2.8, too old to say which WCH-Link it is: update it with WCH-LinkUtility " +
            "(https://www.wch-ic.com/downloads/WCH-LinkUtility_ZIP.html), then flash again. The CH32V003 takes a WCH-LinkE.",
            Refused(new FakeWchLinkE { Variant = null }));
        Assert.StartsWith("The WCH-LinkE did not reach the chip: wire ", Refused(new FakeWchLinkE { NoChip = true }), StringComparison.Ordinal);
        Assert.Equal("The chip the WCH-LinkE reached is a CH32V20x, not the CH32V003 the target 'ch32v003-evt' is for: flash it with " +
            "its own board's target (-t).", Refused(new FakeWchLinkE { Family = 0x05 }));
        Assert.Equal("The chip the WCH-LinkE reached is not a CH32V003 (the WCH-LinkE says its family is 99), which the target " +
            "'ch32v003-evt' is for: flash it with its own board's target (-t).", Refused(new FakeWchLinkE { Family = 99 }));

        var guarded = Refused(new FakeWchLinkE { WriteProtected = true });
        Assert.StartsWith("The CH32V003's flash is write-protected where the program goes (erasing page 1 of 4): unprotect it with wlink ",
            guarded, StringComparison.Ordinal);
        Assert.EndsWith(" Until then the CH32V003's flash holds part of a program.", guarded, StringComparison.Ordinal);

        var program = Bytes(200, 1);
        Assert.Equal($"The CH32V003's flash does not hold what was written: byte 77 of 'Blink.bin' reads {program[77] ^ 0x10} where the " +
            $"file has {program[77]} (1 byte differs). Flash again; if it fails at the same byte, the chip's flash is worn out.",
            Refused(new FakeWchLinkE { StuckByte = 77 }));
    }

    [Fact]
    public void A_WCH_LinkE_in_its_ARM_mode_is_told_how_to_switch_and_the_file_must_be_a_bin_that_fits()
    {
        var arm = new FakeUsbHost().Add(new UsbFound(new UsbId(0x1A86, 0x8012), "/dev/bus/usb/001/016") { Product = "WCH-Link" },
            _ => throw new InvalidOperationException("not opened"));
        var message = Assert.Throws<ChipSharpException>(() => new WchLinkFlasher(arm, () => [], _ => { })
            .Flash(Bin(Bytes(10, 3)), Shipped.Load("ch32v003-evt"), new FlashOptions(), null)).Message;
        Assert.Contains("ARM", message, StringComparison.Ordinal);

        var target = Shipped.Load("ch32v003-evt");
        var hex = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "Blink.hex");
        File.WriteAllText(hex, ":00000001FF\n");
        Assert.Equal("wch-link writes a raw .bin alone, and 'Blink.hex' is not one: give it the .bin chipsharp build wrote (target " +
            "'ch32v003-evt' must have \"image\": \"bin\").", Assert.Throws<ChipSharpException>(() => WchLinkFlasher.Image(hex, target,
                Ch32v003Flash.Origin)).Message);
        Assert.Equal("'Blink.bin' is empty: there is nothing to write. Give it the .bin chipsharp build wrote.",
            Assert.Throws<ChipSharpException>(() => WchLinkFlasher.Image(Bin([]), target, Ch32v003Flash.Origin)).Message);
        Assert.Equal("'Blink.bin' is 16385 bytes, more than the 16384 bytes of the CH32V003's flash from where it goes (16384 in all): " +
            "build the program for the target again, or make it smaller.", Assert.Throws<ChipSharpException>(() =>
                WchLinkFlasher.Image(Bin(new byte[16385]), target, Ch32v003Flash.Origin)).Message);
        var image = WchLinkFlasher.Image(Bin([1, 2, 3]), target, Ch32v003Flash.Origin);
        Assert.Equal((64, 3), (image.Pages.Length, image.Length));
        Assert.Equal(Ch32v003Flash.Origin, WchLinkFlasher.Start(target));
    }

    // ---- helpers ----

    private void Flash(FakeWchLinkE chip, string bin, List<FlashProgress>? stages = null) =>
        new WchLinkFlasher(new FakeUsbHost().Add(WchLinkE, _ => chip), () => [], _ => { }).Flash(bin, Shipped.Load("ch32v003-evt"),
            new FlashOptions(), stages is null ? null : new Stages(stages));

    private string Refused(FakeWchLinkE chip) =>
        Assert.Throws<ChipSharpException>(() => Flash(chip, Bin(Bytes(200, 1)))).Message;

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

    /// <summary>
    /// A WCH-LinkE in its RISC-V mode with a CH32V003 behind it: the WCH-Link's commands (wlink's and minichlink's facts) over
    /// a RISC-V debug module of the External Debug Support 0.13.2 (dmcontrol's halt and resume, dmstatus, hartinfo's data0 at
    /// 0xe00000f4, abstract commands that write the core's registers and run the program buffer, autoexec on data0) whose
    /// program buffer this model runs, instruction by instruction (c.lw, c.sw, c.addi, c.andi, c.bnez, c.ebreak), against the
    /// chip's memory: data0 and data1, the flash controller of the CH32V003's reference manual (KEYR and MODEKEYR's keys,
    /// CTLR's LOCK, FLOCK, PAGE_PG, PAGE_ER, BUFLOAD, BUFRST and STRT, ADDR, STATR's WRPRTERR and EOP) and its 16 KB of flash in
    /// 64-byte pages, programmed through the page buffer.
    /// </summary>
    private sealed class FakeWchLinkE : IUsbLink
    {
        private const uint DataBase = 0xE00000F4, FlashBase = 0x08000000;
        private const uint Keyr = 0x40022004, Statr = 0x4002200C, Ctlr = 0x40022010, Addr = 0x40022014, ModeKeyr = 0x40022024;

        private readonly Queue<byte[]> _replies = new();
        private readonly uint[] _gpr = new uint[32];
        private readonly uint[] _progbuf = new uint[8];
        private readonly byte[] _pageBuffer = new byte[64];
        private uint _data0, _data1, _command, _auto, _abstractcs;
        private uint _ctlr = (1u << 7) | (1u << 15), _statr, _addr;
        private int _keys, _modeKeys;

        public UsbFound Device => WchLinkE;

        public int Interface => 0;

        public byte? Variant { get; init; } = 18;

        public byte Family { get; init; } = 9;

        public bool NoChip { get; init; }

        public bool ReadProtected { get; set; }

        public bool WriteProtected { get; init; }

        /// <summary>A flash byte that reads back with bit 4 flipped; -1 for none.</summary>
        public int StuckByte { get; init; } = -1;

        public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, 16 * 1024).ToArray();

        public bool Halted { get; private set; }

        public bool Attached { get; private set; }

        public int PagesErased { get; private set; }

        public int PagesWritten { get; private set; }

        public bool FlashLocked => (_ctlr & ((1u << 7) | (1u << 15))) != 0;

        public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds)
        {
            Assert.Equal(1, endpoint);
            Assert.Equal(0x81, data[0]);
            Assert.Equal(data.Length - 3, data[2]);
            var payload = data[3..].ToArray();
            switch (data[1], payload.Length > 0 ? payload[0] : -1)
            {
                case (0x0D, 0x01):
                    Reply(0x0D, Variant is { } variant ? [2, 8, variant, 0] : [2, 8]);
                    break;
                case (0x0C, _):
                    Reply(0x0C, [1]);
                    break;
                case (0x0D, 0x02):
                    if (NoChip)
                    {
                        _replies.Enqueue([0x81, 0x55, 0x01, 0x01]);
                        break;
                    }

                    Attached = true;
                    Reply(0x0D, [Family, 0x00, 0x30, 0x05, 0x00]);
                    break;
                case (0x0D, 0xFF):
                    Attached = false;
                    Reply(0x0D, []);
                    break;
                case (0x06, 0x01):
                    Reply(0x06, [ReadProtected ? (byte)1 : (byte)2]);
                    break;
                case (0x06, 0x02):
                    ReadProtected = false;
                    Array.Fill(Flash, (byte)0xFF);
                    Reply(0x06, []);
                    break;
                case (0x08, _):
                    var value = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(1));
                    var result = payload[5] == 1 ? DmiRead(payload[0]) : DmiWrite(payload[0], value);
                    var reply = new byte[6];
                    reply[0] = payload[0];
                    BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(1), result);
                    Reply(0x08, reply);
                    break;
                default:
                    throw new InvalidOperationException($"command {data[1]} {Convert.ToHexString(payload)}");
            }
        }

        public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds)
        {
            if (_replies.Count == 0)
            {
                throw new UsbException(UsbFailure.Timeout, "nothing to read");
            }

            var reply = _replies.Dequeue();
            reply.CopyTo(data);
            return reply.Length;
        }

        public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds) => throw new UsbException(UsbFailure.Stall, "none");

        public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "none");

        public void Dispose()
        {
        }

        private void Reply(byte command, byte[] payload) => _replies.Enqueue([0x82, command, (byte)payload.Length, .. payload]);

        private uint DmiRead(byte register)
        {
            switch (register)
            {
                case RiscvDebugModule.Data0:
                    var value = _data0;
                    if ((_auto & 1) != 0)
                    {
                        Execute(_command);   // autoexec: the read gives the word before the program runs again
                    }

                    return value;
                case RiscvDebugModule.Data1:
                    return _data1;
                case RiscvDebugModule.DmStatus:
                    return Halted ? RiscvDebugModule.AllHalted : RiscvDebugModule.AllRunning | RiscvDebugModule.AllResumeAck;
                case RiscvDebugModule.HartInfo:
                    return 0x00002000 | (DataBase & 0x7FF);
                case RiscvDebugModule.AbstractCs:
                    return _abstractcs;
                default:
                    return 0;
            }
        }

        private uint DmiWrite(byte register, uint value)
        {
            switch (register)
            {
                case RiscvDebugModule.Data0:
                    _data0 = value;
                    if ((_auto & 1) != 0)
                    {
                        Execute(_command);
                    }

                    break;
                case RiscvDebugModule.Data1:
                    _data1 = value;
                    break;
                case RiscvDebugModule.DmControl:
                    if ((value & RiscvDebugModule.HaltReq) != 0)
                    {
                        Halted = true;
                    }
                    else if ((value & RiscvDebugModule.ResumeReq) != 0)
                    {
                        Halted = false;
                    }

                    break;
                case RiscvDebugModule.AbstractCs:
                    _abstractcs &= ~(value & RiscvDebugModule.CmdErr);
                    break;
                case RiscvDebugModule.Command:
                    _command = value;
                    Execute(value);
                    break;
                case RiscvDebugModule.AbstractAuto:
                    _auto = value;
                    break;
                case >= RiscvDebugModule.ProgBuf0 and < RiscvDebugModule.ProgBuf0 + 8:
                    _progbuf[register - RiscvDebugModule.ProgBuf0] = value;
                    break;
            }

            return 0;
        }

        /// <summary>An abstract command: access register (a write of data0 into a register), then the program buffer when postexec.</summary>
        private void Execute(uint command)
        {
            if (!Halted)
            {
                _abstractcs |= 4u << 8;   // cmderr 4: not halted
                return;
            }

            if ((command & RiscvDebugModule.Transfer) != 0 && (command & RiscvDebugModule.Write) != 0)
            {
                _gpr[(command & 0xFFFF) - RiscvDebugModule.Gpr] = _data0;
            }

            if ((command & RiscvDebugModule.PostExec) != 0)
            {
                Run();
            }
        }

        /// <summary>The program buffer, compressed instructions two to a word, until c.ebreak.</summary>
        private void Run()
        {
            for (var pc = 0; pc < 16;)
            {
                var instruction = (ushort)(_progbuf[pc / 2] >> (pc % 2 * 16));
                if (instruction == 0x9002)
                {
                    return;
                }

                var funct3 = instruction >> 13;
                var op = instruction & 3;
                int Reg(int bits) => 8 + ((instruction >> bits) & 7);
                int MemoryOffset() => ((instruction >> 10) & 7) << 3 | ((instruction >> 6) & 1) << 2 | ((instruction >> 5) & 1) << 6;
                switch (funct3, op)
                {
                    case (0b010, 0b00):   // c.lw
                        _gpr[Reg(2)] = Load(_gpr[Reg(7)] + (uint)MemoryOffset());
                        break;
                    case (0b110, 0b00):   // c.sw
                        Store(_gpr[Reg(7)] + (uint)MemoryOffset(), _gpr[Reg(2)]);
                        break;
                    case (0b000, 0b01):   // c.addi
                        var rd = (instruction >> 7) & 31;
                        var add = (instruction >> 2) & 31 | ((instruction >> 12) & 1) << 5;
                        _gpr[rd] += (uint)(add >= 32 ? add - 64 : add);
                        break;
                    case (0b100, 0b01) when ((instruction >> 10) & 3) == 0b10:   // c.andi
                        var mask = (instruction >> 2) & 31 | ((instruction >> 12) & 1) << 5;
                        _gpr[Reg(7)] &= (uint)(mask >= 32 ? mask - 64 : mask);
                        break;
                    case (0b111, 0b01):   // c.bnez
                        var o = ((instruction >> 12) & 1) << 8 | ((instruction >> 10) & 3) << 3 | ((instruction >> 5) & 3) << 6
                            | ((instruction >> 3) & 3) << 1 | ((instruction >> 2) & 1) << 5;
                        if (_gpr[Reg(7)] != 0)
                        {
                            pc += (o >= 256 ? o - 512 : o) / 2;
                            continue;
                        }

                        break;
                    default:
                        throw new InvalidOperationException($"instruction {instruction:X4} is not one of the programs'");
                }

                pc++;
            }
        }

        private uint Load(uint address)
        {
            if (address >= FlashBase && address < FlashBase + Flash.Length)
            {
                var offset = (int)(address - FlashBase);
                var value = BinaryPrimitives.ReadUInt32LittleEndian(Flash.AsSpan(offset));
                return StuckByte >= offset && StuckByte < offset + 4 ? value ^ (0x10u << (8 * (StuckByte - offset))) : value;
            }

            return address switch
            {
                DataBase => _data0,
                DataBase + 4 => _data1,
                Ctlr => _ctlr,
                Statr => _statr,
                Addr => _addr,
                _ => 0,
            };
        }

        private void Store(uint address, uint value)
        {
            if (address >= FlashBase && address < FlashBase + Flash.Length)
            {
                // a word into the page buffer, while PAGE_PG is set
                Assert.True((_ctlr & (1u << 16)) != 0, "a store into the flash outside fast programming");
                BinaryPrimitives.WriteUInt32LittleEndian(_pageBuffer.AsSpan((int)(address & 63)), value);
                return;
            }

            switch (address)
            {
                case DataBase:
                    _data0 = value;
                    break;
                case DataBase + 4:
                    _data1 = value;
                    break;
                case Keyr:
                    _keys = (_keys, value) switch { (0, 0x45670123) => 1, (1, 0xCDEF89AB) => 2, _ => -1 };
                    if (_keys == 2)
                    {
                        _ctlr &= ~(1u << 7);
                    }

                    break;
                case ModeKeyr:
                    _modeKeys = (_modeKeys, value) switch { (0, 0x45670123) => 1, (1, 0xCDEF89AB) => 2, _ => -1 };
                    if (_modeKeys == 2 && (_ctlr & (1u << 7)) == 0)
                    {
                        _ctlr &= ~(1u << 15);
                    }

                    break;
                case Addr:
                    _addr = value;
                    break;
                case Statr:
                    _statr &= ~(value & ((1u << 4) | (1u << 5)));
                    break;
                case Ctlr:
                    Control(value);
                    break;
            }
        }

        private void Control(uint value)
        {
            if ((value & ((1u << 7) | (1u << 15))) != 0)
            {
                _ctlr |= value & ((1u << 7) | (1u << 15));   // LOCK, FLOCK: locked again until the keys
                _keys = _modeKeys = 0;
                return;
            }

            if (FlashLocked)
            {
                return;
            }

            _ctlr = value;
            var page = (int)((_addr - FlashBase) & ~63u);
            if ((value & (1u << 17)) != 0 && (value & (1u << 6)) != 0)
            {
                if (WriteProtected)
                {
                    _statr |= 1u << 4;
                    return;
                }

                Array.Fill(Flash, (byte)0xFF, page, 64);   // fast page erase
                PagesErased++;
                _statr |= 1u << 5;
            }
            else if ((value & (1u << 16)) != 0 && (value & (1u << 19)) != 0)
            {
                Array.Fill(_pageBuffer, (byte)0xFF);         // the page buffer reset
            }
            else if ((value & (1u << 16)) != 0 && (value & (1u << 6)) != 0)
            {
                for (var i = 0; i < 64; i++)
                {
                    Flash[page + i] &= _pageBuffer[i];       // fast programming of the page from its buffer
                }

                PagesWritten++;
                _statr |= 1u << 5;
            }
        }
    }
}
