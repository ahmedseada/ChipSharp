namespace ChipSharp.Hardware;

/// <summary>
/// The board as a USB gamepad: 16 buttons, two sticks and a direction pad. The console's serial port stays beside it, on
/// the same cable.
/// <code>
/// var x = Adc.Read(26) * 254 / 4095 - 127;            // a joystick's two potentiometers, 0 to 4095 on the Pico
/// var y = Adc.Read(27) * 254 / 4095 - 127;
/// UsbGamepad.LeftStick(x, y);
/// if (!Pin.Read(14)) { UsbGamepad.Press(1); } else { UsbGamepad.Release(1); }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The buttons are numbers, 1 to 16, as a PC shows them (Windows' "Set up USB game controllers", joy.cpl): which one is A,
/// B or Start is each game's choice. It is a plain HID gamepad, not an Xbox controller: a game that takes only XInput
/// controllers does not see it.
/// </para>
/// <para>
/// The rest is as <see cref="UsbKeyboard"/>: the same boards, a report every 4 ms at most, nothing done before a PC has
/// set the device up (<see cref="IsConnected"/>), everything let go when the program ends or fails, native code only; not
/// yet tried on a real board.
/// </para>
/// </remarks>
public static class UsbGamepad
{
    /// <summary>True while a PC has set the USB device up.</summary>
    public static bool IsConnected => throw ChipOnly.Method("UsbGamepad.IsConnected");

    /// <summary>Holds button <paramref name="button"/>, 1 to 16, down until <see cref="Release"/>.</summary>
    public static void Press(int button) => throw ChipOnly.Method("UsbGamepad.Press");

    /// <summary>Lets button <paramref name="button"/>, 1 to 16, go.</summary>
    public static void Release(int button) => throw ChipOnly.Method("UsbGamepad.Release");

    /// <summary>
    /// Where the left stick is: <paramref name="x"/> -127 (left) to 127 (right), <paramref name="y"/> -127 (up) to 127
    /// (down); 0 is the middle.
    /// </summary>
    public static void LeftStick(int x, int y) => throw ChipOnly.Method("UsbGamepad.LeftStick");

    /// <summary>Where the right stick is, as <see cref="LeftStick"/>.</summary>
    public static void RightStick(int x, int y) => throw ChipOnly.Method("UsbGamepad.RightStick");

    /// <summary>Which way the direction pad is pressed; <see cref="UsbDirection.None"/> lets it go.</summary>
    public static void DirectionPad(UsbDirection direction) => throw ChipOnly.Method("UsbGamepad.DirectionPad");
}

/// <summary>Which way <see cref="UsbGamepad"/>'s direction pad is pressed.</summary>
public enum UsbDirection
{
    /// <summary>Not pressed.</summary>
    None = 0,

    /// <summary>Up.</summary>
    Up = 1,

    /// <summary>Up and right.</summary>
    UpRight = 2,

    /// <summary>Right.</summary>
    Right = 3,

    /// <summary>Down and right.</summary>
    DownRight = 4,

    /// <summary>Down.</summary>
    Down = 5,

    /// <summary>Down and left.</summary>
    DownLeft = 6,

    /// <summary>Left.</summary>
    Left = 7,

    /// <summary>Up and left.</summary>
    UpLeft = 8,
}
