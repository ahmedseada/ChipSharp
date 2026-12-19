using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "avrdude" through a USBASP (<c>chipsharp flash --programmer usbasp</c>, <see cref="FlashOptions.Programmer"/>)
/// in place of an ISP target's own programmer, an Uno running ArduinoISP: for the ATtiny85 and both ATmega328P boards
/// (atmega328p-bare, atmega328p-bare-16mhz). avrdude -c usbasp with no port and no speed (avrdude finds the USBASP on
/// USB), the ISP clock slow (-B 10: 93.75 kHz, for a chip at 1 MHz), the flash erased first (no -D), no fuse; refused for a
/// board with a bootloader, with a port, or for a programmer it does not know; and a flash with a stand-in for avrdude
/// (<see cref="FakeTool"/>), which works and which fails as a USBASP flash fails: no USBASP (unplugged, no driver on
/// Windows), the chip not reached (the wiring, the power, an old firmware's clock).
/// </summary>
public sealed class AvrdudeUsbaspTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_USBASP_writes_the_chip_with_no_port_no_speed_a_slow_clock_and_no_fuse()
    {
        var tiny = AvrdudeSettings.Read(Shipped.Load("attiny85"));
        var arguments = AvrdudeFlasher.UsbaspArguments(tiny, @"C:\Blink\Blink.hex");

        Assert.Equal(["-c", "usbasp", "-p", "attiny85", "-B", "10", "-U", @"flash:w:C:\Blink\Blink.hex:i"], arguments);
        Assert.DoesNotContain("-P", arguments);
        Assert.DoesNotContain("-b", arguments);
        Assert.DoesNotContain("-D", arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("fuse", StringComparison.Ordinal));
        // the Arduino IDE's copy keeps its avrdude.conf in etc, next to bin
        Assert.Equal(["-C", @"C:\avrdude\etc\avrdude.conf", "-c", "usbasp"],
            AvrdudeFlasher.UsbaspArguments(tiny, @"C:\Blink\Blink.hex", @"C:\avrdude\etc\avrdude.conf").Take(4));
        Assert.Equal(@"-c usbasp -p atmega328p -B 10 -U ""flash:w:C:\My programs\Blink.hex:i""",
            AvrdudeFlasher.CommandLine(AvrdudeFlasher.UsbaspArguments(AvrdudeSettings.Read(Shipped.Load("atmega328p-bare")),
                @"C:\My programs\Blink.hex")));
    }

    [Theory]
    [InlineData("attiny85", "usbasp")]
    [InlineData("atmega328p-bare", "USBasp")]
    [InlineData("atmega328p-bare-16mhz", " usbasp ")]
    public async Task A_flash_through_the_USBASP_runs_avrdude_with_no_port_and_reports_each_stage(string board,
        string programmer)
    {
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude", 0, "avrdude: 1104 bytes of flash verified");
        var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null,
            () => throw new InvalidOperationException("The serial ports are not listed for a USBASP."));
        var target = Shipped.Load(board);
        var hex = Hex();
        var stages = new List<FlashProgress>();

        await flasher.FlashAsync(hex, target, new FlashOptions(Programmer: programmer), new Stages(stages),
            CancellationToken.None);

        var commandLine = AvrdudeFlasher.CommandLine(AvrdudeFlasher.UsbaspArguments(AvrdudeSettings.Read(target), hex));
        Assert.Equal(commandLine, avrdude.CommandLine);
        Assert.Equal(
            [
                new FlashProgress($"USBASP: avrdude {commandLine}", 0),
                new FlashProgress($"USBASP: written and verified; the {board} runs it", 1),
            ],
            stages);
    }

    [Fact]
    public async Task The_USBASP_is_refused_for_a_bootloader_with_a_port_and_another_programmer_is_unknown()
    {
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude");
        var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null, () => []);
        var hex = Hex();
        async Task<string> Refused(string board, FlashOptions options) =>
            (await Assert.ThrowsAsync<ChipSharpException>(() =>
                flasher.FlashAsync(hex, Shipped.Load(board), options, null, CancellationToken.None))).Message;

        Assert.Equal("chipsharp flash -t uno writes the program through the board's bootloader (arduino at 115200 baud, " +
            "on its USB port), so --programmer has nothing to do: it is for a chip with no bootloader, written through ISP " +
            "(a target whose \"avrdude\" has \"isp\": true, as attiny85 and atmega328p-bare). Leave it out.",
            await Refused("uno", new FlashOptions(Programmer: "usbasp")));
        Assert.StartsWith("chipsharp flash -t promicro writes the program through the board's bootloader (avr109 at 57600",
            await Refused("promicro", new FlashOptions(Programmer: "usbasp")));
        Assert.Equal("--programmer usbasp writes the chip through a USBASP, a USB device with no serial port, which " +
            "avrdude finds on USB itself: leave --port (COM5) out.",
            await Refused("attiny85", new FlashOptions("COM5", "usbasp")));
        Assert.Equal("--programmer usbtiny: chipsharp flash writes a chip through usbasp (a USBASP on USB), or, without " +
            "--programmer, through the target's own ISP programmer.",
            await Refused("atmega328p-bare", new FlashOptions(Programmer: "usbtiny")));
        Assert.Null(avrdude.CommandLine);
    }

    [Fact]
    public async Task A_failed_USBASP_flash_says_whether_the_USBASP_or_the_chip_was_not_reached()
    {
        var hex = Hex();
        async Task<string> Failure(string board, params string[] said)
        {
            var avrdude = new FakeTool(Path.Combine(_scratch, Guid.NewGuid().ToString("N")), "avrdude", 1, said);
            var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null, () => []);
            return (await Assert.ThrowsAsync<ChipSharpException>(() => flasher.FlashAsync(hex, Shipped.Load(board),
                new FlashOptions(Programmer: "usbasp"), null, CancellationToken.None))).Message;
        }

        // avrdude 8's words, and 6.3's (the Arduino IDE's)
        foreach (var said in new[]
        {
            "avrdude error: cannot find USB device with vid=0x16c0 pid=0x5dc vendor='www.fischl.de' product='USBasp'",
            "avrdude: error: could not find USB device with vid=0x16c0 pid=0x5dc vendor='www.fischl.de' product='USBasp'",
        })
        {
            Assert.StartsWith("avrdude could not flash 'Blink.hex' through the USBASP (exit code 1). avrdude found no USBASP " +
                "on USB: check that it is plugged in (Windows' Device Manager shows it as USBasp, USB 16c0:05dc) and, on " +
                "Windows, that it has a libusb driver, which it needs once: Zadig (https://zadig.akeo.ie) installs it " +
                "(Options > List All Devices, USBasp, libusb-win32, Install Driver).", await Failure("attiny85", said));
        }

        var tiny = await Failure("attiny85", "avrdude: error: program enable: target doesn't answer. 1",
            "avrdude: initialization failed, rc=-1");
        Assert.StartsWith("avrdude could not flash 'Blink.hex' through the USBASP (exit code 1). The USBASP did not reach " +
            "the chip: check the wiring (the USBASP's pin 5 (RST) to the chip's RESET, pin 1; its pin 1 (MOSI) to MOSI, pin " +
            "5; pin 9 (MISO) to MISO, pin 6; pin 7 (SCK) to SCK, pin 7; pin 10 (GND) to pin 4; pin 2 (VCC) to pin 8), and " +
            "that the chip has 5 V", tiny);
        Assert.DoesNotContain("JP3", tiny, StringComparison.Ordinal);
        Assert.Contains("RSTDISBL programmed", tiny, StringComparison.Ordinal);

        var mega = await Failure("atmega328p-bare-16mhz", "avrdude: warning: cannot set sck period. please check for usbasp " +
            "firmware update.", "avrdude: error: program enable: target doesn't answer. 1");
        Assert.Contains("(the USBASP's pin 5 (RST) to the chip's RESET, pin 1; its pin 1 (MOSI) to MOSI, pin 17; pin 9 " +
            "(MISO) to MISO, pin 18; pin 7 (SCK) to SCK, pin 19; pin 10 (GND) to pins 8 and 22; pin 2 (VCC) to pins 7 and " +
            "20)", mega, StringComparison.Ordinal);
        Assert.Contains("put the jumper on its slow-SCK pins (JP3, \"Slow SCK\")", mega, StringComparison.Ordinal);
        Assert.Contains("only with the crystal in place", mega, StringComparison.Ordinal);

        Assert.Contains("The chip on the USBASP is not the target's (atmega328p)",
            await Failure("atmega328p-bare", "avrdude: Expected signature for ATmega328P is 1E 95 0F"));
        Assert.Equal("avrdude could not flash 'Blink.hex' through the USBASP (exit code 1). avrdude printed nothing.",
            await Failure("attiny85"));
    }

    /// <summary>An image to flash: its contents do not matter to a stand-in avrdude.</summary>
    private string Hex()
    {
        var path = Path.Combine(_scratch, "program", "Blink.hex");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ":00000001FF\r\n");
        return path;
    }

    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}
