using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;

namespace ChipSharp.Runtime.Rp2350;

/// <summary>
/// The runtime of RP2350 programs on its Arm cores (target "rp2350" and its boards, e.g. "rp2350-zero"): the ARMv7-M runtime
/// (<see cref="ArmV7MRuntime"/>: the reset handler, the vector table, the delays, the clock and the timer event on the
/// time this runtime gives it, the helpers, float math with the Cortex-M33's single-precision FPU, the failures and their
/// messages, the heap), which ARMv8-M Mainline's Cortex-M33 runs as it is, plus what this chip needs, which implements the
/// rest of the hardware contract (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="ImageDefFileName"/>: the IMAGE_DEF block the bootrom looks for in the first 4 KB of flash (no boot2,
/// unlike the RP2040), linked right after the vector table (<see cref="InterruptEntry"/>).</item>
/// <item><see cref="ChipHeaderFileName"/>: the registers the runtime uses, by hand (as the RP2040 runtime's), from the
/// datasheet and pico-sdk 2.2.0's hardware_regs; a test checks them against the SVD (chips/svd/RP2350.svd).</item>
/// <item><see cref="SourceFileName"/>: start-up (the crystal, PLL_SYS at 150 MHz, the TICKS block for TIMER0's
/// microseconds), the base's time on TIMER0's 64-bit count (in place of the base's SysTick, <see
/// cref="ArmV7MRuntime.SysTickFileName"/>, which the core's clock gating may stop in WFI) and its alarm on TIMER0's alarm 0,
/// the stack's limit (MSPLIM, ARMv8-M's), and what runs before the program stops.</item>
/// <item><see cref="PinsSourceFileName"/>: <c>ChipSharp_Runtime_Pin*</c> on GPIO 0-29 through SIO, the pads' pulls and
/// isolation, and the pin event on IO_IRQ_BANK0.</item>
/// <item><see cref="UartFileName"/>: UART0 and UART1, UART0 as the console both ways; Uart and the uart event;
/// <see cref="ConsoleFileName"/> makes the text, shared with the other runtimes.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="AdcFileName"/> and <see cref="PwmFileName"/>: the
/// RP2040's I2C, SPI, ADC and PWM, at the RP2350's addresses and clocks.</item>
/// <item><see cref="BitstreamFileName"/>: the RP2040's bit streams (ChipSharp.Hardware.Bitstream), on the same PIO.</item>
/// <item><see cref="PulseCounterFileName"/>: the pulse counters (ChipSharp.Hardware.PulseCounter), a pin's edges counted
/// by PIO2's state machines.</item>
/// <item><see cref="I2sFileName"/>: the RP2040's I2S bus (ChipSharp.Hardware.I2s), a state machine of PIO1 with DMA.</item>
/// <item><see cref="StorageFileName"/>, for a program that uses ChipSharp.Hardware.Storage only (<see cref="Storage"/>):
/// the flash after the program.</item>
/// <item><see cref="PsramFileName"/> and <see cref="PsramHeaderFileName"/>, for a board whose heap is in a PSRAM on the
/// QMI's chip select 1 (<see cref="HeapInPsram"/>: the Pico Plus 2's "link.heap", a memory region at
/// <see cref="PsramWindow"/>) and a program that uses the heap: the PSRAM brought up before the heap starts
/// (<c>chipsharp_heap_memory</c>, in place of the ARMv7-M base's, which the header
/// <see cref="ArmV7MRuntime.HeapMemoryHeader"/> leaves out), and the storage area's flash writes made to keep it. Not
/// yet tried on a real board.</item>
/// <item>For a board whose "consolePort" is "usb" (<see cref="ConsoleOnUsb"/>: the board "rp2350-zero-usb"), and only
/// then, the console on the chip's own USB port, a CDC serial port: <see cref="UsbFileName"/>,
/// <see cref="UsbConsoleHeaderFileName"/>, and the files the RP2040 shares (<see cref="UsbCdcConsole"/>); UART0 and UART1
/// are then the program's serial ports alone. Not yet tried on a real board.</item>
/// </list>
/// The RP2040's C (src/ChipSharp.Runtime.Rp2040) is where these files come from: the peripherals are the RP2040's, register
/// for register, at other addresses, resets and interrupts; rp2350_chip.h says what differs. No live loader: the RP2350's
/// engine is the native one alone. targets/chip/rp2350.json says what the chip is and why the start-up is as it is;
/// docs/targets/rp2350.md has the rest.
/// </summary>
public sealed class Rp2350Runtime : IArchRuntime, IStorageRuntime, IUsbClassRuntime, IDeviceModeRuntime
{
    /// <summary>What the runtime's C files share: the registers by hand, the clocks, the interrupts, the events' entries.</summary>
    public const string ChipHeaderFileName = "rp2350_chip.h";

