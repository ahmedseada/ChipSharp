using System.Globalization;
using System.Text;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// The access point and ESP-NOW on the ESP32-S3's ESP-IDF build in Espressif's QEMU, which has no radio: ESP-IDF's driver
/// never ends its start there. So this shows what a program gets from a radio that does not come up, and that it goes on:
/// Start is false after ten seconds, everything after it at once, the chip's own address is the one in its eFuses, a Send
/// before Start stops with its message, and so does a call that would wait under Interrupts.Off. Nothing here has been on the
/// air.
/// </summary>
public sealed class EspIdfRadioQemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [EspIdfFact]
    public async Task Without_a_radio_Start_is_false_after_ten_seconds_and_the_program_goes_on()
    {
        var build = EspIdfTestBuild.Build("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Console.WriteLine("start");
            Console.WriteLine($"address {EspNow.Address}, waiting {EspNow.Available}");
            try
            {
                EspNow.Send(MacAddress.Broadcast, [1]);
            }
            catch (InvalidOperationException e)
            {
                Console.WriteLine(e.Message);
            }

            var from = Stopwatch.GetTimestamp();
            Console.WriteLine($"access point {WifiAccessPoint.Start("lab", "password")}, {(long)Stopwatch.GetElapsedTime(from).TotalMilliseconds} ms");
            Console.WriteLine($"{WifiAccessPoint.IsStarted} {WifiAccessPoint.Address} {WifiAccessPoint.Stations}");
            from = Stopwatch.GetTimestamp();
            Console.WriteLine($"ESP-NOW {EspNow.Start(1)}, access point {WifiAccessPoint.Start("lab", "password")}, {(long)Stopwatch.GetElapsedTime(from).TotalMilliseconds} ms");
            WifiAccessPoint.Stop();
            EspNow.Stop();
            Console.WriteLine("stopped");
            Interrupts.Off();
            EspNow.Start(1);
            Console.WriteLine("not reached");
            """, _scratch, network: "wifi", name: "Radio");
        Assert.Contains("as the program uses", build.BuildLine);

        // in the PC's time: the driver never idles while it waits for the radio, so ten seconds counted in instructions take minutes
        var run = await EspQemu.RunAsync(EspIdfTestBuild.Options(build, nic: false, milliseconds: 60_000) with
        {
            IcountShift = null, Efuse = Efuse(0x02, 0x1a, 0x2b, 0x3c, 0x4d, 0x5e),
        });

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        var text = Encoding.UTF8.GetString([.. run.Boot, .. run.Uart0]);
        var lines = text[text.IndexOf("start\r\n", StringComparison.Ordinal)..].Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        Assert.Contains("address 02:1a:2b:3c:4d:5e, waiting 0", lines);
        Assert.Contains("EspNow.Send needs ESP-NOW started: call EspNow.Start first.", lines);
        Assert.InRange(Milliseconds(lines, "access point False, "), 10_000, 13_000);
        Assert.Contains("False 0.0.0.0 0", lines);
        Assert.InRange(Milliseconds(lines, "ESP-NOW False, access point False, "), 0, 1_000);
        Assert.Contains("stopped", lines);
        Assert.Contains("chipsharp_radio: esp_wifi_start has not ended in 10 s: the radio stays off until the chip restarts (QEMU has no radio, and never ends it)",
            text);
        Assert.Contains("Unhandled exception. System.InvalidOperationException: EspNow.Start waits for the radio, which it cannot do while " +
            "Interrupts.Off holds the interrupts off: call it after Interrupts.Restore.", text);
        Assert.DoesNotContain("not reached", text);
    }

    /// <summary>
    /// An ESP32-S3's eFuses as QEMU's file has them, blocks 0 and 1 of 24 bytes and then the others: revision 0.3, as ESP-IDF's
    /// own QEMU file says (block 1's word 3, bits 18 and 19), and the chip's MAC in block 1's first six bytes, the last first.
    /// QEMU's own eFuses are all zero, a chip without a MAC.
    /// </summary>
    private static byte[] Efuse(params ReadOnlySpan<byte> mac)
    {
        var efuse = new byte[1024];
        mac.CopyTo(efuse.AsSpan(24));
        efuse.AsSpan(24, 6).Reverse();
        efuse[24 + 14] = 0x0c;
        return efuse;
    }

    private static long Milliseconds(IEnumerable<string> lines, string label) => long.Parse(
        Assert.Single(lines, line => line.StartsWith(label, StringComparison.Ordinal))[label.Length..^3], CultureInfo.InvariantCulture);
}
