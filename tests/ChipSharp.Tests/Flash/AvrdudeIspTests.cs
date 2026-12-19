using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.Shared;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "avrdude" through an ISP programmer, for the ATtiny85 on its own (the target "attiny85"): an Arduino Uno
/// running Arduino's ArduinoISP sketch, STK500 version 1 at 19200 baud. The flash is erased first (no -D), the port must
/// be given (ChipSharp never guesses which serial port is a programmer), the fuses are never written; a flash with a
/// stand-in for avrdude (<see cref="FakeTool"/>), which works and which fails as an ISP flash fails: the chip not
/// reached (the wiring, the capacitor, a disabled reset).
/// </summary>
public sealed class AvrdudeIspTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly AvrdudeSettings Isp = new("stk500v1", "attiny85", 19200, Isp: true);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_ATtiny85_is_flashed_through_an_Uno_as_ISP_erased_first_and_no_fuse_written()
    {
        Assert.Equal(Isp, AvrdudeSettings.Read(Shipped.Load("attiny85")));
        var arguments = AvrdudeFlasher.Arguments(Isp, "COM5", @"C:\Blink\Blink.hex");
        Assert.Equal(["-c", "stk500v1", "-p", "attiny85", "-P", "COM5", "-b", "19200", "-U", @"flash:w:C:\Blink\Blink.hex:i"],
            arguments);
        Assert.DoesNotContain("-D", arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("fuse", StringComparison.Ordinal));

        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("bad-isp", """{ "inherits": "attiny85", "avrdude": { "isp": "yes" } }""")));
        Assert.Equal("Target 'bad-isp': \"avrdude.isp\" must be true or false, not 'yes'.",
            Assert.Throws<ChipSharpException>(() => AvrdudeSettings.Read(targets.Load("bad-isp"))).Message);
        // the bootloaders' boards are as they were
        Assert.False(AvrdudeSettings.Read(Shipped.Load("uno")).Isp);
        Assert.False(AvrdudeSettings.Read(Shipped.Load("promicro")).Isp);
    }

    [Fact]
    public async Task An_ISP_flash_needs_the_programmers_port_and_lists_no_serial_port()
    {
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude");
        var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null,
            () => throw new InvalidOperationException("The serial ports are not listed for an ISP flash."));

        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(Hex(), Shipped.Load("attiny85"), new FlashOptions(), null, CancellationToken.None));

        Assert.Equal("chipsharp flash -t attiny85 writes the chip through an ISP programmer (stk500v1 at 19200 baud: an " +
            "Arduino Uno running the ArduinoISP sketch), whose serial port it must be given: add --port with the Uno's " +
            "port (COM5, or /dev/ttyACM0), as the Arduino IDE shows it under Tools > Port. Through a USBASP instead: add " +
            "--programmer usbasp, and no port.", error.Message);
        Assert.Null(avrdude.CommandLine);
    }

    [Fact]
    public async Task An_ISP_flash_runs_avrdude_on_the_port_given_and_reports_each_stage()
    {
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude", 0, "avrdude: 1104 bytes of flash verified");
        var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null,
            () => throw new InvalidOperationException("A port was given."));
        var hex = Hex();
        var stages = new List<FlashProgress>();

        await flasher.FlashAsync(hex, Shipped.Load("attiny85"), new FlashOptions(" COM7 "), new Stages(stages),
            CancellationToken.None);

        var commandLine = AvrdudeFlasher.CommandLine(AvrdudeFlasher.Arguments(Isp, "COM7", hex));
        Assert.Equal(commandLine, avrdude.CommandLine);
        Assert.Equal(
            [
                new FlashProgress($"COM7: avrdude {commandLine}", 0),
                new FlashProgress("COM7: written and verified; the attiny85 runs it", 1),
            ],
            stages);
    }

    [Fact]
    public async Task A_failed_ISP_flash_says_the_chip_was_not_reached_and_how_to_wire_it()
    {
        var hex = Hex();
        async Task<string> Failure(params string[] said)
        {
            var avrdude = new FakeTool(Path.Combine(_scratch, Guid.NewGuid().ToString("N")), "avrdude", 1, said);
            var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null, () => []);
            return (await Assert.ThrowsAsync<ChipSharpException>(() =>
                flasher.FlashAsync(hex, Shipped.Load("attiny85"), new FlashOptions("COM5"), null, CancellationToken.None))).Message;
        }

        var notReached = await Failure("avrdude: Device signature = 0x000000",
            "avrdude: Yikes!  Invalid device signature.");
        Assert.StartsWith("avrdude could not flash 'Blink.hex' to the board on COM5 (exit code 1). The programmer on COM5 " +
            "did not reach the chip: check the ISP wiring (the Uno's D10 to the chip's RESET, pin 1; D11 to MOSI, pin 5; D12 " +
            "to MISO, pin 6; D13 to SCK, pin 7; 5 V to pin 8, GND to pin 4)", notReached);
        Assert.Contains("a 10 uF capacitor joins the Uno's RESET and GND", notReached, StringComparison.Ordinal);
        Assert.Contains("only with the crystal in place", notReached, StringComparison.Ordinal);
        Assert.Contains("RSTDISBL programmed, such as 0x5D", notReached, StringComparison.Ordinal);
        Assert.Contains("The programmer on COM5 did not reach the chip",
            await Failure("avrdude: stk500_recv(): programmer is not responding"));
        Assert.Contains("The chip on that board is not the target's (attiny85)",
            await Failure("avrdude: Expected signature for ATtiny85 is 1E 93 0B"));
    }

    /// <summary>
    /// The ISP lines' pins come from the target's "isp": the DIP-8 ATtiny85's, the DIP-28 ATmega328P's on both of its
    /// boards, each wiring the Uno's ArduinoISP pins to them; a target without "isp" gets the lines by name.
    /// </summary>
    [Fact]
    public async Task A_failed_ISP_flash_tells_the_wiring_of_each_chips_package()
    {
        var tiny = IspPins.Read(Shipped.Load("attiny85"))!;
        Assert.Equal((1, 5, 6, 7, "8", "4"), (tiny.Reset, tiny.Mosi, tiny.Miso, tiny.Sck, string.Join(",", tiny.Vcc),
            string.Join(",", tiny.Gnd)));
        foreach (var board in new[] { "atmega328p-bare", "atmega328p-bare-16mhz" })
        {
            var mega = IspPins.Read(Shipped.Load(board))!;
            Assert.Equal("the Uno's D10 to the chip's RESET, pin 1; D11 to MOSI, pin 17; D12 to MISO, pin 18; D13 to SCK, " +
                "pin 19; 5 V to pins 7 and 20, GND to pins 8 and 22", mega.Uno);
            Assert.Equal(new AvrdudeSettings("stk500v1", "atmega328p", 19200, Isp: true), AvrdudeSettings.Read(Shipped.Load(board)));
        }

        // the bootloaders' boards have none; nor has a target of the owner's that gives no "isp"
        Assert.Null(IspPins.Read(Shipped.Load("uno")));
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("no-pins", """{ "inherits": "attiny85", "isp": null }"""),
            ("bad-pins", """{ "inherits": "attiny85", "isp": { "reset": "one" } }""")));
        Assert.Null(IspPins.Read(targets.Load("no-pins")));
        Assert.StartsWith("Target 'bad-pins': \"isp\" gives the ISP lines' pins on the chip's package",
            Assert.Throws<ChipSharpException>(() => IspPins.Read(targets.Load("bad-pins"))).Message);

        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude", 1, "avrdude: initialization failed, rc=-1");
        var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null, () => []);
        var hex = Hex();
        var mega328 = (await Assert.ThrowsAsync<ChipSharpException>(() => flasher.FlashAsync(hex,
            Shipped.Load("atmega328p-bare"), new FlashOptions("COM5"), null, CancellationToken.None))).Message;
        Assert.Contains("check the ISP wiring (the Uno's D10 to the chip's RESET, pin 1; D11 to MOSI, pin 17;", mega328,
            StringComparison.Ordinal);
        var unknown = (await Assert.ThrowsAsync<ChipSharpException>(() => flasher.FlashAsync(hex, targets.Load("no-pins"),
            new FlashOptions("COM5"), null, CancellationToken.None))).Message;
        Assert.Contains("check the ISP wiring (the Uno's D10 to the chip's RESET, D11 to MOSI, D12 to MISO, D13 to SCK, 5 V " +
            "and GND)", unknown, StringComparison.Ordinal);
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
