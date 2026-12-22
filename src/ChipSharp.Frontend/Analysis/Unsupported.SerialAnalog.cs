using ChipSharp.Abstractions;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of serial ports, analog inputs and PWM outputs, or a pin or port it does not have for
/// one (see <see cref="SerialAnalogRules"/>). Like the target's other rules, the heading says what the program needs
/// and that the target does not have it, and the hint holds for good.
/// </summary>
internal sealed partial record Unsupported
{
    private const string ForAChip = "Serial ports, analog inputs and PWM outputs are a chip's: build the program for " +
        "one that has them, e.g. with -t pico.";

    /// <summary>
    /// A class of ChipSharp.Hardware the target has nothing for: "ChipSharp.Hardware.Adc needs analog inputs (an ADC),
    /// and the target 'host' has none".
    /// </summary>
    public static Unsupported NoHardware(string type, string needs, string target) =>
        Rule($"{type} needs {needs}, and the target '{target}' has none", ForAChip);

    /// <summary>
    /// ChipSharp.Hardware.Adc on a chip that has an ADC ChipSharp cannot drive, the target's "adcRefused" saying why (the
    /// ESP8266's, read only through Espressif's closed PHY library): "... the target 'd1-mini' has none ChipSharp can
    /// read: why".
    /// </summary>
    public static Unsupported AdcRefused(string type, string target, string why) =>
        Rule($"{type} needs analog inputs (an ADC), and the target '{target}' has none ChipSharp can read: {why}",
            "Read the voltage with an ADC on the I2C or SPI bus instead (an ADS1115, an MCP3008), or build the program " +
            "for a chip whose ADC ChipSharp reads, e.g. with -t pico.");

    /// <summary>Console.Read or Console.ReadLine on a target whose console does not read.</summary>
    public static Unsupported NoConsoleInput(string target) => Rule(
        $"Console.Read and Console.ReadLine need a console that reads, and the target '{target}' has none",
        "On a chip the console reads a serial port (on the Pico, UART0's RX: GPIO 1, at 115200 baud): build the " +
        "program for one, e.g. with -t pico.");

    /// <summary>Console.KeyAvailable on a target whose console does not read.</summary>
    public static Unsupported NoConsoleKeys(string target) => Rule(
        $"Console.KeyAvailable needs a console that reads, and the target '{target}' has none",
        "On a chip the console reads a serial port (on the Pico, UART0's RX: GPIO 1, at 115200 baud): build the " +
        "program for one, e.g. with -t pico.");

    /// <summary>Console.ReadLine, which returns a new string, on a target without a heap.</summary>
    public static Unsupported ReadLineWithoutHeap(string target) => Rule(
        $"Console.ReadLine makes a string, which needs a heap, and the target '{target}' has no heap",
        "Read the line char by char with Console.Read, into a span of a constant size (stackalloc char[64]).");

    /// <summary>Pwm.Duty, which takes a double, on a target whose C has no 64-bit double (SDCC's: the PFS154's).</summary>
    public static Unsupported DutyWithoutDouble(string target) => Rule(
        $"Pwm.Duty takes a double, and the target '{target}' has no 64-bit double (\"double64\": false)",
        "Give the time high instead: Pwm.PulseMicroseconds(pin, microseconds), from the start of each period.");

    /// <summary>Adc.Temperature on a chip without a temperature sensor ("adcTemperature": false: the CH32V003).</summary>
    public static Unsupported NoTemperatureSensor(string target) => Rule(
        $"Adc.Temperature needs the chip's temperature sensor, and the target '{target}' has none " +
        "(\"adcTemperature\": false)",
        "Wire a sensor to the chip instead: an analog one (an NTC, a TMP36) to an analog input, or one on the I2C bus " +
        "(a BMP280).");

    /// <summary>The program's own use of double on a target whose C has no 64-bit double (SDCC's chips).</summary>
    public static Unsupported DoubleWithoutDouble64(string target) => Rule(
        $"double (C#'s 64-bit floating point) is not available, and the target '{target}' compiles C whose double " +
        "has 32 bits (\"double64\": false)",
        "Use float and MathF instead; a program with double would compute with less precision than .NET does.");

    /// <summary>Pin.Input(pin, Pull.Down) on a target whose chip has no pull-down resistors ("pullDown": false).</summary>
    public static Unsupported NoPullDown(string target) => Rule(
        $"Pin.Input(pin, Pull.Down) needs a pull-down, and the target '{target}' has none (\"pullDown\": false)",
        "Use Pull.Up with a button to ground (every chip has a pull-up), or wire a resistor from the pin to ground.");

