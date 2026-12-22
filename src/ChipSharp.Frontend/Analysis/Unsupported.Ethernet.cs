namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of the board's own Ethernet port (see <see cref="EthernetRules"/>), in C# words: the
/// heading says what the program needs and why the target does not give it, the hint where Ethernet runs and the W5500
/// meanwhile.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// The boards whose file names their Ethernet port: the ESP32's (<c>"espIdf.ethernet"</c>, native Ethernet A) and the
    /// STM32H743's (<c>"ethernet"</c>, under lwIP: native Ethernet B).
    /// </summary>
    private const string EthernetBoards = "-t wt32-eth01, -t olimex-esp32-poe, -t nucleo-h743zi2, -t weact-h743-lan8720";

    /// <summary>
    /// A call of ChipSharp.Hardware.Ethernet on a target whose file names no Ethernet port of its own: every board but
    /// the ESP32 boards with one. It says where Ethernet runs, and the W5500 module, which any board with an SPI bus has.
    /// </summary>
    public static Unsupported NoEthernet(string target) => Rule(
        $"ChipSharp.Hardware.Ethernet needs the board's own Ethernet port, and the target '{target}' has none",
        $"Build the program for a board with one ({EthernetBoards}): the ESP32's through ESP-IDF, the STM32H743's through " +
        "lwIP. On this board, a W5500 module on an SPI bus has Net's members, with DHCP or a fixed address: " +
        "ChipSharp.Components.W5500 (docs/components/ethernet.md).");

    /// <summary>
    /// Wifi, WifiAccessPoint, EspNow, Ble or BleSerial beside Ethernet on a board whose ESP32 makes the Ethernet's 50 MHz
    /// clock (<c>"espIdf.ethernet.clock": { "mode": "out" }</c>: the Olimex ESP32-POE's GPIO 17): ESP-IDF's
    /// esp_eth_mac_esp.h says, of EMAC_CLK_OUT, "ESP32 Errata: If you want the Ethernet to work with Wi-Fi or BT, don't
    /// select ESP32 as RMII CLK output as it would result in clock instability".
    /// </summary>
    public static Unsupported EthernetClockBesideRadio(string target, int clockPin) => Rule(
        $"Wi-Fi and Bluetooth LE cannot run beside Ethernet on the target '{target}', whose ESP32 makes the Ethernet's " +
        $"clock (GPIO {clockPin})",
        "Espressif's errata: with the ESP32's own clock out to the PHY, Ethernet is unstable beside Wi-Fi or Bluetooth " +
        "(ESP-IDF v6.1.1, esp_eth_mac_esp.h, EMAC_CLK_OUT). Use Ethernet alone on this board, or a board whose PHY has " +
        "its own oscillator (-t wt32-eth01).");

    /// <summary>
    /// Ethernet.Connect or Ethernet.Disconnect in what an interrupt handler runs: they wait for the port
    /// (Interrupts.Waits), whose driver's events cannot come while a handler runs.
    /// </summary>
    public static readonly Unsupported EthernetInHandler = Rule(
        "an interrupt handler cannot wait for the Ethernet port (Ethernet.Connect, Ethernet.Disconnect)",
        "Connect waits for the cable's link and an address, up to its timeout, and Disconnect until the port has " +
        "stopped, and the port's events cannot come while a handler runs: set a static volatile field in the handler " +
        "and call them in Main. Ethernet.IsConnected and Ethernet.Address do not wait, and a handler may read them.");
}
