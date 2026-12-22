namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of Wi-Fi (see <see cref="WifiRules"/>), in C# words: the heading says what the program
/// needs and why the target does not give it.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>A call of ChipSharp.Hardware.Wifi on a target with no radio: "the target 'uno' has none".</summary>
    public static Unsupported NoWifi(string target) => Rule(
        $"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has none",
        $"Build the program for a target that has it: the PC (-t host), whose Wifi is the PC's own connection, or an " +
        $"ESP32 board ({EspIdfBoards}), where a program that uses Wifi is built with ESP-IDF. {Modem}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Wifi on a target whose radio ChipSharp does not drive yet (the target file's
    /// <c>"wifi": { "radio": ... }</c>, with <c>"wifi": false</c> among its capabilities and no <c>"espIdf"</c> block
    /// that turns it on): the Pico W's, since Wi-Fi wave 2's D2 gave the ESP32-C3, C6 and C5 theirs. It says what is
    /// planned (the Pico W's CYW43439, the Wi-Fi study's route 3), where Wifi runs now (the ESP32 chips' boards: the S3's
    /// and the ESP32's since wave 1 and D1, the C3's, C6's and C5's since D2), and the modem meanwhile.
    /// </summary>
    public static Unsupported WifiRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has a radio ({radio}), which ChipSharp does not " +
        "drive yet",
        "Planned: the Pico W's CYW43439, after the ESP32 chips. The ESP32-S3, ESP32, ESP32-C3, C6 and C5 have Wifi now: " +
        $"build for one of their boards ({EspIdfBoards}), where a program that uses Wifi is built with ESP-IDF. {Modem}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Wifi on a target whose radio ChipSharp does not drive, with no plan to (the target
    /// file's <c>"wifi": { "radio": ..., "planned": false }</c>): the ESP8266's, the only one, so the hint is for its
    /// boards. It says where Wifi runs, and the modem with its limit there; no "yet", as nothing is decided.
    /// </summary>
    public static Unsupported WifiRadioNotPlanned(string target, string radio) => Rule(
        $"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has a radio ({radio}), which ChipSharp does not " +
        "drive",
        "Wifi runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses it " +
        "is built with ESP-IDF, and on the PC (-t host, the PC's own connection). On this board, an ESP-01S or another " +
        "ESP-AT modem on the serial port has Wifi's four members: ChipSharp.Components.EspAt (or EspAtCore, an IWifi). " +
        ModemOnConsolePort);

    /// <summary>
    /// What a modem means on the ESP8266, whose one serial port that also receives, UART0, is the console's
    /// (docs/components/radio-parts.md, "One port for the console and the modem"). <see cref="NetRadioNotPlanned"/> ends
    /// with it too.
    /// </summary>
    private const string ModemOnConsolePort = "That port, the only one here that also receives, is the console's too: the " +
        "modem takes each line the program prints for a command, so print little, and never text that came from the " +
        "network (docs/components/radio-parts.md).";

    /// <summary>
    /// Wifi.Connect or Wifi.Disconnect in what an interrupt handler runs: they wait for the network (Interrupts.Waits),
    /// whose events cannot come while a handler runs.
    /// </summary>
    public static readonly Unsupported WifiInHandler = Rule(
        "an interrupt handler cannot wait for the Wi-Fi network (Wifi.Connect, Wifi.Disconnect)",
        "Connect waits for an address, up to its timeout, and Disconnect until the network is left, and the network's " +
        "events cannot come while a handler runs: set a static volatile field in the handler and call them in Main. " +
        "Wifi.IsConnected and Wifi.Address do not wait, and a handler may read them.");

    /// <summary>
    /// The boards whose programs that use Wifi (or Net) are built with ESP-IDF, one of each chip: the ESP32-S3's (wave 1),
    /// the ESP32's (D1), the ESP32-C3's, C6's and C5's (D2).
    /// </summary>
    private const string EspIdfBoards = "-t esp32s3-devkitc, -t esp32-devkitc, -t esp32c3-supermini, -t esp32c6-supermini, -t esp32c5-devkitc";

    /// <summary>The ESP-AT modem, which any board with a serial port has meanwhile.</summary>
    private const string Modem = "On this board, an ESP-AT modem on a serial port has Wifi's four members: " +
        "ChipSharp.Components.EspAt (or EspAtCore, an IWifi).";
}
