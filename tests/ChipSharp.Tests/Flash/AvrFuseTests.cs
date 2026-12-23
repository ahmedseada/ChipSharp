using System.Text;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude.Fuses;
using ChipSharp.Flasher.Usb;
using ChipSharp.Flasher.UsbAsp;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// chipsharp fuses (src/ChipSharp.Flasher.Avrdude/Fuses): the chips' fuse fields and the boards' fuses by name, from their
/// target files, and the command against a fake chip behind a fake USBASP and a fake ArduinoISP (a loopback socket): what
/// it reads, writes and reads back, and every refusal. No real port is opened.
/// </summary>
public sealed class AvrFuseTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly UsbFound UsbAsp = new(new UsbId(0x16C0, 0x05DC), "/dev/bus/usb/001/012") { Product = "USBasp" };

    private static readonly FlashOptions WithUsbAsp = new(Programmer: "usbasp");

    private static readonly byte[] Atmega328p = [0x1E, 0x95, 0x0F];

    private static readonly byte[] Attiny85 = [0x1E, 0x93, 0x0B];

    private const string Atmega328pFactory = "clock: internal RC 8 MHz, CKDIV8 on, CKOUT off, BOD off, EESAVE off, WDTON off, " +
        "boot section 2048 words, BOOTRST off, SPIEN on, RSTDISBL off, DWEN off";

    private const string Atmega328pCrystal = "clock: crystal 8 to 16 MHz (low power oscillator), CKDIV8 off, CKOUT off, BOD off, " +
        "EESAVE off, WDTON off, boot section 2048 words, BOOTRST off, SPIEN on, RSTDISBL off, DWEN off";

    private const string Attiny85Rest = "CKOUT off, BOD off, EESAVE off, WDTON off, SELFPRGEN off, SPIEN on, RSTDISBL off, DWEN off";

    [Fact]
    public void The_boards_fuses_by_name_give_the_datasheets_bytes_and_bytes_read_back_say_their_names()
    {
        var bare = Shipped.Load("atmega328p-bare");
        var layout = AvrFuseLayout.Of(bare)!;
        Assert.Equal("low 0x62, high 0xD9, extended 0xFF", layout.Show(layout.Factory()));
        Assert.Equal("low 0x62, high 0xD9, extended 0xFF", layout.Show(layout.BytesOf(layout.Wanted(bare))));
        var crystal = Shipped.Load("atmega328p-bare-16mhz");
        Assert.Equal("low 0xFF, high 0xD9, extended 0xFF", layout.Show(layout.BytesOf(layout.Wanted(crystal))));
        Assert.Equal(Atmega328pFactory, layout.Describe(layout.Codes(layout.Factory())));
        Assert.Equal(Atmega328pCrystal, layout.Describe(layout.Wanted(crystal)));
        Assert.Equal((0xFF, 0xFF, 0x07), (layout.Used(AvrFuseByte.Low), layout.Used(AvrFuseByte.High), layout.Used(AvrFuseByte.Extended)));
        Assert.Equal("clock: bits 000000 (not a value ChipSharp names)", layout.Fields[0].Describe(0));

        var attiny85 = Shipped.Load("attiny85");
        var tiny = AvrFuseLayout.Of(attiny85)!;
        Assert.Equal("low 0x62, high 0xDF, extended 0xFF", tiny.Show(tiny.Factory()));
        Assert.Equal("low 0xE2, high 0xDF, extended 0xFF", tiny.Show(tiny.BytesOf(tiny.Wanted(attiny85))));
        Assert.Equal(0x01, tiny.Used(AvrFuseByte.Extended));

        // the Digispark's own, micronucleus's t85_default: low 0xE1, high 0xDD, extended 0xFE
        var digispark = Shipped.Load("digispark");
        Assert.Equal("low 0xE1, high 0xDD, extended 0xFE", tiny.Show(tiny.BytesOf(tiny.Wanted(digispark))));
        Assert.Equal("clock: PLL 16 MHz, CKDIV8 off, CKOUT off, BOD 2.7 V, EESAVE off, WDTON off, SELFPRGEN on, SPIEN on, " +
            "RSTDISBL off, DWEN off", tiny.Describe(tiny.Codes(Bytes(0xE1, 0xDD, 0xFE))));
    }

    [Fact]
    public void Every_shipped_target_with_fuses_states_them_by_name_and_only_the_ISP_boards_are_written()
    {
        var written = new List<string>();
        foreach (var name in Shipped.Names)
        {
            var target = Shipped.Load(name);
            var layout = AvrFuseLayout.Of(target);
            if (target.Settings["fuses"] is null)
            {
                continue;
            }

            Assert.NotNull(layout);
            layout.CheckSafe(layout.BytesOf(layout.Wanted(target)));
            if (target.Flasher is not null && AvrFuseProgrammer.Bootloader(target) is null)
            {
                written.Add(name);
            }
        }

        Assert.Equal(["atmega328p-bare", "atmega328p-bare-16mhz", "attiny85"], written.Order());
    }

    [Fact]
    public void A_board_file_or_fuse_layout_that_is_wrong_is_refused_with_why()
    {
        string Refused(Action<JsonObject> change, bool layoutOnly = false)
        {
            var board = With(Shipped.Load("atmega328p-bare"), change);
            return Assert.Throws<ChipSharpException>(() =>
            {
                var layout = AvrFuseLayout.Of(board)!;
                if (!layoutOnly)
                {
                    layout.Wanted(board);
                }
            }).Message;
        }

        Assert.Equal("Target 'atmega328p-bare': \"fuses\" names \"clockSource\", which the atmega328p-bare's fuses do not have " +
            "(it has clock, ckdiv8, ckout, brownOut, eesave, watchdogAlwaysOn, bootSize, bootReset, spien, rstdisbl, dwen).",
            Refused(s => s["fuses"]!["clockSource"] = "rc"));
        Assert.Equal("Target 'atmega328p-bare': \"fuses\".\"clock\" must be one of rc-8mhz, crystal-8-16mhz, full-swing-crystal, " +
            "not 'rc-16mhz'.", Refused(s => s["fuses"]!["clock"] = "rc-16mhz"));
        Assert.Equal("Target 'atmega328p-bare': \"fuses\".\"ckdiv8\" must be true (programmed) or false.",
            Refused(s => s["fuses"]!["ckdiv8"] = "off"));
        Assert.Equal("Target 'atmega328p-bare' asks for SPIEN off, which chipsharp fuses never writes: ISP needs it: with SPIEN " +
            "unprogrammed no ISP programmer reaches the chip again (DS Table 31-6). Nothing was written.",
            Refused(s => s["fuses"]!["spien"] = false));
        Assert.Equal("Target 'atmega328p-bare' asks for RSTDISBL on, which chipsharp fuses never writes: it makes the reset pin " +
            "(PC6) an I/O pin, and ISP needs the reset: only a high-voltage programmer reaches the chip then (DS Table 31-6). " +
            "Nothing was written.", Refused(s => s["fuses"]!["rstdisbl"] = true));
        Assert.StartsWith("Target 'atmega328p-bare' asks for DWEN on, which chipsharp fuses never writes: debugWIRE takes the reset pin",
            Refused(s => s["fuses"]!["dwen"] = true));

        Assert.Equal("Target 'atmega328p-bare': \"fuseFields\" must have \"spien\" as a flag with \"keep\": chipsharp fuses never " +
            "writes a layout that does not say where ISP's own fuses are.", Refused(s => s["fuseFields"]!["spien"]!.AsObject().Remove("keep"), true));
        Assert.Equal("Target 'atmega328p-bare': \"fuseFields\" \"clock\": the value \"rc-8mhz\" must give 6 bits of 0 and 1, not '1000'.",
            Refused(s => s["fuseFields"]!["clock"]!["values"]!["rc-8mhz"]![0] = "1000", true));
        Assert.Equal("Target 'atmega328p-bare': \"fuseFields\" \"clock\": \"factory\" must be one of its values' names.",
            Refused(s => s["fuseFields"]!["clock"]!["factory"] = "rc-1mhz", true));
        Assert.Equal("Target 'atmega328p-bare': \"fuseFields\" has two fields on one bit of the low byte.",
            Refused(s => s["fuseFields"]!["ckout"]!["bits"] = new JsonArray(7), true));
        Assert.Equal("Target 'atmega328p-bare': \"fuseFields\" \"ckout\": \"byte\" must be low, high or extended, not 'fuse'.",
            Refused(s => s["fuseFields"]!["ckout"]!["byte"] = "fuse", true));
        Assert.Equal("Target 'atmega328p-bare': \"fuseFields\" \"brownOut\": a field of 3 bits needs \"values\", by name.",
            Refused(s => s["fuseFields"]!["brownOut"]!.AsObject().Remove("values"), true));

        var none = With(Shipped.Load("atmega328p-bare"), s => s.Remove("fuses"));
        Assert.Equal("chipsharp fuses -t atmega328p-bare: the board file says no fuses (\"fuses\"), so there is nothing to write: its " +
            "chip runs with the fuses it has. chipsharp fuses -t atmega328p-bare --read shows them.",
            Assert.Throws<ChipSharpException>(() => AvrFuseProgrammer.Plan(none, WithUsbAsp)).Message);
    }

    [Fact]
    public void A_kept_fuse_is_never_written_whatever_builds_the_bytes()
    {
        var layout = AvrFuseLayout.Of(Shipped.Load("atmega328p-bare"))!;
        string Refused(byte high) => Assert.Throws<ChipSharpException>(() => layout.CheckSafe(Bytes(0x62, high, 0xFF))).Message;

        Assert.Equal("chipsharp fuses would write SPIEN off, which it never writes: ISP needs it: with SPIEN unprogrammed no ISP " +
            "programmer reaches the chip again (DS Table 31-6). Nothing was written.", Refused(0xF9));
        Assert.StartsWith("chipsharp fuses would write RSTDISBL on, which it never writes: it makes the reset pin (PC6) an I/O pin",
            Refused(0x59));
        Assert.StartsWith("chipsharp fuses would write DWEN on, which it never writes: debugWIRE takes the reset pin", Refused(0x99));
        layout.CheckSafe(Bytes(0xFF, 0xD9, 0xFD));
    }

    [Fact]
    public void Every_refusal_says_why_before_any_programmer_is_opened()
    {
        var chip = new FakeIspChip(Atmega328p, 0x62, 0xD9, 0xFF);
        var host = new FakeUsbHost().Add(UsbAsp, _ => new FakeUsbAsp(chip));
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(host, (_, _) => { }), _ => { });
        string Refused(string board, FlashOptions options)
        {
            var target = Shipped.Load(board);
            var read = Assert.Throws<ChipSharpException>(() => fuses.Read(target, options)).Message;
            var write = Assert.Throws<ChipSharpException>(() => fuses.Write(target, options, () => true, _ => { })).Message;
            Assert.Equal(read, write);
            return read;
        }

        Assert.Equal("The uno is flashed through its bootloader (an STK500 bootloader, over serial), which can neither read nor " +
            "write fuses, and which starts only with the fuses it came with: ChipSharp leaves them as they are. chipsharp fuses " +
            "is for a chip flashed through an ISP programmer (a USBASP, or an Arduino Uno running ArduinoISP): -t " +
            "atmega328p-bare, atmega328p-bare-16mhz or attiny85. Nothing was read or written.", Refused("uno", WithUsbAsp));
        Assert.StartsWith("The nano is flashed through its bootloader (an STK500 bootloader, over serial)", Refused("nano", WithUsbAsp));
        Assert.StartsWith("The nano-old-bootloader is flashed through its bootloader (an STK500 bootloader, over serial)",
            Refused("nano-old-bootloader", new FlashOptions(Port: "COM5")));
        Assert.StartsWith("The promicro is flashed through its bootloader (Caterina, over USB serial)", Refused("promicro", WithUsbAsp));
        Assert.StartsWith("The digispark is flashed through its bootloader (Micronucleus, over USB)", Refused("digispark", WithUsbAsp));
        Assert.Equal("chipsharp fuses reads and writes an AVR chip's fuses; the pico's chip has none ChipSharp knows (its target " +
            "file gives no \"fuseFields\"). Nothing was read or written.", Refused("pico", WithUsbAsp));
        Assert.StartsWith("chipsharp fuses -t attiny85 goes through an ISP programmer: an Arduino Uno running the ArduinoISP " +
            "sketch, whose serial port it must be given (--port COM5", Refused("attiny85", new FlashOptions()));
        Assert.StartsWith("chipsharp fuses --programmer avrisp: the programmers chipsharp fuses knows are a USBASP",
            Refused("atmega328p-bare", new FlashOptions(Programmer: "avrisp")));
        Assert.StartsWith("chipsharp fuses --flasher avrdude: chipsharp fuses goes through ChipSharp's own ISP clients only",
            Refused("atmega328p-bare", new FlashOptions(Programmer: "usbasp", Flasher: "avrdude")));

        Assert.Empty(host.Opened);
        Assert.Empty(chip.Instructions);
    }

    [Fact]
    public void Read_through_a_USBASP_says_the_fuses_by_name_the_bytes_beside_them_and_writes_nothing()
    {
        var chip = new FakeIspChip(Atmega328p, 0x62, 0xD9, 0xFF);
        var usbAsp = new FakeUsbAsp(chip);
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(new FakeUsbHost().Add(UsbAsp, _ => usbAsp), (_, _) => { }), _ => { });

        Assert.Equal(
            [
                $"atmega328p-bare: the ATmega328P's fuses, through the USBASP: {Atmega328pFactory}",
                "  bytes: low 0x62, high 0xD9, extended 0xFF",
                "  as the board file wants them",
            ], fuses.Read(Shipped.Load("atmega328p-bare"), WithUsbAsp));
        Assert.Equal("  the board file wants clock: crystal 8 to 16 MHz (low power oscillator), CKDIV8 off: chipsharp fuses -t " +
            "atmega328p-bare-16mhz writes them", fuses.Read(Shipped.Load("atmega328p-bare-16mhz"), WithUsbAsp)[2]);

        Assert.All(chip.Instructions, instruction => Assert.Contains(instruction[0], (byte[])[0x30, 0x50, 0x58]));
        Assert.Equal((0x62, 0xD9, 0xFF), (chip.Low, chip.High, chip.Extended));
        Assert.False(usbAsp.Connected);
    }

    [Fact]
    public void Write_through_a_USBASP_says_what_changes_writes_only_those_bytes_and_reads_them_back()
    {
        var chip = new FakeIspChip(Atmega328p, 0x62, 0xD9, 0xFF);
        var usbAsp = new FakeUsbAsp(chip);
        var delays = new List<int>();
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(new FakeUsbHost().Add(UsbAsp, _ => usbAsp), (ms, _) => delays.Add(ms)),
            _ => throw new InvalidOperationException("ArduinoISP's wait"));
        var output = new List<string>();
        var asked = 0;

        Assert.True(fuses.Write(Shipped.Load("atmega328p-bare-16mhz"), WithUsbAsp, () => ++asked == 1, output.Add));

        Assert.Equal(
            [
                $"atmega328p-bare-16mhz: the ATmega328P's fuses, through the USBASP: {Atmega328pFactory} (low 0x62, high 0xD9, extended 0xFF)",
                "chipsharp fuses writes:",
                "  clock: internal RC 8 MHz -> crystal 8 to 16 MHz (low power oscillator)",
                "  CKDIV8 on -> off",
                "  bytes: low 0x62 -> 0xFF",
                "  then the chip runs, and answers ISP, only with its crystal in place",
                $"Written and read back: {Atmega328pCrystal} (low 0xFF, high 0xD9, extended 0xFF)",
                "From now on the chip runs, and answers ISP, only with its crystal in place.",
            ], output);
        Assert.Equal(1, asked);
        Assert.Equal((0xFF, 0xD9, 0xFF), (chip.Low, chip.High, chip.Extended));
        Assert.Equal([[0xAC, 0xA0, 0x00, 0xFF]], chip.Writes);
        Assert.Equal([UsbAspFlasher.ConnectMilliseconds, AvrFuseProgrammer.FuseWriteMilliseconds], delays);
        Assert.False(usbAsp.Connected);
    }

    [Fact]
    public void Write_through_ArduinoISP_on_its_port_and_read_back_says_they_are_the_boards()
    {
        var chip = new FakeIspChip(Attiny85, 0x62, 0xDF, 0xFF);
        var arduinoIsp = new FakeArduinoIsp(chip);
        using var port = new LoopbackSerialPort(arduinoIsp);
        var waits = new List<int>();
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(new FakeUsbHost(), (_, _) => { }), waits.Add);
        var output = new List<string>();
        var attiny85 = Shipped.Load("attiny85");

        Assert.True(fuses.Write(attiny85, new FlashOptions(Port: port.Name), () => true, output.Add));

        Assert.Equal(
            [
                $"attiny85: the ATtiny85's fuses, through ArduinoISP on {port.Name}: clock: internal RC 8 MHz, CKDIV8 on, {Attiny85Rest} " +
                "(low 0x62, high 0xDF, extended 0xFF)",
                "chipsharp fuses writes:",
                "  CKDIV8 on -> off",
                "  bytes: low 0x62 -> 0xE2",
                $"Written and read back: clock: internal RC 8 MHz, CKDIV8 off, {Attiny85Rest} (low 0xE2, high 0xDF, extended 0xFF)",
            ], output);
        Assert.Equal((0xE2, 0xDF, 0xFF), (chip.Low, chip.High, chip.Extended));
        Assert.Equal([[0xAC, 0xA0, 0x00, 0xE2]], chip.Writes);
        Assert.Equal([AvrFuseProgrammer.FuseWriteMilliseconds], waits);
        Assert.Equal(FakeArduinoIsp.LeaveProgmode, arduinoIsp.Commands[^1][0]);

        Assert.Equal("  as the board file wants them", fuses.Read(attiny85, new FlashOptions(Port: port.Name))[2]);
    }

    [Fact]
    public void Nothing_is_written_when_not_confirmed_or_when_the_chip_has_the_boards_fuses_already()
    {
        var chip = new FakeIspChip(Atmega328p, 0x62, 0xD9, 0xFF);
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(new FakeUsbHost().Add(UsbAsp, _ => new FakeUsbAsp(chip)), (_, _) => { }),
            _ => { });
        var output = new List<string>();

        Assert.False(fuses.Write(Shipped.Load("atmega328p-bare-16mhz"), WithUsbAsp, () => false, output.Add));
        Assert.Equal("Nothing written.", output[^1]);
        Assert.Empty(chip.Writes);

        output.Clear();
        Assert.False(fuses.Write(Shipped.Load("atmega328p-bare"), WithUsbAsp, () => throw new InvalidOperationException("asked"),
            output.Add));
        Assert.Equal(
            [
                $"atmega328p-bare: the ATmega328P's fuses, through the USBASP: {Atmega328pFactory} (low 0x62, high 0xD9, extended 0xFF)",
                "They are what the board file wants: nothing written.",
            ], output);
        Assert.Empty(chip.Writes);
    }

    [Fact]
    public void Fuses_that_do_not_read_back_as_written_are_said_by_name()
    {
        var chip = new FakeIspChip(Atmega328p, 0x62, 0xD9, 0xFF) { StuckLow = 0x80 };
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(new FakeUsbHost().Add(UsbAsp, _ => new FakeUsbAsp(chip)), (_, _) => { }),
            _ => { });

        Assert.Equal("The ATmega328P's fuses do not read back as written: CKDIV8 on where off was written (low 0x7F, not 0xFF). " +
            "Check the wiring and the chip's power, then run chipsharp fuses -t atmega328p-bare-16mhz --read.",
            Assert.Throws<ChipSharpException>(() =>
                fuses.Write(Shipped.Load("atmega328p-bare-16mhz"), WithUsbAsp, () => true, _ => { })).Message);
    }

    [Fact]
    public void A_chip_that_is_not_the_boards_or_not_reached_is_refused_and_nothing_written()
    {
        var tiny = new FakeIspChip(Attiny85, 0x62, 0xDF, 0xFF);
        var fuses = new AvrFuseProgrammer(new UsbAspFlasher(new FakeUsbHost().Add(UsbAsp, _ => new FakeUsbAsp(tiny)), (_, _) => { }),
            _ => { });
        Assert.Equal("The chip on the USBASP is an ATtiny85, not the ATmega328P: use its own board's target (-t). Nothing was written.",
            Assert.Throws<ChipSharpException>(() => fuses.Write(Shipped.Load("atmega328p-bare"), WithUsbAsp, () => true, _ => { })).Message);
        Assert.Empty(tiny.Writes);

        var unwired = new FakeIspChip([0xFF, 0xFF, 0xFF], 0xFF, 0xFF, 0xFF);
        using var port = new LoopbackSerialPort(new FakeArduinoIsp(unwired));
        var error = Assert.Throws<ChipSharpException>(() =>
            fuses.Read(Shipped.Load("attiny85"), new FlashOptions(Port: port.Name))).Message;
        Assert.StartsWith($"The programmer on {port.Name} did not reach the chip (its signature reads ", error);
        Assert.Contains("the Uno's D10 to the chip's RESET, pin 1", error);
        Assert.Empty(unwired.Writes);
    }

    private static Dictionary<AvrFuseByte, byte> Bytes(byte low, byte high, byte extended) =>
        new() { [AvrFuseByte.Low] = low, [AvrFuseByte.High] = high, [AvrFuseByte.Extended] = extended };

    private static TargetDescription With(TargetDescription board, Action<JsonObject> change)
    {
        var settings = board.Settings.DeepClone().AsObject();
        change(settings);
        return new TargetDescription
        {
            Name = board.Name, InheritanceChain = board.InheritanceChain, Backend = board.Backend, Toolchain = board.Toolchain,
            Runtime = board.Runtime, Triple = board.Triple, Cpu = board.Cpu, PointerSize = board.PointerSize,
            Endian = board.Endian, Memory = board.Memory, Pins = board.Pins, Capabilities = board.Capabilities,
            Settings = settings, MissingValues = board.MissingValues,
        };
    }

    /// <summary>
    /// An AVR chip as ISP reaches it: its signature, its three fuse bytes, and the instructions it answers (Read Signature
    /// Byte, the fuses' reads and writes, Poll RDY/BSY), each as the byte it shifts back as the fourth goes out.
    /// </summary>
    private sealed class FakeIspChip(byte[] signature, byte low, byte high, byte extended)
    {
        public byte Low { get; private set; } = low;

        public byte High { get; private set; } = high;

        public byte Extended { get; private set; } = extended;

        /// <summary>The low byte's bits that keep their value whatever is written (a write that does not take).</summary>
        public byte StuckLow { get; init; }

        public List<byte[]> Instructions { get; } = [];

        public List<byte[]> Writes => Instructions.Where(instruction => instruction[0] == 0xAC).ToList();

        public byte Send(byte[] instruction)
        {
            Instructions.Add(instruction);
            switch (instruction[0], instruction[1])
            {
                case (0x30, _):
                    return signature[instruction[2]];
                case (0x50, 0x00):
                    return Low;
                case (0x58, 0x08):
                    return High;
                case (0x50, 0x08):
                    return Extended;
                case (0xAC, 0xA0):
                    Low = (byte)((instruction[3] & ~StuckLow) | (Low & StuckLow));
                    return 0;
                case (0xAC, 0xA8):
                    High = instruction[3];
                    return 0;
                case (0xAC, 0xA4):
                    Extended = instruction[3];
                    return 0;
                case (0xF0, _):
                    return 0;
                default:
                    throw new InvalidOperationException($"an instruction the chip was not to get: {Convert.ToHexString(instruction)}");
            }
        }
    }

    /// <summary>A USBASP with the chip on its ISP lines: its names, its clock, connect, Programming Enable and TRANSMIT.</summary>
    private sealed class FakeUsbAsp(FakeIspChip chip) : IUsbLink
    {
        public UsbFound Device => UsbAsp;

        public int Interface => 0;

        public bool Connected { get; private set; }

        public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds)
        {
            if (request.RequestType == 0x80)
            {
                return Descriptor(request, data);
            }

            switch (request.Request)
            {
                case UsbAspDevice.ConnectRequest:
                    Connected = true;
                    return 0;
                case UsbAspDevice.DisconnectRequest:
                    Connected = false;
                    return 0;
                case UsbAspDevice.ClockRequest:
                case UsbAspDevice.EnableRequest:
                    data[0] = 0;
                    return 1;
                case UsbAspDevice.TransmitRequest:
                    Assert.True(Connected);
                    byte[] instruction = [(byte)request.Value, (byte)(request.Value >> 8), (byte)request.Index, (byte)(request.Index >> 8)];
                    byte[] reply = [0, instruction[0], instruction[1], chip.Send(instruction)];
                    reply.CopyTo(data);
                    return 4;
                default:
                    throw new UsbException(UsbFailure.Stall, $"request {request.Request}");
            }
        }

        public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "chipsharp fuses writes no flash");

        public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "the USBASP has no bulk endpoint");

        public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds) =>
            throw new UsbException(UsbFailure.Stall, "the USBASP has no bulk endpoint");

        public void Dispose()
        {
        }

        private static int Descriptor(UsbRequest request, Span<byte> data)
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
                    var text = Encoding.Unicode.GetBytes(index == 1 ? UsbAspDevice.ManufacturerName : UsbAspDevice.ProductName);
                    byte[] descriptor = [(byte)(2 + text.Length), 3, .. text];
                    descriptor.CopyTo(data);
                    return descriptor.Length;
                default:
                    throw new UsbException(UsbFailure.Stall, "a descriptor it does not have");
            }
        }
    }

    /// <summary>
    /// ArduinoISP with the chip on its ISP lines, answering STK500 version 1 as the sketch does: GET_SYNC, GET_PARAMETER,
    /// SET_DEVICE, SET_DEVICE_EXT, ENTER_PROGMODE, LEAVE_PROGMODE, READ_SIGN (from the chip), UNIVERSAL (to the chip).
    /// </summary>
    private sealed class FakeArduinoIsp(FakeIspChip chip) : ISerialDevice
    {
        public const byte GetSync = 0x30, GetParameter = 0x41, SetDevice = 0x42, SetDeviceExt = 0x45, EnterProgmode = 0x50,
            LeaveProgmode = 0x51, Universal = 0x56, ReadSign = 0x75;

        private readonly List<byte> _in = [];

        public List<byte[]> Commands { get; } = [];

        public void Receive(ReadOnlySpan<byte> bytes, Action<byte[]> send)
        {
            _in.AddRange(bytes.ToArray());
            while (_in.Count > 0 && Length(_in[0]) is var length and > 0 && _in.Count >= length)
            {
                var command = _in.GetRange(0, length).ToArray();
                _in.RemoveRange(0, length);
                Commands.Add(command);
                void Answer(params byte[] data) => send([0x14, .. data, 0x10]);
                switch (command[0])
                {
                    case GetParameter:
                        Answer(command[1] == 0x81 ? (byte)1 : (byte)18);
                        break;
                    case ReadSign:
                        Answer([chip.Send([0x30, 0, 0, 0]), chip.Send([0x30, 0, 1, 0]), chip.Send([0x30, 0, 2, 0])]);
                        break;
                    case Universal:
                        Answer(chip.Send(command[1..5]));
                        break;
                    default:
                        Answer();
                        break;
                }
            }

            if (_in.Count > 0 && Length(_in[0]) == 0)
            {
                _in.Clear();
                send([0x15]);
            }
        }

        private static int Length(byte first) => first switch
        {
            GetSync or EnterProgmode or LeaveProgmode or ReadSign => 2,
            GetParameter => 3,
            Universal => 6,
            SetDeviceExt => 7,
            SetDevice => 22,
            _ => 0,
        };
    }
}
