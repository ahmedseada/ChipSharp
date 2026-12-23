using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;
using ChipSharp.Flasher.UsbAsp;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 3, "usbasp": ChipSharp's own USBASP client (src/ChipSharp.Flasher.UsbAsp), written clean-room from protocol
/// facts, with no USBASP and no USB: the ISP instructions (AVR910's), the chips it writes and the ones it names, a .hex in
/// pages, how each line is wired; each control request (the names in the descriptors, the slow clock, the ISP instruction
/// in wValue and wIndex, the flash's 200-byte blocks with the page's length and flags in wIndex) and what each wrong answer
/// says; and whole flashes of the ATtiny85 and the bare ATmega328P through <see cref="FakeUsbAsp"/> (the firmware's requests
/// over a chip that answers ISP), the signature checked before any erase and never a fuse or lock bit, with every refusal:
/// a device with the ids but not the names, a chip not reached, MISO's all ones, another chip, the ATmega328 for the
/// ATmega328P, an erase that never ends, a byte read back wrong, the USBASP gone mid-flash, an old firmware's clock.
/// </summary>
public sealed class UsbAspFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly UsbFound UsbAsp = new(new UsbId(0x16C0, 0x05DC), "/dev/bus/usb/001/012") { Product = "USBasp" };

    private const string Attiny85Wiring = "MOSI to the chip's MOSI, pin 5; MISO to MISO, pin 6; SCK to SCK, pin 7; RST to RESET, " +
        "pin 1; GND to pin 4; VCC to pin 8 when the USBASP powers the chip (" + UsbAspWiring.Plugs + ")";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void The_ISP_instructions_chips_and_wiring_are_the_datasheets()
    {
        Assert.Equal([0xAC, 0x53, 0x00, 0x00], AvrIsp.ProgrammingEnable);
        Assert.Equal([0xAC, 0x80, 0x00, 0x00], AvrIsp.ChipErase);
        Assert.Equal([0xF0, 0x00, 0x00, 0x00], AvrIsp.PollReady);
        Assert.Equal([0x30, 0x00, 0x02, 0x00], AvrIsp.ReadSignature(2));
        Assert.True(AvrIsp.IsBusy([0, 0, 0, 1]));
        Assert.False(AvrIsp.IsBusy([0xF0, 0, 0, 0xFE]));

        Assert.Equal([AvrIspChip.Attiny85, AvrIspChip.Atmega328p], AvrIspChip.Writable);
        Assert.Equal((8192, 64), (AvrIspChip.Attiny85.FlashBytes, AvrIspChip.Attiny85.PageBytes));
        Assert.Equal((32768, 128), (AvrIspChip.Atmega328p.FlashBytes, AvrIspChip.Atmega328p.PageBytes));
        Assert.Same(AvrIspChip.Atmega328p, AvrIspChip.Named("m328p"));
        Assert.Null(AvrIspChip.Named("atmega168"));
        Assert.Equal("ATmega328", AvrIspChip.NameOf([0x1E, 0x95, 0x14]));
        Assert.Equal("ATtiny45", AvrIspChip.NameOf([0x1E, 0x92, 0x06]));
        Assert.Null(AvrIspChip.NameOf([0x1F, 0x93, 0x0B]));
        Assert.Null(AvrIspChip.NameOf([0x1E, 0x93]));
        Assert.Equal("1E 93 0B", AvrIspChip.Show([0x1E, 0x93, 0x0B]));

        Assert.Equal(Attiny85Wiring, UsbAspWiring.Of(Shipped.Load("attiny85")));
        Assert.Equal("MOSI to the chip's MOSI, pin 17; MISO to MISO, pin 18; SCK to SCK, pin 19; RST to RESET, pin 1; GND to pins 8 " +
            $"and 22; VCC to pins 7 and 20 when the USBASP powers the chip ({UsbAspWiring.Plugs})", UsbAspWiring.Of(Shipped.Load("atmega328p-bare")));
        Assert.Equal("its MOSI, MISO, SCK, RST and GND to the chip's MOSI, MISO, SCK, RESET and GND, and its VCC to the chip's VCC when " +
            $"the USBASP powers the chip ({UsbAspWiring.Plugs})", UsbAspWiring.Of(Shipped.Load("uno")));
    }

    [Fact]
    public void A_hex_is_laid_out_in_the_chips_pages_and_must_be_Intel_HEX_with_bytes_that_fit()
    {
        var image = AvrIspImage.Read(Hex((0, Bytes(70, 1)), (200, Bytes(2, 2))), AvrIspChip.Attiny85, "attiny85");
        Assert.Equal([0, 64, 192], image.Pages);
        Assert.Equal(72, image.Bytes);
        Assert.Equal([.. Bytes(70, 1)[64..], .. Enumerable.Repeat((byte)0xFF, 58)], image.Page(64).ToArray());

        Assert.Equal("'Big.hex' loads bytes up to address 8194, past the ATtiny85's 8 KB of flash: it is not a program for this chip " +
            "(build it for the target 'attiny85').", Assert.Throws<ChipSharpException>(() =>
                AvrIspImage.Read(Hex([(8190u, (byte[])[1, 2, 3, 4])], "Big.hex"), AvrIspChip.Attiny85, "attiny85")).Message);
        var bin = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "Blink.bin");
        File.WriteAllBytes(bin, [0, 1, 2]);
        Assert.Equal("'Blink.bin' is not an Intel HEX file: give the flasher usbasp the .hex chipsharp build wrote for target 'attiny85'.",
            Assert.Throws<ChipSharpException>(() => AvrIspImage.Read(bin, AvrIspChip.Attiny85, "attiny85")).Message);
        Assert.Equal("'Empty.hex' loads no bytes: there is nothing to flash.",
            Assert.Throws<ChipSharpException>(() => AvrIspImage.Read(Hex([], "Empty.hex"), AvrIspChip.Attiny85, "attiny85")).Message);
    }

    [Fact]
    public void Each_request_is_the_firmwares_and_each_wrong_answer_says_what_came()
    {
        var link = new ScriptedUsbLink(UsbAsp,
        [
            new UsbControlIn(new UsbRequest(0xC0, 10, 8, 0), [0], Asked: 4),
            new UsbControlIn(new UsbRequest(0xC0, 5, 0, 0), [0], Asked: 4),
            new UsbControlIn(new UsbRequest(0xC0, 3, 0x0030, 0x0001), [0, 0x30, 0, 0x93], Asked: 4),
            new UsbControlOut(new UsbRequest(0x40, 6, 0x0040, 0x0340), Bytes(64, 3)),
            new UsbControlOut(new UsbRequest(0x40, 6, 0x0100, 0x1100), Bytes(256, 4)[..200]),
            new UsbControlOut(new UsbRequest(0x40, 6, 0x01C8, 0x1200), Bytes(256, 4)[200..]),
            new UsbControlIn(new UsbRequest(0xC0, 4, 0x0100, 0), Bytes(256, 4)[..200], Asked: 200),
            new UsbControlIn(new UsbRequest(0xC0, 4, 0x01C8, 0), Bytes(256, 4)[200..], Asked: 56),
            new UsbControlIn(new UsbRequest(0xC0, 1, 0, 0), [], Asked: 4),
            new UsbControlIn(new UsbRequest(0xC0, 2, 0, 0), [], Asked: 4),
        ]);
        var device = new UsbAspDevice(link);

        Assert.True(device.Clock(UsbAspDevice.SlowClock));
        Assert.True(device.EnterProgramming());
        Assert.Equal([0, 0x30, 0, 0x93], device.Send(AvrIsp.ReadSignature(1)));
        device.WritePage(0x40, Bytes(64, 3));        // one block: the first and the last, 64 in wIndex's low byte
        device.WritePage(0x100, Bytes(256, 4));      // a 256-byte page: 200 then 56, its length's high nibble in wIndex
        var back = new byte[256];
        device.ReadFlash(0x100, back);
        Assert.Equal(Bytes(256, 4), back);
        device.Connect();
        device.Disconnect();
        Assert.True(link.Done);

        Assert.False(new UsbAspDevice(new ScriptedUsbLink(UsbAsp, [new UsbControlIn(UsbRequest.VendorIn(10, 8), [])])).Clock(8));
        Assert.Equal(("it answers the request that starts programming with nothing", true), Error(
            new UsbControlIn(UsbRequest.VendorIn(5), []), device => device.EnterProgramming()));
        Assert.Equal(("it answers an ISP instruction with nothing", true), Error(
            new UsbControlIn(UsbRequest.VendorIn(3, 0x53AC, 0), []), device => device.Send(AvrIsp.ProgrammingEnable)));
        Assert.Equal(("it answered an ISP instruction with 2 bytes, not 4", false), Error(
            new UsbControlIn(UsbRequest.VendorIn(3, 0x53AC, 0), [1, 2]), device => device.Send(AvrIsp.ProgrammingEnable)));
        Assert.Equal(("it answers a read of the flash with nothing", true), Error(
            new UsbControlIn(UsbRequest.VendorIn(4, 0), []), device => device.ReadFlash(0, new byte[64])));
        Assert.Equal(("it answered a read of 64 bytes of the flash at byte 0 with 10", false), Error(
            new UsbControlIn(UsbRequest.VendorIn(4, 0), new byte[10]), device => device.ReadFlash(0, new byte[64])));
        Assert.Equal("its device descriptor came with 8 bytes, too few to hold its names", Assert.Throws<UsbException>(() =>
            new UsbAspDevice(new ScriptedUsbLink(UsbAsp, [new UsbControlIn(UsbRequest.StandardIn(6, 0x0100), new byte[8])])).Names()).Message);
        Assert.Equal(((string?)null, (string?)null),
            new UsbAspDevice(new ScriptedUsbLink(UsbAsp, [new UsbControlIn(UsbRequest.StandardIn(6, 0x0100), new byte[18])])).Names());

        static (string, bool) Error(UsbStep step, Action<UsbAspDevice> act)
        {
            var error = Assert.Throws<UsbAspException>(() => act(new UsbAspDevice(new ScriptedUsbLink(UsbAsp, [step]))));
            return (error.Message, error.MissingRequest);
        }
    }

    // ---- whole flashes ----

    [Theory]
    [InlineData("attiny85", 0x93, 0x0B, 64, 8192)]
    [InlineData("atmega328p-bare", 0x95, 0x0F, 128, 32768)]
    public void A_chip_with_no_bootloader_is_checked_erased_written_read_back_and_let_go_never_a_fuse(string board, byte first,
        byte second, int page, int flash)
    {
        var usbAsp = new FakeUsbAsp([0x1E, first, second], flash, page);
        Array.Fill(usbAsp.Flash, (byte)0x00);   // an old program
        var program = Bytes(page * 2 + 5, 5);
        var stages = new List<FlashProgress>();

        Flash(usbAsp, board, program, stages);

        Assert.Equal(program, usbAsp.Flash[..program.Length]);
        Assert.All(usbAsp.Flash[program.Length..], b => Assert.Equal(0xFF, b));   // the chip erased whole
        // the signature before the erase; the erase once; no instruction that writes a fuse or a lock bit (AC A0, A8, A4, E0)
        var instructions = usbAsp.Instructions.Select(Convert.ToHexString).ToList();
        Assert.True(instructions.IndexOf("30000200") < instructions.IndexOf("AC800000"));
        Assert.Single(instructions, instruction => instruction == "AC800000");
        Assert.DoesNotContain(instructions, instruction => instruction.StartsWith("ACA", StringComparison.Ordinal)
            || instruction.StartsWith("ACE", StringComparison.Ordinal));
        Assert.False(usbAsp.Connected);   // RESET let go of
        Assert.Equal(8, usbAsp.Clock);
        Assert.Equal([
            $"USBASP: found {UsbAsp}; ISP clock 93.75 kHz",
            $"USBASP: reached the {(board == "attiny85" ? "ATtiny85" : "ATmega328P")}; erasing its flash",
            $"USBASP: writing {program.Length} bytes: 3 pages of {page} bytes",
            "USBASP: written 3 of 3 pages",
            "USBASP: read back 3 of 3 pages",
            $"USBASP: {program.Length} bytes written and verified (3 pages); the {board} runs it",
        ], stages.Select(stage => stage.Stage));
    }

    [Fact]
    public void Each_refusal_says_what_to_check_and_whether_the_flash_was_erased()
    {
        const string Erased = " The ATtiny85's flash was erased, and holds at most part of the program until it is flashed again.";

        Assert.Equal("The USB device 16c0:05dc plugged in is not a USBASP: it says it is \"V-USB device\" by \"obdev.at\", where a USBASP " +
            "says \"USBasp\" by \"www.fischl.de\". Many hobby USB devices share the ids 16c0:05dc, so a USBASP is known by its names, " +
            "as avrdude knows it. Plug the USBASP in and unplug the other device. (A clone whose firmware names itself otherwise is " +
            "not one ChipSharp knows; avrdude's own -c usbasp-clone takes it.)",
            Refused(new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { Names = ("obdev.at", "V-USB device") }));

        var silent = new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { Answers = false };
        Assert.Equal($"The USBASP did not reach the ATtiny85: it does not answer the instruction that starts programming. Check the wiring: " +
            $"{Attiny85Wiring}. Check that the chip has 5 V: the USBASP's own on its VCC pin with its supply jumper on, or the " +
            "breadboard's, the grounds joined. A chip whose fuses pick a crystal runs, and answers, only with the crystal in place (and " +
            "its two 22 pF capacitors). A chip whose reset pin was made an I/O pin (its RSTDISBL fuse programmed) answers no ISP " +
            "programmer again: only a high-voltage programmer brings it back.", Refused(silent));
        Assert.Equal(3, silent.Connects);   // three tries, each a fresh connect

        Assert.Equal($"The USBASP reached no ATtiny85: the chip took programming mode, but its signature reads all ones, as a MISO line " +
            $"pulled high reads. Check the wiring, above all MISO: {Attiny85Wiring}. Check that nothing else on the board drives the " +
            "ISP lines, then flash again. Nothing was written.", Refused(new FakeUsbAsp([0xFF, 0xFF, 0xFF], 8192, 64)));
        Assert.Contains("its signature reads all zeros, as a MISO line held low reads.", Refused(new FakeUsbAsp([0, 0, 0], 8192, 64)),
            StringComparison.Ordinal);
        Assert.Equal("The chip on the USBASP is an ATtiny45, not the ATtiny85 the target 'attiny85' is for: flash it with its own board's " +
            "target (-t), or put the target's chip on the USBASP. Nothing was written.", Refused(new FakeUsbAsp([0x1E, 0x92, 0x06], 4096, 64)));
        Assert.Equal("The chip on the USBASP has the signature 1E 99 99, not the ATtiny85's (1E 93 0B) the target 'attiny85' is for: " +
            "flash it with its own board's target (-t). Nothing was written.", Refused(new FakeUsbAsp([0x1E, 0x99, 0x99], 8192, 64)));
        var m328 = new FakeUsbAsp([0x1E, 0x95, 0x14], 32768, 128);
        Assert.Equal("The chip on the USBASP is an ATmega328, not the ATmega328P the target 'atmega328p-bare' is for (the two look alike: " +
            "ATMEGA328-PU and ATMEGA328P-PU, and avrdude refuses one for the other too). Use an ATmega328P. Nothing was written.",
            Refused(m328, "atmega328p-bare"));
        Assert.DoesNotContain(m328.Instructions, instruction => instruction[1] == 0x80);   // never erased

        Assert.Equal($"The ATtiny85 did not finish erasing its flash within 109 ms (its datasheet gives 9 ms): check that its power holds " +
            "steady (a 100 nF capacitor across its VCC and GND, close to it, helps), then flash again. Its flash may be partly erased.",
            Refused(new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { Busy = true }));
        var program = Bytes(100, 6);
        Assert.Equal($"The ATtiny85's flash does not hold what was written: byte 70 reads {program[70] ^ 0x40} where 'Blink.hex' has " +
            $"{program[70]} (1 byte differs). Flash again, with short wires to the chip and its power steady; if it fails at the same " +
            "byte again, the chip's flash may be worn out.", Refused(new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { Stuck = 70 },
                program: program));
        Assert.Equal($"The USBASP went away (unplugged?) while writing page 2 of 2 (at byte 64): plug it in again, then flash again.{Erased}",
            Refused(new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { GoneAtPage = 64 }, program: program));
    }

    [Fact]
    public void An_old_firmware_runs_its_own_clock_and_says_so_and_the_target_must_be_written_through_ISP()
    {
        var old = new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { SlowClock = false };
        var stages = new List<FlashProgress>();
        Flash(old, "attiny85", Bytes(10, 7), stages);
        Assert.Equal($"USBASP: found {UsbAsp}, whose firmware is older than version 1.3: it cannot slow its ISP clock for a chip at 1 " +
            "MHz, and runs it at its own 375 kHz (8 kHz with its slow-clock jumper on)", stages[0].Stage);
        Assert.Contains("This USBASP's firmware is older than version 1.3 and cannot slow its ISP clock, which a chip at 1 MHz (a new " +
            "one: its CKDIV8 fuse) needs: put the jumper on its slow-clock pins (JP3, \"Slow SCK\"), or update its firmware " +
            "(https://www.fischl.de/usbasp/), then flash again. ",
            Refused(new FakeUsbAsp(AvrIspChip.Attiny85.Signature, 8192, 64) { SlowClock = false, Answers = false }), StringComparison.Ordinal);

        Assert.Equal("chipsharp flash -t uno writes the program through the board's bootloader, so the flasher usbasp has nothing to do: " +
            "it writes a chip with no bootloader through ISP (a target whose \"avrdude\" has \"isp\": true, as attiny85 and " +
            "atmega328p-bare), and would erase a bootloader. Flash the uno with its own flasher, avr-serial.",
            Assert.Throws<ChipSharpException>(() => UsbAspFlasher.ChipOf(Shipped.Load("uno"))).Message);
        Assert.Equal("--programmer usbtiny: the flasher usbasp writes the chip through a USBASP, so --programmer can only be usbasp, or " +
            "left out.", Assert.Throws<ChipSharpException>(() => new UsbAspFlasher(new FakeUsbHost(), (_, _) => { }).Flash(
                HexFile(Bytes(10, 8)), Shipped.Load("attiny85"), new FlashOptions(Programmer: "usbtiny"), null)).Message);
        Assert.StartsWith("No USBASP is plugged in (no USB device has its ids, 16c0:05dc): plug it in by USB, and wire it to the board: " +
            Attiny85Wiring + ". An Arduino Uno running ArduinoISP is flashed through without --programmer usbasp, with --port and its " +
            "serial port.", Assert.Throws<ChipSharpException>(() => new UsbAspFlasher(new FakeUsbHost(), (_, _) => { }).Flash(
                HexFile(Bytes(10, 8)), Shipped.Load("attiny85"), new FlashOptions(Programmer: "usbasp"), null)).Message,
            StringComparison.Ordinal);
    }

    // ---- helpers ----

    private void Flash(FakeUsbAsp usbAsp, string board, byte[] program, List<FlashProgress>? stages = null) =>
        new UsbAspFlasher(new FakeUsbHost().Add(UsbAsp, _ => usbAsp), (_, _) => { }).Flash(HexFile(program), Shipped.Load(board),
            new FlashOptions(Programmer: "usbasp"), stages is null ? null : new Stages(stages));

    private string Refused(FakeUsbAsp usbAsp, string board = "attiny85", byte[]? program = null) =>
        Assert.Throws<ChipSharpException>(() => Flash(usbAsp, board, program ?? Bytes(100, 6))).Message;

    private string Hex(params (uint Address, byte[] Data)[] blocks) => Hex(blocks, "Blink.hex");

    private string Hex((uint Address, byte[] Data)[] blocks, string name)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        using var file = File.Create(path);
        IntelHexImageFormat.Write(blocks, 0, file);
        return path;
    }

    private string HexFile(byte[] program) => Hex([(0u, program)], "Blink.hex");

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
    /// A USBASP at the other end of the USB, as Thomas Fischl's firmware answers (the facts of its protocol: the vendor
    /// requests' numbers and their data), with a chip on its ISP lines that answers AVR910's instructions: Programming Enable
    /// echoed in its third byte, the signature, the chip erase (the whole flash FF), RDY/BSY; the flash read and written in
    /// blocks of up to 200 bytes (the page's length and the first and last block's flags in wIndex, written into erased flash
    /// only). It keeps every ISP instruction.
    /// </summary>
    private sealed class FakeUsbAsp(byte[] signature, int flashBytes, int pageBytes) : IUsbLink
    {
        public UsbFound Device => UsbAsp;

        public int Interface => 0;

        public (string Manufacturer, string Product) Names { get; init; } = ("www.fischl.de", "USBasp");

        public byte[] Flash { get; } = Enumerable.Repeat((byte)0xFF, flashBytes).ToArray();

        /// <summary>False: the chip never answers Programming Enable (not wired, no power).</summary>
        public bool Answers { get; init; } = true;

        /// <summary>False: a firmware older than 1.3, which cannot choose the slow clock.</summary>
        public bool SlowClock { get; init; } = true;

        /// <summary>True: RDY/BSY says busy for ever.</summary>
        public bool Busy { get; init; }

        /// <summary>A byte address whose byte reads back with bit 6 flipped; -1 for none.</summary>
        public int Stuck { get; init; } = -1;

        /// <summary>The page address whose write finds the USBASP gone; -1 for none.</summary>
        public int GoneAtPage { get; init; } = -1;

        public List<byte[]> Instructions { get; } = [];

        public bool Connected { get; private set; }

        public int Connects { get; private set; }

        public int Clock { get; private set; } = -1;

        public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds)
        {
            if (request.RequestType == 0x80)
            {
                return Descriptor(request, data);
            }

            Assert.Equal(0xC0, request.RequestType);
            switch (request.Request)
            {
                case UsbAspDevice.ConnectRequest:
                    Connected = true;
                    Connects++;
                    return 0;
                case UsbAspDevice.DisconnectRequest:
                    Connected = false;
                    return 0;
                case UsbAspDevice.ClockRequest:
                    if (!SlowClock)
                    {
                        return 0;
                    }

                    Clock = request.Value;
                    data[0] = 0;
                    return 1;
                case UsbAspDevice.EnableRequest:
                    data[0] = Answers && Connected ? (byte)0 : (byte)1;
                    return 1;
                case UsbAspDevice.TransmitRequest:
                    byte[] instruction = [(byte)request.Value, (byte)(request.Value >> 8), (byte)request.Index, (byte)(request.Index >> 8)];
                    Instructions.Add(instruction);
                    byte[] reply = [0, instruction[0], instruction[1], instruction[2]];
                    switch (instruction[0])
                    {
                        case 0x30:
                            reply[3] = signature[instruction[2]];
                            break;
                        case 0xAC when instruction[1] == 0x80:
                            Array.Fill(Flash, (byte)0xFF);
                            break;
                        case 0xF0:
                            reply[3] = Busy ? (byte)1 : (byte)0;
                            break;
                    }

                    reply.CopyTo(data);
                    return 4;
                case UsbAspDevice.ReadFlashRequest:
                    for (var i = 0; i < data.Length; i++)
                    {
                        var at = request.Value + i;
                        data[i] = at == Stuck ? (byte)(Flash[at] ^ 0x40) : Flash[at];
                    }

                    return data.Length;
                default:
                    throw new UsbException(UsbFailure.Stall, $"request {request.Request}");
            }
        }

        public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds)
        {
            Assert.Equal((0x40, UsbAspDevice.WriteFlashRequest), (request.RequestType, request.Request));
            var length = (request.Index & 0xFF) | ((request.Index >> 8) & 0xF0) << 4;
            Assert.Equal(pageBytes, length);
            if (request.Value == GoneAtPage)
            {
                throw new UsbException(UsbFailure.Disconnected, "the USBASP went away");
            }

            for (var i = 0; i < data.Length; i++)
            {
                Flash[request.Value + i] &= data[i];   // ISP writes only into erased flash
            }
        }

        public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "the USBASP has no bulk endpoint");

        public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "the USBASP has no bulk endpoint");

        public void Dispose()
        {
        }

        private int Descriptor(UsbRequest request, Span<byte> data)
        {
            switch (request.Value >> 8, request.Value & 0xFF)
            {
                case (1, _):
                    var device = new byte[18];
                    device[14] = 1;
                    device[15] = 2;
                    device.CopyTo(data);
                    return 18;
                case (3, 0):
                    byte[] languages = [4, 3, 0x09, 0x04];
                    languages.CopyTo(data);
                    return 4;
                case (3, var index):
                    var text = Encoding.Unicode.GetBytes(index == 1 ? Names.Manufacturer : Names.Product);
                    byte[] descriptor = [(byte)(2 + text.Length), 3, .. text];
                    descriptor.CopyTo(data);
                    return descriptor.Length;
                default:
                    throw new UsbException(UsbFailure.Stall, "a descriptor it does not have");
            }
        }
    }
}
