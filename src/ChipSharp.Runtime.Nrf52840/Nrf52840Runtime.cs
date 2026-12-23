using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;

namespace ChipSharp.Runtime.Nrf52840;

/// <summary>
/// The runtime of nRF52840 programs (target "nrf52840" and its boards, e.g. "nrf52840-supermini"): the ARMv7-M runtime
/// (<see cref="ArmV7MRuntime"/>: the reset handler with the FPU on, the vector table, the delays, the clock and the
//timer / event, the helpers, float math, the failures and their messages, the heap) but its SysTick time, plus what
//this chip / needs, which implements the rest of the hardware contract
//(src/ChipSharp.Runtime.Shared/chipsharp_hardware.h): / <list type="bullet">
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupts and pins, as ChipSharp.Chips writes them from Nordic's SVD and chips/nrf52840.json
/// (src/ChipSharp.Chips/Generated); <see cref="ChipHeaderFileName"/> has what the runtime's C files share.</item>
/// <item><see cref="SourceFileName"/>: start-up (Nordic's workarounds for the chip's revision, the pins UICR leaves the
/// program, the 32 MHz crystal, TIMER1), the microseconds since start-up on TIMER1, in place of the base's SysTick
/// (<see cref="ArmV7MRuntime.SysTickFileName"/>, which is not built: SysTick does not count while the core sleeps on
//the / nRF52840), the base's alarm on TIMER1's compare, and what runs before the program stops.</item>
/// <item><see cref="PinsSourceFileName"/>: <c>ChipSharp_Runtime_Pin*</c> by port * 32 + bit (P0.00-P0.31, P1.00-P1.15),
/// the pulls up and down, and the pin event on GPIOTE's eight channels.</item>
/// <item><see cref="UarteFileName"/>: UARTE0 as the console (Console.Write, Console.Read, the failure messages),
/// ChipSharp.Hardware's Uart port 0 with a 64-byte receive buffer, and the uart event, through EasyDMA;
/// <see cref="ConsoleFileName"/> makes the text, shared with the other runtimes.</item>
/// <item><see cref="TwimFileName"/>, <see cref="SpimFileName"/>, <see cref="SaadcFileName"/> and
/// <see cref="PwmFileName"/>: ChipSharp.Hardware's I2c (TWIM0 as bus 0), Spi (SPIM2 as bus 0), Adc (the SAADC's
//AIN0-AIN7, / 0 to 4095 against VDD, and TEMP) and Pwm (PWM0-PWM3, four channels each), all on any pins.</item>
/// <item>For a board whose "consolePort" is "usb" (<see cref="ConsoleOnUsb"/>: the board "nrf52840-supermini-usb"), and
/// only then, the console on the chip's own USB port, a CDC serial port: <see cref="UsbFileName"/> (USBD's driver and
/// the chip's part), <see cref="UsbConsoleHeaderFileName"/>, the descriptors and the CDC function the RP2040 and the
/// RP2350 share (<see cref="UsbCdcConsole"/>); UARTE0 is then the program's serial port 0 alone. Not yet tried on a real
/// board.</item>
/// <item>For a program that uses ChipSharp.Hardware.Ble, linked for Nordic's SoftDevice S140 6.1.1 that the board keeps
/// below it (<see cref="SoftDeviceBuild.IsOn"/>: the build's copy of the target has the capability "ble"), and only then:
/// Bluetooth LE's core shared with the other radios (<see cref="BleFileName"/>), its SoftDevice port and the start-up's
/// check of the SoftDevice (<see cref="BleSourceFileName"/>, <see cref="BleHeaderFileName"/>), and the ARMv7-M base's
/// configuration under the SoftDevice (VTOR left at the MBR's table, SVCall at its level 4: <see cref="SoftDevice"/>).
/// Bluetooth LE steps 3 and 4, the beacon and the GATT peripheral (its events in SWI2, the SoftDevice's interrupt for the
/// program), and step 5: in such a build the Storage, ADC and USB console files go through the SoftDevice's calls for the
/// NVMC, TEMP and POWER, which it keeps (each file looks for <see cref="BleHeaderFileName"/>); not yet tried on a real
/// board.</item>
/// <item>For a program that uses ChipSharp.Hardware.ThreadNetwork (<see cref="ThreadBuild.IsOn"/>), and only then: OpenThread
/// on the chip's IEEE 802.15.4 radio, from sources that setup downloads, with ChipSharp's port of it
/// (<see cref="Thread"/>), and the header that tells the storage file (<see cref="ThreadHeaderFileName"/>). Not yet tried on
/// a real board.</item>
/// </list>
/// targets/chip/nrf52840.json says what the chip is and why the start-up is as it is; docs/targets/nrf52840.md has the
/// board, its bootloader and its memory.
/// </summary>
public sealed class Nrf52840Runtime : IArchRuntime, IStorageRuntime, IUsbClassRuntime, IThreadRuntime
{
    /// <summary>The chip's registers (ChipSharp.Chips, from Nordic's SVD and chips/nrf52840.json).</summary>
    public const string RegistersFileName = "nrf52840_registers.h";

