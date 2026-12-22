namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.UsbMouse"/>: the numbers checked against what a report holds (16 bits
/// of movement, 8 of the wheel) and handed to the runtime.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.UsbMouse))]
internal static class UsbMouse
{
    public static bool IsConnected => ChipRuntime.UsbMouseConnected();

    public static void Move(int x, int y)
    {
        CheckMove(x, "x");
        CheckMove(y, "y");
        ChipRuntime.UsbMouseMove(x, y, 0);
    }

    public static void Scroll(int steps)
    {
        if (steps < -127 || steps > 127)
        {
            Runtime.ThrowValue("A turn of the mouse's wheel is -127 to 127 steps.", "steps", steps);
        }

        ChipRuntime.UsbMouseMove(0, 0, steps);
    }

    public static void Press(UsbMouseButton button) => ChipRuntime.UsbMouseButton(Number(button), true);

    public static void Release(UsbMouseButton button) => ChipRuntime.UsbMouseButton(Number(button), false);

    public static void Click(UsbMouseButton button)
    {
        var number = Number(button);
        ChipRuntime.UsbMouseButton(number, true);
        ChipRuntime.UsbMouseButton(number, false);
    }

    private static void CheckMove(int distance, string parameter)
    {
        if (distance < -32767 || distance > 32767)
        {
            Runtime.ThrowValue("A movement of the mouse is -32767 to 32767.", parameter, distance);
        }
    }

    private static int Number(UsbMouseButton button)
    {
        var number = (int)button;
        if (number < 0 || number > (int)UsbMouseButton.Forward)
        {
            Runtime.ThrowValue("This is no button of UsbMouseButton.", "button", number);
        }

        return number;
    }
}

/// <summary><see cref="ChipSharp.Hardware.UsbMouseButton"/>, with its values.</summary>
[Substitute(typeof(ChipSharp.Hardware.UsbMouseButton))]
internal enum UsbMouseButton
{
    Left = 0,
    Right = 1,
    Middle = 2,
    Back = 3,
    Forward = 4,
}
