namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of the USB device classes (see <see cref="UsbClassRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    // every board with "usbClasses": true, and below those of them with room for every class at once; a test holds both to the
    // target files, which the check of one target does not read
    private const string UsbBoards = "pico-usb, rp2040-w25q128-usb, rp2350-zero-usb, bluepill-usb, blackpill-f411-usb, " +
        "weact-h743-usb or nrf52840-supermini-usb";

    /// <summary>
    /// A call of a USB class on a target without them (no <c>"usbClasses": true</c> in its file): the chip has no USB
    /// device ChipSharp gives classes to, or this board leaves it off, and <paramref name="board"/> is the one with it on.
    /// </summary>
    public static Unsupported NoUsbClasses(string name, string target, string? board) => Rule(
        $"ChipSharp.Hardware.{name} needs a USB port whose device classes ChipSharp runs, and the target '{target}' " +
        (board is null ? "has none" : "leaves its chip's USB port off (its console is on a UART)"),
        board is null
            ? $"Build the program for a board that has one: {UsbBoards}."
            : $"Build the program for '{board}', the chip's board with its console on the USB port.");

    /// <summary>A call of a USB class in a build for the interpreter, which has none.</summary>
    public static Unsupported UsbClassesInterpreted(string name, string target) => Rule(
        $"ChipSharp.Hardware.{name} is the native code's only, and this build of the target '{target}' is for the " +
        "interpreter",
        "Build the program to native code (--engine native, the default).");

    /// <summary>
    /// A call of the USB class <paramref name="name"/> on a chip whose endpoints the console and
    /// <paramref name="others"/>, which the program uses too, have taken.
    /// </summary>
    public static Unsupported TooFewUsbEndpoints(string name, string others, string target, int endpoints) => Rule(
        $"{name} does not fit beside {others} on the target '{target}': its chip has {endpoints} USB endpoints beside " +
        $"endpoint 0, the console's serial port takes most of them, and {others} the last",
        "Use one of them in the program, or build it for a chip with more endpoints (pico-usb, rp2040-w25q128-usb, " +
        "rp2350-zero-usb, bluepill-usb, weact-h743-usb and nrf52840-supermini-usb have room for all). UsbKeyboard, UsbMouse and " +
        "UsbGamepad share one endpoint: they fit together on every one of these boards.");

    /// <summary>A call of a USB class's member that waits for the PC, in what an interrupt handler runs.</summary>
    public static readonly Unsupported UsbClassInHandler = Rule(
        "an interrupt handler cannot wait for the PC to take what a USB class sends (every member of UsbKeyboard, UsbMouse, " +
        "UsbGamepad and UsbMidi but IsConnected, the keyboard's lights and UsbMidi.TryRead)",
        "The USB port cannot answer the PC while a handler runs: set a static volatile field in the handler, and press the " +
        "keys or play the notes in Main.");
}
