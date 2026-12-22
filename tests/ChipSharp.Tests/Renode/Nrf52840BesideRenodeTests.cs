using ChipSharp.Build;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// Bluetooth LE steps 5 and 6 in Renode's nRF52840, on ChipSharp's SoftDevice stand-in, as their reports' hand runs did:
/// Storage and the temperature beside the SoftDevice (the flash at once before sd_softdevice_enable, through its calls
/// and their SoC events after, an operation it gives up on tried again; sd_temp_get once it is enabled), the USB
/// console's VBUS handed to the SoftDevice on nrf52840-supermini-usb, and BleSerial's example (the Nordic UART Service:
/// each line back with its number, kept with Settings, 20 bytes a notification).
/// </summary>
public sealed class Nrf52840BesideRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const string Rx = "6E400002-B5A3-F393-E0A9-E50E24DCCA9E";

    private const string Tx = "6E400003-B5A3-F393-E0A9-E50E24DCCA9E";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// Storage erased and written before Ble.Start (done at once, no event), and after it through the SoftDevice: the
    /// script's "flash error" makes the first erase fail (NRF_EVT_FLASH_OPERATION_ERROR), the runtime tries again, and
    /// the bytes read back; the temperature comes from sd_temp_get, the script's 31.25 C.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task Storage_and_the_temperature_go_through_the_SoftDevice_once_it_is_enabled()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            Span<byte> back = stackalloc byte[4];
            var size = Storage.EraseSize;
            Console.WriteLine($"erase before: {Storage.Erase(0, size)}");
            Console.WriteLine($"write before: {Storage.Write(0, 1, 2, 3, 4)}");
            Ble.Start("ChipSharp store");
            Console.WriteLine($"erase after: {Storage.Erase(size, size)}");
            Console.WriteLine($"write after: {Storage.Write(size, 5, 6, 7, 8)}");
            Storage.Read(0, back);
            Console.WriteLine($"read before: {back[0]} {back[3]}");
            Storage.Read(size, back);
            Console.WriteLine($"read after: {back[0]} {back[3]}");
            Console.WriteLine($"temperature: {(int)(Adc.Temperature() * 100)}");
            while (true)
            {
            }
            """;
        var run = await BuildAndRunAsync(Source, "Store", 500, "1 flash error\n2 temperature 31.25\n");

        Assert.Equal("erase before: True\r\nwrite before: True\r\nerase after: True\r\nwrite after: True\r\nread before: 1 4\r\n" +
            "read after: 5 8\r\ntemperature: 3125\r\n", run.Text());
        var lines = Timed(run).Select(line => line.Text).Where(line => !line.EndsWith("-> NRF_ERROR_NOT_FOUND", StringComparison.Ordinal))
            .ToList();
        var enable = lines.FindIndex(line => line.StartsWith("sd_softdevice_enable ", StringComparison.Ordinal));
        Assert.True(enable > 0, string.Join("\n", lines));

        // before: each done at once, no event
        var before = lines[..enable];
        Assert.Matches(@"^sd_flash_page_erase page \d+ \(0x[0-9A-F]{8}\) -> NRF_SUCCESS, erased$",
            Assert.Single(before, line => line.StartsWith("sd_flash_page_erase ", StringComparison.Ordinal)));
        Assert.Matches(@"^sd_flash_write 0x[0-9A-F]{8} words 1 01 02 03 04 -> NRF_SUCCESS, written$",
            Assert.Single(before, line => line.StartsWith("sd_flash_write ", StringComparison.Ordinal)));
        Assert.DoesNotContain(before, line => line.Contains("NRF_EVT_FLASH", StringComparison.Ordinal));

        // after: the failed erase, tried again, each ending in its SoC event; then the write
        var after = lines[enable..].Where(line => (line.Contains("flash", StringComparison.OrdinalIgnoreCase)
            && line != "flash error next") || line.StartsWith("sd_temp_get ", StringComparison.Ordinal)).ToList();
        Assert.True(after.Count == 10, string.Join("\n", lines));
        Assert.Matches(@"^sd_flash_page_erase page (\d+) \(0x[0-9A-F]{8}\) -> NRF_SUCCESS$", after[0]);
        Assert.Equal("flash error, nothing done", after[1]);
        Assert.Equal("sd_evt_get -> NRF_SUCCESS, NRF_EVT_FLASH_OPERATION_ERROR", after[2]);
        Assert.Equal(after[0], after[3]);
        Assert.StartsWith("flash erased page ", after[4], StringComparison.Ordinal);
        Assert.Equal("sd_evt_get -> NRF_SUCCESS, NRF_EVT_FLASH_OPERATION_SUCCESS", after[5]);
        Assert.Matches(@"^sd_flash_write 0x[0-9A-F]{8} words 1 05 06 07 08 -> NRF_SUCCESS$", after[6]);
        Assert.StartsWith("flash written ", after[7], StringComparison.Ordinal);
        Assert.Equal("sd_evt_get -> NRF_SUCCESS, NRF_EVT_FLASH_OPERATION_SUCCESS", after[8]);
        Assert.Equal("sd_temp_get -> NRF_SUCCESS, 125 (31.25 C)", after[9]);

        // the erase takes 85 ms each time (tERASEPAGE), the program waiting for it
        var timed = Timed(run);
        var erases = timed.Where(line => line.Text == after[0]).Select(line => line.Milliseconds).ToList();
        Assert.Equal(2, erases.Count);
        Assert.InRange(erases[1] - erases[0], 85, 86);
    }

    /// <summary>
    /// The USB console beside the SoftDevice (nrf52840-supermini-usb, VBUS from the start): the console turns USBD on and
    /// connects before sd_softdevice_enable, then hands POWER over: the SoftDevice's USB events asked for, USBREGSTATUS
    /// looked at once; the regulator's ready event a millisecond after VBUS, and VBUS's going as the SoftDevice's event.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_USB_console_hands_VBUS_to_the_SoftDevice_when_it_is_enabled()
    {
        var built = await Nrf52840ExampleTests.BuildAsync("nrf52840-ble-serial", _scratch, keepElf: true,
            target: "nrf52840-supermini-usb");
        output.WriteLine(built.ToString());
        var ramStart = Nrf52840BleRenodeTests.RamStart(built.Elf!);
        var run = await RunAsync(built.Elf!, "usb", 300, ramStart, "0 vbus on\n200 vbus off\n");

        var lines = run.Events.Where(e => e.Kind is "sd" or "usb")
            .Select(e => e.Kind == "usb" ? "usb " + e.Value : e.Value)
            .Where(line => !line.EndsWith("-> NRF_ERROR_NOT_FOUND", StringComparison.Ordinal)
                && !line.StartsWith("sd_ble_", StringComparison.Ordinal) && !line.StartsWith("sd_clock_", StringComparison.Ordinal)
                && line != "sd_evt_get -> NRF_SUCCESS, NRF_EVT_HFCLKSTARTED")
            .ToList();
        Assert.Equal(
            [
                "usb vbus on",
                "usb usbd enable 1",
                "usb usbd pullup 1",
                "sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS",
                "sd_power_usbdetected_enable 1 -> NRF_SUCCESS",
                "sd_power_usbremoved_enable 1 -> NRF_SUCCESS",
                "sd_power_usbpwrrdy_enable 1 -> NRF_SUCCESS",
                "sd_power_usbregstatus_get -> NRF_SUCCESS, vbusdetect",
                "usb vbus ready",
                "sd_evt_get -> NRF_SUCCESS, NRF_EVT_POWER_USB_POWER_READY",
                "sd_power_usbregstatus_get -> NRF_SUCCESS, vbusdetect outputrdy",
                "usb vbus off",
                "sd_evt_get -> NRF_SUCCESS, NRF_EVT_POWER_USB_REMOVED",
            ],
            lines.Take(13));
    }

    /// <summary>
    /// The BleSerial example with ble.md's script: the NUS table (one base, its three UUIDs), each line back with its
    /// number as notifications of TX, 20 bytes each (the second in two, the queue of one refusing the second until the
    /// first has gone), the count kept with Settings, the phone's refusals (TX not readable or writable, 21 bytes to RX),
    /// a line while the port is closed dropped, and the console's lines.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_serial_example_sends_each_line_back_with_its_number()
    {
        var built = await Nrf52840ExampleTests.BuildAsync("nrf52840-ble-serial", _scratch, keepElf: true);
        output.WriteLine(built.ToString());
        var ramStart = Nrf52840BleRenodeTests.RamStart(built.Elf!);
        var script = string.Concat(new[]
        {
            "100 connect", $"150 subscribe {Tx}", $"200 write {Rx} 68 69 0D 0A",
            $"300 write {Rx} 43 68 69 70 53 68 61 72 70 20 6F 76 65 72 20 42 6C 75 65 74",
            $"310 write {Rx} 6F 6F 74 68 20 4C 45 0D 0A", $"400 read {Tx}", $"410 write {Tx} 00",
            $"420 write {Rx} 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14", $"450 unsubscribe {Tx}",
            $"500 write {Rx} 6F 6B 0A", "600 disconnect", "700 connect", $"750 subscribe {Tx}", $"800 write {Rx} 0A",
        }.Select(step => step + "\n"));

        var run = await RunAsync(built.Elf!, "serial", 850, ramStart, script);

        Assert.Equal("ChipSharp serial: connect to \"ChipSharp serial\" in Serial Bluetooth Terminal\r\nlines so far: 0\r\n" +
            "a phone opened the port\r\nline 1: 2 bytes\r\nline 2: 27 bytes\r\nthe port closed\r\nline 3: 2 bytes\r\n" +
            "a phone opened the port\r\nline 4: 0 bytes\r\n", run.Text());
        var lines = Timed(run).Select(line => line.Text).ToList();
        Assert.Equal(
            [
                "sd_ble_uuid_vs_add 6E400000-B5A3-F393-E0A9-E50E24DCCA9E -> NRF_SUCCESS, type 2",
                "sd_ble_gatts_service_add primary 6E400001-B5A3-F393-E0A9-E50E24DCCA9E -> NRF_SUCCESS, handle 12",
                $"sd_ble_gatts_characteristic_add service 12 {Rx} write_wo_resp,write read none write open stack max 20 vlen " +
                    "value none -> NRF_SUCCESS, handles 14 -",
                $"sd_ble_gatts_characteristic_add service 12 {Tx} notify read none write none stack max 20 vlen value none " +
                    "cccd open -> NRF_SUCCESS, handles 16 17",
            ],
            lines.Where(line => line.StartsWith("sd_ble_uuid_vs_add ", StringComparison.Ordinal)
                || line.StartsWith("sd_ble_gatts_service_add ", StringComparison.Ordinal)
                || line.StartsWith("sd_ble_gatts_characteristic_add ", StringComparison.Ordinal)).Distinct());
        Assert.Equal(
            [
                $"phone notified {Tx} 31 3A 20 68 69 0D 0A",
                $"phone notified {Tx} 32 3A 20 43 68 69 70 53 68 61 72 70 20 6F 76 65 72 20 42 6C",
                $"phone notified {Tx} 75 65 74 6F 6F 74 68 20 4C 45 0D 0A",
                $"phone notified {Tx} 34 3A 20 0D 0A",
            ],
            lines.Where(line => line.StartsWith("phone notified ", StringComparison.Ordinal)));
        Assert.Contains($"phone read {Tx} refused (not readable)", lines);
        Assert.Contains($"phone write {Tx} 00 refused (not writable)", lines);
        Assert.Contains($"phone write {Rx} 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14 refused (too long, max 20)",
            lines);
        Assert.Contains($"sd_ble_gatts_hvx conn 0 handle 16 notify 75 65 74 6F 6F 74 68 20 4C 45 0D 0A -> NRF_ERROR_RESOURCES", lines);

        // the count kept: Settings' unit erased once, through the SoftDevice, while the phone waited
        Assert.Single(lines, line => line.StartsWith("sd_flash_page_erase ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("sd_flash_write ", StringComparison.Ordinal));
    }

    private async Task<RenodeResult> BuildAndRunAsync(string source, string name, double milliseconds, string? phone)
    {
        var dll = Path.Combine(_scratch, name, name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nrf52840-supermini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name, "out"),
            KeepIntermediates = true,
        });
        var elf = Assert.Single(result.IntermediatePaths, path => path.EndsWith(".elf", StringComparison.Ordinal));
        return await RunAsync(elf, name, milliseconds, Nrf52840BleRenodeTests.RamStart(elf), phone);
    }

    private async Task<RenodeResult> RunAsync(string elf, string name, double milliseconds, uint ramStart, string? phone)
    {
        var machine = RenodeMachine.Nrf52840SuperMini.WithSoftDeviceStandIn(Nrf52840BleRenodeTests.Info(), ramStart, phone);
        var run = await RenodeRun.RunAsync(new RenodeOptions(machine, elf, milliseconds), Path.Combine(_scratch, name, "renode"));
        output.WriteLine(run.ToString());
        return run;
    }

    /// <summary>The stand-in's lines and the phone's ("phone X"), with their times, in the order of the events file.</summary>
    private static List<(double Milliseconds, string Text)> Timed(RenodeResult run) =>
    [
        .. run.Events.Where(e => e.Kind is "sd" or "phone")
            .Select(e => (e.Milliseconds, e.Kind == "phone" ? "phone " + e.Value : e.Value)),
    ];
}