    /// <summary>The chip's interrupts: the NVIC's IRQ numbers.</summary>
    public const string InterruptsFileName = "nrf52840_interrupts.h";

    /// <summary>The chip's pins: P0.00-P0.31, P1.00-P1.15, their ports' registers.</summary>
    public const string PinsFileName = "nrf52840_pins.h";

    /// <summary>What the runtime's C files share: the pins' registers by number, EasyDMA's RAM, the events'
    //entries.</summary>
    public const string ChipHeaderFileName = "nrf52840_chip.h";

    /// <summary>The C file with the start-up, the time and the alarm on TIMER1 and the program's end.</summary>
    public const string SourceFileName = "nrf52840_runtime.c";

    /// <summary>The C file with the pins, their pulls and the pin event.</summary>
    public const string PinsSourceFileName = "nrf52840_pins.c";

    /// <summary>The C file with UARTE0: the console both ways, Uart and the uart event.</summary>
    public const string UarteFileName = "nrf52840_uarte.c";

    /// <summary>The C file with TWIM0, ChipSharp.Hardware's I2C bus 0.</summary>
    public const string TwimFileName = "nrf52840_twim.c";

    /// <summary>The C file with SPIM2, ChipSharp.Hardware's SPI bus 0.</summary>
    public const string SpimFileName = "nrf52840_spim.c";

    /// <summary>The C file with the SAADC's analog inputs and TEMP's temperature.</summary>
    public const string SaadcFileName = "nrf52840_saadc.c";

    /// <summary>The C file with the PWM outputs on PWM0-PWM3.</summary>
    public const string PwmFileName = "nrf52840_pwm.c";

    /// <summary>
    /// The C file with the console on the USB port (USBD's driver, the power, the interrupts and the reboot into the
    /// bootloader for the shared CDC function, the console's functions, the program's end), for a board whose console is
    /// there.
    /// </summary>
    public const string UsbFileName = "nrf52840_usb.c";

    /// <summary>The header that tells the runtime's other files the console is on the USB port (only in such a build).</summary>
    public const string UsbConsoleHeaderFileName = "nrf52840_usb_console.h";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes
    //(src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>Bluetooth LE's core, shared with the other runtimes that have a radio (src/ChipSharp.Runtime.Shared).</summary>
    public const string BleFileName = "chipsharp_ble.c";

    /// <summary>
    /// The C file with the core's radio layer on Nordic's SoftDevice S140 6.1.1 (its SVC calls, its GATT server, the event
    /// pump on SWI2) and the start-up's check of the SoftDevice, for a program that uses Ble.
    /// </summary>
    public const string BleSourceFileName = "nrf52840_ble.c";

    /// <summary>The header that tells the runtime's other files the program is linked for the SoftDevice (only in such a build).</summary>
    public const string BleHeaderFileName = "nrf52840_ble.h";

    /// <summary>The header that tells the runtime's other files the program has OpenThread (only in such a build).</summary>
    public const string ThreadHeaderFileName = "nrf52840_thread.h";

    /// <summary>
    /// Nordic's SoftDevice S140 6.1.1 under a program that uses Ble: SVCall at its priority level 4 (S140 SoftDevice
    /// Specification, "Interrupt priority levels": "Level 4 is used by higher-level deferrable tasks and the API functions
    /// executed as SVC interrupts", and "The priorities of the interrupts reserved by the SoftDevice cannot be changed. This
    /// includes the SVC interrupt.").
    /// </summary>
    public static ResidentSupervisor SoftDevice { get; } = new("Nordic's SoftDevice S140 6.1.1", 4);

    /// <summary>The CPU's clock: always 64 MHz on the nRF52840.</summary>
    public const long ClockHertz = 64_000_000;

    private readonly ArmV7MRuntime _armv7m = new();

    public string Name => "nrf52840";

