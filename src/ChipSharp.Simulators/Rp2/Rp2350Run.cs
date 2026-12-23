// Ported to C# from tools/rp2350-sim/run.mjs (ChipSharp's own), W6e P4 and P5: its options, usage text and messages (the
// modules' parsers it imports from tools/rp2040-sim are Rp2Options', which Rp2040Run takes too), the UF2 loading and its
// checks, the boot through Raspberry Pi's A2 boot ROM (which Rp2350BootRom finds: not run.mjs's, as rp2350js embeds
// it), the register answers (installAnswers: AnsweredBlock), the PPB's moved registers (fixSystemRegisters), WFI's wake
// for an interrupt PRIMASK holds back (wakeForMaskedInterrupt), PIO stepped by the cycle (pioBusy, stepPiosByTheCycle,
// through the chip's ReplacedStepThings), the pins' lines (a PWM output's edges measured: pwmEdge) and UART0's and
// UART1's, --input, --send, --adc (the chip's ADC and its temperature sensor, an ADS1115's inputs), --uart0,
// --flash-file, --ms, --psram and --no-psram (psram.mjs's QmiPsram: Rp2350Psram.cs), the devices on the buses (--i2c,
// --spi: attachBuses, Rp2Buses), on pins (--pin, --lcd, --wave, --loop: the shared Ws2812Pin, LcdOnPins and PinWaves),
// --padauk (the shared PadaukSocket, its supplies from PWM outputs, its measurements on the ADC or an ADS1115), the USB
// host and its --usb-* options (usb-host.mjs and usb-classes.mjs: UsbHost), --uart-timing and --break (uart-line.mjs's
// attachUartLine: Rp2UartLine), all through Rp2Chip and Rp2350Model; the boot ROM's reboot watched once the USB host is
// attached, the main loop, its stop reasons and exit codes. The same lines, to the same streams, as run.mjs prints them.
//
// Numbers are written as JavaScript writes them (Devices/JsText.cs), a line ends with "\n" as Node's console.log ends it.

using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;
using static ChipSharp.Simulators.Rp2.Rp2Options;
using static ChipSharp.Simulators.Rp2.Rp2Text;
using CortexM33Core = ChipSharp.Simulators.CortexM.CortexM33Core;
using GPIOPin = ChipSharp.Simulators.Rp2350.GPIOPin;
using GPIOPinState = ChipSharp.Simulators.Rp2350.GPIOPinState;
using IPeripheral = ChipSharp.Simulators.Rp2350.IPeripheral;
using RP2350 = ChipSharp.Simulators.Rp2350.RP2350;
using RP2350Options = ChipSharp.Simulators.Rp2350.RP2350Options;
using WaitType = ChipSharp.Simulators.Rp2350.WaitType;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// rp2350-sim's run.mjs in C#: runs a .uf2 image for the RP2350's Arm cores (the Waveshare RP2350-Zero) on the ported
/// rp2350js, booted by Raspberry Pi's A2 boot ROM as the chip boots, and prints what the program does: every change of a
/// GPIO pin and every line written to UART0 and UART1, each with the simulated time it happened at (see
/// tools/rp2350-sim/run.mjs for the options and the lines). Exit code: 0 when the program ran, 1 when the image is not
/// valid or does not boot, 2 for wrong arguments (and when the boot ROM's file is missing or wrong), 3 when the program
/// went wrong.
/// </summary>
public static partial class Rp2350Run
{
    private const uint UF2_MAGIC_START0 = 0x0a324655;
    private const uint UF2_MAGIC_START1 = 0x9e5d5157;
    private const uint UF2_MAGIC_END = 0x0ab16f30;
    private const uint UF2_FLAG_FAMILY_ID = 0x00002000;
    private const uint RP2350_ARM_S_FAMILY_ID = 0xe48bff59;
    private const uint FLASH_START = 0x10000000;
    private const uint FLASH_END = 0x14000000; // the XIP window's cached alias, as rp2350js maps it
    private const int PIN_COUNT = 30; // the RP2350A's GPIO 0-29
    private const double ADC_REFERENCE = 3.3; // the board's 3.3 V
    private const int ADC_TEMPERATURE = 4; // the RP2350A's temperature sensor: the ADC's input 4 (0.706 V at 27 C, 1.721 mV less a degree)

    // run.mjs's usage, with the parts its modules give (devices/catalog.mjs's busUsage is the shared DeviceCatalog.BusUsage,
    // usb-host.mjs's USB_USAGE UsbHost's, the others Rp2Options')
    private static readonly string USAGE = "Usage: node run.mjs <image.uf2> [--ms <simulated milliseconds>] [--uart0 <output file>] " +
        "[--input <pin>=<high|low>[@<milliseconds>ms]]... " + DeviceCatalog.BusUsage([0, 1]) + " " + PIN_USAGE + " " + LCD_USAGE + " " +
        WAVE_USAGE + " " + PADAUK_USAGE + " " +
        "[--send <uart>=<text>[@<milliseconds>ms]]... [--adc <pin|temp|<address>:A<n>>=<volts>V|<celsius>C|<reading>[@<milliseconds>ms]]... " +
        UsbHost.USB_USAGE + " [--flash-file <file>] " + QmiPsram.PSRAM_USAGE + " " + UART_LINE_USAGE;

