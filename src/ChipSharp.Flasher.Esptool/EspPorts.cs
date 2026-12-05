using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;
using ChipSharp.Image.Esp;

namespace ChipSharp.Flasher.Esptool;

/// <summary>
/// The USB ports of an Espressif devkit, by the chip esptool flashes on it (<c>--chip</c>): the kinds of port it has, the
/// likeliest first, each by its USB ids; what to plug in, for messages; and the name of its reset button.
/// </summary>
/// <param name="Chip">esptool's name of the chip, e.g. "esp32s3".</param>
/// <param name="Board">The devkit, e.g. "ESP32-S3-DevKitC-1".</param>
/// <param name="Kinds">Its ports' kinds, the one to take first first, each with the USB ids (vendor, product) it shows.</param>
/// <param name="PlugIn">What to plug in, for messages.</param>
/// <param name="ResetButton">The button that resets the chip, as the board labels it: RESET, EN, RST.</param>
public sealed record EspBoard(string Chip, string Board, IReadOnlyList<(string Name, (int Vendor, int Product)[] Ids)> Kinds,
    string PlugIn, string ResetButton)
{
    /// <summary>The bridges Espressif's devkits and other ESP32 boards have: Silicon Labs' CP2102N (and CP2102), WCH's CH343, CH340 and CH9102.</summary>
    private static readonly (int Vendor, int Product)[] Bridges = [(0x10c4, 0xea60), (0x1a86, 0x55d3), (0x1a86, 0x7523), (0x1a86, 0x55d4)];

    /// <summary>The chip's own USB Serial/JTAG (Espressif 303A:1001), which is also what the ROM's download mode shows on it.</summary>
    private static readonly (int Vendor, int Product)[] UsbSerialJtag = [(0x303a, 0x1001)];

    /// <summary>
    /// The ESP32-C5-DevKitC-1: the chip's USB Serial/JTAG on the port marked "USB", the devkit's CP2102N bridge on the
    /// one marked "UART" (docs.espressif.com/projects/esp-dev-kits, esp32c5/esp32-c5-devkitc-1, user guide).
    /// </summary>
    public static EspBoard Esp32c5 { get; } = new("esp32c5", "ESP32-C5-DevKitC-1",
        [("USB Serial/JTAG", UsbSerialJtag), ("USB-to-UART bridge", Bridges)],
        "Plug the board in by USB: either USB-C port of the ESP32-C5-DevKitC-1 works, the one marked \"USB\" (the chip's " +
        "own USB Serial/JTAG) or the one marked \"UART\" (a USB-to-UART bridge, which needs its driver: Silicon Labs' " +
        "CP210x)", "RESET");

    /// <summary>
    /// The ESP32-DevKitC: the ESP32 has no USB of its own, so the board's one USB port is its USB-to-UART bridge on UART0,
    /// a CP2102N on Espressif's devkit (10C4:EA60), a CH340 (1A86:7523) or CH9102 (1A86:55D4) on many others
    /// (docs.espressif.com/projects/esp-dev-kits, esp32/esp32-devkitc, user guide: the EN and Boot buttons).
    /// </summary>
    public static EspBoard Esp32 { get; } = new("esp32", "ESP32-DevKitC",
        [("USB-to-UART bridge", Bridges)],
        "Plug the board in by its USB port (the ESP32-DevKitC's USB-to-UART bridge: Silicon Labs' CP2102N, which needs " +
        "its CP210x driver, or WCH's CH340 or CH9102 on other ESP32 boards, which need theirs)", "EN");

    /// <summary>
    /// The ESP32-S3-DevKitC-1: the chip's USB Serial/JTAG on the port marked "USB" (GPIO19 and GPIO20), the devkit's
    /// CP2102N bridge on UART0 on the one marked "UART" (docs.espressif.com/projects/esp-dev-kits, esp32s3/esp32-s3-devkitc-1,
    /// user guide: the RST and Boot buttons).
    /// </summary>
    public static EspBoard Esp32s3 { get; } = new("esp32s3", "ESP32-S3-DevKitC-1",
        [("USB Serial/JTAG", UsbSerialJtag), ("USB-to-UART bridge", Bridges)],
        "Plug the board in by USB: either Micro-USB port of the ESP32-S3-DevKitC-1 works, the one marked \"USB\" (the chip's " +
        "own USB Serial/JTAG) or the one marked \"UART\" (a USB-to-UART bridge, which needs its driver: Silicon Labs' " +
        "CP210x)", "RST");

    /// <summary>
    /// The WEMOS D1 Mini (ESP8266): no USB of its own, its one USB port a CH340 bridge (1A86:7523) on UART0, whose DTR and
    /// RTS reset the chip into the ROM's download mode; its button is marked RST (www.wemos.cc/en/latest/d1/d1_mini.html).
    /// </summary>
    public static EspBoard Esp8266 { get; } = new("esp8266", "D1 Mini",
        [("USB-to-UART bridge", Bridges)],
        "Plug the board in by its USB port (the D1 Mini's CH340 bridge, which needs WCH's CH340 driver on older Windows)",
        "RST");

    /// <summary>
    /// The ESP32-C6 SuperMini: one USB-C port, the chip's own USB Serial/JTAG (GPIO12 and GPIO13), and no USB-to-UART bridge
    /// (espboards.dev, esp32-c6-super-mini: "no USB-to-serial converter chip"); its buttons are BOOT (GPIO9) and RST. Not yet
    /// tried on a real board.
    /// </summary>
    public static EspBoard Esp32c6 { get; } = new("esp32c6", "ESP32-C6 SuperMini",
        [("USB Serial/JTAG", UsbSerialJtag)],
        "Plug the board in by its USB-C port (the ESP32-C6's own USB Serial/JTAG, which needs no driver); if it does not show " +
        "up, hold BOOT while you plug it in, which starts the ROM's download mode", "RST");

    /// <summary>
    /// The ESP32-C3 SuperMini: one USB-C port, the chip's own USB Serial/JTAG (GPIO18 and GPIO19), and no USB-to-UART bridge
    /// (RandomNerdTutorials, getting-started-esp32-c3-super-mini: "USB-C, supports USB CDC"; arduino-esp32's
    /// nologo_esp32c3_super_mini variant); its buttons are BOOT (GPIO9) and RST. Not yet tried on a real board.
    /// </summary>
    public static EspBoard Esp32c3 { get; } = new("esp32c3", "ESP32-C3 SuperMini",
        [("USB Serial/JTAG", UsbSerialJtag)],
        "Plug the board in by its USB-C port (the ESP32-C3's own USB Serial/JTAG, which needs no driver); if it does not show " +
        "up, hold BOOT while you plug it in, which starts the ROM's download mode", "RST");

    public static IReadOnlyList<EspBoard> All { get; } = [Esp32c5, Esp32, Esp32s3, Esp8266, Esp32c6, Esp32c3];

    /// <summary>The devkit of the chip esptool calls <paramref name="chip"/>; a board with the chip's USB Serial/JTAG and a bridge when ChipSharp has none.</summary>
    public static EspBoard For(string chip) =>
        All.FirstOrDefault(board => string.Equals(board.Chip, chip, StringComparison.OrdinalIgnoreCase))
        ?? new EspBoard(chip, $"{chip} board", [("USB Serial/JTAG", UsbSerialJtag), ("USB-to-UART bridge", Bridges)],
            "Plug the board in by USB", "RESET");
}

