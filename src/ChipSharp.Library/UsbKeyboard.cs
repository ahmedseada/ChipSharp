namespace ChipSharp.Library;

/// <summary>
/// ChipSharp's C# for <see cref="ChipSharp.Hardware.UsbKeyboard"/>: the keys checked and handed to the runtime as their
/// usage numbers (HID Usage Tables 1.5, section 10), and text made into keys on the US English layout.
/// </summary>
[Substitute(typeof(ChipSharp.Hardware.UsbKeyboard))]
internal static class UsbKeyboard
{
    private const int FirstKey = (int)UsbKey.A;
    private const int LastKey = (int)UsbKey.F24;
    private const int FirstModifier = (int)UsbKey.LeftControl;
    private const int LastModifier = (int)UsbKey.RightWindows;
    private const byte Shift = 128;

    /// <summary>
    /// The key for each printable ASCII character, space to ~, on the US English layout, with <see cref="Shift"/> when it
    /// takes Shift: HID Usage Tables 1.5, section 10, names each key by the two characters it has there
    /// ("Keyboard 1 and !").
    /// </summary>
    private static ReadOnlySpan<byte> Keys =>
    [
        44, Shift + 30, Shift + 52, Shift + 32, Shift + 33, Shift + 34, Shift + 36, 52, // space ! " # $ % & '
        Shift + 38, Shift + 39, Shift + 37, Shift + 46, 54, 45, 55, 56,                 // ( ) * + , - . /
        39, 30, 31, 32, 33, 34, 35, 36, 37, 38,                                         // 0 to 9
        Shift + 51, 51, Shift + 54, 46, Shift + 55, Shift + 56, Shift + 31,             // : ; < = > ? @
        Shift + 4, Shift + 5, Shift + 6, Shift + 7, Shift + 8, Shift + 9, Shift + 10,   // A to G
        Shift + 11, Shift + 12, Shift + 13, Shift + 14, Shift + 15, Shift + 16,         // H to M
        Shift + 17, Shift + 18, Shift + 19, Shift + 20, Shift + 21, Shift + 22,         // N to S
        Shift + 23, Shift + 24, Shift + 25, Shift + 26, Shift + 27, Shift + 28, Shift + 29, // T to Z
        47, 49, 48, Shift + 35, Shift + 45, 53,                                         // [ \ ] ^ _ `
        4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16,                                   // a to m
        17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29,                             // n to z
        Shift + 47, Shift + 49, Shift + 48, Shift + 53,                                 // { | } ~
    ];

    public static bool IsConnected => ChipRuntime.UsbKeyboardConnected();

    public static bool NumLock => (ChipRuntime.UsbKeyboardLights() & 1) != 0;

    public static bool CapsLock => (ChipRuntime.UsbKeyboardLights() & 2) != 0;

    public static bool ScrollLock => (ChipRuntime.UsbKeyboardLights() & 4) != 0;

    public static void Press(UsbKey key) => ChipRuntime.UsbKeyboardKey(Usage((int)key, "key"), true);

    public static void Release(UsbKey key) => ChipRuntime.UsbKeyboardKey(Usage((int)key, "key"), false);

    public static void ReleaseAll() => ChipRuntime.UsbKeyboardRelease();

    public static void Tap(UsbKey key) => ChipRuntime.UsbKeyboardTap(Usage((int)key, "key"), false);

    public static void Tap(UsbKey modifier, UsbKey key)
    {
        var held = Usage((int)modifier, "modifier");
        var usage = Usage((int)key, "key");
        ChipRuntime.UsbKeyboardKey(held, true);
        ChipRuntime.UsbKeyboardTap(usage, false);
        ChipRuntime.UsbKeyboardKey(held, false);
    }

    // the string's characters one by one: a span over it would be made on the heap
    public static void Type(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Check(text[i]);
        }

