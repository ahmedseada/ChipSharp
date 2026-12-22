namespace ChipSharp.Hardware;

/// <summary>
/// The board as a USB keyboard: the program presses keys on the PC (or phone, or anything that takes a USB keyboard) the
/// board is plugged into. The console's serial port stays beside it, on the same cable.
/// <code>
/// Pin.Input(14, Pull.Up);                             // a button from GPIO 14 to GND
/// while (true)
/// {
///     while (Pin.Read(14)) { }                        // wait for the button: never type on its own at power-up
///     UsbKeyboard.Type("Hello from ChipSharp\n");     // US layout
///     UsbKeyboard.Tap(UsbKey.LeftControl, UsbKey.S);  // Ctrl+S
///     while (!Pin.Read(14)) { }                       // let go
///     Timing.DelayMilliseconds(50);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>What it types goes to whatever window has the focus</b>, as with any keyboard. Let a program type only when someone
/// asks for it (a button, a command on the console), never on its own at power-up: a board that types as soon as it is
/// plugged in is hard to stop, and to flash again.
/// </para>
/// <para>
/// <b>The layout.</b> USB sends keys, not letters: which letter a key gives is the PC's choice. <see cref="Type(string)"/>
/// presses the keys that give the text on a PC set to the <b>US English (QWERTY) layout</b>. On another layout other
/// letters appear (on a German one Y and Z change places and most signs are elsewhere). <see cref="UsbKey"/>'s names are
/// the US layout's too: the key where that one has the letter.
/// </para>
/// <para>
/// Each change is a report the PC takes at its next look, every 4 ms, so a letter takes about 8 ms. A call waits until the
/// change before it is on its way: so the PC sees every press and every release. When the PC takes nothing (it is asleep),
/// a call waits 0.1 s at most; the keys held are then as the program last had them once it wakes. Before a PC has set the
/// device up (<see cref="IsConnected"/>), a call does nothing. Every key is let go when the program ends or fails.
/// </para>
/// <para>
/// It needs a board whose console is the chip's own USB port, and <c>chipsharp check</c> refuses it on any other:
/// pico-usb, rp2350-zero-usb, bluepill-usb, blackpill-f411-usb, weact-h743-usb, nrf52840-supermini-usb. A keyboard, a
/// <see cref="UsbMouse"/> and a <see cref="UsbGamepad"/> share one endpoint, so a program may have all three. Six keys at
/// once, beside Ctrl, Shift, Alt and Windows; a seventh is left out. It is not a boot keyboard: a PC's firmware set-up
/// may not see it. Native code only; not yet tried on a real board. docs/hardware/usb-devices.md says more, with the USB
/// ids and what they may be used for.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class UsbKeyboard
{
    /// <summary>True while a PC has set the USB device up: keys pressed reach it.</summary>
    public static bool IsConnected => throw ChipOnly.Method("UsbKeyboard.IsConnected");

    /// <summary>
    /// Holds <paramref name="key"/> down until <see cref="Release"/> or <see cref="ReleaseAll"/>; the PC repeats it
    /// meanwhile, as any key held. One that is down already stays down.
    /// </summary>
    public static void Press(UsbKey key) => throw ChipOnly.Method("UsbKeyboard.Press");

    /// <summary>Lets <paramref name="key"/> go; one that is not down changes nothing.</summary>
    public static void Release(UsbKey key) => throw ChipOnly.Method("UsbKeyboard.Release");

    /// <summary>Lets every key go.</summary>
    public static void ReleaseAll() => throw ChipOnly.Method("UsbKeyboard.ReleaseAll");

    /// <summary>Presses <paramref name="key"/> once and lets it go.</summary>
    public static void Tap(UsbKey key) => throw ChipOnly.Method("UsbKeyboard.Tap");

    /// <summary>
    /// A shortcut: holds <paramref name="modifier"/> (<see cref="UsbKey.LeftControl"/>, say), presses
    /// <paramref name="key"/> once, and lets both go.
    /// </summary>
    public static void Tap(UsbKey modifier, UsbKey key) => throw ChipOnly.Method("UsbKeyboard.Tap");

    /// <summary>
    /// Types <paramref name="text"/> on a PC set to the US English layout: the printable ASCII characters, <c>\n</c> as
    /// Enter and <c>\t</c> as Tab; <c>\r</c> is left out, so that both kinds of line ending are one Enter. A text with any
    /// other character is an <see cref="ArgumentException"/>, before a key is pressed.
    /// </summary>
    public static void Type(string text) => throw ChipOnly.Method("UsbKeyboard.Type");

    /// <summary>Types <paramref name="text"/> as <see cref="Type(string)"/> does: characters on the stack, no string.</summary>
    public static void Type(ReadOnlySpan<char> text) => throw ChipOnly.Method("UsbKeyboard.Type");

    /// <summary>True while the PC has Num Lock on (the keyboard's light, which the PC sets).</summary>
    public static bool NumLock => throw ChipOnly.Method("UsbKeyboard.NumLock");

    /// <summary>True while the PC has Caps Lock on: letters then come out in the other case, <see cref="Type(string)"/>'s too.</summary>
    public static bool CapsLock => throw ChipOnly.Method("UsbKeyboard.CapsLock");

    /// <summary>True while the PC has Scroll Lock on.</summary>
    public static bool ScrollLock => throw ChipOnly.Method("UsbKeyboard.ScrollLock");
}