    /// <summary>
    /// Runs run.mjs's command line (without the script's name): the image and the options, printing to stdout and stderr
    /// what run.mjs prints to standard output and error; returns its exit code. The boot ROM's file is found through the
    /// process's environment (<see cref="Rp2350BootRom"/>).
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr) =>
        Run(args, stdout, stderr, Environment.GetEnvironmentVariable);

    /// <summary>
    /// <see cref="Run(IReadOnlyList{string}, TextWriter, TextWriter)"/>, with the environment's variables read through
    /// <paramref name="environment"/> (<see cref="Rp2350BootRom.Variable"/>, the tools folder's).
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentNullException.ThrowIfNull(environment);
        try
        {
            return new Session(stdout, stderr, environment).Execute(args);
        }
        catch (ExitException exit)
        {
            return exit.Code;
        }
    }

    /// <summary>run.mjs's process.exit: the run ends there with this code.</summary>
    private sealed class ExitException(int code) : Exception
    {
        public int Code { get; } = code;
    }

    // ---- options -------------------------------------------------------------------------------------------------------

    private sealed record InputOption(int Pin, bool High, double? At);

    private sealed record SendOption(int Port, IReadOnlyList<byte> Bytes, double? At);

    private sealed record AdcOption(int Input, string What, double Reading, double? At);

    private sealed class Options
    {
        public string? Image { get; set; }

        public double Ms { get; set; } = 1000;

        public string? Uart0 { get; set; }

        public string? FlashFile { get; set; }

        public List<InputOption> Inputs { get; } = [];

        public List<object> Buses { get; } = [];

        public List<SendOption> Sends { get; } = [];

        public List<AdcOption> Adc { get; } = [];

        public List<PinOption> Pins { get; } = [];

        public List<WaveOption> Waves { get; } = [];

        public List<LoopOption> Loops { get; } = [];

        public UsbOptions Usb { get; } = new(); // usb-host.mjs's usbOptions()

        public bool? Psram { get; set; }

        public PadaukOption? Padauk { get; set; }

        public UartLineOptions UartLine { get; } = new(); // uart-line.mjs's uartLineOptions()

        public LcdOption? Lcd { get; set; }
    }

    /// <summary>One run: run.mjs's module state (its options, the chip).</summary>
    private sealed partial class Session(TextWriter stdout, TextWriter stderr, Func<string, string?> environment)
    {
        private RP2350 _mcu = null!;

        // the bytes of flash the image's blocks filled (Rp2Chip's ImageBytes)
        private int _imageBytes;

        // console.log: a line to standard output
        private void Log(string line)
        {
            stdout.Write(line);
            stdout.Write('\n');
        }

        // console.error: a line to standard error
        private void Error(string line)
        {
            stderr.Write(line);
            stderr.Write('\n');
        }

        private ExitException Usage(string message)
        {
            Error($"run.mjs: {message}");
            Error(USAGE);
            return new ExitException(2);
        }

        private ExitException Fail(string message)
        {
            Error($"run.mjs: {message}");
            return new ExitException(1);
        }

        // ---- the options --------------------------------------------------------------------------------------------

        // (a module's parser shared with rp2040-sim's run.mjs, Rp2Options, says what is wrong with a UsageException)
        private Options ParseArguments(IReadOnlyList<string> args)
        {
            try
            {
                return ParseOptions(args);
            }
            catch (UsageException e)
            {
                throw Usage(e.Message);
            }
        }

        private Options ParseOptions(IReadOnlyList<string> args)
        {
            var options = new Options();
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                string Value()
                {
                    i++;
                    return i < args.Count ? args[i] : throw Usage($"{arg} needs a value.");
                }

                if (arg == "--ms")
                {
                    var text = Value();
                    options.Ms = JsNumber(text);
                    if (!double.IsFinite(options.Ms) || options.Ms <= 0)
                    {
                        throw Usage($"--ms must be a positive number of milliseconds, not '{text}'.");
                    }
                }
                else if (arg == "--uart0")
                {
                    options.Uart0 = Value();
                }
                else if (UART_LINE_OPTIONS.Contains(arg))
                {
                    // the UARTs' frame formats, breaks and sending times, as rp2040-sim's (tools/rp2040-sim/uart-line.mjs)
                    var error = ParseUartLineOption(arg, arg == "--uart-timing" ? null : Value(), options.UartLine);
                    if (error is not null)
                    {
                        throw Usage(error);
                    }
                }
                else if (arg == "--flash-file")
                {
                    // the flash kept in a file, as rp2040-sim's: read before the image is loaded over it, written after the run
                    options.FlashFile = Value();
                }
                else if (arg is "--psram" or "--no-psram")
                {
                    // the PSRAM on chip select 1, checked (psram.mjs), or nothing there
                    options.Psram = arg == "--psram";
                }
                else if (arg == "--input")
                {
                    var text = Value();
                    var match = InputPattern().Match(text);
                    if (!match.Success || JsNumber(match.Groups[1].Value) >= PIN_COUNT)
                    {
                        throw Usage($"--input takes a pin from 0 to 29, a level and maybe a time, e.g. 3=high or 3=high@100ms, not '{text}'.");
                    }

                    options.Inputs.Add(new InputOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Value == "high", TimeOf(match.Groups[3])));
                }
                else if (arg == "--send")
                {
                    var text = Value();
                    var match = SendPattern().Match(text);
                    if (!match.Success)
                    {
                        throw Usage($"--send takes a UART (0 or 1), text and maybe a time, e.g. \"0=led on\\r\", not '{text}'.");
                    }

                    options.Sends.Add(new SendOption((int)JsNumber(match.Groups[1].Value), Unescape(match.Groups[2].Value), TimeOf(match.Groups[3])));
                }
                else if (arg == "--adc" && ParseDeviceAnalog(i + 1 < args.Count ? args[i + 1] : null) is not null)
                {
                    // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device with the bus options
                    options.Buses.Add(ParseDeviceAnalog(Value())!);
                }
                else if (arg == "--padauk")
                {
                    // a Padauk chip in a programmer's socket (tools/rp2040-sim/devices/padauk-socket.mjs)
                    var socket = ParsePadaukOption(Value(), text => DigitsPattern().IsMatch(text) && JsNumber(text) < PIN_COUNT ? (int)JsNumber(text) : null,
                        text => AnalogPinPattern().IsMatch(text) ? (int)JsNumber(text) - 26 : null);
                    options.Padauk = socket;
                }
                else if (arg == "--adc")
                {
                    var text = Value();
                    var match = AdcPattern().Match(text);
                    if (!match.Success || (match.Groups[1].Value == "temp") != (match.Groups[3].Success && match.Groups[3].Value == "C"))
                    {
                        throw Usage("--adc takes an analog pin (26 to 29) and volts or a reading (0 to 4095), or temp and degrees Celsius, " +
                            $"and maybe a time, e.g. 26=1.65V or temp=30C, not '{text}'.");
                    }

                    var number = JsNumber(match.Groups[2].Value);
                    double? volts = match.Groups[1].Value == "temp" ? 0.706 - (number - 27) * 0.001721
                        : match.Groups[3].Success && match.Groups[3].Value == "V" ? number : null;
                    var reading = volts is null ? number : JsText.Round((volts.Value / ADC_REFERENCE) * 4096);
                    if (!IsInteger(reading) || reading < 0 || reading > 4096)
                    {
                        throw Usage($"--adc: '{text}' is outside what the ADC reads: 0 to 3.3 V, 0 to 4095.");
                    }

                    var shown = volts ?? (reading * ADC_REFERENCE) / 4096;
                    options.Adc.Add(new AdcOption(
                        match.Groups[1].Value == "temp" ? ADC_TEMPERATURE : (int)JsNumber(match.Groups[1].Value) - 26,
                        match.Groups[1].Value == "temp" ? $"temperature {JsText.Number(number)} C" : $"GPIO{match.Groups[1].Value} {JsText.Fixed(shown, 3)} V",
                        Math.Min(reading, 4095),
                        TimeOf(match.Groups[4])));
                }
                else if (arg is "--i2c" or "--spi")
                {
                    // (devices/catalog.mjs's parseI2cOption and parseSpiOption, as rp2040-sim's buses.mjs calls them, but with
                    // GPIO9 for the example's chip select)
                    options.Buses.Add(ParseBusOption(arg, Value(), "9"));
                }
                else if (arg == "--pin")
                {
                    options.Pins.Add(ParsePinOption(Value(), PIN_COUNT));
                }
                else if (arg == "--lcd")
                {
                    // a character LCD on pins of its own (lcd-pins.mjs)
                    options.Lcd = ParseLcdOption(Value(), text => DigitsPattern().IsMatch(text) && JsNumber(text) < PIN_COUNT ? (int)JsNumber(text) : null);
                }
                else if (arg is "--wave" or "--loop")
                {
                    // a signal driven on pins (tools/rp2040-sim/devices/pin-waves.mjs)
                    if (arg == "--wave")
                    {
                        options.Waves.Add(ParseWaveOption(Value(), PIN_COUNT));
                    }
                    else
                    {
                        options.Loops.Add(ParseLoopOption(Value(), PIN_COUNT));
                    }
                }
                else if (UsbHost.USB_OPTIONS.Contains(arg))
                {
                    string? value = null;
                    if (arg != "--no-usb-host")
                    {
                        i++;
                        value = i < args.Count ? args[i] : null;
                    }

                    var error = UsbHost.ParseUsbOption(arg, value, options.Usb, Unescape, Escaped);
                    if (error is not null)
                    {
                        throw Usage(error);
                    }
                }
                else if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    throw Usage($"unknown option '{arg}'.");
                }
                else if (options.Image is null)
                {
                    options.Image = arg;
                }
                else
                {
                    throw Usage($"only one image, please ('{options.Image}' and '{arg}').");
                }
            }

            if (options.Image is null)
            {
                throw Usage("which .uf2 image?");
            }

            return options;
        }

        // ---- the image -------------------------------------------------------------------------------------------------

        // Writes every block's payload into flash; returns how many blocks there were. Only the RP2350's Arm Secure family.
        private int LoadUf2(string path, byte[] flash)
        {
            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw Fail($"cannot read '{path}': {FsError(e, path)}");
            }

            if (data.Length == 0 || data.Length % 512 != 0)
            {
                throw Fail($"'{path}' is {data.Length.ToString(CultureInfo.InvariantCulture)} bytes long; a UF2 file is made of 512-byte blocks.");
            }

            var blocks = data.Length / 512;
            for (var block = 0; block < blocks; block++)
            {
                var at = block * 512;
                uint Word(int offset) => BitConverter.ToUInt32(data, at + offset); // little-endian, as getUint32(..., true)
                if (Word(0) != UF2_MAGIC_START0 || Word(4) != UF2_MAGIC_START1 || Word(508) != UF2_MAGIC_END)
                {
                    throw Fail($"block {block.ToString(CultureInfo.InvariantCulture)} of '{path}' does not have the UF2 magic numbers.");
                }

                if ((Word(8) & UF2_FLAG_FAMILY_ID) == 0 || Word(28) != RP2350_ARM_S_FAMILY_ID)
                {
                    throw Fail($"block {block.ToString(CultureInfo.InvariantCulture)} is for family 0x{JsHex(Word(28))}, not the RP2350's Arm " +
                        $"Secure image (0x{JsHex(RP2350_ARM_S_FAMILY_ID)}).");
                }

                var address = Word(12);
                var size = Word(16);
                if (size > 476 || address < FLASH_START || (long)address + size > FLASH_START + (long)flash.Length)
                {
                    throw Fail($"block {block.ToString(CultureInfo.InvariantCulture)} writes {size.ToString(CultureInfo.InvariantCulture)} bytes at " +
                        $"0x{JsHex(address)}, which is not in flash.");
                }

                Array.Copy(data, at + 32, flash, address - FLASH_START, size);
                _imageBytes += (int)size;
            }

            return blocks;
        }

        // ---- the register answers and the fixes of the core's model -----------------------------------------------------

        // installAnswers: the blocks rp2350js does not model, answered as far as the start-up needs
        private void InstallAnswers()
        {
            // XOSC (datasheet 8.2): STATUS (0x04) reads STABLE (bit 31) and ENABLED (bit 12) once the crystal is on
            _mcu.Peripherals[0x40048] = new AnsweredBlock(new() { [0x04] = 0x80001000 });
            // PLL_USB (8.6): CS (0x00) reads LOCK (bit 31), so the ADC's clock (48 MHz) starts
            _mcu.Peripherals[0x40058] = new AnsweredBlock(new() { [0x00] = 0x80000000 });
            // TICKS (8.5): TIMER0's generator is written; rp2350js's TIMER0 counts microseconds of the simulated time on its own
            _mcu.Peripherals[0x40108] = new AnsweredBlock([]);
        }

        // fixSystemRegisters: rp2350js's PPB has NVIC_IPR at 0xe500-0xe53f (its NVIC_BASE 0xe100 plus an offset, 0x400, that
        // already counts from 0xe000): the program's accesses at the architecture's addresses (NVIC_IPR0-12, 0xE000E400-
        // 0xE000E430, as on ARMv7-M: its ARM's B3.4.9) are moved there, so that the interrupts' priorities are the ones the
        // start-up gives them and BASEPRI masks them. Its SysTick registers are 0x10 too far on in the same way (its
        // SYSTICK_BASE 0xe010 plus offsets 0x10-0x1c): SYST_CSR, RVR, CVR and CALIB (0xE000E010-0xE000E01C) are moved there
        // too, for Uart.DetectBaud, which times a character's edges on SysTick.
        private void FixSystemRegisters()
        {
            var ppb = _mcu.Ppb;
            static uint Moved(uint offset) => offset is >= 0xe400 and <= 0xe43f ? offset + 0x100
                : offset is >= 0xe010 and <= 0xe01f ? offset + 0x10 : offset;
            ppb.ReplacedReadUint32ViaCore = (offset, core) => ppb.ReadUint32ViaCore(Moved(offset), core);
            ppb.ReplacedWriteUint32ViaCore = (offset, value, core) => ppb.WriteUint32ViaCore(Moved(offset), value, core);
        }

        // wakeForMaskedInterrupt: WFI wakes the core for an interrupt that would preempt but for PRIMASK (ARMv8-M ARM, WFI: "a
        // WFI wakeup event"): ChipSharp's sleep sets PRIMASK, looks, then WFI, so that an interrupt between the look and the
        // WFI is not lost. rp2350js wakes a core only for an interrupt it takes, so with PRIMASK set it never would: the
        // harness wakes it when an enabled interrupt (or SysTick's) is pending above BASEPRI's mask. True when it did.
        private bool WakeForMaskedInterrupt(CortexM33Core core)
        {
            if (!core.Waiting || core.Regs.Primask == 0)
            {
                return false;
            }

            var state = _mcu.Ppb.CoreState[0];
            var mask = core.Regs.Basepri & 0xe0;
            bool Above(long priority) => mask == 0 || (priority & 0xe0) < mask;
            var pending = state.PendingSystick && state.SystickIntEnable && Above(state.Shpr3 >> 24);
            for (var irq = 0; irq < 52 && !pending; irq++)
            {
                var bank = irq >> 5;
                var bit = 1u << (irq & 31);
                pending = (state.NvicPending[bank] & state.NvicEnabled[bank] & bit) != 0 && Above(state.NvicPriority[irq] << 4);
            }

            if (pending)
            {
                core.Waiting = false;
            }

            return pending;
        }

        // ---- PIO in time to the cycle -------------------------------------------------------------------------------------

        private const WaitType WAIT_PIN = WaitType.Pin; // a WAIT on a pin or a GPIO stalled
        private const WaitType WAIT_TX_FIFO = WaitType.TxFIFO; // a PULL stalled
        private const WaitType WAIT_OUT = WaitType.Out; // an OUT with autopull stalled

        // pioBusy: true while a state machine runs and has something to do: not one stalled on an empty TX FIFO with no delay
        // left, which does nothing until the program writes it, nor one whose WAIT waits for a level its pin does not have,
        // which does nothing until the pin changes (rp2350js's gpioInputValueHasBeenSet then completes the WAIT itself: a
        // pulse counter's state machine, waiting for its pin's next edge).
        private bool PioBusy()
        {
            var mcu = _mcu;
            for (var i = 0; i < mcu.PioActiveSmCount; i++)
            {
                var machine = mcu.PioActiveSms[i];
                // (gpio[...]?.inputValue: a pin past the chip's is undefined, which no polarity is)
                var index = (long)machine.WaitIndex + machine.Pio.Gpiobase;
                var resting = machine.Waiting && machine.RemainingDelay == 0
                    && (((machine.WaitType == WAIT_OUT || machine.WaitType == WAIT_TX_FIFO) && machine.TxFIFO.Empty)
                        || (machine.WaitType == WAIT_PIN
                            && !(index >= 0 && index < mcu.Gpio.Length && mcu.Gpio[index].InputValue == machine.WaitPolarity)));
                if (!resting)
                {
                    return true;
                }
            }

            return false;
        }

        // stepPiosByTheCycle: rp2350js's stepThings, one cycle at a time while a PIO is busy: its state machines' cycle, then
        // the clock's, so that a pin a state machine drives changes at its cycle's time, not at the instruction's start.
        private void StepPiosByTheCycle()
        {
            var mcu = _mcu;
            mcu.ReplacedStepThings = cycles =>
            {
                if (!PioBusy())
                {
                    mcu.StepThings(cycles);
                    return;
                }

                for (var cycle = 0; cycle < cycles; cycle++)
                {
                    mcu.StepThings(1);
                }
            };
        }

        // nothingCanWake: true when nothing can wake the sleeping core: no interrupt enabled in the NVIC, SysTick's interrupt
        // off (as chipsharp_halt leaves the chip).
        private bool NothingCanWake()
        {
            var state = _mcu.Ppb.CoreState[0];
            return state.NvicEnabled[0] == 0 && state.NvicEnabled[1] == 0 && !(state.SystickIntEnable && state.SystickTimer.Enable);
        }

        // ---- PWM outputs ----------------------------------------------------------------------------------------------------

        // What each PWM output did last: its last rising and falling edges, the last line printed, and the alarm that says it
        // is steady when no edge comes.
        private sealed class PwmOutput
        {
            public double? Rise { get; set; }

            public double? Fall { get; set; }

            public string? Printed { get; set; }

            public IAlarm Steady { get; set; } = null!;
        }

        private readonly Dictionary<int, PwmOutput> _pwmOutputs = [];

        // pwmEdge, as rp2040-sim's: a PWM output's whole period printed when it differs from the one before; no edge for 2.5
        // periods is printed as steady. True when the pin is a PWM output, whose edges are measured rather than printed.
        private bool PwmEdge(int index, GPIOPinState state)
        {
            var clock = _mcu.Clock;
            var pin = _mcu.Gpio[index];
            _pwmOutputs.TryGetValue(index, out var output);
            if (pin.FunctionSelect != GPIOPin.FUNCTION_PWM)
            {
                output?.Steady.Cancel();
                _pwmOutputs.Remove(index);
                return false;
            }

            void Print(PwmOutput printing, string text)
            {
                if (text != printing.Printed)
                {
                    Log($"{Milliseconds(clock.Nanos)} GPIO{index.ToString(CultureInfo.InvariantCulture)} PWM {text}");
                    printing.Printed = text;
                }
            }

            if (output is null)
            {
                var created = output = new PwmOutput();
                output.Steady = clock.CreateAlarm(() =>
                {
                    Print(created, $"steady {(pin.OutputValue ? "high" : "low")}");
                    created.Rise = null;
                    created.Fall = null;
                });
                _pwmOutputs[index] = output;
            }

            var now = clock.Nanos;
            var high = state == GPIOPinState.High;
            if (high && output.Rise is { } rise && output.Fall is { } fall && fall > rise)
            {
                var period = now - rise;
                var highTime = fall - rise;
                Print(output, $"{JsText.Fixed(1e9 / period, 2)} Hz, duty {JsText.Fixed((100 * highTime) / period, 2)}% " +
                    $"({JsText.Fixed(highTime / 1000, 2)} us high)");
            }

            if (high)
            {
                output.Rise = now;
            }
            else
            {
                output.Fall = now;
            }

            // the slice's period: its counter's wraps, through its divider
            var slice = _mcu.Pwm.Channels[(index >> 1) & 7];
            output.Steady.Schedule((2.5 * (slice.Timer.Top + 1) * slice.Timer.Prescaler * 1e9) / _mcu.ClkSys);
            return true;
        }

        // ---- serial ports and analog inputs ---------------------------------------------------------------------------

        // startSerialAnalog: the sends, byte after byte at the port's speed; the analog inputs' voltages.
        private void StartSerialAnalog(Options options)
        {
            var clock = _mcu.Clock;
            foreach (var port in new[] { 0, 1 })
            {
                var queue = new Queue<SendOption>(options.Sends.Where(send => send.Port == port));
                if (queue.Count == 0)
                {
                    continue;
                }

                var uart = _mcu.Uart[port];
                SendOption? send = null;
                var next = 0;
                IAlarm alarm = null!;
                alarm = clock.CreateAlarm(() =>
                {
                    if (send is null)
                    {
                        send = queue.Dequeue();
                        next = 0;
                        Log($"{Milliseconds(clock.Nanos)} input: UART{port.ToString(CultureInfo.InvariantCulture)} \"{Escaped(send.Bytes)}\"");
                    }

                    if (next < send.Bytes.Count)
                    {
                        uart.FeedByte(send.Bytes[next++]);
                    }

                    var baudRate = uart.BaudRate;
                    var byteNanos = (10 * 1e9) / (baudRate == 0 || double.IsNaN(baudRate) ? 115200 : baudRate);
                    if (next < send.Bytes.Count)
                    {
                        alarm.Schedule(byteNanos);
                    }
                    else if (queue.Count > 0)
                    {
                        send = null;
                        alarm.Schedule(Math.Max(byteNanos, (queue.Peek().At ?? 0) * 1e6 - clock.Nanos));
                    }
                });
                alarm.Schedule((queue.Peek().At ?? 0) * 1e6);
            }

            // the temperature sensor reads 27 C unless an --adc says otherwise (rp2350js starts every input at 0 V)
            var adc = _mcu.Adc;
            adc.ChannelValues[ADC_TEMPERATURE] = JsText.Round((0.706 / ADC_REFERENCE) * 4096);
            foreach (var (input, what, reading, at) in options.Adc)
            {
                if (at is null)
                {
                    adc.ChannelValues[input] = reading;
                }
                else
                {
                    clock.CreateAlarm(() =>
                    {
                        Log($"{Milliseconds(clock.Nanos)} input: {what} ({JsText.Number(reading)})");
                        adc.ChannelValues[input] = reading;
                    }).Schedule(at.Value * 1e6);
                }
            }
        }

        // ---- the run ----------------------------------------------------------------------------------------------------

        public int Execute(IReadOnlyList<string> args)
        {
            var options = ParseArguments(args);

            // the boot ROM rp2350js embeds, which ChipSharp does not include (not run.mjs's: chipsim's)
            var bootrom = Rp2350BootRom.Load(environment, out var missing);
            if (bootrom is null)
            {
                Error($"run.mjs: {missing}");
                return 2;
            }

            // new RP2350({ coreArch: 'arm' }), whose constructor copies its A2 boot ROM in before its first reset
            var words = new uint[bootrom.Length / 4];
            Buffer.BlockCopy(bootrom, 0, words, 0, bootrom.Length); // little-endian, as rp2350js's Uint32Array holds it
            var mcu = _mcu = new RP2350(new RP2350Options { Bootrom = words });
            // errors only (the blocks rp2350js does not model warn on every access); an error stops the run
            mcu.Logger = new ConsoleLogger(LogLevel.Error, stdout, stderr, true);
            mcu.ConsoleWarn = stderr;
            if (options.FlashFile is not null && File.Exists(options.FlashFile))
            {
                var saved = File.ReadAllBytes(options.FlashFile);
                Array.Copy(saved, mcu.Flash, Math.Min(saved.Length, mcu.Flash.Length));
            }

            var blocks = LoadUf2(options.Image!, mcu.Flash);
            InstallAnswers();
            FixSystemRegisters();
            StepPiosByTheCycle();
            if (options.Psram is { } present)
            {
                new QmiPsram(mcu, present, text => Log($"{Milliseconds(mcu.Clock.Nanos)} {text}")).Install();
            }

            mcu.Reset(); // the bootrom runs from here, and finds the image in flash

            Log($"booting {options.Image} ({blocks.ToString(CultureInfo.InvariantCulture)} UF2 blocks), running {JsText.Number(options.Ms)} ms of simulated time");

            var clock = mcu.Clock;
            var core = mcu.Core[0];
            var booted = false;

            // the chip on chipsim's shared devices (Rp2Chip, Rp2350Model): their time is the clock's, their pins the GPIOs
            var chip = new Rp2Chip(new Rp2350Model(mcu), _imageBytes, Log);

            // the devices on pins (--pin: devices/ws2812-pin.mjs's chains, the shared Ws2812Pin): each takes its pin's highs and
            // lows, which are not printed
            var finishPins = Ws2812Pin.Attach(chip, [.. options.Pins.Select(pin => new PinDevice(PinText(pin.Pin), pin.Device))], chip.Pin);
            var pinDevices = new HashSet<int>(options.Pins.Select(pin => pin.Pin));
            // a character LCD's pins (--lcd: devices/lcd-pins.mjs, the shared LcdOnPins): their edges are the display's, not printed
            var finishLcd = LcdOnPins.Attach(chip, options.Lcd is { } lcd ? new LcdPinsOption([.. lcd.Pins.Select(PinText)], lcd.Device) : null,
                chip.Pin);
            options.Lcd?.Pins.ToList().ForEach(pin => pinDevices.Add(pin));

            // the pins: printed from the boot on; an --input drives a pin, the others follow their pad's pull
            var driven = chip.Driven;
            var quiet = new HashSet<int>(QuietPins(options.Buses)); // (chip selects that would drown the rest)
            for (var index = 0; index < PIN_COUNT; index++)
            {
                var pinIndex = index;
                var pin = mcu.Gpio[index];
                var (port, bit) = chip.Pin(index);
                pin.AddListener((state, _) =>
                {
                    if (!driven.Contains(pinIndex) && (state == GPIOPinState.Input || state == GPIOPinState.InputPullUp ||
                        state == GPIOPinState.InputPullDown))
                    {
                        pin.SetInputValue(state == GPIOPinState.InputPullUp);
                    }

                    if (!booted || PwmEdge(pinIndex, state))
                    {
                        return;
                    }

                    if (pinDevices.Contains(pinIndex) && (state == GPIOPinState.High || state == GPIOPinState.Low))
                    {
                        port.ExternalChanged(bit); // the device's level(high): its devices take the pin's level from it
                        return; // a device's pin: its edges are the device's
                    }

                    if (quiet.Contains(pinIndex))
                    {
                        return;
                    }

                    Log($"{Milliseconds(clock.Nanos)} GPIO{pinIndex.ToString(CultureInfo.InvariantCulture)} {PinState(state)}");
                });
            }

            var uartBytes = new List<byte>();
            List<byte>[] lines = [[], []];
            foreach (var port in new[] { 0, 1 })
            {
                var name = $"UART{port.ToString(CultureInfo.InvariantCulture)}";
                mcu.Uart[port].OnByte = value =>
                {
                    if (port == 0)
                    {
                        uartBytes.Add(unchecked((byte)value));
                    }

                    if (value == 0x0a)
                    {
                        Log($"{Milliseconds(clock.Nanos)} {name}: {StripCr(Latin1(lines[port]))}");
                        lines[port].Clear();
                    }
                    else
                    {
                        lines[port].Add(unchecked((byte)value));
                    }
                };
                mcu.Uart[port].OnBaudRateChange = baud =>
                {
                    if (booted)
                    {
                        Log($"{Milliseconds(clock.Nanos)} {name} baud {JsText.Number(baud)}");
                    }
                };
            }

            // a Padauk chip in a programmer's socket (--padauk: devices/padauk-socket.mjs's attachPadaukRp2, the shared
            // PadaukSocket): the pins it drives are driven as an --input drives them; each watched pin's level changes go to it
            // after run.mjs's own listener (ListenToLevels, below); its supplies' measurements on the ADC are set as each
            // conversion starts, those on an ADS1115 go to the device with the bus options
            var socket = options.Padauk is { } padauk ? AttachPadauk(chip, padauk) : null;

            // attachBuses: the devices on the I2C and SPI buses (--i2c, --spi, an ADS1115's --adc: Rp2Buses, as rp2040-sim's
            // buses.mjs, but that an SPI device is given no clock), and what the buses do
            var finishBuses = Rp2Buses.Attach(chip, [.. options.Buses.OfType<BusDevice>()],
                [.. options.Buses.OfType<DeviceAnalogOption>().Select(input => new DeviceAnalogInput((int)input.Address, input.Channel, input.Volts, input.At))],
                spiClockToDevices: false);
            // the Padauk socket's supplies measured on an ADS1115 (its sources, which run.mjs adds to the bus options): the buses
            // come after the socket here, so the ADS1115s take them now (PadaukSocket.Sources), as Rp2040Run does
            foreach (var source in socket?.Sources ?? [])
            {
                foreach (var bus in chip.I2cBuses)
                {
                    if (bus.Devices.GetValueOrDefault(source.Address) is Ads1115 converter)
                    {
                        converter.Source(source.Channel, source.Volts);
                    }
                }
            }

            ListenToLevels(chip, pinDevices);

            // the USB host on the USB controller (tools/rp2040-sim/usb-host.mjs: UsbHost): a program whose console is the USB
            // port meets it once its pull-up is on; any other never does
            var usbHost = new UsbHost(new UsbHostIo(
                new Rp2350UsbController(mcu.UsbCtrl),
                mcu.UsbDPRAM,
                () => clock.Nanos,
                callback => clock.CreateAlarm(callback),
                (endpoint, bytes) => mcu.UsbCtrl.EndpointReadDone(endpoint, [.. bytes.Select(value => unchecked((byte)value))], bytes.Count),
                text => Log($"{Milliseconds(clock.Nanos)} {text}")), options.Usb);

            // the bootrom's reboot into BOOTSEL, as the program finds it (pico-sdk's rom_func_lookup: rom_table_lookup, its 16-bit
            // pointer at 0x16, called with the code 'RB' and RT_FLAG_FUNC_ARM_SEC): the lookup's answer is caught as it returns,
            // the call of that address as it starts; the run stops there, with the arguments
            var romTableLookup = mcu.ReadUint16(0x16) & ~1u;
            const uint ROM_REBOOT = 'R' | ('B' << 8);
            var romWatching = false;
            uint? lookupReturn = null;
            uint? reboot = null;
            uint[]? called = null;
            void WatchRom()
            {
                var pc = core.PC;
                var r = core.Regs.R;
                if (pc == romTableLookup && r[0] == ROM_REBOOT)
                {
                    lookupReturn = r[14] & ~1u;
                }
                else if (lookupReturn is not null && pc == lookupReturn)
                {
                    reboot = r[0] & ~1u;
                    lookupReturn = null;
                }
                else if (reboot is not null && pc == reboot)
                {
                    called = [r[0], r[1], r[2], r[3]];
                    Log($"{Milliseconds(clock.Nanos)} reboot: rom_reboot({string.Join(", ", called.Select(Hex))}): " +
                        $"{((called[0] & 0xf) == 2 ? "the chip restarts in BOOTSEL mode, as the drive RP2350" : "not into BOOTSEL")}");
                }
            }

            foreach (var (pinNumber, high, at) in options.Inputs)
            {
                if (at is null)
                {
                    chip.Drive(pinNumber, high);
                }
                else
                {
                    clock.CreateAlarm(() =>
                    {
                        Log($"{Milliseconds(clock.Nanos)} input: GPIO{pinNumber.ToString(CultureInfo.InvariantCulture)} {(high ? "high" : "low")}");
                        chip.Drive(pinNumber, high);
                    }).Schedule(at.Value * 1e6);
                }
            }

            StartSerialAnalog(options);
            // uart-line.mjs's attachUartLine (Rp2UartLine, as rp2040-sim's)
            Rp2UartLine.Attach([.. mcu.Uart.Select(uart => new Rp2350UartLinePort(uart))], clock, () => mcu.ClkPeri, options.UartLine,
                (nanos, text) => Log($"{Milliseconds(nanos)} {text}"));

            // the waves and loops on pins (--wave, --loop: devices/pin-waves.mjs, the shared PinWaves): their pins driven as an
            // --input drives them, their edges not printed
            PinWaves.Attach(chip, [.. options.Waves.Select(wave => new PinWave(PinText(wave.Pin), wave.Hertz, wave.At))],
                [.. options.Loops.Select(loop => new PinLoop(PinText(loop.Clock), PinText(loop.Sample), loop.Hertz, loop.At))], chip.Pin);

            uint? breakpoint = null;
            core.OnBreak = code => breakpoint = code;

            var end = options.Ms * 1e6;
            var reason = $"{JsText.Number(options.Ms)} ms of simulated time have passed";
            var exitCode = 0;
            while (clock.Nanos < end)
            {
                if (core.Waiting && PioBusy())
                {
                    // asleep while a PIO has bits to send: its cycles, one at a time, until it rests or the core wakes
                    var until = Math.Min(clock.Nanos + Math.Max(clock.NanosToNextAlarm, 0), end);
                    do
                    {
                        mcu.StepThings(1);
                    }
                    while (clock.Nanos < until && core.Waiting && PioBusy());
                    continue;
                }

                if (core.Waiting)
                {
                    if (WakeForMaskedInterrupt(core))
                    {
                        continue;
                    }

                    if (booted && NothingCanWake())
                    {
                        var ipsr = core.Regs.Ipsr;
                        reason = ipsr == 0
                            ? "the program has finished: the core sleeps and nothing is scheduled to wake it"
                            : $"the program is stuck in the {ExceptionName(ipsr)} handler: the core sleeps there and nothing is scheduled to wake it";
                        exitCode = ipsr == 0 ? 0 : 3;
                        break;
                    }

                    var nanos = clock.NanosToNextAlarm;
                    if (nanos <= 0)
                    {
                        reason = "the core sleeps and nothing is scheduled to wake it";
                        exitCode = booted ? 0 : 1;
                        break;
                    }

                    clock.Tick(Math.Min(nanos, end - clock.Nanos));
                    continue;
                }

                var pc = core.PC;
                try
                {
                    mcu.Step();
                }
                catch (Exception e) when (e is not ExitException)
                {
                    reason = $"the simulator stopped at pc {Hex(pc)}: {e.Message}";
                    exitCode = 3;
                    break;
                }

                romWatching = romWatching || usbHost.Attached;
                if (romWatching)
                {
                    WatchRom();
                    if (called is not null)
                    {
                        reason = "the program rebooted the chip through the bootrom's reboot, as the 1200-baud touch asks";
                        break;
                    }
                }

                if (!booted && core.PC >= FLASH_START && core.PC < FLASH_END)
                {
                    booted = true;
                    Log($"{Milliseconds(clock.Nanos)} booted: the bootrom entered the image at {Hex(core.PC)}");
                }

                if (breakpoint is { } code)
                {
                    reason = $"the program hit a breakpoint (bkpt #{code.ToString(CultureInfo.InvariantCulture)}) at pc {Hex(pc)}, e.g. its failure stop";
                    exitCode = 3;
                    break;
                }
            }

            if (!booted && exitCode == 0)
            {
                reason = "the bootrom did not start the image: it found no valid IMAGE_DEF in the first 4 KB of flash";
                exitCode = 1;
            }

            // what the USB controller had already sent when the run stopped (the model hands an IN packet to the host 10
            // microseconds after the program makes it AVAILABLE), for a program whose USB port is attached
            if (usbHost.Attached)
            {
                var settled = clock.Nanos + 100e3;
                while (clock.NanosToNextAlarm > 0 && clock.Nanos + clock.NanosToNextAlarm <= settled)
                {
                    clock.Tick(clock.NanosToNextAlarm);
                }
            }

            usbHost.Finish();
            if (options.Usb.File is not null)
            {
                File.WriteAllBytes(options.Usb.File, [.. usbHost.ConsoleBytes]);
            }

            if (usbHost.Errors > 0 && exitCode == 0)
            {
                exitCode = 3;
            }

            // what the devices have not printed yet (an LCD that has not settled, a frame of LEDs)
            finishBuses();
            finishPins();
            finishLcd();
            socket?.Finish();
            foreach (var port in new[] { 0, 1 })
            {
                if (lines[port].Count > 0)
                {
                    Log($"{Milliseconds(clock.Nanos)} UART{port.ToString(CultureInfo.InvariantCulture)}: {Latin1(lines[port])} (no line ending)");
                }
            }

            if (options.Uart0 is not null)
            {
                File.WriteAllBytes(options.Uart0, [.. uartBytes]);
            }

            if (options.FlashFile is not null)
            {
                File.WriteAllBytes(options.FlashFile, mcu.Flash);
            }

            Log($"{Milliseconds(clock.Nanos)} stopped: {reason}");
            return exitCode;
        }

        // devices/padauk-socket.mjs's attachPadaukRp2, on the shared PadaukSocket: the socket on its pins (each watched at the
        // changes of its level, Rp2Chip.LevelPins), and each measurement on the ADC set as a conversion starts (rp2350js's
        // onADCRead wrapped: the measurement's volts, against the ADC's 3.3 V, as a reading of 4096, at most 4095), as
        // Rp2040Run does it on rp2040js's ADC
        private PadaukSocket AttachPadauk(Rp2Chip chip, PadaukOption padauk)
        {
            string? Pin(int? pin) => pin is { } number ? PinText(number) : null;
            PadaukSupply Supply(PadaukSupplyOption supply) => new(Pin(supply.Pin), supply.Gain, supply.Volts);
            // an analog input of the chip (26 to 29), or an ADS1115's channel (padauk-socket.mjs's analog-source entries)
            PadaukSense? Sense(string name) => !padauk.Senses.TryGetValue(name, out var sense) ? null
                : sense.Adc is { } adc ? new PadaukSense($"GPIO{(26 + adc).ToString(CultureInfo.InvariantCulture)}", sense.Divider, sense.Offset)
                : new PadaukSense("", sense.Divider, sense.Offset) { Ads1115 = ((int)sense.Address!.Value, sense.Channel!.Value) };
            int? pa4 = padauk.Pins.TryGetValue("pa4", out var pin4) ? pin4 : null;
            foreach (var watched in new[] { padauk.Pins["pa3"], pa4, padauk.Vdd!.Pin, padauk.Vpp!.Pin, padauk.Boost })
            {
                if (watched is { } pin)
                {
                    chip.LevelPins.Add(pin);
                }
            }

            var socket = PadaukSocket.Attach(chip, new PadaukSocketOption(padauk.Chip, PinText(padauk.Pins["pa3"]), PinText(padauk.Pins["pa6"]),
                Pin(pa4), Supply(padauk.Vdd), Supply(padauk.Vpp), Pin(padauk.Boost), padauk.Rc, Sense("vdd"), Sense("vpp"), padauk.File)
                { VppSenseFirst = padauk.Senses.Keys.FirstOrDefault() == "vpp" },
                chip.Pin)!;
            var adcSenses = padauk.Senses.Where(sense => sense.Value.Adc is not null).ToList();
            if (adcSenses.Count > 0)
            {
                var adc = _mcu.Adc;
                var start = adc.OnADCRead;
                adc.OnADCRead = channel =>
                {
                    foreach (var (name, sense) in adcSenses)
                    {
                        adc.ChannelValues[sense.Adc!.Value] = Math.Min(4095, JsText.Round((socket.Sense(name) / 3.3) * 4096));
                    }

                    start(channel);
                };
            }

            return socket;
        }

        // The listeners that hand each pin's changes to the shared devices that watch it, after run.mjs's own (as
        // padauk-socket.mjs's and buses.mjs's come after it): a pin of Rp2Chip.LevelPins at each change of its level (the
        // Padauk socket's), any other but a device's (--pin, --lcd: run.mjs's listener hands those on) at every change.
        private static void ListenToLevels(Rp2Chip chip, HashSet<int> pinDevices)
        {
            for (var pin = 0; pin < PIN_COUNT; pin++)
            {
                var index = pin;
                var (port, bit) = chip.Pin(index);
                var level = false;
                chip.Model.AddPinListener(index, (_, _) =>
                {
                    if (chip.LevelPins.Contains(index))
                    {
                        var now = chip.Level(index);
                        if (now != level)
                        {
                            level = now;
                            port.ExternalChanged(bit);
                        }
                    }
                    else if (!pinDevices.Contains(index))
                    {
                        port.ExternalChanged(bit);
                    }
                });
            }
        }
    }

    /// <summary>
    /// run.mjs's AnsweredBlock: a block rp2350js does not model, answered as far as the start-up needs: its registers keep
    /// what is written (the atomic aliases too), and a read sees that with the bits of <c>always</c> set.
    /// </summary>
    private sealed class AnsweredBlock(Dictionary<uint, uint> always) : IPeripheral
    {
        private readonly Dictionary<uint, uint> _registers = [];

        public bool ByteAddressable() => false;

        public uint ReadUint32(uint offset)
        {
            var register = offset & 0xfff;
            return _registers.GetValueOrDefault(register) | always.GetValueOrDefault(register);
        }

        public uint ReadUint32ViaCore(uint offset, int core) => ReadUint32(offset);

        public void WriteUint32(uint offset, long value) => _registers[offset & 0xfff] = unchecked((uint)value);

        public void WriteUint32ViaCore(uint offset, long value, int core) => WriteUint32(offset, value);

        public void WriteUint32Atomic(uint offset, long value, uint atomicType)
        {
            // [value, before ^ value, before | value, before & ~value][atomicType] ?? value, as int32s
            var before = unchecked((int)ReadUint32(offset));
            var written = unchecked((int)value);
            long after = atomicType switch
            {
                1 => before ^ written,
                2 => before | written,
                3 => before & ~written,
                _ => value,
            };
            WriteUint32(offset, after);
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------------

    // A pin's number as the shared devices take it ("17": Rp2Chip.FindPin)
    private static string PinText(int pin) => pin.ToString(CultureInfo.InvariantCulture);

    private static string ExceptionName(int number) => number switch
    {
        2 => "NMI",
        3 => "HardFault",
        4 => "MemManage",
        5 => "BusFault",
        6 => "UsageFault",
        7 => "SecureFault",
        11 => "SVCall",
        14 => "PendSV",
        15 => "SysTick",
        >= 16 => $"IRQ {(number - 16).ToString(CultureInfo.InvariantCulture)}",
        _ => $"exception {number.ToString(CultureInfo.InvariantCulture)}",
    };

    // run.mjs's PIN_STATES (rp2350js's five states: no bus keeper, so no "state <n>")
    private static string PinState(GPIOPinState state) => state switch
    {
        GPIOPinState.Low => "low",
        GPIOPinState.High => "high",
        GPIOPinState.Input => "input",
        GPIOPinState.InputPullUp => "input pull-up",
        GPIOPinState.InputPullDown => "input pull-down",
        _ => $"state {((int)state).ToString(CultureInfo.InvariantCulture)}",
    };

    // ---- the patterns: run.mjs's regular expressions, as JavaScript reads them ([0-9] for \d, \z for $; the shared
    // modules' are Rp2Options') ---------------------------------------------------------------------------------------------

    [GeneratedRegex(@"^([0-9]+)=(high|low)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"^([01])=([\s\S]*?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SendPattern();

    [GeneratedRegex(@"^(26|27|28|29|temp)=(-?[0-9]+(?:\.[0-9]+)?)(V|C)?(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex AdcPattern();
}
