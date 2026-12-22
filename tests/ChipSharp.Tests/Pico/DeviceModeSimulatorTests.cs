using System.Diagnostics;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Device mode (P1) between two simulated Picos (tools/rp2040-sim/two-chips.mjs, whose device side device-mode.mjs is,
/// written from the datasheet: it shows the runtime and the model agree, not that a chip does): one Pico the bus's
/// controller (I2c, Spi), the other its device (I2cTarget, SpiPeripheral), each built as chipsharp build builds it. An I2C
/// write the device keeps and the reply a read then gets; an SPI transfer the device echoes one transfer later, in mode 1
/// and in mode 3; and an Uno (tools/avr-sim's device-mode.mjs) as the device of a Pico, I2C and SPI in modes 0 to 3.
/// Never on a real board.
/// </summary>
public sealed class DeviceModeSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static string I2cDevice(int sda, int scl) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Message = new byte[8];

            static void Main()
            {
                I2cTarget.Open(0, sda: {{sda}}, scl: {{scl}}, address: 66, Received, Reply);
                Console.WriteLine("device ready");
                while (true)
                {
                    var length = I2cTarget.Read(0, Message);
                    if (length == 2 && Message[0] == 7)
                    {
                        I2cTarget.Reply(0, Message[1], 42);
                        Console.WriteLine($"stored {Message[1]}");
                    }
                }
            }
        }
        """;

    private const string I2cController = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> read = stackalloc byte[2];
                I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
                Timing.DelayMilliseconds(10);
                Console.WriteLine($"probe {I2c.Probe(0, 66)} {I2c.Probe(0, 67)}");
                Console.WriteLine($"write {I2c.Write(0, 66, 7, 200)}");
                Timing.DelayMilliseconds(5);
                Console.WriteLine($"read {I2c.Read(0, 66, read)} {read[0]} {read[1]}");
                while (true)
                {
                }
            }
        }
        """;

    private static string SpiDevice(int mode, int sck = 18, int tx = 19, int rx = 16, int select = 17) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Received = new byte[8];
            static readonly byte[] Reply = new byte[8];
            static readonly byte[] Transfer = new byte[8];

            static void Main()
            {
                SpiPeripheral.Open(0, sck: {{sck}}, tx: {{tx}}, rx: {{rx}}, select: {{select}}, mode: {{mode}}, Received, Reply);
                Console.WriteLine("device ready");
                while (true)
                {
                    var length = SpiPeripheral.Read(0, Transfer);
                    if (length > 0)
                    {
                        SpiPeripheral.Reply(0, Transfer.AsSpan(0, length));
                        Console.WriteLine($"echo {length}");
                    }
                }
            }
        }
        """;

    private static string SpiController(int mode, int frequency = 1_000_000) => $$"""
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> first = stackalloc byte[3];
                Span<byte> second = stackalloc byte[3];
                Span<byte> third = stackalloc byte[3];
                Pin.Output(17);
                Pin.Write(17, true);
                Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: {{frequency}}, mode: {{mode}});
                Timing.DelayMilliseconds(10);
                Exchange(1, first);
                Exchange(4, second);
                Exchange(7, third);
                Console.WriteLine($"second {second[0]} {second[1]} {second[2]}");
                Console.WriteLine($"third {third[0]} {third[1]} {third[2]}");
                while (true)
                {
                }
            }

            static void Exchange(byte start, Span<byte> into)
            {
                Span<byte> send = stackalloc byte[3];
                send[0] = start;
                send[1] = (byte)(start + 1);
                send[2] = (byte)(start + 2);
                Pin.Write(17, false);
                Spi.Transfer(0, send, into);
                Pin.Write(17, true);
                Timing.DelayMilliseconds(3);
            }
        }
        """;

    [SimulatorFact]
    public async Task An_I2C_write_reaches_the_device_and_a_read_gets_its_reply()
    {
        var device = await ChipBuilds.CliBuildAsync(I2cDevice(4, 5), "I2cDevice", "pico", _scratch);
        var controller = await ChipBuilds.CliBuildAsync(I2cController, "I2cController", "pico", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(controller, device, 60, "--i2c", "0=0");

        Assert.True(exitCode == 0, output);
        Assert.Contains("B: device ready", output);
        Assert.Contains("A: probe True False", output);
        Assert.Contains("A: write True", output);
        Assert.Contains("B: stored 200", output);
        Assert.Contains("A: read True 200 42", output);
    }

    [SimulatorTheory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task An_SPI_transfer_comes_back_from_the_device_one_transfer_later(int mode)
    {
        var device = await ChipBuilds.CliBuildAsync(SpiDevice(mode), "SpiDevice" + mode, "pico", _scratch);
        var controller = await ChipBuilds.CliBuildAsync(SpiController(mode), "SpiController" + mode, "pico", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(controller, device, 60, "--spi", "0=0@17=17");

        Assert.True(exitCode == 0, output);
        Assert.Contains("B: echo 3", output);
        Assert.Contains("A: second 1 2 3", output);
        Assert.Contains("A: third 4 5 6", output);
    }

    /// <summary>An Uno (tools/avr-sim's device-mode.mjs: the TWI as a target) as the I2C target of a Pico, on A4 and A5.</summary>
    [SimulatorFact]
    public async Task An_Uno_as_the_I2C_target_of_a_Pico_keeps_the_write_and_replies()
    {
        var device = await ChipBuilds.CliBuildAsync(I2cDevice(18, 19), "UnoI2cDevice", "uno", _scratch, ".hex");
        var controller = await ChipBuilds.CliBuildAsync(I2cController, "I2cController", "pico", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(controller, device, 60, "--i2c", "0=0");

        Assert.True(exitCode == 0, output);
        Assert.Contains("A: probe True False", output);
        Assert.Contains("A: write True", output);
        Assert.Contains("B: stored 200", output);
        Assert.Contains("A: read True 200 42", output);
    }

    /// <summary>
    /// An Uno as the SPI peripheral of a Pico, in each of its four modes, at 125 kHz with the bytes back to back (the
    /// fastest spi-peripheral.md gives the Uno so): D13, D12 (its TX), D11 and the select on D10.
    /// </summary>
    [SimulatorTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task An_Uno_as_the_SPI_peripheral_of_a_Pico_echoes_one_transfer_later(int mode)
    {
        var device = await ChipBuilds.CliBuildAsync(SpiDevice(mode, sck: 13, tx: 12, rx: 11, select: 10), "UnoSpiDevice" + mode,
            "uno", _scratch, ".hex");
        var controller = await ChipBuilds.CliBuildAsync(SpiController(mode, 125_000), "SlowSpiController" + mode, "pico", _scratch);

        var (exitCode, output) = await ChipBuilds.TwoChipsAsync(controller, device, 80, "--spi", "0=0@17=10");

        Assert.True(exitCode == 0, output);
        Assert.Contains("B: echo 3", output);
        Assert.Contains("A: second 1 2 3", output);
        Assert.Contains("A: third 4 5 6", output);
    }
}

/// <summary>Builds programs as chipsharp build does and runs tools/rp2040-sim's scripts on them.</summary>
internal static class ChipBuilds
{
    /// <summary>
    /// <paramref name="source"/> compiled against ChipSharp.Hardware and built by chipsharp build for
    /// <paramref name="target"/> into <paramref name="scratch"/>: the image (.uf2), with every file of the runtime a build
    /// adds for what the program uses.
    /// </summary>
    public static async Task<string> CliBuildAsync(string source, string name, string target, string scratch,
        string extension = ".uf2")
    {
        Directory.CreateDirectory(scratch);
        var dll = Path.Combine(scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        return await CliBuildDllAsync(dll, name, target, scratch, extension);
    }

    /// <summary>The program at <paramref name="dll"/> built by chipsharp build for <paramref name="target"/>: its image.</summary>
    public static async Task<string> CliBuildDllAsync(string dll, string name, string target, string scratch,
        string extension = ".uf2")
    {
        var output = Path.Combine(scratch, "out-" + name + "-" + target);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output, "--no-cache");
        Assert.True(exitCode == 0, error);
        return Path.Combine(output, Path.GetFileNameWithoutExtension(dll) + extension);
    }

    /// <summary>tools/rp2040-sim/two-chips.mjs on the controller's and the device's images: its exit code and output.</summary>
    public static async Task<(int ExitCode, string Output)> TwoChipsAsync(string controller, string device, int milliseconds,
        params string[] options)
    {
        var start = new ProcessStartInfo(PicoTools.Node ?? "node")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var argument in (string[])[Path.Combine(Repository.Simulator, "two-chips.mjs"), controller, device, "--ms",
                     milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture), .. options])
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("node did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("two-chips.mjs ran for more than 5 minutes.");
        }

        return (process.ExitCode, (await output + await errors).ReplaceLineEndings("\n"));
    }
}