    /// <summary>Pin.Output, Input, Write, Toggle, Read, Low or Release on a PC (host, host-c, host-vm), which has no pins.</summary>
    public static Unsupported NoPins(string target) => Rule(
        $"ChipSharp.Hardware.Pin needs a chip's pins, and the target '{target}' has none",
        "Pins are a chip's, not a PC's: build the program for a chip, e.g. with -t pico.");

    /// <summary>Registers.Read or Registers.Write on a PC (host, host-c, host-vm), which has no chip's registers.</summary>
    public static Unsupported NoRegisters(string target) => Rule(
        $"ChipSharp.Hardware.Registers needs a chip's registers, and the target '{target}' has none",
        "Registers are a chip's, not a PC's: build the program for a chip, e.g. with -t pico.");

    /// <summary>Pin.PulseIn on a target whose runtime does not time pulses (no "pulseIn": true: the PFS154, the PC).</summary>
    public static Unsupported NoPulseIn(string target) => Rule(
        $"Pin.PulseIn needs the runtime's timing of a pulse, and the target '{target}' has none (no \"pulseIn\": true " +
        "in its file)",
        "Time the pulse in C#: loop on Pin.Read until each edge, take Stopwatch.GetTimestamp() there, and give up after a " +
        "while; or build the program for a chip that has it, e.g. with -t uno.");

    /// <summary>
    /// Uart.Close or Uart.DetectBaud (<paramref name="method"/>) on a target with serial ports whose runtime does not have
    /// them yet (no "uartControl": true).
    /// </summary>
    public static Unsupported NoUartControl(string target, string method) => Rule(
        $"Uart.{method} is not in the runtime of the target '{target}' yet (no \"uartControl\": true in its file)",
        "The Raspberry Pi Pico's and the RP2350's runtimes have Uart.Close and Uart.DetectBaud, and the ESP32's; on this " +
        "one, time a 'U''s bit on the RX pin with Pin.PulseIn and open the port at that speed, and let the pins go with " +
        "Pin.Input.");

    /// <summary>
    /// Uart's line control (<paramref name="what"/>: "Open with a frame format", "WaitSent", "SendBreak", ...) on a target
    /// with serial ports whose runtime does not have it yet (no "uartLine": true).
    /// </summary>
    public static Unsupported NoUartLine(string target, string what) => Rule(
        $"Uart.{what} is not in the runtime of the target '{target}' yet (no \"uartLine\": true in its file)",
        "A target whose runtime has Uart's frame formats, breaks, WaitSent, Sending and the driver-enable pin says " +
        "\"uartLine\": true (docs/hardware/uart.md lists the chips); on this one, open the port at 8N1.");

    /// <summary>
    /// Uart.DriverEnable on a target whose UART has nothing to tell the runtime when the last stop bit has gone
    /// ("uartDriverEnable": false: the ESP8266's).
    /// </summary>
    public static Unsupported NoUartDriverEnable(string target) => Rule(
        $"Uart.DriverEnable needs a transmit-complete interrupt, and the target '{target}' has none " +
        "(\"uartDriverEnable\": false)",
        "Switch the driver-enable pin in C#: Pin.Write(pin, true) before Uart.Write, then Uart.WaitSent(port) and " +
        "Pin.Write(pin, false).");

    /// <summary>A constant number of data bits (Uart.Open's dataBits) that is not 7 or 8.</summary>
    public static Unsupported UartDataBits(int bits) => Rule(
        $"{bits} data bits (Uart.Open's dataBits) is not a size ChipSharp's serial ports send",
        "They send 7 or 8 data bits a character. 9 is left out: the RP2040's, the RP2350's, the ESP32s' and the " +
        "nRF52840's UARTs have no 9-bit frames.");

    /// <summary>A constant parity or stop bits (Uart.Open's) that is not one of its enum's values.</summary>
    public static Unsupported UartFrameValue(string parameter, int value, string values) => Rule(
        $"{value} is not a value of Uart.Open's {parameter}",
        $"It is one of {values}.");

    /// <summary>
    /// A frame format, given as constants, that the target's UART does not send ("uart.formats"): "a frame format of 7
    /// data bits, no parity and 1 stop bit (7N1) is not one the target 'bluepill' sends".
    /// </summary>
    public static Unsupported UartFormat(string target, string format, IReadOnlyList<string> formats) => Rule(
        $"a frame format of {format} (Uart.Open's parity, dataBits and stopBits) is not one the target '{target}' sends",
        $"It sends {(formats.Count == 1 ? formats[0] : $"{string.Join(", ", formats.Take(formats.Count - 1))} and {formats[^1]}")} " +
        "(data bits, parity N, E or O, stop bits).");

