using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.Avrdude.Serial;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6b, "avr-serial": ChipSharp's own clients of what avrdude talks to on a serial port (src/ChipSharp.Flasher.Avrdude's
/// Serial folder and AvrSerialFlasher), against stand-ins in the test (<see cref="FakeStk500"/>: Optiboot, or ArduinoISP
/// with a chip whose flash takes a write only where it is erased; <see cref="FakeCaterina"/>: AVR109 as Caterina answers it),
/// never a port or a board: each STK500 command's bytes and its INSYNC ... OK, the sync's retries and the Arduino's reset
/// through DTR and RTS, each AVR109 command and its answer, the chips' facts and a .hex laid out in pages, every refusal and
/// silence word for word; and whole flashes through <c>socket://127.0.0.1:port</c> of the Uno (Optiboot), the ATtiny85
/// (ArduinoISP: the chip erased first) and the Pro Micro (Caterina), each page read back, with what each failure says.
/// </summary>
public sealed class AvrSerialFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the chips and the image ----

    [Fact]
    public void The_chips_are_avrdude_confs_and_the_datasheets()
    {
        var m328p = AvrChip.Atmega328p;
        Assert.Equal(("atmega328p", "1E 95 0F", 32768, 128, 1024, (byte)0x86), (m328p.Part, AvrChip.Show(m328p.Signature),
            m328p.FlashBytes, m328p.PageBytes, m328p.EepromBytes, m328p.Stk500DeviceCode));
        var m32u4 = AvrChip.Atmega32u4;
        Assert.Equal(("atmega32u4", "1E 95 87", 32768, 128, 1024, (byte)0), (m32u4.Part, AvrChip.Show(m32u4.Signature),
            m32u4.FlashBytes, m32u4.PageBytes, m32u4.EepromBytes, m32u4.Stk500DeviceCode));
        var t85 = AvrChip.Attiny85;
        Assert.Equal(("attiny85", "1E 93 0B", 8192, 64, 512, TimeSpan.FromMilliseconds(4.5)), (t85.Part, AvrChip.Show(t85.Signature),
            t85.FlashBytes, t85.PageBytes, t85.EepromBytes, t85.ChipErase));
        Assert.Same(m328p, AvrChip.Named(" M328P "));
        Assert.Same(m32u4, AvrChip.Named("m32u4"));
        Assert.Same(t85, AvrChip.Named("t85"));
        Assert.Null(AvrChip.Named("atmega2560"));
        Assert.Equal("1E95", AvrChip.Show([0x1E, 0x95]));
    }

    [Fact]
    public void A_hex_is_laid_out_in_whole_pages_FF_where_it_loads_nothing_and_must_fit_the_flash()
    {
        var hex = Hex("Gaps.hex", (0, Bytes(10, 1)), (300, Bytes(4, 2)));

        var image = AvrFlashImage.Read(hex, AvrChip.Atmega328p);

        Assert.Equal([0, 256], image.Pages);
        Assert.Equal(14, image.Bytes);
        Assert.Equal(128, image.PageBytes);
        Assert.Equal([.. Bytes(10, 1), .. Enumerable.Repeat((byte)0xFF, 118)], image.Page(0).ToArray());
        Assert.Equal([.. Enumerable.Repeat((byte)0xFF, 44), .. Bytes(4, 2), .. Enumerable.Repeat((byte)0xFF, 80)],
            image.Page(256).ToArray());

        Assert.Equal("'Big.hex' loads bytes up to address 8200, past the attiny85's 8 KB of flash: it is not this chip's program.",
            Assert.Throws<ChipSharpException>(() => AvrFlashImage.Read(Hex("Big.hex", (8190, Bytes(10, 3))), AvrChip.Attiny85)).Message);
        Assert.Equal("'Empty.hex' loads no bytes: there is nothing to flash.",
            Assert.Throws<ChipSharpException>(() => AvrFlashImage.Read(Hex("Empty.hex"), AvrChip.Attiny85)).Message);
    }

    // ---- STK500 ----

    [Fact]
    public void Each_STK500_command_is_its_byte_its_arguments_and_CRC_EOP_answered_INSYNC_then_OK()
    {
        var optiboot = new FakeStk500(AvrChip.Atmega328p.Signature, 32768);
        var stk500 = new Stk500Client(new FakeSerialLink(optiboot, hasResetLines: false));

        stk500.Sync(10, TimeSpan.FromMilliseconds(300), resetBetween: true);
        Assert.Equal(4, stk500.Parameter(Stk500Client.SoftwareMajor));
        stk500.Describe(AvrChip.Atmega328p);
        stk500.EnterProgramming();
        Assert.Equal(AvrChip.Atmega328p.Signature, stk500.Signature());
        stk500.WritePage(256, Bytes(128, 4));
        Assert.Equal(Bytes(128, 4), stk500.ReadPage(256, 128));
        Assert.Equal(0, stk500.Universal(0x30, 0, 0, 0));
        stk500.LeaveProgramming();

        // GET_SYNC twice (the second so that a late answer is not taken for the next command's)
        Assert.Equal("30 30 41 42 45 50 75 55 64 55 74 56 51", optiboot.Kinds);
        Assert.Equal([0x30, 0x20], optiboot.Commands[0]);
        Assert.Equal([0x41, 0x81, 0x20], optiboot.Commands[2]);
        // SET_DEVICE: the device code, then the page (128), the EEPROM (1024) and the flash (32768) sizes, high byte first
        Assert.Equal([0x42, 0x86, 0, 0, 1, 1, 1, 1, 3, 0xFF, 0xFF, 0xFF, 0xFF, 0, 128, 4, 0, 0, 0, 0x80, 0, 0x20], optiboot.Commands[3]);
        Assert.Equal([0x45, 5, 4, 0xD7, 0xC2, 0, 0x20], optiboot.Commands[4]);
        // LOAD_ADDRESS takes the word address, low byte first; PROG_PAGE and READ_PAGE their length, high byte first, and 'F'
        Assert.Equal([0x55, 128, 0, 0x20], optiboot.Commands[7]);
        Assert.Equal([0x64, 0, 128, (byte)'F'], optiboot.Commands[8][..4]);
        Assert.Equal(0x20, optiboot.Commands[8][^1]);
        Assert.Equal([0x74, 0, 128, (byte)'F', 0x20], optiboot.Commands[10]);
        Assert.Equal([0x56, 0x30, 0, 0, 0, 0x20], optiboot.Commands[11]);
    }

    [Fact]
    public void The_Arduino_is_reset_through_DTR_and_RTS_and_the_sync_is_tried_again_with_a_reset_before_each_try()
    {
        var optiboot = new FakeStk500(AvrChip.Atmega328p.Signature, 32768) { SilentSyncs = 2 };
        var link = new FakeSerialLink(optiboot, "COM5");
        var stk500 = new Stk500Client(link);

        stk500.ResetIntoBootloader();
        Assert.Equal([(false, false), (true, true)], link.LineChanges);
        stk500.Sync(10, TimeSpan.FromMilliseconds(300), resetBetween: true);

        // a pulse (on, then off) before each try after the first: two failed tries, so two pulses
        Assert.Equal([(false, false), (true, true), (true, true), (false, false), (true, true), (false, false)], link.LineChanges);
        Assert.Equal("30 30 30 30", optiboot.Kinds);

        // ArduinoISP is not reset between the tries, and a link without lines is never reset
        var isp = new FakeStk500(AvrChip.Attiny85.Signature, 8192, isp: true) { SilentSyncs = 1 };
        var ispLink = new FakeSerialLink(isp);
        new Stk500Client(ispLink).Sync(10, TimeSpan.FromMilliseconds(300), resetBetween: false);
        Assert.Empty(ispLink.LineChanges);
        var socket = new FakeSerialLink(new FakeStk500(AvrChip.Atmega328p.Signature, 32768), hasResetLines: false);
        new Stk500Client(socket).ResetIntoBootloader();
        Assert.Empty(socket.LineChanges);
    }

    [Fact]
    public void Each_wrong_STK500_answer_says_what_came()
    {
        var silent = new FakeStk500(AvrChip.Atmega328p.Signature, 32768) { Listening = false };
        var error = Assert.Throws<AvrSerialException>(() =>
            new Stk500Client(new FakeSerialLink(silent, "COM5")).Sync(3, TimeSpan.FromMilliseconds(10), resetBetween: false));
        Assert.True(error.NoAnswer);
        Assert.Equal("COM5: nothing answered STK500's GET_SYNC (3 tries).", error.Message);

        Assert.Equal("COM5: no answer to STK500's command 75.", Fail([]));
        Assert.Equal("COM5: the bootloader or programmer is out of sync (NOSYNC to command 75).", Fail([0x15]));
        Assert.Equal("COM5: 41 in answer to STK500's command 75, not INSYNC (14).", Fail([0x41]));
        Assert.Equal("COM5: the answer to STK500's command 75 stopped after 2 of 3 bytes.", Fail([0x14, 0x1E, 0x95]));
        Assert.Equal("COM5: STK500's command 75 failed (FAILED).", Fail([0x14, 1, 2, 3, 0x11]));
        Assert.Equal("COM5: the answer to STK500's command 75 did not end.", Fail([0x14, 1, 2, 3]));
        Assert.Equal("COM5: 12 at the end of the answer to STK500's command 75, not OK (10).", Fail([0x14, 1, 2, 3, 0x12]));
        Assert.True(Assert.Throws<AvrSerialException>(() => new Stk500Client(new FakeSerialLink(new Canned([]), "COM5")).Signature())
            .NoAnswer);

        static string Fail(byte[] answer) =>
            Assert.Throws<AvrSerialException>(() => new Stk500Client(new FakeSerialLink(new Canned(answer), "COM5")).Signature()).Message;
    }

    // ---- AVR109 ----

    [Fact]
    public void Each_AVR109_command_is_Caterinas_letter_and_the_flash_goes_by_word_address_high_byte_first()
    {
        var caterina = new FakeCaterina(AvrChip.Atmega32u4.Signature);
        var avr109 = new Avr109Client(new FakeSerialLink(caterina, hasResetLines: false));

        Assert.Equal("CATERIN", avr109.Identify());
        Assert.Equal("10", avr109.Version());
        Assert.Equal(128, avr109.BlockSize());
        avr109.SelectDevice();
        avr109.EnterProgramming();
        Assert.Equal(AvrChip.Atmega32u4.Signature, avr109.Signature());   // it comes last byte first
        avr109.WriteBlock(0x200, Bytes(128, 5));
        Assert.Equal(Bytes(128, 5), avr109.ReadBlock(0x200, 128));
        avr109.Leave();

        Assert.Equal("SVbtTPsABAgLE", caterina.Letters);
        Assert.Equal([0x100, 0x100], caterina.Addresses);
        Assert.Equal(Bytes(128, 5), caterina.Flash[0x200..0x280]);

        Assert.Equal(0, new Avr109Client(new FakeSerialLink(new NoBlocks())).BlockSize());
    }

    [Fact]
    public void Each_wrong_AVR109_answer_says_what_came()
    {
        var silent = new FakeCaterina(AvrChip.Atmega32u4.Signature) { Listening = false };
        var error = Assert.Throws<AvrSerialException>(() => new Avr109Client(new FakeSerialLink(silent, "COM12")).Identify());
        Assert.True(error.NoAnswer);
        Assert.Equal("COM12: nothing answered AVR109's 'S' (the bootloader's name).", error.Message);

        Assert.Equal("COM12: no answer to AVR109's 'P' (programming mode).", Enter([]));
        Assert.Equal("COM12: the bootloader does not know AVR109's 'P' (programming mode) ('?').", Enter([(byte)'?']));
        Assert.Equal("COM12: 41 in answer to AVR109's 'P' (programming mode), not a carriage return.", Enter([0x41]));
        var cut = Assert.Throws<AvrSerialException>(() => new Avr109Client(new FakeSerialLink(new Canned([0x31]), "COM12")).Version());
        Assert.Equal("COM12: the answer to AVR109's 'V' stopped after 1 of 2 bytes.", cut.Message);
        Assert.False(cut.NoAnswer);
        Assert.True(Assert.Throws<AvrSerialException>(() => new Avr109Client(new FakeSerialLink(new Canned([]), "COM12")).Version()).NoAnswer);

        static string Enter(byte[] answer) =>
            Assert.Throws<AvrSerialException>(() => new Avr109Client(new FakeSerialLink(new Canned(answer), "COM12")).EnterProgramming()).Message;
    }

    // ---- whole flashes ----

    [Fact]
    public async Task The_Unos_bootloader_gets_each_page_reads_it_back_and_starts_the_program()
    {
        var optiboot = new FakeStk500(AvrChip.Atmega328p.Signature, 32768);
        using var port = new LoopbackSerialPort(optiboot);
        var hex = Hex("Blink.hex", (0, Bytes(300, 6)));
        var stages = new List<FlashProgress>();

        await Flasher().FlashAsync(hex, Shipped.Load("uno"), new FlashOptions { Port = port.Name }, new Stages(stages), CancellationToken.None);

        Assert.Null(port.Failure);
        Assert.Equal(Bytes(300, 6), optiboot.Flash[..300]);
        Assert.All(optiboot.Flash[300..384], b => Assert.Equal(0xFF, b));
        // the sync, the version, the chip described and its signature; three pages written, three read back, then left
        Assert.Equal("30 30 41 41 42 45 50 75 55 64 55 64 55 64 55 74 55 74 55 74 51", optiboot.Kinds);
        Assert.Equal($"{port.Name}: connecting to the bootloader (STK500) at 115200 baud (avr-serial: ChipSharp's own; " +
            "--flasher avrdude runs avrdude)", stages[0].Stage);
        Assert.Equal($"{port.Name}: the bootloader (STK500 4.4), the atmega328p", stages[1].Stage);
        Assert.Equal($"{port.Name}: writing, 3 of 3 pages of 128 bytes", stages[2].Stage);
        Assert.Equal($"{port.Name}: 300 bytes written and verified (3 pages); the uno runs it", stages[^1].Stage);
    }

    [Theory]
    [InlineData("attiny85", 64)]
    [InlineData("atmega328p-bare", 128)]
    public async Task ArduinoISP_erases_the_chip_first_and_writes_it_through_ISP(string board, int page)
    {
        var chip = board == "attiny85" ? AvrChip.Attiny85 : AvrChip.Atmega328p;
        var isp = new FakeStk500(chip.Signature, chip.FlashBytes, isp: true) { Software = (1, 18) };
        Array.Fill(isp.Flash, (byte)0x00);   // what an old program left: ISP writes only into erased flash
        using var port = new LoopbackSerialPort(isp);
        var hex = Hex("Blink.hex", (0, Bytes(2 * page + 10, 7)));
        var stages = new List<FlashProgress>();

        await Flasher().FlashAsync(hex, Shipped.Load(board), new FlashOptions { Port = port.Name }, new Stages(stages), CancellationToken.None);

        Assert.Equal(Bytes(2 * page + 10, 7), isp.Flash[..(2 * page + 10)]);
        // the chip erased (UNIVERSAL AC 80 00 00), then described and in programming mode again; never a fuse
        Assert.StartsWith("30 30 41 41 42 45 50 75 56 42 45 50 55 64", isp.Kinds, StringComparison.Ordinal);
        Assert.Equal([0x56, 0xAC, 0x80, 0x00, 0x00, 0x20], isp.Commands[8]);
        Assert.Single(isp.Commands, command => command[0] == FakeStk500.Universal);
        Assert.Equal($"{port.Name}: ArduinoISP 1.18, the {chip.Part} reached and erased", stages[1].Stage);
        Assert.Equal($"{port.Name}: connecting to ArduinoISP (STK500) at 19200 baud (avr-serial: ChipSharp's own; --flasher " +
            "avrdude runs avrdude)", stages[0].Stage);
    }

    [Fact]
    public async Task Caterina_on_the_Pro_Micro_gets_each_page_as_one_block_of_flash()
    {
        var caterina = new FakeCaterina(AvrChip.Atmega32u4.Signature);
        using var port = new LoopbackSerialPort(caterina);
        var hex = Hex("Blink.hex", (0, Bytes(200, 8)));
        var stages = new List<FlashProgress>();

        await Flasher().FlashAsync(hex, Shipped.Load("promicro"), new FlashOptions { Port = port.Name }, new Stages(stages),
            CancellationToken.None);

        Assert.Equal(Bytes(200, 8), caterina.Flash[..200]);
        Assert.Equal("SVbtTPsABABAgAgLE", caterina.Letters);
        Assert.Equal($"{port.Name}: CATERIN 1.0, the atmega32u4", stages[1].Stage);
        Assert.Equal($"{port.Name}: 200 bytes written and verified (2 pages); the promicro runs it", stages[^1].Stage);
    }

    [Fact]
    public async Task Each_refusal_of_a_whole_flash_says_what_to_do()
    {
        var uno = Shipped.Load("uno");
        var hex = Hex("Blink.hex", (0, Bytes(200, 9)));

        // another chip's signature
        using (var port = new LoopbackSerialPort(new FakeStk500([0x1E, 0x95, 0x14], 32768)))
        {
            Assert.Equal($"The chip on {port.Name} has the signature 1E 95 14, not the atmega328p's (1E 95 0F): flash it with its " +
                "own board's target (-t).", await Refused(hex, uno, port.Name));
        }

        // a byte that does not come back as it was written
        using (var port = new LoopbackSerialPort(new FakeStk500(AvrChip.Atmega328p.Signature, 32768) { Corrupt = 130 }))
        {
            Assert.Equal("What the flash holds after writing differs from the file at address 130: flash again (another USB cable " +
                "or port).", await Refused(hex, uno, port.Name));
        }

        // ArduinoISP that does not reach the chip: a signature of all zeros
        var attiny85 = Shipped.Load("attiny85");
        using (var port = new LoopbackSerialPort(new FakeStk500([0, 0, 0], 8192, isp: true)))
        {
            var message = await Refused(hex, attiny85, port.Name);
            Assert.StartsWith($"The programmer on {port.Name} did not reach the chip (its signature reads 00 00 00): check the ISP " +
                "wiring (", message, StringComparison.Ordinal);
            Assert.EndsWith("), and that the chip has power.", message, StringComparison.Ordinal);
        }

        // Caterina whose blocks are smaller than a page
        using (var port = new LoopbackSerialPort(new FakeCaterina(AvrChip.Atmega32u4.Signature) { BlockSize = 64 }))
        {
            Assert.Equal($"The board on {port.Name} could not be flashed: {port.Name}: CATERIN writes blocks of 64 bytes, fewer than " +
                "the atmega32u4's page (128): flash it with --flasher avrdude. Flash again, or with --flasher avrdude.",
                await Refused(hex, Shipped.Load("promicro"), port.Name));
        }

        // a bootloader that is out of sync
        using (var port = new LoopbackSerialPort(new Canned([0x14, 0x10], [0x14, 0x10], [0x15])))
        {
            Assert.Equal($"The board on {port.Name} could not be flashed: {port.Name}: the bootloader or programmer is out of sync " +
                "(NOSYNC to command 41). Flash again, or with --flasher avrdude.", await Refused(hex, uno, port.Name));
        }
    }

    [Fact]
    public async Task Nothing_answering_says_what_to_check_for_each_kind_of_board()
    {
        var hex = Hex("Blink.hex", (0, Bytes(64, 10)));

        using (var port = new LoopbackSerialPort(new FakeStk500(AvrChip.Atmega328p.Signature, 32768) { Listening = false }))
        {
            Assert.Equal($"The board on {port.Name} did not answer as its bootloader should: check that it is the target's board " +
                "on that port (another board's bootloader may need another speed than 115200 baud: an older Nano's is -t " +
                "nano-old-bootloader), close any serial monitor that has the port, and unplug the board and plug it in again. " +
                $"({port.Name}: nothing answered STK500's GET_SYNC (10 tries).)", await Refused(hex, Shipped.Load("uno"), port.Name));
        }

        using (var port = new LoopbackSerialPort(new FakeStk500(AvrChip.Attiny85.Signature, 8192, isp: true) { Listening = false }))
        {
            Assert.StartsWith($"Nothing answered on {port.Name} as ArduinoISP should: check that the Uno runs the ArduinoISP sketch " +
                "(its heartbeat LED on D9 breathes), that it is the Uno's port, and that a 10 uF capacitor joins the Uno's RESET and " +
                "GND (minus to GND), so that opening the port does not reset it.", await Refused(hex, Shipped.Load("attiny85"), port.Name),
                StringComparison.Ordinal);
        }

        using (var port = new LoopbackSerialPort(new FakeCaterina(AvrChip.Atmega32u4.Signature) { Listening = false }))
        {
            Assert.Equal($"The bootloader on {port.Name} did not answer as Caterina should: it waits about 8 s after a reset, then " +
                "runs the program again. Flash again (it resets the board through the program's port), or double-tap RST to GND " +
                $"right before it, and close any serial monitor that has a port of the promicro. ({port.Name}: nothing answered " +
                "AVR109's 'S' (the bootloader's name).)", await Refused(hex, Shipped.Load("promicro"), port.Name));
        }
    }

    [Fact]
    public async Task An_ISP_board_needs_the_programmers_port_and_a_board_whose_programmer_it_does_not_speak_is_refused()
    {
        var hex = Hex("Blink.hex", (0, Bytes(64, 11)));

        var missing = await Assert.ThrowsAsync<ChipSharpException>(() =>
            Flasher().FlashAsync(hex, Shipped.Load("attiny85"), new FlashOptions(), null, CancellationToken.None));
        Assert.Equal("chipsharp flash -t attiny85 writes the chip through an ISP programmer (an Arduino Uno running the ArduinoISP " +
            "sketch, at 19200 baud), whose serial port it must be given: add --port with the Uno's port (COM5, or /dev/ttyACM0), " +
            "as the Arduino IDE shows it under Tools > Port. Through a USBASP instead: add --programmer usbasp, and no port.",
            missing.Message);

        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("uno-usbtiny", """{ "name": "uno-usbtiny", "inherits": "uno", "avrdude": { "programmer": "usbtiny", "baud": 115200 } }"""),
            ("uno-m2560", """{ "name": "uno-m2560", "inherits": "uno", "mmcu": "atmega2560" }"""));
        var targets = new TargetLoader(folder);
        Assert.Equal("Target 'uno-usbtiny': the flasher avr-serial talks to an Arduino's bootloader (\"programmer\": \"arduino\"), to " +
            "ArduinoISP (\"stk500v1\" with \"isp\": true) and to Caterina (\"avr109\"), not to \"usbtiny\": flash it with --flasher " +
            "avrdude.", await Refused(hex, targets.Load("uno-usbtiny"), "COM5"));
        Assert.Equal("Target 'uno-m2560': the flasher avr-serial does not know the chip \"atmega2560\" (it knows atmega328p, " +
            "atmega32u4, attiny85): flash it with --flasher avrdude.", await Refused(hex, targets.Load("uno-m2560"), "COM5"));
    }

    // ---- helpers ----

    private static AvrSerialFlasher Flasher() => new(() => [], new CaterinaPorts());

    private static async Task<string> Refused(string hex, TargetDescription target, string port) =>
        (await Assert.ThrowsAsync<ChipSharpException>(() => Flasher().FlashAsync(hex, target, new FlashOptions { Port = port }, null,
            CancellationToken.None))).Message;

    private string Hex(string name, params (uint Address, byte[] Data)[] blocks)
    {
        var path = Path.Combine(_scratch, name);
        Directory.CreateDirectory(_scratch);
        using (var file = File.Create(path))
        {
            IntelHexImageFormat.Write(blocks, 0, file);
        }

        return path;
    }

    private static byte[] Bytes(int count, int seed)
    {
        var bytes = new byte[count];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>A device that answers each write with the next of its answers, then with nothing.</summary>
    private sealed class Canned(params byte[][] answers) : ISerialDevice
    {
        private int _next;

        public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
        {
            if (_next < answers.Length)
            {
                send(answers[_next++]);
            }
        }
    }

    /// <summary>Caterina that writes no blocks: 'b' answers 'N'.</summary>
    private sealed class NoBlocks : ISerialDevice
    {
        public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send) => send([(byte)'N']);
    }

    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
