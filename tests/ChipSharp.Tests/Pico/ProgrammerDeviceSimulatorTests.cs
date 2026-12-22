using System.Globalization;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The simulators' devices for the Padauk programmer (tools/rp2040-sim/devices: ads1115.mjs and mcp4822.mjs, which
/// rp2040-sim, rp2350-sim and avr-sim share): ChipSharp.Components' Ads1115 against the simulated ADS1115 (--i2c
/// 0:0x48=ads1115, its inputs from --adc 0x48:A&lt;n&gt;=&lt;volts&gt;V[@&lt;ms&gt;ms]: a reading is floor(V x 32768 / full scale),
/// clamped, after 1/DR of a second), its registers written by hand (continuous mode, OS while converting, a start
/// during a conversion, the thresholds), Mcp4822 against the simulated MCP4822 (--spi 0=mcp4822@&lt;chip select&gt;), and
/// the options' errors word for word, --padauk's among them. On the Pico here; the Uno's and the RP2350-Zero's runs are
/// UnoProgrammerDeviceTests' and Rp2350ProgrammerDeviceTests'.
/// </summary>
public sealed class ProgrammerDeviceSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    public async Task Ads1115_reads_the_simulated_ADS1115s_inputs_in_its_ranges_rates_and_differential()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Adc(4, 5), "AdcPico", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 700, ProgrammerDevices.Ads1115Inputs);

        Assert.True(run.ExitCode == 0, run.ToString());
        ProgrammerDevices.AssertAds1115(ProgrammerDevices.After(run.Output, "UART0: "), ProgrammerDevices.After(run.Output, ""));
    }

    /// <summary>
    /// The registers by hand: the config at reset (0x8583); continuous at 860 a second, its conversions as the input
    /// changes at 1.5 ms; a single-shot start, and another during it, which does nothing (OS 0 while converting, 1 once
    /// done); the thresholds kept; the conversion register read-only.
    /// </summary>
    [SimulatorFact]
    public async Task Ads1115s_registers_by_hand_convert_continuously_ignore_a_start_while_converting_and_keep_the_thresholds()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Raw(4, 5), "AdcRaw", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 100, "--i2c", "0:0x48=ads1115", "--adc", "0x48:A0=1V", "--adc", "0x48:A0=1.5V@1.5ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        ProgrammerDevices.AssertRaw(ProgrammerDevices.After(run.Output, "UART0: "), ProgrammerDevices.After(run.Output, ""));
    }

    [SimulatorFact]
    public async Task Mcp4822_writes_each_channels_code_gain_and_shutdown_as_the_simulated_MCP4822_logs_them()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Dac(18, 19, 17), "DacPico", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 100, "--spi", "0=mcp4822@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(ProgrammerDevices.Mcp4822Lines, ProgrammerDevices.Mcp4822(run.Output));
        Assert.Equal(["done"], ProgrammerDevices.After(run.Output, "UART0: "));
    }

    /// <summary>
    /// Selects the MCP4822 does not take as a write (5.1: 16 bits while chip select is low): 1 byte, ignored; 3 bytes, the
    /// first 16 bits taken; and SPI mode 1, which it says once (it takes modes 0 and 3).
    /// </summary>
    [SimulatorFact]
    public async Task The_simulated_MCP4822_ignores_a_short_select_takes_16_bits_of_a_long_one_and_names_a_wrong_mode()
    {
        var uf2 = await ProgrammerDevices.BuildAsync("""
            using System;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 1_000_000, mode: 1);
            Pin.Output(17);
            Pin.Write(17, true);
            Pin.Write(17, false);
            Spi.Write(0, 48);                       // 1 byte
            Pin.Write(17, true);
            Pin.Write(17, false);
            Spi.Write(0, 48, 0, 255);               // 3 bytes: A, gain 1x, on, code 0
            Pin.Write(17, true);
            Pin.Write(17, false);
            Spi.Write(0, 63, 160);                  // A, gain 1x, on, code 4000
            Pin.Write(17, true);
            Console.WriteLine("done");
            """, "DacSelects", "pico", _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 100, "--spi", "0=mcp4822@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            [
                "SPI0 MCP4822 SPI mode 1: the chip takes mode 0 or 3", "SPI0 MCP4822 a select of 1 byte: not 16 bits, ignored",
                "SPI0 MCP4822 a select of 3 bytes: the first 16 bits taken, the rest ignored", "SPI0 MCP4822 A: code 0, gain 1x, on: 0.000 V",
                "SPI0 MCP4822 A: code 4000, gain 1x, on: 2.000 V",
            ],
            ProgrammerDevices.Mcp4822(run.Output));
    }

    /// <summary>An --adc for an ADS1115 that is no ADS1115's address, input or volts, and an MCP4822 without its pin: exit 2.</summary>
    [SimulatorFact]
    public async Task The_devices_options_not_shaped_so_stop_the_simulator_with_their_usage()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Dac(18, 19, 17), "DacPico", "pico", _scratch);

        foreach (var value in new[] { "0x40:A0=1V", "0x48:A4=1V", "0x48:A0=6V" })
        {
            var run = await Rp2040Simulator.RunAsync(uf2, 10, "--adc", value);

            Assert.Equal(2, run.ExitCode);
            Assert.Contains("--adc takes an ADS1115's address (0x48 to 0x4b), an input (A0 to A3) and volts (-0.3 to 5.5) for it, and " +
                $"maybe a time, e.g. 0x48:A0=1.25V or 0x48:A1=0.6V@100ms, not '{value}'.", run.Output + run.Errors, StringComparison.Ordinal);
        }

        var spi = await Rp2040Simulator.RunAsync(uf2, 10, "--spi", "0=mcp4822");
        Assert.Equal(2, spi.ExitCode);
        Assert.Contains("mcp4822@<its chip select pin>", spi.Output + spi.Errors, StringComparison.Ordinal);
        Assert.Contains("not '0=mcp4822'.", spi.Output + spi.Errors, StringComparison.Ordinal);
    }

    /// <summary>
    /// rp2040-sim's --padauk not shaped so: exit 2, with what it takes and the chips of padauk-chips.json (the same table
    /// chipsim's --padauk reads, ChipsimPadaukSocketTests).
    /// </summary>
    [SimulatorFact]
    public async Task A_padauk_socket_not_shaped_so_stops_the_simulator_saying_what_it_takes()
    {
        var uf2 = await ProgrammerDevices.BuildAsync(ProgrammerDevices.Dac(18, 19, 17), "DacPico", "pico", _scratch);
        (string Value, string Why)[] cases =
        [
            ("pms150c,pa3=10,pa6=11,vdd=3x2,vpp=2x3.94", "needs pa4 for an OTP chip (PMS150C)"),
            ("pfs999,pa3=10,pa6=11,vdd=3x2,vpp=2x3.94", "takes a chip first"),
            ("pfs154,pa3=10,vdd=3x2,vpp=2x3.94", "needs pa3, pa6, vdd and vpp"),
            ("pfs154,pa3=10,pa6=11,vdd=3x2,vpp=2x3.94,speed=4", "has no key 'speed'"),
            ("pfs154,pa3=40,pa6=11,vdd=3x2,vpp=2x3.94", "has no pin '40' for pa3"),
            ("pfs154,pa3=10,pa6=11,vdd=3x2,vpp=2x3.94,rc=200", "takes rc=<milliseconds> from 0 to 100 ('200')"),
        ];

        foreach (var (value, why) in cases)
        {
            var run = await Rp2040Simulator.RunAsync(uf2, 10, "--padauk", value);

            var said = run.Output + run.Errors;
            Assert.True(run.ExitCode == 2, said);
            Assert.Contains($"--padauk {why}, e.g. pfs154,pa3=10,pa6=11,pa4=12,vdd=3x2,vpp=2x3.94,boost=7,vdd-sense=26/6," +
                "vpp-sense=27/6 (the chips: pfs154, pfs173, ", said, StringComparison.Ordinal);
            Assert.Contains($", empty), not '{value}'.", said, StringComparison.Ordinal);
        }
    }
}