        for (var i = 0; i < text.Length; i++)
        {
            Tap(text[i]);
        }
    }

    public static void Type(ReadOnlySpan<char> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Check(text[i]);
        }

        for (var i = 0; i < text.Length; i++)
        {
            Tap(text[i]);
        }
    }

    /// <summary>Stops the program with an exception's message when <paramref name="character"/> has no key.</summary>
    private static void Check(char character)
    {
        if (KeyOf(character) == 0 && character != '\r')
        {
            Runtime.Throw("System.ArgumentException", "UsbKeyboard.Type types the printable ASCII characters, \\n " +
                "(Enter) and \\t (Tab), on a PC set to the US English keyboard layout.", "text");
        }
    }

    private static void Tap(char character)
    {
        var key = KeyOf(character);
        if (key != 0)
        {
            ChipRuntime.UsbKeyboardTap(key & ~Shift, (key & Shift) != 0);
        }
    }

    /// <summary>The key of <paramref name="character"/>, with <see cref="Shift"/> when it takes it; 0 for none.</summary>
    private static int KeyOf(char character) => character switch
    {
        >= ' ' and <= '~' => Keys[character - ' '],
        '\n' => (int)UsbKey.Enter,
        '\t' => (int)UsbKey.Tab,
        _ => 0,
    };

    /// <summary><paramref name="key"/>, a key's usage number; any other number stops the program with an exception's message.</summary>
    private static int Usage(int key, string parameter)
    {
        if (key < FirstKey || key > LastModifier || (key > LastKey && key < FirstModifier))
        {
            Runtime.ThrowValue("This is no key of UsbKey.", parameter, key);
        }

        return key;
    }
}

/// <summary><see cref="ChipSharp.Hardware.UsbKey"/>, with its values. Keep the two lists the same.</summary>
[Substitute(typeof(ChipSharp.Hardware.UsbKey))]
internal enum UsbKey
{
    A = 4,
    B = 5,
    C = 6,
    D = 7,
    E = 8,
    F = 9,
    G = 10,
    H = 11,
    I = 12,
    J = 13,
    K = 14,
    L = 15,
    M = 16,
    N = 17,
    O = 18,
    P = 19,
    Q = 20,
    R = 21,
    S = 22,
    T = 23,
    U = 24,
    V = 25,
    W = 26,
    X = 27,
    Y = 28,
    Z = 29,
    D1 = 30,
    D2 = 31,
    D3 = 32,
    D4 = 33,
    D5 = 34,
    D6 = 35,
    D7 = 36,
    D8 = 37,
    D9 = 38,
    D0 = 39,
    Enter = 40,
    Escape = 41,
    Backspace = 42,
    Tab = 43,
    Space = 44,
    Minus = 45,
    Equal = 46,
    LeftBracket = 47,
    RightBracket = 48,
    Backslash = 49,
    NonUsHash = 50,
    Semicolon = 51,
    Quote = 52,
    Backquote = 53,
    Comma = 54,
    Period = 55,
    Slash = 56,
    CapsLock = 57,
    F1 = 58,
    F2 = 59,
    F3 = 60,
    F4 = 61,
    F5 = 62,
    F6 = 63,
    F7 = 64,
    F8 = 65,
    F9 = 66,
    F10 = 67,
    F11 = 68,
    F12 = 69,
    PrintScreen = 70,
    ScrollLock = 71,
    Pause = 72,
    Insert = 73,
    Home = 74,
    PageUp = 75,
    Delete = 76,
    End = 77,
    PageDown = 78,
    Right = 79,
    Left = 80,
    Down = 81,
    Up = 82,
    NumLock = 83,
    KeypadDivide = 84,
    KeypadMultiply = 85,
    KeypadSubtract = 86,
    KeypadAdd = 87,
    KeypadEnter = 88,
    Keypad1 = 89,
    Keypad2 = 90,
    Keypad3 = 91,
    Keypad4 = 92,
    Keypad5 = 93,
    Keypad6 = 94,
    Keypad7 = 95,
    Keypad8 = 96,
    Keypad9 = 97,
    Keypad0 = 98,
    KeypadDecimal = 99,
    NonUsBackslash = 100,
    Menu = 101,
    F13 = 104,
    F14 = 105,
    F15 = 106,
    F16 = 107,
    F17 = 108,
    F18 = 109,
    F19 = 110,
    F20 = 111,
    F21 = 112,
    F22 = 113,
    F23 = 114,
    F24 = 115,
    LeftControl = 224,
    LeftShift = 225,
    LeftAlt = 226,
    LeftWindows = 227,
    RightControl = 228,
    RightShift = 229,
    RightAlt = 230,
    RightWindows = 231,
}
