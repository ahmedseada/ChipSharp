using System.Diagnostics;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Ble's overloads that take the Bluetooth SIG's names (the no-hex wave, 2026-12-22: BleCompany, BleService,
/// BleCharacteristic, cited to the SIG's Assigned Numbers in src/ChipSharp.Hardware/BleNames.cs) on the PC's stand-in,
/// traced as BleHostTests' programs are (CHIPSHARP_BLE_TRACE; the trace's format: the comment at the top of
/// BleHostTests.cs), built for host and host-c as chipsharp build builds them: Advertise(name, company, data) puts the
/// company's identifier, low byte first, in front of the data, in the advertisement the number overload sends; 22 bytes
/// at most for the name and the data together after it, more stops the program with .NET's ArgumentException;
/// Characteristic(BleService, BleCharacteristic, ...) and Characteristic(string, BleCharacteristic, ...) add the
/// characteristics the UUIDs as text add, numbered in turn.
/// </summary>
public sealed class BleNamesHostTests : IDisposable
{
    private const string TraceVariable = "CHIPSHARP_BLE_TRACE";

    /// <summary>The flags and "ChipSharp" as the complete local name: the start of every advertisement here.</summary>
    private const string Named = "02 01 06 0A 09 43 68 69 70 53 68 61 72 70";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Advertise_with_a_company_by_name_puts_its_identifier_low_byte_first_in_front_of_the_data(string target)
    {
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            Span<byte> count = stackalloc byte[1];
            Ble.Advertise("ChipSharp", BleCompany.Testing, count);
            count[0] = 1;
            Ble.Advertise("ChipSharp", BleCompany.Testing, count);
            Ble.Advertise("ChipSharp", BleCompany.NordicSemiconductor, ReadOnlySpan<byte>.Empty);
            Span<byte> thirteen = stackalloc byte[13];                // 9 bytes of name, 13 of data: the most there is room for
            thirteen[12] = 13;
            Ble.Advertise("ChipSharp", BleCompany.Testing, thirteen);
            Console.WriteLine("done");
            """, "Beacon", target);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("done\r\n", run.Text);
        Assert.Equal(
            [
                $"0 advertise beacon \"ChipSharp\" {Named} 04 FF FF FF 00",
                $"0 advertise beacon \"ChipSharp\" {Named} 04 FF FF FF 01",
                $"0 advertise beacon \"ChipSharp\" {Named} 03 FF 59 00",
                $"0 advertise beacon \"ChipSharp\" {Named} 10 FF FF FF 00 00 00 00 00 00 00 00 00 00 00 00 0D",
            ],
            run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Characteristics_by_name_join_the_table_as_their_UUIDs_as_text_would_numbered_in_turn(string target)
    {
        // a value written before Start is traced at once; Start traces the table, service by service
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            var battery = Ble.Characteristic(BleService.Battery, BleCharacteristic.BatteryLevel, BleAccess.Read | BleAccess.Notify, 1);
            var temperature = Ble.Characteristic("6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001", BleCharacteristic.Temperature, BleAccess.Read, 2);
            Console.WriteLine(battery);
            Console.WriteLine(temperature);
            Span<byte> level = stackalloc byte[] { 87 };
            Ble.Write(battery, level);
            Ble.Start("ChipSharp");
            """, "Peripheral", target);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("0\r\n1\r\n", run.Text);
        Assert.Equal(
            [
                "0 value 2A19 57",
                "0 service 180F",
                "0 characteristic 0 2A19 read,notify max 1",
                "0 service 6E7C0001-2B5E-4C1A-9C33-5E1D0B7A0001",
                "0 characteristic 1 2A6E read max 2",
                $"0 advertise connectable \"ChipSharp\" {Named}",
            ],
            run.Trace);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_name_and_data_over_22_bytes_after_the_companys_identifier_stop_the_program_with_dotnets_words(string target)
    {
        // the data's length comes from the run: the check sees no constant
        var run = await BuildAndRunAsync("""
            using System;
            using ChipSharp.Hardware;

            var fourteen = new byte[14 + Environment.TickCount % 1];
            Console.WriteLine("before");
            Ble.Advertise("ChipSharp", BleCompany.Testing, fourteen);
            Console.WriteLine("after");
            """, "TooLong", target);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.Equal("Unhandled exception. System.ArgumentException: A Bluetooth LE name and its manufacturer data have at " +
            "most 22 bytes together after the company's identifier: an advertisement holds 31, less 3 for its flags, 2 for " +
            "each one's header and 2 for the identifier. (Parameter 'data')\r\n", run.Errors);
        Assert.Empty(run.Trace);
    }

    /// <summary>What a program printed, its errors and exit code, and its trace's lines.</summary>
    private sealed record TracedRun(int ExitCode, string Text, string Errors, IReadOnlyList<string> Trace)
    {
        public override string ToString() => $"exit code {ExitCode}\n{Text}\n{Errors}\n{string.Join('\n', Trace)}";
    }

    /// <summary>
    /// <paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it and run with a trace (and
    /// no phone): what it printed and traced.
    /// </summary>
    private async Task<TracedRun> BuildAndRunAsync(string source, string name, string target)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });

        var trace = Path.Combine(folder, "trace.txt");
        var start = new ProcessStartInfo(ProgramStore.Runnable(result.OutputPath))
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment.Remove("CHIPSHARP_BLE_SCRIPT");
        start.Environment[TraceVariable] = trace;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"'{result.OutputPath}' did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(timeout.Token);
        var lines = File.Exists(trace)
            ? (await File.ReadAllTextAsync(trace, Encoding.UTF8)).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            : [];
        return new TracedRun(process.ExitCode, await output, await errors, lines);
    }
}