/// <summary>The programs and options of the programmer's devices' runs, and what they print, the same on each board.</summary>
internal static class ProgrammerDevices
{
    /// <summary>The ADS1115's inputs: A0 1.25 V (2 V from 150 ms), A1 0.6 V, A2 0.3 V, A3 3.3 V.</summary>
    public static readonly string[] Ads1115Inputs =
    [
        "--i2c", "0:0x48=ads1115", "--adc", "0x48:A0=1.25V", "--adc", "0x48:A1=0.6V", "--adc", "0x48:A2=0.3V",
        "--adc", "0x48:A3=3.3V", "--adc", "0x48:A0=2V@150ms",
    ];

    /// <summary>The MCP4822's lines for <see cref="Dac"/>: A at 2048 (1x), B at 3000 (2x), A at 1.5 V, B shut down.</summary>
    public static readonly string[] Mcp4822Lines =
    [
        "SPI0 MCP4822 A: code 2048, gain 1x, on: 1.024 V", "SPI0 MCP4822 B: code 3000, gain 2x, on: 3.000 V",
        "SPI0 MCP4822 A: code 3000, gain 1x, on: 1.500 V", "SPI0 MCP4822 B: code 0, gain 1x, shut down",
    ];

    /// <summary>An ADS1115 on I2C0: three rounds 100 ms apart (single, at 860 a second, differential, A3), A2 at ±0.256 V, 0x49.</summary>
    public static string Adc(int sda, int scl) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        I2c.Open(0, sda: {{sda}}, scl: {{scl}}, frequency: 400_000);
        var adc = new Ads1115(bus: 0, range: 4096);
        Console.WriteLine(adc.Open() ? "ADS1115 open" : "no ADS1115");
        for (var i = 0; i < 3; i++)
        {
            Console.WriteLine($"A0 {adc.Read(0)} = {adc.Millivolts(0)} mV; A1 at 860/s {adc.Millivolts(1, 860)} mV; A0-A1 {adc.ReadDifferential(0, 1)}; A3 {adc.Read(3)}");
            Timing.DelayMilliseconds(100);
        }

