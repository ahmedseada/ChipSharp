namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a program that is built with ESP-IDF (it reaches an ESP-IDF feature, Wifi, on a target whose chip file has an
/// <c>"espIdf"</c> block: <see cref="EspIdfRules"/>) cannot have yet, in C# words.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of <paramref name="name"/> (a class of ChipSharp.Hardware, or two of its methods) in a program that uses
    /// <paramref name="features"/> ("Wifi") on <paramref name="target"/>, whose ESP-IDF build has no runtime for it yet
    /// (<paramref name="missing"/>: "I2C buses"). One line per kind, all its places.
    /// </summary>
    public static Unsupported NotInEspIdfBuild(string name, string features, string target, string missing) => Rule(
        $"{name} is not in a program that uses {features} on '{target}' yet: such a program is built with ESP-IDF, and " +
        $"ChipSharp's runtime there has no {missing} yet",
        "They come to the ESP-IDF build in a later Wi-Fi wave (docs/hardware/wifi.md). Until then a program has either: " +
        $"these without {features}, built as before, or {features} without these.");

    /// <summary>
    /// A constant clock of <paramref name="bus"/>'s Open ("I2C", "SPI"), <paramref name="hertz"/>, that <paramref name="target"/>
    /// makes in its freestanding build but not in its ESP-IDF build, a program that uses <paramref name="features"/>
    /// ("Wifi"), which makes <paramref name="lowest"/> to <paramref name="highest"/> Hz (the ESP32's: its buses count
    /// ESP-IDF's 80 MHz APB, not the freestanding build's 40).
    /// </summary>
    public static Unsupported BusClockInEspIdfBuild(string bus, string features, string target, int hertz, int lowest,
        int highest) => Rule(
        $"an {bus} clock of {hertz.ToString(System.Globalization.CultureInfo.InvariantCulture)} Hz is not one '{target}' " +
        $"makes in a program that uses {features}: such a program is built with ESP-IDF, whose {bus} clock is " +
        $"{lowest.ToString(System.Globalization.CultureInfo.InvariantCulture)} to " +
        $"{highest.ToString(System.Globalization.CultureInfo.InvariantCulture)} Hz",
        "ESP-IDF runs the chip's APB, which the bus counts, at 80 MHz, twice the freestanding build's 40 MHz, so the " +
        $"slowest clocks are twice as fast. Use {lowest.ToString(System.Globalization.CultureInfo.InvariantCulture)} Hz " +
        $"or more, or the program without {features}, built as before.");

    /// <summary>
    /// A constant pin of Adc.Input or Adc.Read that is one of ADC2's (<paramref name="pin"/>), in a program that uses the
    /// radio (<paramref name="features"/>: "Wifi", "WifiAccessPoint", "EspNow", or more than one of them) on
    /// <paramref name="target"/>: ADC2 is the radio's while Wi-Fi is on. <paramref name="adc1"/> is ADC1's pins, which
    /// stay; none on a board that leaves a program no pin of ADC1 (the ESP32-CAM, whose analog pins are ADC2's GPIO 13 and
    /// 14: esp32-cam.json's "pinFunctions.adc"), where the hint says so rather than send the program to pins it lacks.
    /// </summary>
    public static Unsupported Adc2WithWifi(string target, string features, int pin, IReadOnlyList<int> adc1) => Rule(
        $"Adc cannot read GPIO {pin} in a program that uses {features} on '{target}': GPIO {pin} is one of ADC2's, and ADC2 " +
        "is the Wi-Fi radio's while Wi-Fi is on",
        "The chip's datasheet says ADC2's channels cannot be used while Wi-Fi is on, and ESP-IDF's ADC driver that \"ADC2 " +
        "is also used by Wi-Fi\". " + (adc1.Count == 0
            ? $"The target '{target}' leaves a program no pin of ADC1, so with {features} a voltage is read another way there: " +
                "an ADC chip on the I2C or SPI bus."
            : $"Use one of ADC1's pins instead: GPIO {string.Join(", ", adc1)}."));
}
