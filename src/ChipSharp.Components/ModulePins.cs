using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A serial module's wires besides its UART, as its driver reaches them: its STATE pin (high while a phone is
/// connected), its KEY pin (the HC-05's command mode), and waits. <see cref="ModulePins"/> is the real one; a module's
/// core (<see cref="Hm10Core{TPort, TPins}"/>, <see cref="Hc05Core{TPort, TPins}"/>, <see cref="Hc06Core{TPort, TPins}"/>)
/// takes it as a type argument (<c>where TPins : struct, IModulePins</c>), so ChipSharp calls the struct's methods
/// directly, with no heap, and a test on .NET gives the same core fake pins and a clock of its own.
/// </summary>
public interface IModulePins
{
    /// <summary>The STATE pin: 1 high, 0 low, -1 when it is not wired.</summary>
    int State();

    /// <summary>Sets the KEY pin high or low: true; false, and nothing, when it is not wired.</summary>
    bool Key(bool high);

    /// <summary>Waits at least <paramref name="milliseconds"/>; every time-out of the module's driver is counted in these waits.</summary>
    void Wait(int milliseconds);
}

/// <summary>
/// A serial module's STATE and KEY pins on the board, through <see cref="Pin"/>, and waits through
/// <see cref="Timing.DelayMilliseconds"/>; a module made with its pins (<c>new Hc05(port: 1, key: 7, state: 6)</c>) makes one
/// of these.
/// </summary>
/// <remarks>
/// A readonly struct of 2 bytes: the two pins + 1, so that one made with <c>default</c> has none. The STATE pin is made an
/// input, the KEY pin an output, low. Plain C# over <see cref="Pin.Read"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMilliseconds"/>; on .NET itself those reach ChipSharp.Hardware, which throws
/// <see cref="PlatformNotSupportedException"/> there.
/// </remarks>
public readonly struct ModulePins : IModulePins
{
    private readonly byte _state;              // the STATE pin + 1; 0: not wired
    private readonly byte _key;                // the KEY pin + 1; 0: not wired

    /// <summary>
    /// The module's STATE pin on <paramref name="state"/> (made an input; -1 when it is not wired) and its KEY pin on
    /// <paramref name="key"/> (made an output, low; -1 when it is not wired).
    /// </summary>
    public ModulePins(int state = -1, int key = -1)
    {
        _state = (uint)state < 255 ? (byte)(state + 1) : (byte)0;
        _key = (uint)key < 255 ? (byte)(key + 1) : (byte)0;
        if (_state != 0)
        {
            Pin.Input(state);
        }

        if (_key != 0)
        {
            Pin.Output(key);
            Pin.Write(key, false);
        }
    }

    /// <summary>The STATE pin's level (<see cref="Pin.Read"/>): 1 high, 0 low; -1 when it is not wired.</summary>
    public int State() => _state == 0 ? -1 : Pin.Read(_state - 1) ? 1 : 0;

    /// <summary>Sets the KEY pin (<see cref="Pin.Write"/>): true; false when it is not wired.</summary>
    public bool Key(bool high)
    {
        if (_key == 0)
        {
            return false;
        }

        Pin.Write(_key - 1, high);
        return true;
    }

    /// <summary>Waits <paramref name="milliseconds"/> (<see cref="Timing.DelayMilliseconds"/>).</summary>
    public void Wait(int milliseconds) => Timing.DelayMilliseconds(milliseconds);
}