        var narrow = new Ads1115(bus: 0, range: 256);
        Console.WriteLine($"{(narrow.Open() ? "" : "no ")}A2 at +-0.256 V: {narrow.Read(2)}, at 6144: {new Ads1115(0, Ads1115Address.Gnd, 6144).Range}");
        var other = new Ads1115(bus: 0, Ads1115Address.Vdd);
        Console.WriteLine(other.Open() ? "0x49 answers" : "nothing at 0x49");
        """;

    /// <summary>The ADS1115's registers by hand (I2C0, address 72): see the run's test.</summary>
    public static string Raw(int sda, int scl) => $$"""
        using System;
        using ChipSharp.Hardware;

        I2c.Open(0, sda: {{sda}}, scl: {{scl}}, frequency: 400_000);
        Console.WriteLine($"config at reset {I2c.ReadUInt16BigEndian(0, 72, 1)}");
        I2c.WriteUInt16BigEndian(0, 72, 1, 17123);
        for (var i = 0; i < 4; i++)
        {
            Timing.DelayMicroseconds(700);
            Console.WriteLine($"conversion {I2c.ReadUInt16BigEndian(0, 72, 0)} config {I2c.ReadUInt16BigEndian(0, 72, 1)}");
        }

        I2c.WriteUInt16BigEndian(0, 72, 1, 50147);
        I2c.WriteUInt16BigEndian(0, 72, 1, 50147);
        Console.WriteLine($"converting: config {I2c.ReadUInt16BigEndian(0, 72, 1)}");
        Timing.DelayMilliseconds(2);
        Console.WriteLine($"done: config {I2c.ReadUInt16BigEndian(0, 72, 1)} conversion {I2c.ReadUInt16BigEndian(0, 72, 0)}");
        I2c.WriteUInt16BigEndian(0, 72, 2, 1000);
        I2c.WriteUInt16BigEndian(0, 72, 0, 1234);
        Console.WriteLine($"lo {I2c.ReadUInt16BigEndian(0, 72, 2)} hi {I2c.ReadUInt16BigEndian(0, 72, 3)} conversion {I2c.ReadUInt16BigEndian(0, 72, 0)}");
        """;

    /// <summary>An MCP4822 on SPI0: A at 2048, B at 3000 with the gain doubled, A at 1500 mV, B shut down.</summary>
    public static string Dac(int sck, int tx, int cs) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Spi.Open(0, sck: {{sck}}, tx: {{tx}}, rx: -1, frequency: 8_000_000, mode: 0);
        var dac = new Mcp4822(bus: 0, cs: {{cs}});
        dac.Write(0, 2048);
        dac.Write(1, 3000, doubleGain: true);
        dac.Millivolts(0, 1500);
        dac.Shutdown(1);
        Console.WriteLine("done");
        """;