    /// <summary>A constant PWM frequency (Pwm.Output) outside what the target's timers make ("pwm.frequency").</summary>
    public static Unsupported PwmFrequency(string target, int hertz, int lowest, int highest) => Rule(
        $"a PWM frequency of {hertz} Hz (Pwm.Output's frequency) is not one the target '{target}' makes",
        $"It makes {lowest} to {highest} Hz.");

    /// <summary>
    /// Two pins the program watches that one line of the chip's pin event watches one at a time ("pinEvent.lines": the
    /// CH32V003's EXTI line 3, PC3 or PD3): "pin 27 (PD3) cannot be watched while pin 19 (PC3) is, on the target
    /// 'ch32v003-evt'".
    /// </summary>
    public static Unsupported SharedPinEventLine(TargetDescription target, int pin, int watched, string line) => Rule(
        $"{PinNames.Of(target, pin)} cannot be watched while {PinNames.Of(target, watched)} is, on the target " +
        $"'{target.Name}'",
        $"Both are on {line}, which watches one pin at a time: watch pins of different lines, or Pin.Unwatch " +
        $"{PinNames.Of(target, watched)} before watching {PinNames.Of(target, pin)}.");

    /// <summary>
    /// Two PWM outputs of one timer ("pwm.timers": the CH32V003's TIM1 and TIM2) at different frequencies: "pin 28
    /// (PD4) cannot run at 50 Hz while pin 16 (PC0) runs at 1000 Hz, on the target 'ch32v003-evt'".
    /// </summary>
    public static Unsupported SharedPwmTimer(TargetDescription target, int pin, int hertz, int running, int runningHertz,
        string timer) => Rule(
        $"{PinNames.Of(target, pin)} cannot run at {hertz} Hz (Pwm.Output's frequency) while " +
        $"{PinNames.Of(target, running)} runs at {runningHertz} Hz, on the target '{target.Name}'",
        $"Both are {timer}'s, whose outputs have one frequency: give both the same, use a pin of another timer, or " +
        $"Pwm.Stop {PinNames.Of(target, running)} first.");

    /// <summary>A constant speed (Uart.Open's baud) outside what the target's serial ports make ("uart.baud").</summary>
    public static Unsupported BaudRate(string target, int baud, int lowest, int highest) => Rule(
        $"a speed of {baud} baud (Uart.Open's baud) is not one the target '{target}' makes",
        $"It makes {lowest} to {highest} baud.");

    /// <summary>A UART the target does not have, given as a constant: "the target 'pico' has no UART2".</summary>
    public static Unsupported NoSuchPort(int port, int ports, string target) => Rule(
        $"the target '{target}' has no UART{port}",
        $"Its serial ports are {ProblemGroup.List([.. Enumerable.Range(0, ports).Select(n => $"UART{n}")])}.");

    /// <summary>
    /// A pin, given as a constant, that cannot be <paramref name="role"/> on the target: "GPIO 6 cannot be UART1's TX
    /// on the target 'pico'" ("pin 4 (D4) cannot be UART0's TX on the target 'uno'": see <see cref="PinNames"/>), with
    /// what the pin is on the board, where its file says ("GPIO 26 is the camera's SIOD.", its "pinUses"), and the pins
    /// that can.
    /// </summary>
    public static Unsupported WrongPin(TargetDescription target, int pin, string role, IReadOnlyList<int> pins) => Rule(
        $"{PinNames.Of(target, pin)} cannot be {role} on the target '{target.Name}'",
        PinNames.Why(target, pin) + (pins.Count == 0
            ? $"No pin of the target can be {role}."
            : $"{char.ToUpperInvariant(role[0])}{role[1..]} can be {PinNames.List(target, pins, "or")}."));

    /// <summary>
    /// A pin, given as a constant, that the target's chip does not have (<see cref="ChipPins"/>, from its "ports"): "the
    /// target 'pms150c-bare' has no pin 8", with the pins it has: "Its chip has pins 0 (PA0) and 3 to 7 (PA3 to PA7)."
    /// </summary>
    public static Unsupported NoSuchPin(TargetDescription target, int pin, IReadOnlyList<int> pins) => Rule(
        $"the target '{target.Name}' has no {PinNames.Number(target, pin)}",
        $"Its chip has {PinNames.List(target, pins, "and")}.");
}
