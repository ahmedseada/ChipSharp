using ChipSharp.Tests.Stm32f411;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The Black Pill's console on its own USB port (the board "blackpill-f411-usb") in Renode's STM32F412 with the
/// STM32F411's memory and, at the OTG_FS's place, Renode's model of the DWC2 core with its USB host terminal on it
/// (<see cref="RenodeMachine.BlackPillUsb"/>): the terminal enumerates the device, opens the CDC port and moves bytes on
/// the bulk endpoints. The example's prompt answers Enter, on and status, what it wrote before the port was open is
/// dropped, and ConsolePort echoes what the PC sends (<see cref="H743UsbRenodeTests"/> runs the same on the STM32H743).
/// </summary>
public sealed class BlackPillUsbRenodeTests(ITestOutputHelper output) : IDisposable
{
    private const int Led = 45; // PC13, lit while low

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// The terminal opens the port about 2 s into the run; the prompt the program wrote before is dropped. Enter gives
    /// the list, on lights the LED (PC13 low), status says so; each char typed comes back first.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_USB_prompt_is_enumerated_and_answers_Enter_on_and_status()
    {
        var built = await BlackPillExampleTests.BuildAsync("blackpill-usb-serial", _scratch);
        output.WriteLine(built.ToString());
        var run = await RunAsync(built.Elf, 3700,
            [H743UsbRenodeTests.Typed("\r", 3000), H743UsbRenodeTests.Typed("on\r", 3200), H743UsbRenodeTests.Typed("status\r", 3400)]);

        Assert.Equal(
            "\r\nChipSharp on a Black Pill, over USB. Commands: on, off, status\r\n" +
            "> on\r\nLED on\r\n" +
            "> status\r\nLED on, 2 commands\r\n" +
            "> ",
            run.Text());
        var led = run.Pins.Where(p => p.Pin == Led && p.State is "low" or "high").ToList();
        Assert.Equal("low", led[^1].State);
        Assert.InRange(led[^1].Milliseconds, 3200, 3300);
    }

    /// <summary>A program that owns the port (ConsolePort): it waits until the PC has it open, says so, then echoes.</summary>
    [RenodeFact]
    [RunsLong]
    public async Task ConsolePort_on_the_USB_port_sees_the_PC_open_it_and_echoes_what_comes()
    {
        var elf = H743UsbRenodeTests.Build("blackpill-f411-usb", "Echo", H743UsbRenodeTests.EchoProgram, _scratch);
        var run = await RunAsync(elf, 3500, [H743UsbRenodeTests.Typed("hello", 3000), H743UsbRenodeTests.Typed(" world", 3200)]);

        Assert.Equal("open\r\nhello world", run.Text());
    }

    private async Task<RenodeResult> RunAsync(string elf, double milliseconds, IReadOnlyList<RenodeSend> sends)
    {
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.BlackPillUsb, elf, milliseconds) { Sends = sends },
            Path.Combine(_scratch, Path.GetFileNameWithoutExtension(elf), "renode"));
        output.WriteLine(run.ToString());
        return run;
    }
}