    /// <summary>
    /// The C file of the storage area (ChipSharp.Hardware.Storage): the flash after the program to 0xF4000 (the bootloader's application-data area included), written a word at a time through the NVMC; only a program that uses Storage has it.
    /// </summary>
    public const string StorageFileName = "nrf52840_storage.c";

    /// <summary>The storage area's file (<see cref="IStorageRuntime"/>), for a program that uses Storage.</summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(StorageFileName)]);
    }

    /// <summary>
    /// OpenThread, mbedTLS, the radio's driver and ChipSharp's port over them (<see cref="IThreadRuntime"/>), for a program that
    /// uses ThreadNetwork.
    /// </summary>
    public SourceLibrary Thread(TargetDescription target, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(environment);
        return Nrf52840Thread.Library(target, environment);
    }

    /// <summary>
    /// The USB classes' files (<see cref="IUsbClassRuntime"/>), for a program that uses UsbKeyboard, UsbMidi or
    /// another of them on a board whose console is the USB port.
    /// </summary>
    public RuntimeSources UsbClasses(TargetDescription target, UsbClassSet classes) => UsbClassDevice.Sources(target, classes);

    /// <summary>
    /// The ARMv7-M start-up and helpers without its SysTick time, the chip's registers, interrupts and pins, its own
    /// runtime functions (the time, the buses, the analog inputs and PWM among them), the console and the text of
    //floats / (the linker leaves out of a program what it does not use). A board's "clockHz", when it says one, must be
    //the / 64 MHz the CPU runs at.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Setting("clockHz") is { } clock && clock != ClockHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{clock}\"; the nrf52840 runtime runs the " +
                $"CPU at {ClockHertz}, the only clock it has.");
        }

        // the base's files but its SysTick time (this runtime's TIMER1 counts the microseconds); with a heap, the base
        // has the text of floats already (strings need it). A program linked for the SoftDevice has the base's
        // configuration under it
        var ble = SoftDeviceBuild.IsOn(target);
        var armv7m = _armv7m.Startup(target).Files.Where(file => file.FileName != ArmV7MRuntime.SysTickFileName)
            .Select(file => ble && file.FileName == ArmV7MRuntime.ConfigFileName
                ? new GeneratedFile(file.FileName, ArmV7MRuntime.ConfigHeader(target, SoftDevice))
                : file).ToList();
        return new RuntimeSources(
        [
            .. armv7m,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(ChipHeaderFileName),
            Source(SourceFileName), Source(PinsSourceFileName), Source(UarteFileName), Source(TwimFileName),
            Source(SpimFileName), Source(SaadcFileName), Source(PwmFileName), Source(ConsoleFileName),
            .. armv7m.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            .. ConsoleOnUsb(target) ? UsbSources(target) : [],
            .. ble ? [Source(BleHeaderFileName), Source(BleFileName), Source(BleSourceFileName)] : Array.Empty<GeneratedFile>(),
            .. ThreadBuild.IsOn(target) ? [Source(ThreadHeaderFileName)] : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>
    /// True when <paramref name="target"/>'s console is the chip's USB port ("consolePort": "usb"); UARTE0 (P0.06 and
    /// P0.08, 115200 baud) when it does not say.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is neither "uart0" nor "usb".</exception>
    public static bool ConsoleOnUsb(TargetDescription target) =>
        UsbCdcConsole.ConsolePort(target, "nRF52840", "UARTE0, P0.06 TX and P0.08 RX, at 115200 baud") == UsbCdcConsole.OnUsb;

    /// <summary>
    /// The USB console's files: the header, the descriptors, the CDC function, the ARMv7-M chips' shared part
    /// (armv7m_usb.h, armv7m_usb_console.h, compiled in this chip's), USBD's driver and the chip's part.
    /// </summary>
    private static GeneratedFile[] UsbSources(TargetDescription target) =>
    [
        Source(UsbConsoleHeaderFileName), UsbCdcConsole.DescriptorsFile(target), Source(UsbCdcConsole.CdcFileName),
        ArmV7MRuntime.Source(ArmV7MRuntime.UsbFileName), ArmV7MRuntime.Source(ArmV7MRuntime.UsbConsoleFileName),
        Source(UsbFileName),
    ];

    /// <summary>The ARMv7-M vector table for the chip's 48 interrupts (the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _armv7m.InterruptEntry(target);

    /// <summary>The ARMv7-M runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _armv7m.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="SourceFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Nrf52840Runtime), fileName));
}