    /// <summary>
    /// The console's lines of <see cref="Adc"/> with <see cref="Ads1115Inputs"/>, and the device's: A0 10000 (1.25 V) in
    /// the first round, 16000 (2 V) in the last; the middle round's A0 read before 150 ms or after, as the board's
    /// timing has it, its millivolts after; A2's 0.3 V clamped at ±0.256 V; nothing at 0x49.
    /// </summary>
    public static void AssertAds1115(IReadOnlyList<string> console, IReadOnlyList<string> lines)
    {
        Assert.Equal(6, console.Count);
        Assert.Equal("ADS1115 open", console[0]);
        Assert.Equal("A0 10000 = 1250 mV; A1 at 860/s 600 mV; A0-A1 5200; A3 26400", console[1]);
        Assert.Matches(@"^A0 1[06]000 = 2000 mV; A1 at 860/s 600 mV; A0-A1 11200; A3 26400$", console[2]);
        Assert.Equal("A0 16000 = 2000 mV; A1 at 860/s 600 mV; A0-A1 11200; A3 26400", console[3]);
        Assert.Equal("A2 at +-0.256 V: 32767, at 6144: 6144", console[4]);
        Assert.Equal("nothing at 0x49", console[5]);
        Assert.Contains("ADS1115 0x48 AIN0 against GND, +-4.096 V, 128 a second, single-shot", lines);
        Assert.Contains("ADS1115 0x48 AIN1 against GND, +-4.096 V, 860 a second, single-shot", lines);
        Assert.Contains("ADS1115 0x48 AIN0 against AIN1, +-4.096 V, 128 a second, single-shot", lines);
        Assert.Contains("ADS1115 0x48 AIN3 against GND, +-4.096 V, 128 a second, single-shot", lines);
        Assert.Contains("ADS1115 0x48 AIN2 against GND, +-0.256 V, 128 a second, single-shot", lines);
        Assert.Contains("input: ADS1115 0x48 A0 2.000 V", lines);
        Assert.Contains("I2C0 0x49 write: no answer", lines);
    }

    /// <summary>The console's and the device's lines of <see cref="Raw"/> with A0 at 1 V, then 1.5 V from 1.5 ms.</summary>
    public static void AssertRaw(IReadOnlyList<string> console, IReadOnlyList<string> lines)
    {
        Assert.Equal("config at reset 34179", console[0]);   // 0x8583
        var continuous = console.Skip(1).Take(4).ToList();
        Assert.All(continuous, line => Assert.EndsWith(" config 17123", line));   // 0x42E3
        var conversions = continuous.Select(line => int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(0, conversions[0]);    // none done yet at 0.7 ms: a conversion takes 1/860 s
        Assert.Equal([0, 8000, 12000], conversions.Distinct());
        Assert.Equal(conversions.Order(), conversions);
        Assert.Equal(["converting: config 17379", "done: config 50147 conversion 12000", "lo 1000 hi 32767 conversion 12000"],
            console.Skip(5));
        Assert.Contains("ADS1115 0x48 AIN0 against GND, +-4.096 V, 860 a second, continuous", lines);
        Assert.Contains("ADS1115 0x48 a conversion started while one was under way: no effect", lines);
        Assert.Contains("input: ADS1115 0x48 A0 1.500 V", lines);
    }

    /// <summary>
    /// <paramref name="source"/> compiled with ChipSharp.Hardware and ChipSharp.Components (next to the program, where
    /// chipsharp build finds it) and built with chipsharp build -t <paramref name="board"/>: its image (.uf2 or .hex).
    /// </summary>
    public static async Task<string> BuildAsync(string source, string name, string board, string scratch)
    {
        var folder = Path.Combine(scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)), overwrite: true);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", Path.Combine(folder, board));

        Assert.True(exitCode == 0, error + printed);
        return printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .First(line => line.EndsWith(".uf2", StringComparison.Ordinal) || line.EndsWith(".hex", StringComparison.Ordinal));
    }

    /// <summary>The MCP4822's lines the simulator printed, in order.</summary>
    public static IReadOnlyList<string> Mcp4822(string output) =>
        [.. After(output, "").Where(line => line.StartsWith("SPI0 MCP4822 ", StringComparison.Ordinal))];

    /// <summary>The simulator's timed lines that start with <paramref name="prefix"/> after the time, without the time and the prefix.</summary>
    public static IReadOnlyList<string> After(string output, string prefix) =>
    [
        .. output.Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 16 && line[0] == '[' && line[16..].StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[(16 + prefix.Length)..]),
    ];
}