    /// <summary>The C file with the IMAGE_DEF block, in the section .vectors after the vector table.</summary>
    public const string ImageDefFileName = "rp2350_image_def.c";

    /// <summary>The C file with the start-up, the alarm on TIMER0, the stack's limit and the program's end.</summary>
    public const string SourceFileName = "rp2350_runtime.c";

    /// <summary>The C file with the pins, their pulls and the pin event.</summary>
    public const string PinsSourceFileName = "rp2350_pins.c";

    /// <summary>The C file with UART0 and UART1: the console both ways, Uart and the uart event.</summary>
    public const string UartFileName = "rp2350_uart.c";

    /// <summary>The C file with the two I2C controllers.</summary>
    public const string I2cFileName = "rp2350_i2c.c";

    /// <summary>The C file with the two SPI controllers.</summary>
    public const string SpiFileName = "rp2350_spi.c";

    /// <summary>The C file with the analog inputs and the temperature sensor.</summary>
    public const string AdcFileName = "rp2350_adc.c";

    /// <summary>The C file with the PWM outputs.</summary>
    public const string PwmFileName = "rp2350_pwm.c";

    /// <summary>The C file with the bit streams: pins timed by PIO0's and PIO1's state machines.</summary>
    public const string BitstreamFileName = "rp2350_bitstream.c";

    /// <summary>The C file with the pulse counters (PulseCounter): PIO2's state machines counting a pin's edges.</summary>
    public const string PulseCounterFileName = "rp2350_pulse_counter.c";

    /// <summary>The C file with the I2S bus (I2s): a state machine of PIO1 drives SCK and WS, DMA fills and empties rings.</summary>
    public const string I2sFileName = "rp2350_i2s.c";

    /// <summary>
    /// The C file with the console on the USB port (the clocks, the reset, the interrupt and the reboot into BOOTSEL of
    /// the shared USB code, the console's functions, the program's end), for a board whose console is there.
    /// </summary>
    public const string UsbFileName = "rp2350_usb.c";

    /// <summary>The header that tells the runtime's other files the console is on the USB port (only in such a build).</summary>
    public const string UsbConsoleHeaderFileName = "rp2350_usb_console.h";

    /// <summary>
    /// The C file of the storage area (ChipSharp.Hardware.Storage): the flash after the program, written through the
    /// bootrom's functions from RAM; only a program that uses Storage has it.
    /// </summary>
    public const string StorageFileName = "rp2350_storage.c";

    /// <summary>
    /// The C file with the heap in the board's PSRAM on the QMI's chip select 1: its bring-up (GPIO47 as CS1, the PSRAM's
    /// reset, ID and QPI, window 1's timing and formats, writes allowed) and chipsharp_heap_memory.
    /// </summary>
    public const string PsramFileName = "rp2350_psram.c";

    /// <summary>
    /// The header of the PSRAM's registers and what a flash write keeps of it, with <see cref="PsramFileName"/> only: the
    /// build's marker, which the storage area's file looks for.
    /// </summary>
    public const string PsramHeaderFileName = "rp2350_psram.h";

