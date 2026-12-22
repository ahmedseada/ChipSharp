using ChipSharp.Tests.Nrf52840;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The 1200-baud touch on nrf52840-supermini-usb while Bluetooth LE runs, in Renode's nRF52840 on ChipSharp's SoftDevice
/// stand-in (as <see cref="Nrf52840BesideRenodeTests"/> runs it), whose USBD is plain memory with the USB console's PC
/// beside it (the script's touch step: SET_LINE_CODING, SET_CONTROL_LINE_STATE with DTR on, then off, on endpoint 0 the way
/// USBD presents them: <see cref="SoftDeviceStandIn"/>). docs/targets/nrf52840.md: a terminal that opens the port at 1200
/// baud and closes it restarts the board into its bootloader: the pull-up off (the PC sees the device go), 0x57 into
/// GPREGRET (Adafruit's DFU_MAGIC_UF2_RESET), through the SoftDevice while it runs (sd_power_gpregret_clr and _set: POWER is
/// its own), and a system reset; at any other speed the port just opens and closes. What it does not show: the
/// enumeration (Renode's nRF52840 has no USBD, and Renode's USB hosts send no SET_LINE_CODING), the bootloader itself (not
/// there: GPREGRET is what it reads), a real PC's timing.
/// </summary>
public sealed class Nrf52840UsbTouchRenodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The BleSerial example built for the USB console's board, VBUS from the start: the console connected, the SoftDevice
    /// enabled; a touch at 9600 baud opens and closes the port and nothing more; a touch at 1200 then reboots into the
    /// bootloader: 5 ms for the status stage, the pull-up off, 5 ms, GPREGRET 0x57 through the SoftDevice, the system reset;
    /// with no bootloader in the run the program then starts again (USBD, which the reset left on in the stand-in's memory,
    /// turned off first and on again; the SoftDevice enabled afresh).
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task Opening_the_USB_console_at_1200_baud_reboots_into_the_bootloader_through_the_SoftDevice()
    {
        var built = await Nrf52840ExampleTests.BuildAsync("nrf52840-ble-serial", _scratch, keepElf: true,
            target: "nrf52840-supermini-usb");
        output.WriteLine(built.ToString());
        var ramStart = Nrf52840BleRenodeTests.RamStart(built.Elf!);
        var machine = RenodeMachine.Nrf52840SuperMini.WithSoftDeviceStandIn(Nrf52840BleRenodeTests.Info(), ramStart,
            "0 vbus on\n50 touch 9600\n80 touch 1200\n");

        var run = await RenodeRun.RunAsync(new RenodeOptions(machine, built.Elf!, 110), Path.Combine(_scratch, "renode"));
        output.WriteLine(run.ToString());

        var timed = run.Events.Where(e => e.Kind == "usb" || (e.Kind == "sd" && e.Value.StartsWith("sd_power_gpregret_",
                StringComparison.Ordinal)) || (e.Kind == "sd" && e.Value.StartsWith("sd_softdevice_enable ", StringComparison.Ordinal)))
            .Select(e => (e.Milliseconds, Text: e.Kind == "usb" ? "usb " + e.Value : e.Value)).ToList();
        Assert.Equal(
            [
                "usb vbus on",
                "usb usbd enable 1",
                "usb usbd pullup 1",
                "sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS",
                "usb vbus ready",
                "usb host touch 9600",
                "usb host SET_LINE_CODING 9600 -> data 7, status",
                "usb host SET_CONTROL_LINE_STATE 3 -> status",
                "usb host SET_CONTROL_LINE_STATE 0 -> status",
                "usb host touch 1200",
                "usb host SET_LINE_CODING 1200 -> data 7, status",
                "usb host SET_CONTROL_LINE_STATE 3 -> status",
                "usb host SET_CONTROL_LINE_STATE 0 -> status",
                "usb usbd pullup 0",
                "sd_power_gpregret_clr id 0 mask 0xFF -> NRF_SUCCESS, gpregret 0x00",
                "sd_power_gpregret_set id 0 mask 0x57 -> NRF_SUCCESS, gpregret 0x57",
                "usb system reset",
            ],
            timed.Select(line => line.Text).Take(17));

        // 5 ms for the request's status stage, the pull-up off, 5 ms more, then GPREGRET and the reset
        double At(string text) => timed.First(line => line.Text == text).Milliseconds;
        var closed = timed.Last(line => line.Text == "usb host SET_CONTROL_LINE_STATE 0 -> status").Milliseconds;
        Assert.InRange(At("usb usbd pullup 0") - closed, 4.9, 5.5);
        Assert.InRange(At("usb system reset") - At("usb usbd pullup 0"), 4.9, 5.5);
        Assert.InRange(At("usb host touch 1200"), 80, 81);

        // and the chip starts again (no bootloader here: the program, its USB console and the SoftDevice afresh)
        Assert.Equal(RenodeStop.TimeUp, run.Stop);
        Assert.Equal(
            ["usb usbd enable 0", "usb usbd enable 1", "usb usbd pullup 1", "sd_softdevice_enable lfclk xtal 250 ppm -> NRF_SUCCESS"],
            timed.Select(line => line.Text).Skip(17).Take(4));
    }
}
