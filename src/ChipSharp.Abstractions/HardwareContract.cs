using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>A value a function of the hardware contract takes or gives, as its C names it.</summary>
public enum HardwareType
{
    /// <summary>Nothing: <c>void</c>.</summary>
    Void,

    /// <summary>A C# int, and a char or bool as C# passes them: <c>chipsharp_i32</c>.</summary>
    Int32,

    /// <summary>A C# uint: <c>chipsharp_u32</c>.</summary>
    UInt32,

    /// <summary>A C# long: <c>chipsharp_i64</c>.</summary>
    Int64,

    /// <summary>A C# double, IEEE's 64 bits: <c>chipsharp_f64</c>; a chip without one has no such function.</summary>
    Float64,

    /// <summary>The first of a span's bytes, read: <c>const chipsharp_u8 *</c>.</summary>
    Bytes,

    /// <summary>The first of a span's bytes, written: <c>chipsharp_u8 *</c>.</summary>
    WritableBytes,

    /// <summary>The runtime's own text in RAM: <c>const char *</c>.</summary>
    Text,

    /// <summary>A runtime's message, in program memory where the chip reads that apart: <c>CHIPSHARP_MESSAGE_CHAR *</c>.</summary>
    Message,

    /// <summary>The size of a piece of the runtime's text: <c>chipsharp_count</c>, C's unsigned int.</summary>
    Count,
}

/// <summary>A parameter of a function of the hardware contract: its name in the C header, and its type.</summary>
public sealed record HardwareParameter(string Name, HardwareType Type);

/// <summary>
/// One function of the hardware contract (<see cref="HardwareContract"/>), as src/ChipSharp.Runtime.Shared's
/// chipsharp_hardware.h declares it.
/// </summary>
/// <param name="Name">Its C symbol, e.g. <c>ChipSharp_Runtime_PinOutput</c> or <c>chipsharp_console_write</c>.</param>
/// <param name="Returns">What it gives.</param>
/// <param name="Parameters">What it takes, in order.</param>
/// <param name="Section">The section of the header it is in, e.g. "Pins".</param>
/// <param name="Guard">
/// What a target needs to have it (see <see cref="HardwareContract.Has"/>): null for every chip, a capability
/// (<c>clock</c>, <c>uart</c>, ...) or an event of the target's interrupts table (<c>interrupts.timer</c>).
/// </param>
/// <param name="CSharp">
/// The C# method a call to it is made from: a method of ChipSharp.Hardware (<c>ChipSharp.Hardware.Pin.Output(int)</c>,
/// which ChipSharp.Frontend's KnownExternals maps) or of ChipSharp.Library's runtime classes
/// (<c>ChipSharp.Library.ChipRuntime.I2cOpen</c>, <c>ChipSharp.Library.Runtime.ClockUtcTicks</c>); null for a function
/// only the runtime calls, or only the program defines.
/// </param>
/// <param name="Kind">Who defines it and who calls it.</param>
/// <param name="Reentrant">May be called from an interrupt handler while Main is inside it (<c>CHIPSHARP_REENTRANT</c>).</param>
/// <param name="NoReturn">Never returns (<c>CHIPSHARP_NORETURN</c>).</param>
public sealed record HardwareFunction(
    string Name,
    HardwareType Returns,
    IReadOnlyList<HardwareParameter> Parameters,
    string Section,
    string? Guard,
    string? CSharp,
    HardwareFunctionKind Kind,
    bool Reentrant,
    bool NoReturn)
{
    /// <summary>
    /// False for a function the interpreter does not have: it stays at its stable list of ABI 3 (the bytecode's
    /// <c>BytecodeAbi.Externals</c>), and the functions added since are the native code's only.
    /// </summary>
    public bool Interpreter { get; init; } = true;

    /// <summary>
    /// The name of the TIR external function a call is made of, as KnownExternals names them:
    /// <c>ChipSharp.Runtime.PinOutput</c> for <c>ChipSharp_Runtime_PinOutput</c>; null for a runtime hook.
    /// </summary>
    public string? ExternalName => Name.StartsWith(HardwareContract.RuntimePrefix, StringComparison.Ordinal)
        ? "ChipSharp.Runtime." + Name[HardwareContract.RuntimePrefix.Length..]
        : null;

    /// <summary>True when a parameter or the result is a double, which a chip without a 64-bit double does not have.</summary>
    public bool NeedsDouble64 => Returns == HardwareType.Float64 || Parameters.Any(p => p.Type == HardwareType.Float64);

    /// <summary>The TIR type of the result, for a function the program calls.</summary>
    public TirType TirReturns() => HardwareContract.TirTypeOf(Returns);

    /// <summary>The TIR types of the parameters, for a function the program calls.</summary>
    public IReadOnlyList<TirType> TirParameters() => [.. Parameters.Select(p => HardwareContract.TirTypeOf(p.Type))];
}

/// <summary>Who defines a function of the hardware contract, and who calls it.</summary>
public enum HardwareFunctionKind
{
    /// <summary>The chip's runtime defines it; the program's code calls it (ChipSharp.Hardware, Console.Read, the clock).</summary>
    Runtime,

    /// <summary>The chip's runtime defines it; the shared runtime code calls it (the console's output, the stops).</summary>
    Hook,

    /// <summary>The program defines it (the code generator writes it); the runtime calls it.</summary>
    Program,
}

/// <summary>
/// ChipSharp's hardware contract: every function a chip's runtime provides, the same on every chip, so that one
/// frontend, one code generator and one conformance suite serve them all. src/ChipSharp.Runtime.Shared's
/// <see cref="HeaderFileName"/> declares them in C, with what each must do; this is the same list for C#, which
/// ChipSharp.Frontend's KnownExternals maps ChipSharp.Hardware's calls with. A chip's runtime ships the header and each
/// of its C files includes it, so the compiler checks every definition against it; the tests check that the header and
/// this list say the same, and that every chip's runtime defines what its target's file says it has
/// (<see cref="For"/>).
/// </summary>
/// <remarks>
/// A function's guard says which targets have it: none (every chip), a capability that is true or a count above 0
/// (<c>"clock": true</c>, <c>"uart": 2</c>), or an event of the target's <c>"interrupts"</c> table
/// (<c>interrupts.timer</c>). A target without a 64-bit double (<c>"double64": false</c>, SDCC's chips) has none of the
/// functions that take or give one.
/// </remarks>
public static class HardwareContract
{
    /// <summary>The C header: in src/ChipSharp.Runtime.Shared, shipped with each architecture's runtime.</summary>
    public const string HeaderFileName = "chipsharp_hardware.h";

    /// <summary>What the symbols of the functions the program's code calls start with.</summary>
    public const string RuntimePrefix = "ChipSharp_Runtime_";

    private const string Pin = "ChipSharp.Hardware.Pin";
    private const string Timing = "ChipSharp.Hardware.Timing";
    private const string Registers = "ChipSharp.Hardware.Registers";
    private const string Interrupts = "ChipSharp.Hardware.Interrupts";
    private const string ChipRuntime = "ChipSharp.Library.ChipRuntime";
    private const string Runtime = "ChipSharp.Library.Runtime";

