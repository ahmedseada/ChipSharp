namespace ChipSharp.Hardware;

/// <summary>
/// The board as a USB mouse: the program moves the PC's pointer, turns the wheel and clicks. The console's serial port
/// stays beside it, on the same cable.
/// <code>
/// UsbMouse.Move(10, 0);                               // 10 to the right
/// UsbMouse.Click(UsbMouseButton.Left);
/// UsbMouse.Scroll(-1);                                // one step down
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// Let a program move or click only when someone asks for it (a button, a joystick, a command on the console), never on
/// its own at power-up. A movement is a step from where the pointer is, in the PC's own units: its pointer speed and
/// acceleration apply, so the same step is not the same number of pixels on every PC.
/// </para>
/// <para>
/// The rest is as <see cref="UsbKeyboard"/>: the same boards, a report every 4 ms at most (a call waits for the one before
/// it, 0.1 s at most while the PC takes nothing: the movement is then dropped), nothing done before a PC has set the
/// device up (<see cref="IsConnected"/>), every button let go when the program ends or fails, native code only; not yet
/// tried on a real board.
/// </para>
/// </remarks>
public static class UsbMouse
{
    /// <summary>True while a PC has set the USB device up.</summary>
    public static bool IsConnected => throw ChipOnly.Method("UsbMouse.IsConnected");

    /// <summary>
    /// Moves the pointer by <paramref name="x"/> to the right (negative: to the left) and <paramref name="y"/> down
    /// (negative: up), each -32767 to 32767.
    /// </summary>
    public static void Move(int x, int y) => throw ChipOnly.Method("UsbMouse.Move");

    /// <summary>Turns the wheel by <paramref name="steps"/>, -127 to 127: up when positive, down when negative.</summary>
    public static void Scroll(int steps) => throw ChipOnly.Method("UsbMouse.Scroll");

    /// <summary>Holds <paramref name="button"/> down until <see cref="Release"/>: to drag, with <see cref="Move"/> between.</summary>
    public static void Press(UsbMouseButton button) => throw ChipOnly.Method("UsbMouse.Press");

    /// <summary>Lets <paramref name="button"/> go.</summary>
    public static void Release(UsbMouseButton button) => throw ChipOnly.Method("UsbMouse.Release");

    /// <summary>Presses <paramref name="button"/> once and lets it go.</summary>
    public static void Click(UsbMouseButton button) => throw ChipOnly.Method("UsbMouse.Click");
}

/// <summary>A button of <see cref="UsbMouse"/>.</summary>
public enum UsbMouseButton
{
    /// <summary>The left button.</summary>
    Left = 0,

    /// <summary>The right button: the context menu.</summary>
    Right = 1,

    /// <summary>The middle button (the wheel pressed).</summary>
    Middle = 2,

    /// <summary>The fourth button: back in a browser.</summary>
    Back = 3,

    /// <summary>The fifth button: forward in a browser.</summary>
    Forward = 4,
}
