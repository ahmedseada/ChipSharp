// ChipSharp's own (W6e P4): rp2350js's RP2350 (ported in Rp2350/) as Rp2Chip takes an RP2 chip (IRp2Model), so that
// chipsim's shared devices run on it as rp2350-sim's run.mjs hands them its clock and pins (deviceClock, and
// rp2040-sim's modules on rp2350js's GPIO pins), as Rp2040Model does it for the RP2040; and its UARTs as uart-line.mjs
// takes them (IUartLinePort).

using ChipSharp.Simulators.Rp2040;
using Rp2350Gpio = ChipSharp.Simulators.Rp2350.GPIOPin;
using Rp2350PinState = ChipSharp.Simulators.Rp2350.GPIOPinState;
using Rp2350Chip = ChipSharp.Simulators.Rp2350.RP2350;
using Rp2350Uart = ChipSharp.Simulators.Rp2350.RPUART;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// rp2350js's RP2350 as <see cref="Rp2Chip"/> needs it: its clock (rp2040js's SimulationClock, which the port shares),
/// GPIO0 to GPIO29 (the RP2350A's: run.mjs's PIN_COUNT; the chip's GPIO30 to GPIO47 are the RP2350B's), its clocks. Its
/// I2C and SPI controllers are none until they are ported (P5), so the chip has no buses yet.
/// </summary>
public sealed class Rp2350Model(Rp2350Chip mcu) : IRp2Model
{
    private const int PIN_COUNT = 30; // run.mjs's: the RP2350A's GPIO 0-29

    public string Name => "RP2350";

    public double Nanos => mcu.Clock.Nanos;

    /// <summary>
    /// An alarm of the chip's clock (run.mjs's deviceClock: createAlarm with the callback as fire), marked as a signal's
    /// when asked (padauk-socket.mjs and pin-waves.mjs set alarm.signal; rp2350-sim's main loop does not look at it).
    /// </summary>
    public IAlarm CreateAlarm(Action callback, bool signal)
    {
        var alarm = mcu.Clock.CreateAlarm(callback);
        if (alarm is ClockAlarm clockAlarm)
        {
            clockAlarm.Signal = signal;
        }

        return alarm;
    }

    public int GpioCount => PIN_COUNT;

    public GPIOPinState PinState(int pin) => State(mcu.Gpio[pin].Value);

    // rawInputValue is the GPIO's private field; its STATUS register's INFROMPAD (bit 17) is that bit (gpio-pin.ts's status)
    public bool RawInputValue(int pin) => (mcu.Gpio[pin].Status & (1 << 17)) != 0;

    public void SetInputValue(int pin, bool high) => mcu.Gpio[pin].SetInputValue(high);

    public bool IsPwmOutput(int pin) => mcu.Gpio[pin].FunctionSelect == Rp2350Gpio.FUNCTION_PWM;

    public void AddPinListener(int pin, GPIOPinListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        mcu.Gpio[pin].AddListener((state, oldState) => listener(State(state), State(oldState)));
    }

    public double ClkSys => mcu.ClkSys;

    public double ClkPeri => mcu.ClkPeri;

    // later: P5: rp2350js's RPI2C and RPSPI, as IRp2I2c and IRp2Spi
    public IReadOnlyList<IRp2I2c> I2c => [];

    public IReadOnlyList<IRp2Spi> Spi => [];

    public byte[] Ram => mcu.Sram;

    public int ProgramCounter => unchecked((int)mcu.Core[0].PC);

    /// <summary>rp2350js's GPIOPinState as rp2040js's (the same five states, in the same order; rp2350js has no bus keeper).</summary>
    public static GPIOPinState State(Rp2350PinState state) => state switch
    {
        Rp2350PinState.Low => GPIOPinState.Low,
        Rp2350PinState.High => GPIOPinState.High,
        Rp2350PinState.Input => GPIOPinState.Input,
        Rp2350PinState.InputPullUp => GPIOPinState.InputPullUp,
        _ => GPIOPinState.InputPullDown,
    };
}

/// <summary>rp2350js's RPUART as uart-line.mjs uses it.</summary>
internal sealed class Rp2350UartLinePort(Rp2350Uart uart) : IUartLinePort
{
    public Action<uint, long>? ReplacedWriteUint32 { set => uart.ReplacedWriteUint32 = value; }

    public void WriteUint32(uint offset, long value) => uart.WriteUint32(offset, value);

    public Func<uint>? ReplacedFlags { set => uart.ReplacedFlags = value; }

    public uint Flags => uart.Flags;

    public double BaudDivider => uart.BaudDivider;

    public uint LineCtrlRegister => uart.LineCtrlRegister;

    public void FeedByte(uint value) => uart.FeedByte(value);
}