/// <summary>Which of this computer's serial ports (<see cref="SerialPorts.List"/>) an ESP32 board is on.</summary>
public static class EspPorts
{
    /// <summary>What to plug in, for messages: the ESP32-C5-DevKitC-1's.</summary>
    public static string PlugIn => EspBoard.Esp32c5.PlugIn;

    /// <summary>The port of the ESP32-C5-DevKitC-1 (<see cref="Choose(IReadOnlyList{SerialPortInfo}, EspBoard)"/>).</summary>
    public static string Choose(IReadOnlyList<SerialPortInfo> ports) => Choose(ports, EspBoard.Esp32c5);

    /// <summary>
    /// The port to flash <paramref name="board"/> through: the one port with the ids of its first kind of port (the
    /// chip's USB Serial/JTAG, where it has one), else of the next (a UART bridge's). More than one of a kind is an error
    /// that lists them (say which with --port); none, an error that says what to plug in.
    /// </summary>
    public static string Choose(IReadOnlyList<SerialPortInfo> ports, EspBoard board)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(board);

        foreach (var (_, ids) in board.Kinds)
        {
            var found = ports.Where(port => port.VendorId is { } v && ids.Contains((v, port.ProductId ?? -1))).ToList();
            if (found.Count == 1)
            {
                return found[0].Name;
            }

            if (found.Count > 1)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"{found.Count} serial ports look like an ESP32 board's: {string.Join(", ", found)}. Say which is the " +
                    $"board's with --port, e.g. --port {found[0].Name}."));
            }
        }

        var chip = EspChip.All.FirstOrDefault(c => string.Equals(c.Esptool, board.Chip, StringComparison.OrdinalIgnoreCase))?.Name
            ?? board.Chip;
        throw new ChipSharpException(ports.Count == 0
            ? $"No serial port was found. {board.PlugIn}, or give its port with --port (e.g. --port {SerialPorts.Example})."
            : $"None of the serial ports looks like an {chip} board's: {string.Join(", ", ports)}. {board.PlugIn}, or give " +
              $"its port with --port, e.g. --port {ports[^1].Name}.");
    }
}