/// <summary>
/// A key of <see cref="UsbKeyboard"/>, by what it is on a US English keyboard. The values are the keys' usage numbers on
/// the Keyboard/Keypad page of the HID Usage Tables 1.5, section 10
/// (https://www.usb.org/sites/default/files/hut1_5.pdf).
/// </summary>
public enum UsbKey
{
    /// <summary>The letter A.</summary>
    A = 4,

    /// <summary>The letter B.</summary>
    B = 5,

    /// <summary>The letter C.</summary>
    C = 6,

    /// <summary>The letter D.</summary>
    D = 7,

    /// <summary>The letter E.</summary>
    E = 8,

    /// <summary>The letter F.</summary>
    F = 9,

    /// <summary>The letter G.</summary>
    G = 10,

    /// <summary>The letter H.</summary>
    H = 11,

    /// <summary>The letter I.</summary>
    I = 12,

    /// <summary>The letter J.</summary>
    J = 13,

    /// <summary>The letter K.</summary>
    K = 14,

    /// <summary>The letter L.</summary>
    L = 15,

    /// <summary>The letter M.</summary>
    M = 16,

    /// <summary>The letter N.</summary>
    N = 17,

    /// <summary>The letter O.</summary>
    O = 18,

    /// <summary>The letter P.</summary>
    P = 19,

    /// <summary>The letter Q.</summary>
    Q = 20,

    /// <summary>The letter R.</summary>
    R = 21,

    /// <summary>The letter S.</summary>
    S = 22,

    /// <summary>The letter T.</summary>
    T = 23,

    /// <summary>The letter U.</summary>
    U = 24,

    /// <summary>The letter V.</summary>
    V = 25,

    /// <summary>The letter W.</summary>
    W = 26,

    /// <summary>The letter X.</summary>
    X = 27,

    /// <summary>The letter Y.</summary>
    Y = 28,

    /// <summary>The letter Z.</summary>
    Z = 29,

    /// <summary>1 and !, in the row above the letters (as .NET's ConsoleKey names these).</summary>
    D1 = 30,

    /// <summary>2 and @.</summary>
    D2 = 31,

    /// <summary>3 and #.</summary>
    D3 = 32,

    /// <summary>4 and $.</summary>
    D4 = 33,

    /// <summary>5 and %.</summary>
    D5 = 34,

    /// <summary>6 and ^.</summary>
    D6 = 35,

    /// <summary>7 and &amp;.</summary>
    D7 = 36,

    /// <summary>8 and *.</summary>
    D8 = 37,

    /// <summary>9 and (.</summary>
    D9 = 38,

    /// <summary>0 and ).</summary>
    D0 = 39,

    /// <summary>Enter.</summary>
    Enter = 40,

    /// <summary>Esc.</summary>
    Escape = 41,

    /// <summary>Backspace: the character before the cursor.</summary>
    Backspace = 42,

    /// <summary>Tab.</summary>
    Tab = 43,

    /// <summary>The space bar.</summary>
    Space = 44,

    /// <summary>- and _.</summary>
    Minus = 45,

    /// <summary>= and +.</summary>
    Equal = 46,

    /// <summary>[ and {.</summary>
    LeftBracket = 47,

    /// <summary>] and }.</summary>
    RightBracket = 48,

    /// <summary>\ and |.</summary>
    Backslash = 49,

    /// <summary>The key beside Enter on keyboards that are not US ones (# and ~ on a British one).</summary>
    NonUsHash = 50,

    /// <summary>; and :.</summary>
    Semicolon = 51,

    /// <summary>' and ".</summary>
    Quote = 52,

    /// <summary>` and ~.</summary>
    Backquote = 53,

    /// <summary>, and &lt;.</summary>
    Comma = 54,

    /// <summary>. and &gt;.</summary>
    Period = 55,

    /// <summary>/ and ?.</summary>
    Slash = 56,

    /// <summary>Caps Lock.</summary>
    CapsLock = 57,

    /// <summary>F1.</summary>
    F1 = 58,