    /// <summary>
    /// Where the QMI's chip select 1 is in the cached XIP mirror, and how much: 0x11000000, 16 MB (datasheet 12.14.1: "chip
    /// select 1 ... starts from 0x11000000"; each chip select "corresponds to a 16 MB AHB address window"). A board's heap
    /// is in its PSRAM when "link.heap" names first a memory region that starts there.
    /// </summary>
    public const ulong PsramWindow = 0x1100_0000;

    /// <inheritdoc cref="PsramWindow"/>
    public const ulong PsramWindowSize = 0x100_0000;

    /// <summary>The XIP space, 0x10000000-0x1fffffff: the flash and the PSRAM, cached and not, and the cache's maintenance.</summary>
    private const ulong XipStart = 0x1000_0000, XipEnd = 0x2000_0000;

    /// <summary>
    /// True when <paramref name="target"/>'s heap is in a PSRAM on the QMI's chip select 1: its "link.heap" names first a
    /// memory region other than "link.data"'s that starts at <see cref="PsramWindow"/> (the Pico Plus 2's "psram"), which
    /// the runtime then brings up before the heap starts (<see cref="PsramFileName"/>). False for a heap in SRAM. Stops the
    /// build when that first region is elsewhere in the XIP space (the flash's window, the uncached mirror), or longer than
    /// chip select 1's 16 MB.
    /// </summary>
    public static bool HeapInPsram(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var name = target.HeapRegions.FirstOrDefault();
        if (name is null || name == target.Setting("link.data") || !target.Memory.TryGetValue(name, out var region)
            || region.Origin < XipStart || region.Origin >= XipEnd)
        {
            return false; // the heap in SRAM (a region that is missing: ChipSettings says so)
        }

        if (region.Origin != PsramWindow || region.Size == 0 || region.Size > PsramWindowSize)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'link.heap' is \"{name}\", at 0x{region.Origin:x8}, " +
                $"{region.Size} bytes; on the RP2350 a heap in the XIP space is in a PSRAM on the QMI's chip select 1, the " +
                $"16 MB the cache maps at 0x{PsramWindow:x8}: a region that starts there and is 16 MB at most, e.g. \"psram\": " +
                "{ \"origin\": \"0x11000000\", \"size\": \"8M\" }. Without one the heap is in SRAM.");
        }

        return true;
    }

    /// <summary>The storage area's file (<see cref="IStorageRuntime"/>), for a program that uses Storage.</summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(StorageFileName)]);
    }

    /// <summary>
    /// The USB classes' files (<see cref="IUsbClassRuntime"/>), for a program that uses UsbKeyboard, UsbMidi or
    /// another of them on a board whose console is the USB port.
    /// </summary>
    public RuntimeSources UsbClasses(TargetDescription target, UsbClassSet classes) => UsbClassDevice.Sources(target, classes);

    /// <summary>The C file of ChipSharp.Hardware.I2cTarget, the RP2040's and the RP2350's; only a program that uses it has it.</summary>
    public const string I2cTargetFileName = "chipsharp_rp2_i2c_target.c";

    /// <summary>The C file of ChipSharp.Hardware.SpiPeripheral, the RP2040's and the RP2350's; only a program that uses it has it.</summary>
    public const string SpiPeripheralFileName = "chipsharp_rp2_spi_peripheral.c";

    /// <summary>What those two files need of this chip: its addresses, interrupts and pins.</summary>
    public const string DeviceHeaderFileName = "rp2350_device.h";

    /// <summary>I2cTarget's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources I2cTarget(TargetDescription target) =>
        new([Source(DeviceHeaderFileName), Source(I2cTargetFileName)]);

    /// <summary>SpiPeripheral's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources SpiPeripheral(TargetDescription target) =>
        new([Source(DeviceHeaderFileName), Source(SpiPeripheralFileName)]);

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The system clock the start-up sets: PLL_SYS, 12 MHz * 125 / 5 / 2.</summary>
    public const long ClockHertz = 150_000_000;

    /// <summary>
    /// The IMAGE_DEF the bootrom boots, word by word: the minimum Arm one (datasheet 5.9.5.1, Table 503): the start
    /// marker, IMAGE_TYPE (an executable, Secure, Arm, RP2350), LAST, the link to itself, the end marker.
    /// </summary>
    public static IReadOnlyList<uint> ImageDef { get; } = [0xffffded3, 0x10210142, 0x000001ff, 0x00000000, 0xab123579];

    private readonly ArmV7MRuntime _armv7m = new();

    public string Name => "rp2350";

    /// <summary>
    /// The ARMv7-M start-up, time and helpers, the chip's own runtime functions (the buses, the analog inputs and PWM
    /// among them), the console and the text of floats (the linker leaves out of a program what it does not use). A
    /// board's "clockHz", when it says one, must be the 150 MHz the start-up sets.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Setting("clockHz") is { } clock && clock != ClockHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{clock}\"; the rp2350 runtime runs the " +
                $"CPU at {ClockHertz} (PLL_SYS, 125 times a 12 MHz crystal / 10).");
        }

        // with a heap, the ARMv7-M runtime has the text of floats already (strings need it); its SysTick time is left out,
        // as rp2350_runtime.c counts the time on TIMER0
        var armv7m = _armv7m.Startup(target).Files.Where(file => file.FileName != ArmV7MRuntime.SysTickFileName).ToList();
        var psram = HeapInPsram(target) && target.HasHeap;
        return new RuntimeSources(
        [
            .. armv7m,
            Source(ChipHeaderFileName), Source(SourceFileName), Source(PinsSourceFileName), Source(UartFileName),
            Source(I2cFileName), Source(SpiFileName), Source(AdcFileName), Source(PwmFileName), Source(ConsoleFileName),
            .. armv7m.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            Source(BitstreamFileName), Source(PulseCounterFileName), Source(I2sFileName),
            .. ConsoleOnUsb(target) ? UsbSources(target) : [],
            .. psram ? new[] { Source(PsramHeaderFileName), Source(PsramFileName), ArmV7MRuntime.HeapMemoryHeader } : [],
        ]);
    }

    /// <summary>
    /// True when <paramref name="target"/>'s console is the chip's USB port ("consolePort": "usb"); UART0 (GPIO 0 and 1,
    /// 115200 baud) when it does not say.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is neither "uart0" nor "usb".</exception>
    public static bool ConsoleOnUsb(TargetDescription target) =>
        UsbCdcConsole.ConsolePort(target, "RP2350", "UART0, GPIO 0 TX and GPIO 1 RX, at 115200 baud") == UsbCdcConsole.OnUsb;

    /// <summary>
    /// The USB console's files: the header, the descriptors, the CDC function, the controller, the ARMv7-M chips'
    /// shared part (armv7m_usb.h, armv7m_usb_console.h, compiled in this chip's), this chip's part.
    /// </summary>
    private static GeneratedFile[] UsbSources(TargetDescription target) =>
    [
        Source(UsbConsoleHeaderFileName), UsbCdcConsole.DescriptorsFile(target), Source(UsbCdcConsole.CdcFileName),
        Source(UsbCdcConsole.Rp2ControllerFileName), ArmV7MRuntime.Source(ArmV7MRuntime.UsbFileName),
        ArmV7MRuntime.Source(ArmV7MRuntime.UsbConsoleFileName), Source(UsbFileName),
    ];

    /// <summary>
    /// The ARMv7-M vector table for the chip's 52 interrupts (the target's "vectors"), then the IMAGE_DEF block: both in
    /// the section .vectors, first in flash, and the objects link in the order of their files, so the table starts the
    /// image (where the bootrom enters it) and the block follows it, inside the first 4 KB the bootrom searches.
    /// </summary>
    public RuntimeSources InterruptEntry(TargetDescription target) =>
        new([.. _armv7m.InterruptEntry(target).Files, Source(ImageDefFileName)]);

    /// <summary>The ARMv7-M runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _armv7m.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="SourceFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Rp2350Runtime), fileName));
}
