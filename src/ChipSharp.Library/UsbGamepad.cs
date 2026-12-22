namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.UsbGamepad"/>: the numbers checked against what a report holds (16
/// buttons, a signed byte for each way of a stick, 8 directions) and handed to the runtime, the buttons from 0.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.UsbGamepad))]
internal static class UsbGamepad
{
    public static bool IsConnected => ChipRuntime.UsbGamepadConnected();

    public static void Press(int button) => ChipRuntime.UsbGamepadButton(Number(button), true);

    public static void Release(int button) => ChipRuntime.UsbGamepadButton(Number(button), false);

    public static void LeftStick(int x, int y) => Stick(0, x, y);

    public static void RightStick(int x, int y) => Stick(1, x, y);

    public static void DirectionPad(UsbDirection direction)
    {
        var number = (int)direction;
        if (number < 0 || number > (int)UsbDirection.UpLeft)
        {
            Runtime.ThrowValue("This is no direction of UsbDirection.", "direction", number);
        }

        ChipRuntime.UsbGamepadHat(number);
    }

    private static void Stick(int stick, int x, int y)
    {
        CheckStick(x, "x");
        CheckStick(y, "y");
        ChipRuntime.UsbGamepadStick(stick, x, y);
    }

    private static void CheckStick(int position, string parameter)
    {
        if (position < -127 || position > 127)
        {
            Runtime.ThrowValue("A gamepad's stick is at -127 to 127 each way.", parameter, position);
        }
    }

    private static int Number(int button)
    {
        if (button < 1 || button > 16)
        {
            Runtime.ThrowValue("A gamepad's buttons are 1 to 16.", "button", button);
        }

        return button - 1;
    }
}

/// <summary><see cref="ChipSharp.Hardware.UsbDirection"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.UsbDirection))]
internal enum UsbDirection
{
    None = 0,
    Up = 1,
    UpRight = 2,
    Right = 3,
    DownRight = 4,
    Down = 5,
    DownLeft = 6,
    Left = 7,
    UpLeft = 8,
}