    /// <summary>F2.</summary>
    F2 = 59,

    /// <summary>F3.</summary>
    F3 = 60,

    /// <summary>F4.</summary>
    F4 = 61,

    /// <summary>F5.</summary>
    F5 = 62,

    /// <summary>F6.</summary>
    F6 = 63,

    /// <summary>F7.</summary>
    F7 = 64,

    /// <summary>F8.</summary>
    F8 = 65,

    /// <summary>F9.</summary>
    F9 = 66,

    /// <summary>F10.</summary>
    F10 = 67,

    /// <summary>F11.</summary>
    F11 = 68,

    /// <summary>F12.</summary>
    F12 = 69,

    /// <summary>Print Screen.</summary>
    PrintScreen = 70,

    /// <summary>Scroll Lock.</summary>
    ScrollLock = 71,

    /// <summary>Pause.</summary>
    Pause = 72,

    /// <summary>Insert.</summary>
    Insert = 73,

    /// <summary>Home.</summary>
    Home = 74,

    /// <summary>Page Up.</summary>
    PageUp = 75,

    /// <summary>Delete: the character after the cursor.</summary>
    Delete = 76,

    /// <summary>End.</summary>
    End = 77,

    /// <summary>Page Down.</summary>
    PageDown = 78,

    /// <summary>The right arrow.</summary>
    Right = 79,

    /// <summary>The left arrow.</summary>
    Left = 80,

    /// <summary>The down arrow.</summary>
    Down = 81,

    /// <summary>The up arrow.</summary>
    Up = 82,

    /// <summary>Num Lock.</summary>
    NumLock = 83,

    /// <summary>/ on the number pad.</summary>
    KeypadDivide = 84,

    /// <summary>* on the number pad.</summary>
    KeypadMultiply = 85,

    /// <summary>- on the number pad.</summary>
    KeypadSubtract = 86,

    /// <summary>+ on the number pad.</summary>
    KeypadAdd = 87,

    /// <summary>Enter on the number pad.</summary>
    KeypadEnter = 88,

    /// <summary>1 on the number pad (End with Num Lock off).</summary>
    Keypad1 = 89,

    /// <summary>2 on the number pad (Down).</summary>
    Keypad2 = 90,

    /// <summary>3 on the number pad (Page Down).</summary>
    Keypad3 = 91,

    /// <summary>4 on the number pad (Left).</summary>
    Keypad4 = 92,

    /// <summary>5 on the number pad.</summary>
    Keypad5 = 93,

    /// <summary>6 on the number pad (Right).</summary>
    Keypad6 = 94,

    /// <summary>7 on the number pad (Home).</summary>
    Keypad7 = 95,

    /// <summary>8 on the number pad (Up).</summary>
    Keypad8 = 96,

    /// <summary>9 on the number pad (Page Up).</summary>
    Keypad9 = 97,

    /// <summary>0 on the number pad (Insert).</summary>
    Keypad0 = 98,

    /// <summary>. on the number pad (Delete).</summary>
    KeypadDecimal = 99,

    /// <summary>The key between the left Shift and Z on keyboards that are not US ones.</summary>
    NonUsBackslash = 100,

    /// <summary>The menu key, beside the right Ctrl: the context menu.</summary>
    Menu = 101,

    /// <summary>F13: few keyboards have F13 to F24, so they suit shortcuts of a program's own.</summary>
    F13 = 104,

    /// <summary>F14.</summary>
    F14 = 105,

    /// <summary>F15.</summary>
    F15 = 106,

    /// <summary>F16.</summary>
    F16 = 107,

    /// <summary>F17.</summary>
    F17 = 108,

    /// <summary>F18.</summary>
    F18 = 109,

    /// <summary>F19.</summary>
    F19 = 110,

    /// <summary>F20.</summary>
    F20 = 111,

    /// <summary>F21.</summary>
    F21 = 112,

    /// <summary>F22.</summary>
    F22 = 113,

    /// <summary>F23.</summary>
    F23 = 114,

    /// <summary>F24.</summary>
    F24 = 115,

    /// <summary>The left Ctrl.</summary>
    LeftControl = 224,

    /// <summary>The left Shift.</summary>
    LeftShift = 225,

    /// <summary>The left Alt (Option on a Mac).</summary>
    LeftAlt = 226,

    /// <summary>The left Windows key (Command on a Mac).</summary>
    LeftWindows = 227,

    /// <summary>The right Ctrl.</summary>
    RightControl = 228,

    /// <summary>The right Shift.</summary>
    RightShift = 229,

    /// <summary>The right Alt (AltGr on many layouts).</summary>
    RightAlt = 230,

    /// <summary>The right Windows key.</summary>
    RightWindows = 231,
}