    private static readonly HardwareType I32 = HardwareType.Int32;
    private static readonly HardwareType U32 = HardwareType.UInt32;
    private static readonly HardwareType I64 = HardwareType.Int64;
    private static readonly HardwareType F64 = HardwareType.Float64;
    private static readonly HardwareType Void = HardwareType.Void;

    /// <summary>Every function, in the header's order.</summary>
    public static IReadOnlyList<HardwareFunction> Functions { get; } =
    [
        // start-up and the program
        Hook("Start-up and the program", null, "chipsharp_chip_init", Void),
        new("chipsharp_entry", I32, [], "Start-up and the program", null, null, HardwareFunctionKind.Program, false, false),

        // ChipSharp.Hardware.Pin
        Call("Pins", null, "PinOutput", $"{Pin}.Output(int)", Void, ("pin", I32)),
        Call("Pins", null, "PinInput", $"{Pin}.Input(int)", Void, ("pin", I32)),
        Call("Pins", null, "PinInputPull", $"{Pin}.Input(int, Pull)", Void, ("pin", I32), ("pull", I32)),
        Call("Pins", null, "PinWrite", $"{Pin}.Write(int, bool)", Void, ("pin", I32), ("high", I32)),
        Call("Pins", null, "PinToggle", $"{Pin}.Toggle(int)", Void, ("pin", I32)),
        Call("Pins", null, "PinRead", $"{Pin}.Read(int)", I32, ("pin", I32)),

        // ChipSharp.Hardware.Pin on a line a resistor pulls up (open drain), and a pulse's length: the native code's
        // only (not the interpreter's, whose list of functions is ABI 3's)
        Call("Open drain", null, "PinLow", $"{Pin}.Low(int)", Void, ("pin", I32)) with { Interpreter = false },
        Call("Open drain", null, "PinRelease", $"{Pin}.Release(int)", Void, ("pin", I32)) with { Interpreter = false },
        Wait("Pulses", "pulseIn", "PinPulseIn", $"{Pin}.PulseIn(int, bool, int)", I32, ("pin", I32), ("high", I32),
            ("timeout", I32)) with { Interpreter = false },

        // Timing's delays: they wait, so a handler never calls them
        Wait("Delays", null, "DelayMilliseconds", $"{Timing}.DelayMilliseconds(int)", Void, ("milliseconds", I32)),
        Wait("Delays", null, "DelayMicroseconds", $"{Timing}.DelayMicroseconds(int)", Void, ("microseconds", I32)),

        // ChipSharp.Hardware.Registers
        Call("Registers", null, "RegisterRead", $"{Registers}.Read(uint)", U32, ("address", U32)),
        Call("Registers", null, "RegisterWrite", $"{Registers}.Write(uint, uint)", Void, ("address", U32), ("value", U32)),

        // ChipSharp.Hardware.Interrupts: the native code's only, as the open-drain pins
        Call("Interrupts off", null, "InterruptsOff", $"{Interrupts}.Off()", I32) with { Interpreter = false },
        Call("Interrupts off", null, "InterruptsRestore", $"{Interrupts}.Restore(int)", Void, ("state", I32))
            with { Interpreter = false },

        // the timer event
        Call("The timer event", "interrupts.timer", "TimerEveryMilliseconds", $"{Timing}.EveryMilliseconds(int)", Void,
            ("milliseconds", I32)),
        Call("The timer event", "interrupts.timer", "TimerEveryMicroseconds", $"{Timing}.EveryMicroseconds(int)", Void,
            ("microseconds", I32)),
        Call("The timer event", "interrupts.timer", "TimerAfterMilliseconds", $"{Timing}.AfterMilliseconds(int)", Void,
            ("milliseconds", I32)),
        Call("The timer event", "interrupts.timer", "TimerAfterMicroseconds", $"{Timing}.AfterMicroseconds(int)", Void,
            ("microseconds", I32)),
        Call("The timer event", "interrupts.timer", "TimerStop", $"{Timing}.Stop()", Void),

        // the pin event
        Call("The pin event", "interrupts.pin", "PinWatch", $"{Pin}.Watch(int)", Void, ("pin", I32)),
        Call("The pin event", "interrupts.pin", "PinWatchRising", $"{Pin}.WatchRising(int)", Void, ("pin", I32)),
        Call("The pin event", "interrupts.pin", "PinWatchFalling", $"{Pin}.WatchFalling(int)", Void, ("pin", I32)),
        Call("The pin event", "interrupts.pin", "PinUnwatch", $"{Pin}.Unwatch(int)", Void, ("pin", I32)),

        // the clock and the uptime (ChipSharp.Library's Runtime.Clock...)
        Call("The clock", "clock", "ClockUtcTicks", $"{Runtime}.ClockUtcTicks", I64),
        Call("The clock", "clock", "ClockLocalTicks", $"{Runtime}.ClockLocalTicks", I64),
        Call("The clock", "clock", "ClockStart", $"{Runtime}.ClockStart", Void, ("ticks", I64)),
        Call("The clock", "clock", "ClockTimestamp", $"{Runtime}.ClockTimestamp", I64),
        Call("The clock", "clock", "ClockFrequency", $"{Runtime}.ClockFrequency", I64),
        Call("The clock", "clock", "ClockElapsedTicks", $"{Runtime}.ClockElapsedTicks", I64, ("start", I64), ("end", I64)),
        Call("The clock", "clock", "ClockTickCount64", $"{Runtime}.ClockTickCount64", I64),
        Call("Time zones", null, "LocalUtcOffset", $"{Runtime}.LocalUtcOffset", I64),

        // the console, both ways
        new("chipsharp_console_write", Void, [new("bytes", HardwareType.Text), new("count", HardwareType.Count)],
            "The console", "console", null, HardwareFunctionKind.Hook, true, false),
        Wait("The console's input", "consoleInput", "ConsoleRead", $"{ChipRuntime}.ConsoleRead", I32),
        // Console.KeyAvailable: whether input waits, not waiting itself; the native code's only (see Interpreter)
        Call("The console's input", "consoleInput", "ConsoleKeyAvailable", $"{ChipRuntime}.ConsoleKeyAvailable", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.ConsolePort (ChipSharp.Library's ChipRuntime.ConsolePort...): the console's port as raw
        // bytes, on every chip with a console; Flush waits; the native code's only (see Interpreter)
        Call("The console's port", "console", "ConsolePortOpen", $"{ChipRuntime}.ConsolePortOpen", Void)
            with { Interpreter = false },
        Call("The console's port", "console", "ConsolePortWrite", $"{ChipRuntime}.ConsolePortWrite", Void,
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Call("The console's port", "console", "ConsolePortRead", $"{ChipRuntime}.ConsolePortRead", I32,
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("The console's port", "console", "ConsolePortAvailable", $"{ChipRuntime}.ConsolePortAvailable", I32)
            with { Interpreter = false },
        Wait("The console's port", "console", "ConsolePortFlush", $"{ChipRuntime}.ConsolePortFlush", Void)
            with { Interpreter = false },
        Call("The console's port", "console", "ConsolePortConnected", $"{ChipRuntime}.ConsolePortConnected", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.Uart (ChipSharp.Library's ChipRuntime.Uart...)
        Call("Serial ports", "uart", "UartOpen", $"{ChipRuntime}.UartOpen", Void, ("port", I32), ("tx", I32), ("rx", I32),
            ("baud", I32)),
        Call("Serial ports", "uart", "UartWriteByte", $"{ChipRuntime}.UartWriteByte", Void, ("port", I32), ("value", I32)),
        Call("Serial ports", "uart", "UartReadByte", $"{ChipRuntime}.UartReadByte", I32, ("port", I32)),
        Call("Serial ports", "uart", "UartAvailable", $"{ChipRuntime}.UartAvailable", I32, ("port", I32)),
        Call("Serial ports", "uart", "UartWatch", $"{ChipRuntime}.UartWatch", Void, ("port", I32)),
        Call("Serial ports", "uart", "UartUnwatch", $"{ChipRuntime}.UartUnwatch", Void, ("port", I32)),
        // Uart.Close, and Uart.DetectBaud, which waits: a chip whose runtime has them ("uartControl": true) compiles them
        // for a program that calls them (UartControlRuntime); the native code's only (see Interpreter)
        Call("Serial port control", "uartControl", "UartClose", $"{ChipRuntime}.UartClose", Void, ("port", I32))
            with { Interpreter = false },
        Wait("Serial port control", "uartControl", "UartDetectBaud", $"{ChipRuntime}.UartDetectBaud", I32, ("port", I32),
            ("timeout", I32)) with { Interpreter = false },
        // Uart.Open's frame formats, WaitSent, Sending, SendBreak, BreakReceived and DriverEnable: a chip whose runtime has
        // them ("uartLine": true) compiles them for a program that calls one (UartLineRuntime); WaitSent and SendBreak
        // wait; the native code's only (see Interpreter)
        Call("Serial line control", "uartLine", "UartFormat", $"{ChipRuntime}.UartFormat", Void, ("port", I32),
            ("parity", I32), ("data_bits", I32), ("stop_bits", I32)) with { Interpreter = false },
        Wait("Serial line control", "uartLine", "UartWaitSent", $"{ChipRuntime}.UartWaitSent", Void, ("port", I32))
            with { Interpreter = false },
        Call("Serial line control", "uartLine", "UartSending", $"{ChipRuntime}.UartSending", I32, ("port", I32))
            with { Interpreter = false },
        Wait("Serial line control", "uartLine", "UartSendBreak", $"{ChipRuntime}.UartSendBreak", Void, ("port", I32),
            ("break_time", I32), ("mark_time", I32)) with { Interpreter = false },
        Call("Serial line control", "uartLine", "UartBreakReceived", $"{ChipRuntime}.UartBreakReceived", I32, ("port", I32))
            with { Interpreter = false },
        Call("Serial line control", "uartLine", "UartDriverEnable", $"{ChipRuntime}.UartDriverEnable", Void, ("port", I32),
            ("pin", I32)) with { Interpreter = false },

        // ChipSharp.Hardware.I2c
        Call("The I2C buses", "i2c", "I2cOpen", $"{ChipRuntime}.I2cOpen", Void, ("bus", I32), ("sda", I32), ("scl", I32),
            ("frequency", I32)),
        Call("The I2C buses", "i2c", "I2cWrite", $"{ChipRuntime}.I2cWrite", I32, ("bus", I32), ("address", I32),
            ("data", HardwareType.Bytes), ("count", I32), ("stop", I32)),
        Call("The I2C buses", "i2c", "I2cRead", $"{ChipRuntime}.I2cRead", I32, ("bus", I32), ("address", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)),

        // ChipSharp.Hardware.Spi
        Call("The SPI buses", "spi", "SpiOpen", $"{ChipRuntime}.SpiOpen", Void, ("bus", I32), ("sck", I32), ("tx", I32),
            ("rx", I32), ("frequency", I32), ("mode", I32)),
        Call("The SPI buses", "spi", "SpiWrite", $"{ChipRuntime}.SpiWrite", Void, ("bus", I32), ("data", HardwareType.Bytes),
            ("count", I32)),
        Call("The SPI buses", "spi", "SpiRead", $"{ChipRuntime}.SpiRead", Void, ("bus", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)),
        Call("The SPI buses", "spi", "SpiTransfer", $"{ChipRuntime}.SpiTransfer", Void, ("bus", I32),
            ("write", HardwareType.Bytes), ("write_count", I32), ("read", HardwareType.WritableBytes), ("read_count", I32)),

        // ChipSharp.Hardware.I2cTarget: the chip as a device on an I2C bus; the runtime keeps Open's two buffers, and its
        // interrupt moves the bytes; none waits (a late program holds the bus's clock); the native code's only (see
        // Interpreter), and only a program that calls them has their files (DeviceModeRuntime)
        Call("The I2C target", "i2cTarget", "I2cTargetOpen", $"{ChipRuntime}.I2cTargetOpen", Void, ("bus", I32), ("sda", I32),
            ("scl", I32), ("address", I32), ("received", HardwareType.WritableBytes), ("received_count", I32),
            ("reply", HardwareType.WritableBytes), ("reply_count", I32)) with { Interpreter = false },
        Call("The I2C target", "i2cTarget", "I2cTargetRead", $"{ChipRuntime}.I2cTargetRead", I32, ("bus", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("The I2C target", "i2cTarget", "I2cTargetRequested", $"{ChipRuntime}.I2cTargetRequested", I32, ("bus", I32))
            with { Interpreter = false },
        Call("The I2C target", "i2cTarget", "I2cTargetReply", $"{ChipRuntime}.I2cTargetReply", I32, ("bus", I32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Call("The I2C target", "i2cTarget", "I2cTargetClose", $"{ChipRuntime}.I2cTargetClose", Void, ("bus", I32))
            with { Interpreter = false },

        // ChipSharp.Hardware.SpiPeripheral: the chip as a device on an SPI bus, as the I2C target (but nothing holds the
        // controller's clock: a late program's transfers get filler bytes)
        Call("The SPI peripheral", "spiPeripheral", "SpiPeripheralOpen", $"{ChipRuntime}.SpiPeripheralOpen", Void, ("bus", I32),
            ("sck", I32), ("tx", I32), ("rx", I32), ("select", I32), ("mode", I32), ("received", HardwareType.WritableBytes),
            ("received_count", I32), ("reply", HardwareType.WritableBytes), ("reply_count", I32)) with { Interpreter = false },
        Call("The SPI peripheral", "spiPeripheral", "SpiPeripheralRead", $"{ChipRuntime}.SpiPeripheralRead", I32, ("bus", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("The SPI peripheral", "spiPeripheral", "SpiPeripheralReply", $"{ChipRuntime}.SpiPeripheralReply", I32,
            ("bus", I32), ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Call("The SPI peripheral", "spiPeripheral", "SpiPeripheralClose", $"{ChipRuntime}.SpiPeripheralClose", Void,
            ("bus", I32)) with { Interpreter = false },

        // ChipSharp.Hardware.Adc
        Call("Analog inputs", "adc", "AdcInput", $"{ChipRuntime}.AdcInput", Void, ("pin", I32)),
        Call("Analog inputs", "adc", "AdcRead", $"{ChipRuntime}.AdcRead", I32, ("pin", I32)),
        Call("Analog inputs", "adc", "AdcTemperature", $"{ChipRuntime}.AdcTemperature", F64),
        Call("Analog inputs", "adc", "AdcReference", $"{ChipRuntime}.AdcReference", F64),
        Call("Analog inputs", "adc", "AdcFullScale", $"{ChipRuntime}.AdcFullScale", I32),

        // ChipSharp.Hardware.Pwm
        Call("PWM outputs", "pwm", "PwmOutput", $"{ChipRuntime}.PwmOutput", Void, ("pin", I32), ("frequency", I32)),
        Call("PWM outputs", "pwm", "PwmDuty", $"{ChipRuntime}.PwmDuty", Void, ("pin", I32), ("duty", F64)),
        Call("PWM outputs", "pwm", "PwmPulse", $"{ChipRuntime}.PwmPulse", Void, ("pin", I32), ("microseconds", I32)),
        Call("PWM outputs", "pwm", "PwmStop", $"{ChipRuntime}.PwmStop", Void, ("pin", I32)),

        // ChipSharp.Hardware.Dac: the chip's DAC outputs (the ESP32's, the STM32H743's); the native code's only (see
        // Interpreter)
        Call("Analog outputs", "dac", "DacOutput", $"{ChipRuntime}.DacOutput", Void, ("pin", I32))
            with { Interpreter = false },
        Call("Analog outputs", "dac", "DacWrite", $"{ChipRuntime}.DacWrite", Void, ("pin", I32), ("value", I32))
            with { Interpreter = false },
        Call("Analog outputs", "dac", "DacVolts", $"{ChipRuntime}.DacVolts", Void, ("pin", I32), ("volts", F64))
            with { Interpreter = false },
        Call("Analog outputs", "dac", "DacStop", $"{ChipRuntime}.DacStop", Void, ("pin", I32))
            with { Interpreter = false },

        // ChipSharp.Hardware.Bitstream: a pin the chip times itself (the RP2040's and RP2350's PIO, the ESP32s' RMT, the
        // AVRs' loop counted in cycles); Write waits; the native code's only (see Interpreter)
        Call("Bit streams", "bitstream", "BitstreamOpen", $"{ChipRuntime}.BitstreamOpen", Void, ("pin", I32),
            ("zero_high", I32), ("one_high", I32), ("period", I32), ("reset", I32)) with { Interpreter = false },
        Wait("Bit streams", "bitstream", "BitstreamWrite", $"{ChipRuntime}.BitstreamWrite", Void, ("pin", I32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },

        // ChipSharp.Hardware.PulseCounter: a pin's rising edges counted in hardware (the ESP32s' PCNT, the RP2040's and
        // RP2350's PIO); Measure and Gate wait; the native code's only (see Interpreter)
        Call("Pulse counters", "pulseCounter", "PulseCounterOpen", $"{ChipRuntime}.PulseCounterOpen", Void, ("pin", I32))
            with { Interpreter = false },
        Call("Pulse counters", "pulseCounter", "PulseCounterRead", $"{ChipRuntime}.PulseCounterRead", U32, ("pin", I32))
            with { Interpreter = false },
        Call("Pulse counters", "pulseCounter", "PulseCounterClear", $"{ChipRuntime}.PulseCounterClear", Void, ("pin", I32))
            with { Interpreter = false },
        Wait("Pulse counters", "pulseCounter", "PulseCounterMeasure", $"{ChipRuntime}.PulseCounterMeasure", I32,
            ("pin", I32), ("microseconds", I32)) with { Interpreter = false },
        Wait("Pulse counters", "pulseCounter", "PulseCounterGate", $"{ChipRuntime}.PulseCounterGate", I32, ("pin", I32),
            ("output", I32), ("periods", I32), ("timeout", I32)) with { Interpreter = false },
        Call("Pulse counters", "pulseCounter", "PulseCounterClose", $"{ChipRuntime}.PulseCounterClose", Void, ("pin", I32))
            with { Interpreter = false },

        // ChipSharp.Hardware.I2s: digital audio, the chip the bus's controller (the ESP32s' I2S peripherals, the RP2040's
        // and RP2350's PIO with DMA); Read and Write wait; the native code's only (see Interpreter)
        Call("I2S audio", "i2s", "I2sOpen", $"{ChipRuntime}.I2sOpen", Void, ("bus", I32), ("sck", I32), ("ws", I32),
            ("data_in", I32), ("data_out", I32), ("sample_rate", I32), ("bits", I32), ("channels", I32))
            with { Interpreter = false },
        Wait("I2S audio", "i2s", "I2sRead", $"{ChipRuntime}.I2sRead", Void, ("bus", I32),
            ("data", HardwareType.WritableBytes), ("count", I32), ("width", I32)) with { Interpreter = false },
        Wait("I2S audio", "i2s", "I2sWrite", $"{ChipRuntime}.I2sWrite", Void, ("bus", I32), ("data", HardwareType.Bytes),
            ("count", I32), ("width", I32)) with { Interpreter = false },
        Call("I2S audio", "i2s", "I2sAvailable", $"{ChipRuntime}.I2sAvailable", I32, ("bus", I32))
            with { Interpreter = false },
        Call("I2S audio", "i2s", "I2sClose", $"{ChipRuntime}.I2sClose", Void, ("bus", I32)) with { Interpreter = false },

        // ChipSharp.Hardware.Wifi (ChipSharp.Library's ChipRuntime.Wifi...): Connect and Disconnect wait; the native
        // code's only (see Interpreter)
        Wait("Wi-Fi", "wifi", "WifiConnect", $"{ChipRuntime}.WifiConnect", I32, ("name", HardwareType.Bytes),
            ("name_count", I32), ("password", HardwareType.Bytes), ("password_count", I32), ("timeout", I32))
            with { Interpreter = false },
        Call("Wi-Fi", "wifi", "WifiConnected", $"{ChipRuntime}.WifiConnected", I32) with { Interpreter = false },
        Call("Wi-Fi", "wifi", "WifiAddress", $"{ChipRuntime}.WifiAddress", U32) with { Interpreter = false },
        Wait("Wi-Fi", "wifi", "WifiDisconnect", $"{ChipRuntime}.WifiDisconnect", Void) with { Interpreter = false },

        // ChipSharp.Hardware.Ethernet (ChipSharp.Library's ChipRuntime.Ethernet...): the board's Ethernet port (native
        // Ethernet A); the Connects and Disconnect wait; the native code's only (see Interpreter)
        Wait("Ethernet", "ethernet", "EthernetConnect", $"{ChipRuntime}.EthernetConnect", I32, ("timeout", I32))
            with { Interpreter = false },
        Wait("Ethernet", "ethernet", "EthernetUseAddress", $"{ChipRuntime}.EthernetUseAddress", I32, ("address", U32),
            ("subnet_mask", U32), ("gateway", U32), ("name_server", U32), ("timeout", I32)) with { Interpreter = false },
        Call("Ethernet", "ethernet", "EthernetConnected", $"{ChipRuntime}.EthernetConnected", I32) with { Interpreter = false },
        Call("Ethernet", "ethernet", "EthernetAddress", $"{ChipRuntime}.EthernetAddress", U32) with { Interpreter = false },
        Wait("Ethernet", "ethernet", "EthernetDisconnect", $"{ChipRuntime}.EthernetDisconnect", Void)
            with { Interpreter = false },

        // ChipSharp.Hardware.Storage (ChipSharp.Library's ChipRuntime.Storage...): the flash the program leaves free, or
        // the data EEPROM; Read, Write and Erase wait (an erase takes milliseconds); the native code's only (see
        // Interpreter)
        Call("Storage", "storage", "StorageSize", $"{ChipRuntime}.StorageSize", I32) with { Interpreter = false },
        Call("Storage", "storage", "StorageEraseSize", $"{ChipRuntime}.StorageEraseSize", I32) with { Interpreter = false },
        Call("Storage", "storage", "StorageWriteSize", $"{ChipRuntime}.StorageWriteSize", I32) with { Interpreter = false },
        Wait("Storage", "storage", "StorageRead", $"{ChipRuntime}.StorageRead", I32, ("offset", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Wait("Storage", "storage", "StorageWrite", $"{ChipRuntime}.StorageWrite", I32, ("offset", I32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Wait("Storage", "storage", "StorageErase", $"{ChipRuntime}.StorageErase", I32, ("offset", I32), ("length", I32))
            with { Interpreter = false },

        // ChipSharp.Hardware.ExternalFlash (ChipSharp.Library's ChipRuntime.ExternalFlash...): the board's flash chip,
        // mapped into memory; every function may wait (the first call brings the flash up); the native code's only
        Wait("External flash", "externalFlash", "ExternalFlashSize", $"{ChipRuntime}.ExternalFlashSize", I32)
            with { Interpreter = false },
        Wait("External flash", "externalFlash", "ExternalFlashAddress", $"{ChipRuntime}.ExternalFlashAddress", U32)
            with { Interpreter = false },
        Wait("External flash", "externalFlash", "ExternalFlashRead", $"{ChipRuntime}.ExternalFlashRead", I32,
            ("offset", I32), ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Wait("External flash", "externalFlash", "ExternalFlashWrite", $"{ChipRuntime}.ExternalFlashWrite", I32,
            ("offset", I32), ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Wait("External flash", "externalFlash", "ExternalFlashErase", $"{ChipRuntime}.ExternalFlashErase", I32,
            ("offset", I32), ("length", I32)) with { Interpreter = false },

        // ChipSharp.Hardware.SdBus (ChipSharp.Library's ChipRuntime.SdBus...): the chip's SD host controller, commands and
        // blocks of 512 bytes; every function may wait for the bus; the native code's only
        Wait("SD bus", "sdBus", "SdBusOpen", $"{ChipRuntime}.SdBusOpen", Void, ("clock", I32), ("command", I32),
            ("data0", I32), ("data1", I32), ("data2", I32), ("data3", I32)) with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusClose", $"{ChipRuntime}.SdBusClose", Void) with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusClock", $"{ChipRuntime}.SdBusClock", I32, ("hertz", I32))
            with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusWidth", $"{ChipRuntime}.SdBusWidth", Void, ("lines", I32))
            with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusCommand", $"{ChipRuntime}.SdBusCommand", I32, ("index", I32), ("argument", U32),
            ("response", I32)) with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusResponse", $"{ChipRuntime}.SdBusResponse", U32, ("word", I32))
            with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusRead", $"{ChipRuntime}.SdBusRead", I32, ("index", I32), ("argument", U32),
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Wait("SD bus", "sdBus", "SdBusWrite", $"{ChipRuntime}.SdBusWrite", I32, ("index", I32), ("argument", U32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },

        // ChipSharp.Hardware.CameraBus (ChipSharp.Library's ChipRuntime.CameraBus...): a camera's 8-bit parallel bus, a
        // frame at a time; Open waits for the clock's start, Capture for the camera; the native code's only
        Wait("Camera bus", "camera", "CameraBusOpen", $"{ChipRuntime}.CameraBusOpen", I32, ("xclk", I32), ("pclk", I32),
            ("vsync", I32), ("href", I32), ("data0", I32), ("data1", I32), ("data2", I32), ("data3", I32), ("data4", I32),
            ("data5", I32), ("data6", I32), ("data7", I32), ("frequency", I32)) with { Interpreter = false },
        Wait("Camera bus", "camera", "CameraBusClose", $"{ChipRuntime}.CameraBusClose", Void) with { Interpreter = false },
        Wait("Camera bus", "camera", "CameraBusCapture", $"{ChipRuntime}.CameraBusCapture", I32,
            ("data", HardwareType.WritableBytes), ("count", I32), ("timeout", I32)) with { Interpreter = false },
        Call("Camera bus", "camera", "CameraBusLength", $"{ChipRuntime}.CameraBusLength", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.Ble (ChipSharp.Library's ChipRuntime.Ble...): the chip's Bluetooth LE radio, a beacon or a
        // GATT peripheral; Advertise, Start and Stop wait for the radio, Write while its queue is full; the PC has them (its
        // stand-in, "ble": true in host.json), and the nRF52840's build for its SoftDevice (SoftDeviceBuild.On's copy of
        // the target; every chip's file says "ble": false); the native code's only (see Interpreter)
        Wait("Bluetooth LE", "ble", "BleAdvertise", $"{ChipRuntime}.BleAdvertise", Void, ("name", HardwareType.Bytes),
            ("name_count", I32), ("data", HardwareType.Bytes), ("data_count", I32)) with { Interpreter = false },
        Call("Bluetooth LE", "ble", "BleCharacteristic", $"{ChipRuntime}.BleCharacteristic", I32,
            ("service", HardwareType.Bytes), ("service_count", I32), ("uuid", HardwareType.Bytes), ("uuid_count", I32),
            ("access", I32), ("max_length", I32)) with { Interpreter = false },
        Wait("Bluetooth LE", "ble", "BleStart", $"{ChipRuntime}.BleStart", Void, ("name", HardwareType.Bytes),
            ("name_count", I32)) with { Interpreter = false },
        Wait("Bluetooth LE", "ble", "BleStop", $"{ChipRuntime}.BleStop", Void) with { Interpreter = false },
        Call("Bluetooth LE", "ble", "BleConnected", $"{ChipRuntime}.BleConnected", I32) with { Interpreter = false },
        Wait("Bluetooth LE", "ble", "BleWrite", $"{ChipRuntime}.BleWrite", Void, ("characteristic", I32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Call("Bluetooth LE", "ble", "BleRead", $"{ChipRuntime}.BleRead", I32, ("characteristic", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("Bluetooth LE", "ble", "BleSubscribed", $"{ChipRuntime}.BleSubscribed", I32, ("characteristic", I32))
            with { Interpreter = false },

        // ChipSharp.Hardware.BleSerial (ChipSharp.Library's ChipRuntime.BleSerial...): the Nordic UART Service as a byte
        // stream on the same radio, ConsolePort's shape; Open waits for the radio, Write and Flush for its queue
        Wait("Bluetooth LE serial", "ble", "BleSerialOpen", $"{ChipRuntime}.BleSerialOpen", Void,
            ("name", HardwareType.Bytes), ("name_count", I32)) with { Interpreter = false },
        Wait("Bluetooth LE serial", "ble", "BleSerialWrite", $"{ChipRuntime}.BleSerialWrite", Void,
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Call("Bluetooth LE serial", "ble", "BleSerialRead", $"{ChipRuntime}.BleSerialRead", I32,
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("Bluetooth LE serial", "ble", "BleSerialAvailable", $"{ChipRuntime}.BleSerialAvailable", I32)
            with { Interpreter = false },
        Wait("Bluetooth LE serial", "ble", "BleSerialFlush", $"{ChipRuntime}.BleSerialFlush", Void)
            with { Interpreter = false },
        Call("Bluetooth LE serial", "ble", "BleSerialConnected", $"{ChipRuntime}.BleSerialConnected", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.UsbKeyboard, UsbMouse and UsbGamepad (ChipSharp.Library's ChipRuntime.Usb...): the boards
        // whose console is the chip's own USB port ("usbClasses": true in their files); a change waits until the one
        // before it has gone to the PC; the native code's only (see Interpreter). A build adds their files for a program
        // that uses one alone (UsbClassRuntime)
        Wait("USB HID", "usbClasses", "UsbKeyboardKey", $"{ChipRuntime}.UsbKeyboardKey", Void, ("usage", I32), ("down", I32))
            with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbKeyboardTap", $"{ChipRuntime}.UsbKeyboardTap", Void, ("usage", I32),
            ("shift", I32)) with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbKeyboardRelease", $"{ChipRuntime}.UsbKeyboardRelease", Void)
            with { Interpreter = false },
        Call("USB HID", "usbClasses", "UsbKeyboardLights", $"{ChipRuntime}.UsbKeyboardLights", I32)
            with { Interpreter = false },
        Call("USB HID", "usbClasses", "UsbKeyboardConnected", $"{ChipRuntime}.UsbKeyboardConnected", I32)
            with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbMouseMove", $"{ChipRuntime}.UsbMouseMove", Void, ("x", I32), ("y", I32),
            ("wheel", I32)) with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbMouseButton", $"{ChipRuntime}.UsbMouseButton", Void, ("button", I32),
            ("down", I32)) with { Interpreter = false },
        Call("USB HID", "usbClasses", "UsbMouseConnected", $"{ChipRuntime}.UsbMouseConnected", I32)
            with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbGamepadButton", $"{ChipRuntime}.UsbGamepadButton", Void, ("button", I32),
            ("down", I32)) with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbGamepadStick", $"{ChipRuntime}.UsbGamepadStick", Void, ("stick", I32), ("x", I32),
            ("y", I32)) with { Interpreter = false },
        Wait("USB HID", "usbClasses", "UsbGamepadHat", $"{ChipRuntime}.UsbGamepadHat", Void, ("direction", I32))
            with { Interpreter = false },
        Call("USB HID", "usbClasses", "UsbGamepadConnected", $"{ChipRuntime}.UsbGamepadConnected", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.UsbMidi, on the same boards, its files added the same way: a message sent waits for room
        // among those before it
        Wait("USB MIDI", "usbClasses", "UsbMidiSend", $"{ChipRuntime}.UsbMidiSend", Void, ("message", I32))
            with { Interpreter = false },
        Call("USB MIDI", "usbClasses", "UsbMidiRead", $"{ChipRuntime}.UsbMidiRead", I32) with { Interpreter = false },
        Call("USB MIDI", "usbClasses", "UsbMidiConnected", $"{ChipRuntime}.UsbMidiConnected", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.UsbDisk, on the same boards, its files added the same way: the PC's commands are answered in
        // the USB interrupt, and a block of 512 bytes handed over, which none of these waits for
        Call("USB disk", "usbClasses", "UsbDiskOpen", $"{ChipRuntime}.UsbDiskOpen", Void, ("blocks", I32),
            ("writable", I32)) with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskClose", $"{ChipRuntime}.UsbDiskClose", Void) with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskRequest", $"{ChipRuntime}.UsbDiskRequest", I32) with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskBlock", $"{ChipRuntime}.UsbDiskBlock", I32) with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskTake", $"{ChipRuntime}.UsbDiskTake", I32,
            ("data", HardwareType.WritableBytes)) with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskGive", $"{ChipRuntime}.UsbDiskGive", I32, ("data", HardwareType.Bytes))
            with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskComplete", $"{ChipRuntime}.UsbDiskComplete", Void, ("done", I32))
            with { Interpreter = false },
        Call("USB disk", "usbClasses", "UsbDiskConnected", $"{ChipRuntime}.UsbDiskConnected", I32)
            with { Interpreter = false },
        // ChipSharp.Hardware.Net (ChipSharp.Library's ChipRuntime.Net...): the network's sockets on the target's own IP
        // stack, TCP both ways, UDP and names; every function waits for the stack or reads its state under the stack's
        // lock, so none is reentrant and a handler calls none; the PC has them ("net": true in host.json: chipsharp_net.c
        // over Windows' sockets), and the ESP32-S3's and ESP32's ESP-IDF builds (over lwIP: EspIdfBuild.Net); the native
        // code's only (see Interpreter)
        Wait("Networking", "net", "NetResolve", $"{ChipRuntime}.NetResolve", U32, ("host", HardwareType.Bytes),
            ("host_count", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetConnect", $"{ChipRuntime}.NetConnect", I32, ("address", U32), ("port", I32),
            ("timeout", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetListen", $"{ChipRuntime}.NetListen", I32, ("port", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetAccept", $"{ChipRuntime}.NetAccept", I32, ("listener", I32), ("timeout", I32))
            with { Interpreter = false },
        Wait("Networking", "net", "NetWrite", $"{ChipRuntime}.NetWrite", I32, ("socket", I32), ("data", HardwareType.Bytes),
            ("count", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetRead", $"{ChipRuntime}.NetRead", I32, ("socket", I32),
            ("data", HardwareType.WritableBytes), ("count", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetAvailable", $"{ChipRuntime}.NetAvailable", I32, ("socket", I32))
            with { Interpreter = false },
        Wait("Networking", "net", "NetConnected", $"{ChipRuntime}.NetConnected", I32, ("socket", I32))
            with { Interpreter = false },
        Wait("Networking", "net", "NetRemoteAddress", $"{ChipRuntime}.NetRemoteAddress", U32, ("socket", I32))
            with { Interpreter = false },
        Wait("Networking", "net", "NetRemotePort", $"{ChipRuntime}.NetRemotePort", I32, ("socket", I32))
            with { Interpreter = false },
        Wait("Networking", "net", "NetOpenUdp", $"{ChipRuntime}.NetOpenUdp", I32, ("local_port", I32))
            with { Interpreter = false },
        Wait("Networking", "net", "NetSend", $"{ChipRuntime}.NetSend", I32, ("socket", I32), ("address", U32), ("port", I32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetReceive", $"{ChipRuntime}.NetReceive", I32, ("socket", I32),
            ("data", HardwareType.WritableBytes), ("count", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetClose", $"{ChipRuntime}.NetClose", Void, ("socket", I32)) with { Interpreter = false },
        Wait("Networking", "net", "NetError", $"{ChipRuntime}.NetError", I32) with { Interpreter = false },
        Wait("Networking", "net", "NetSockets", $"{ChipRuntime}.NetSockets", I32) with { Interpreter = false },

        // ChipSharp.Hardware.WifiAccessPoint (ChipSharp.Library's ChipRuntime.AccessPoint...): the Wi-Fi radio as an access
        // point; Start and Stop wait for the radio, the reads read static state; named AccessPoint, not Wifi..., so that
        // the ESP-IDF build's Wifi feature (whose functions are those that start ChipSharp.Runtime.Wifi) does not need
        // it; the PC (host.json says "wifiAccessPoint": true: a stand-in) and the ESP32-S3's and ESP32's ESP-IDF builds (over
        // ESP-IDF's SoftAP: EspIdfBuild.AccessPoint) have them; the native code's only (see Interpreter)
        Wait("Wi-Fi access point", "wifiAccessPoint", "AccessPointStart", $"{ChipRuntime}.AccessPointStart", I32,
            ("name", HardwareType.Bytes), ("name_count", I32), ("password", HardwareType.Bytes), ("password_count", I32),
            ("channel", I32), ("max_stations", I32)) with { Interpreter = false },
        Wait("Wi-Fi access point", "wifiAccessPoint", "AccessPointStop", $"{ChipRuntime}.AccessPointStop", Void)
            with { Interpreter = false },
        Call("Wi-Fi access point", "wifiAccessPoint", "AccessPointStarted", $"{ChipRuntime}.AccessPointStarted", I32)
            with { Interpreter = false },
        Call("Wi-Fi access point", "wifiAccessPoint", "AccessPointAddress", $"{ChipRuntime}.AccessPointAddress", U32)
            with { Interpreter = false },
        Call("Wi-Fi access point", "wifiAccessPoint", "AccessPointStations", $"{ChipRuntime}.AccessPointStations", I32)
            with { Interpreter = false },

        // ChipSharp.Hardware.EspNow (ChipSharp.Library's ChipRuntime.EspNow...): messages between ESP32s by MAC address,
        // a MAC as two numbers (its first two bytes, its last four); Start and Stop wait for the radio, Send for the
        // peer's acknowledgement; Receive, Available and the reads take the glue's queue under a spinlock, which a handler
        // may take; the PC (host.json says "espNow": true: a stand-in) and the ESP32-S3's and ESP32's ESP-IDF builds
        // (EspIdfBuild.EspNow) have them; the native code's only (see Interpreter)
        Wait("ESP-NOW", "espNow", "EspNowStart", $"{ChipRuntime}.EspNowStart", I32, ("channel", I32))
            with { Interpreter = false },
        Wait("ESP-NOW", "espNow", "EspNowStop", $"{ChipRuntime}.EspNowStop", Void) with { Interpreter = false },
        Wait("ESP-NOW", "espNow", "EspNowSend", $"{ChipRuntime}.EspNowSend", I32, ("peer_high", I32), ("peer_low", U32),
            ("data", HardwareType.Bytes), ("count", I32), ("timeout", I32)) with { Interpreter = false },
        Call("ESP-NOW", "espNow", "EspNowReceive", $"{ChipRuntime}.EspNowReceive", I32,
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("ESP-NOW", "espNow", "EspNowSenderHigh", $"{ChipRuntime}.EspNowSenderHigh", I32) with { Interpreter = false },
        Call("ESP-NOW", "espNow", "EspNowSenderLow", $"{ChipRuntime}.EspNowSenderLow", U32) with { Interpreter = false },
        Call("ESP-NOW", "espNow", "EspNowAvailable", $"{ChipRuntime}.EspNowAvailable", I32) with { Interpreter = false },
        Call("ESP-NOW", "espNow", "EspNowAddressHigh", $"{ChipRuntime}.EspNowAddressHigh", I32) with { Interpreter = false },
        Call("ESP-NOW", "espNow", "EspNowAddressLow", $"{ChipRuntime}.EspNowAddressLow", U32) with { Interpreter = false },

        // ChipSharp.Hardware.ThreadNetwork (ChipSharp.Library's ChipRuntime.Thread...): a Thread mesh network over an IEEE
        // 802.15.4 radio, an IPv6 address as four numbers (four bytes each, the first in the highest 8 bits); every member
        // waits for Thread's software or takes its lock, so no handler calls any; the PC has a stand-in (host.json says
        // "thread": true), over the core every radio shares (chipsharp_thread.c); the native code's only (see Interpreter)
        Wait("Thread", "thread", "ThreadCreate", $"{ChipRuntime}.ThreadCreate", I32, ("name", HardwareType.Bytes),
            ("name_count", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadJoin", $"{ChipRuntime}.ThreadJoin", I32, ("role", I32), ("timeout", I32))
            with { Interpreter = false },
        Wait("Thread", "thread", "ThreadJoinWithCode", $"{ChipRuntime}.ThreadJoinWithCode", I32,
            ("code", HardwareType.Bytes), ("code_count", I32), ("role", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadAddWithCode", $"{ChipRuntime}.ThreadAddWithCode", I32,
            ("code", HardwareType.Bytes), ("code_count", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadHasNetwork", $"{ChipRuntime}.ThreadHasNetwork", I32) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadImport", $"{ChipRuntime}.ThreadImport", I32, ("credentials", HardwareType.Bytes),
            ("count", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadExport", $"{ChipRuntime}.ThreadExport", I32,
            ("credentials", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadForget", $"{ChipRuntime}.ThreadForget", Void) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadLeave", $"{ChipRuntime}.ThreadLeave", Void) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadState", $"{ChipRuntime}.ThreadState", I32) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadAddress", $"{ChipRuntime}.ThreadAddress", U32, ("part", I32))
            with { Interpreter = false },
        Wait("Thread", "thread", "ThreadOpen", $"{ChipRuntime}.ThreadOpen", I32, ("port", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadClose", $"{ChipRuntime}.ThreadClose", Void) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadSend", $"{ChipRuntime}.ThreadSend", I32, ("to0", U32), ("to1", U32), ("to2", U32),
            ("to3", U32), ("port", I32), ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadReceive", $"{ChipRuntime}.ThreadReceive", I32,
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadSender", $"{ChipRuntime}.ThreadSender", U32, ("part", I32))
            with { Interpreter = false },
        Wait("Thread", "thread", "ThreadSenderPort", $"{ChipRuntime}.ThreadSenderPort", I32) with { Interpreter = false },
        Wait("Thread", "thread", "ThreadError", $"{ChipRuntime}.ThreadError", I32) with { Interpreter = false },

        // ChipSharp.Hardware.Zigbee (ChipSharp.Library's ChipRuntime.Zigbee...): the board as devices of a Zigbee network over
        // an IEEE 802.15.4 radio; every member waits for Zigbee's software or takes its lock, so no handler calls any; the PC
        // has a stand-in (host.json says "zigbee": true), over the core every radio shares (chipsharp_zigbee.c); the native
        // code's only (see Interpreter)
        Wait("Zigbee", "zigbee", "ZigbeeAddDevice", $"{ChipRuntime}.ZigbeeAddDevice", I32, ("kind", I32))
            with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeHasNetwork", $"{ChipRuntime}.ZigbeeHasNetwork", I32) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeJoin", $"{ChipRuntime}.ZigbeeJoin", I32, ("role", I32), ("timeout", I32))
            with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeJoinWithCode", $"{ChipRuntime}.ZigbeeJoinWithCode", I32,
            ("code", HardwareType.Bytes), ("code_count", I32), ("role", I32), ("timeout", I32)) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeCreateCode", $"{ChipRuntime}.ZigbeeCreateCode", I32,
            ("code", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeAddress", $"{ChipRuntime}.ZigbeeAddress", U32, ("part", I32))
            with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeForget", $"{ChipRuntime}.ZigbeeForget", Void) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeLeave", $"{ChipRuntime}.ZigbeeLeave", Void) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeState", $"{ChipRuntime}.ZigbeeState", I32) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeReport", $"{ChipRuntime}.ZigbeeReport", I32, ("device", I32), ("attribute", I32),
            ("value", I32)) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeReadChange", $"{ChipRuntime}.ZigbeeReadChange", I32) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeChangeValue", $"{ChipRuntime}.ZigbeeChangeValue", I32) with { Interpreter = false },
        Wait("Zigbee", "zigbee", "ZigbeeError", $"{ChipRuntime}.ZigbeeError", I32) with { Interpreter = false },

        // ChipSharp.Hardware.Can (ChipSharp.Library's ChipRuntime.Can...): the chip's own CAN controllers (the ESP32s'
        // TWAI, the STM32F103's bxCAN, the STM32H743's FDCAN in classic mode); a chip whose runtime has them ("can": the
        // number of buses) compiles them for a program that calls them (CanRuntime); Send polls the controller's transmit
        // buffers with a time limit, so a handler may call every one; the native code's only (see Interpreter)
        Call("CAN", "can", "CanOpen", $"{ChipRuntime}.CanOpen", Void, ("bus", I32), ("tx", I32), ("rx", I32),
            ("bitrate", I32), ("mode", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanSend", $"{ChipRuntime}.CanSend", I32, ("bus", I32), ("id", I32), ("flags", I32),
            ("data", HardwareType.Bytes), ("count", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanReceive", $"{ChipRuntime}.CanReceive", I64, ("bus", I32),
            ("data", HardwareType.WritableBytes), ("count", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanAvailable", $"{ChipRuntime}.CanAvailable", I32, ("bus", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanFilter", $"{ChipRuntime}.CanFilter", Void, ("bus", I32), ("filter", I32), ("id", I32),
            ("mask", I32), ("extended", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanAcceptAll", $"{ChipRuntime}.CanAcceptAll", Void, ("bus", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanState", $"{ChipRuntime}.CanState", I32, ("bus", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanTransmitErrors", $"{ChipRuntime}.CanTransmitErrors", I32, ("bus", I32))
            with { Interpreter = false },
        Call("CAN", "can", "CanReceiveErrors", $"{ChipRuntime}.CanReceiveErrors", I32, ("bus", I32))
            with { Interpreter = false },
        Call("CAN", "can", "CanLost", $"{ChipRuntime}.CanLost", I32, ("bus", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanRecover", $"{ChipRuntime}.CanRecover", Void, ("bus", I32)) with { Interpreter = false },
        Call("CAN", "can", "CanClose", $"{ChipRuntime}.CanClose", Void, ("bus", I32)) with { Interpreter = false },

        // the failure output and the stops, which the architecture's failures and start-up call
        new("chipsharp_failure_write", Void, [new("text", HardwareType.Text), new("count", HardwareType.Count)],
            "Failure output and the stops", null, null, HardwareFunctionKind.Hook, false, false),
        Hook("Failure output and the stops", null, "chipsharp_before_halt", Void),
        Hook("Failure output and the stops", null, "chipsharp_halt", Void, noReturn: true),
        Hook("Failure output and the stops", null, "chipsharp_halt_failure", Void, noReturn: true),
        new("chipsharp_hardware_failure", Void,
            [new("text", HardwareType.Message), new("n0", I32), new("n1", I32), new("n2", I32), new("n3", I32)],
            "Failure output and the stops", null, null, HardwareFunctionKind.Hook, false, true),
    ];

    /// <summary>The function with the C symbol <paramref name="name"/>; null when the contract has none.</summary>
    public static HardwareFunction? Find(string name) => Functions.FirstOrDefault(f => f.Name == name);

    /// <summary>
    /// The function a call to the C# method <paramref name="csharp"/> becomes, e.g. for
    /// <c>ChipSharp.Hardware.Pin.Write(int, bool)</c>; null when the contract has none.
    /// </summary>
    public static HardwareFunction? ForCSharp(string csharp) => Functions.FirstOrDefault(f => f.CSharp == csharp);

    /// <summary>
    /// The functions <paramref name="target"/>'s runtime must define (not those the program does): those whose guard it
    /// has (<see cref="Has"/>), without the ones of a double on a target whose C has none.
    /// </summary>
    public static IReadOnlyList<HardwareFunction> For(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var double64 = !target.Capabilities.TryGetValue("double64", out var value)
            || !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
        return
        [
            .. Functions.Where(f => f.Kind != HardwareFunctionKind.Program && Has(target, f.Guard)
                && (double64 || !f.NeedsDouble64)),
        ];
    }

    /// <summary>
    /// True when <paramref name="target"/> has what <paramref name="guard"/> names: always for null; for
    /// <c>interrupts.&lt;event&gt;</c>, when its interrupts table has the event; for a capability, when it is true or a
    /// number above 0.
    /// </summary>
    public static bool Has(TargetDescription target, string? guard)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (guard is null)
        {
            return true;
        }

        if (guard.StartsWith("interrupts.", StringComparison.Ordinal))
        {
            return target.Settings["interrupts"] is JsonObject events && events.ContainsKey(guard["interrupts.".Length..]);
        }

        return target.Capabilities.TryGetValue(guard, out var value)
            && (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
                || (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0));
    }

    /// <summary>The TIR type a value of <paramref name="type"/> is passed as.</summary>
    public static TirType TirTypeOf(HardwareType type) => type switch
    {
        HardwareType.Void => TirType.Void,
        HardwareType.Int32 or HardwareType.UInt32 => TirType.I32,
        HardwareType.Int64 => TirType.I64,
        HardwareType.Float64 => TirType.F64,
        HardwareType.Bytes or HardwareType.WritableBytes or HardwareType.Text or HardwareType.Message => TirType.Ptr,
        HardwareType.Count => throw new ArgumentException(
            "A count is the runtime's own (C's unsigned int, as wide as the chip's int): no program passes one.", nameof(type)),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>A function the program calls, which a handler may call too.</summary>
    private static HardwareFunction Call(string section, string? guard, string name, string csharp, HardwareType returns,
        params (string Name, HardwareType Type)[] parameters) =>
        new(RuntimePrefix + name, returns, [.. parameters.Select(p => new HardwareParameter(p.Name, p.Type))], section, guard,
            csharp, HardwareFunctionKind.Runtime, true, false);

    /// <summary>A function the program calls that waits, which a handler never calls.</summary>
    private static HardwareFunction Wait(string section, string? guard, string name, string csharp, HardwareType returns,
        params (string Name, HardwareType Type)[] parameters) =>
        Call(section, guard, name, csharp, returns, parameters) with { Reentrant = false };

    /// <summary>A hook of the runtime that takes nothing.</summary>
    private static HardwareFunction Hook(string section, string? guard, string name, HardwareType returns,
        bool noReturn = false) =>
        new(name, returns, [], section, guard, null, HardwareFunctionKind.Hook, false, noReturn);
}
