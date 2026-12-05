using System.Diagnostics;
using System.Text;
using Xunit.Sdk;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// A program for the ESP8266's core run in QEMU's simulator machine on its LX106 configuration: <c>qemu-system-xtensa -M sim
/// -cpu lx106 -semihosting</c> (Espressif's QEMU, 9.2.2_20261109, and QEMU's own have the core: target/xtensa/core-lx106), the
/// .elf put in memory by QEMU's loader device, which also starts the CPU at its entry (the machine's own reset vector is
/// 0x50000000, where nothing is: -kernel does not do). The machine is the core and its local memories (QEMU's
/// core-isa.h: INSTRAM 0x40000000 and 0x40100000, INSTROM 0x40200000, DATARAM 0x3FFC0000, ...), no peripheral of the
/// ESP8266's: a program talks to the PC through semihosting, the Xtensa simulator's SIMCALL (a2 the call, SYS_write 4,
/// SYS_exit 1; a3-a5 its arguments), which QEMU answers when -semihosting is on. The time is -icount's (2^shift ns an
/// instruction, sleep=off: a CPU in WAITI skips to the next timer), the same every run. What the program writes to fd 1
/// is <see cref="Lx106Run.Output"/>, what it exits with its code; a run that goes on past the limit is killed.
/// </summary>
internal static class Lx106Qemu
{
    /// <summary>-icount's shift: 2^2 ns an instruction, as the ESP32s' QEMU runs.</summary>
    public const int IcountShift = 2;

    /// <summary>Null when QEMU runs the LX106 here (and esp-clang builds for it); otherwise why not.</summary>
    public static readonly Lazy<string?> Missing = new(() =>
    {
        if (QemuTools.MissingEspClang.Value is { } clang)
        {
            return clang;
        }

        if (QemuTools.Qemu is not { } qemu)
        {
            return $"QEMU (qemu-system-xtensa) was not found ({QemuTools.QemuVariable}, the PATH, {QemuTools.QemuFolder}).";
        }

        var start = new ProcessStartInfo(qemu, "-cpu help") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(start)!;
        var cpus = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return cpus.Contains("lx106", StringComparison.Ordinal) ? null : $"'{qemu}' has no lx106 core (-cpu help).";
    });

    /// <summary>Runs <paramref name="elf"/> until it exits through semihosting, or <paramref name="timeout"/> passes.</summary>
    public static async Task<Lx106Run> RunAsync(string elf, TimeSpan timeout)
    {
        var start = new ProcessStartInfo(QemuTools.Qemu!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in (string[])["-M", "sim", "-cpu", "lx106", "-nodefaults", "-display", "none", "-no-reboot",
            "-semihosting", "-icount", $"shift={IcountShift},align=off,sleep=off", "-device", $"loader,file={elf},cpu-num=0"])
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        KillOnClose.Add(process);
        var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(timeout);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }

        await copy;
        return new Lx106Run(Binary(output.ToArray()), timedOut ? null : process.ExitCode, await errors);
    }

    /// <summary>
    /// What the program wrote, from what QEMU's stdout carried: on Windows QEMU writes semihosting's bytes to a text
    /// stream, which writes each "\n" as "\r\n" (so a program's "\r\n" comes as "\r\r\n"), and this undoes that exactly;
    /// elsewhere the bytes as they are.
    /// </summary>
    private static byte[] Binary(byte[] stdout)
    {
        if (!OperatingSystem.IsWindows())
        {
            return stdout;
        }

        var bytes = new List<byte>(stdout.Length);
        for (var i = 0; i < stdout.Length; i++)
        {
            if (stdout[i] == '\r' && i + 1 < stdout.Length && stdout[i + 1] == '\n')
            {
                continue;
            }

            bytes.Add(stdout[i]);
        }

        return [.. bytes];
    }
}

/// <summary>What a run printed (<see cref="Output"/>), the code it exited with (null: it was killed at the limit), and QEMU's own messages.</summary>
internal sealed record Lx106Run(byte[] Output, int? ExitCode, string Errors)
{
    public string Text => Encoding.UTF8.GetString(Output);

    public override string ToString() => $"exit code {(ExitCode is { } code ? code.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none (killed at the limit)")}\n{Text}\n{Errors}";
}

/// <summary>A test that runs ESP8266 programs in QEMU's LX106: skipped, with the reason, without QEMU's core or esp-clang.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class Lx106QemuFactAttribute : FactAttribute
{
    public Lx106QemuFactAttribute()
    {
        if (Lx106Qemu.Missing.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="Lx106QemuFactAttribute"/>, once per case, each case in a collection of its own.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class Lx106QemuTheoryAttribute : TheoryAttribute
{
    public Lx106QemuTheoryAttribute()
    {
        if (Lx106Qemu.Missing.Value is { } reason)
        {
            Skip = reason;
        }
    }
}
