using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A device an --i2c or --spi puts on a bus: which bus, the device, its address (I2C), what follows '@' (a DS1307's date,
/// an AS5600's magnet), its pin (SPI: a latch or chip select), what follows '=' (a file of its bytes, a disk image, a
/// part's values that change with time, a CAN or LoRa node's settings), and an SPI part's pins in order (SpiParts).
/// </summary>
public sealed record BusDevice(string Kind, int Bus, string Device, int? Address = null, string? At = null, string? Pin = null,
    string? File = null, IReadOnlyList<string?>? Pins = null);

/// <summary>An --adc: the voltage on an analog input from the start or from a time on; a reading when it gave one.</summary>
public sealed record AnalogInput(string Pin, double? Volts, int? Reading, double? AtMilliseconds);

/// <summary>An --adc for a device's input (an ADS1115's: 0x48:A0=1.25V): its address, the channel, the volts, the time or none.</summary>
public sealed record DeviceAnalogInput(int Address, int Channel, double Volts, double? AtMilliseconds);

/// <summary>
/// The simulated devices chipsim puts on a chip's buses: tools/rp2040-sim/devices/catalog.mjs (with the devices it imports)
/// in C#, with the same names, options and lines, for every chip (chipsim's, and rp2040-sim's, rp2350-sim's and
/// avr-sim's in time):
/// <code>
/// --i2c &lt;bus&gt;:&lt;address&gt;=&lt;device&gt;     a device at an address (0x68 or 104) on an I2C bus:
///                                      mpu6050   accelerometer and gyroscope (Sensors.cs)
///                                      bmp280    pressure and temperature (Sensors.cs)
///                                      lcd1602   a 16x2 character LCD on a PCF8574 backpack (Lcd.cs)
///                                      lcd2004   the same, 20x4
///                                      stuck     a device that holds the clock low for ever once addressed
///                                      ds1307[@&lt;date&gt;]  a real-time clock (Ds1307.cs), from the PC's time, or from a
///                                                date (2026-11-27T18:00:00), or halted (@halted)
///                                      as5600[@&lt;raw angle&gt;|@none|@weak|@strong]  a magnetic angle sensor
///                                                (As5600.cs): its magnet still at a raw angle (0 to 4095), or missing,
///                                                too weak, too strong
///                                      mb85rc04|mb85rc16|mb85rc64|mb85rc256|mb85rc512|mb85rc1m  an I2C FRAM (Mb85rc.cs),
///                                                at its base address
///                                      ads1115   a 16-bit analog-to-digital converter (Ads1115.cs), its inputs'
///                                                voltages from --adc &lt;address&gt;:A&lt;n&gt;=&lt;volts&gt;V[@&lt;ms&gt;ms]
///                                      qmc5883l[@overflow], hmc5883l[@overflow]  compasses (Compasses.cs)
///                                      adxl345   an accelerometer; ina226[@overflow]  a power monitor; max17048  a
///                                                LiPo fuel gauge (MotionPower.cs)
///                                      mcp9808, lm75[@half], sht4x, bmp180  temperature (humidity, pressure) sensors
///                                                (Temperature.cs)
///                                      tcs34725, apds9960[@up|@down|@left|@right]  colour (and proximity, gesture)
///                                                sensors; max30102[@&lt;beats a minute&gt;]  a pulse sensor;
///                                                vl53l0x[@&lt;mm&gt;|@none]  a distance sensor (Optical.cs)
///                                      pcf8563[@&lt;date&gt;|@halted]  a real-time clock; mcp4725  a 12-bit DAC;
///                                                mpr121[@&lt;touched electrodes&gt;|@overcurrent]  a touch controller;
///                                                pcf8575[@&lt;pins held low&gt;]  a 16-bit I/O expander (IoParts.cs)
///                                      scd4x[@fast|@badcrc], sgp30[@badcrc], ens160[@warm|@new|@invalid|@nomisr|@noise]
///                                                air sensors (Air.cs)
///                                      mlx90614[@badpec|@flag]  an infrared thermometer; veml7700[@&lt;lux&gt;],
///                                                ltr390[@&lt;lux&gt;:&lt;UV index x 100&gt;]  light sensors (LightHeat.cs)
///                                      mpu9250[@6500|@overflow], bno055[@running|@failed|@reset]  motion sensors
///                                                (MotionFusion.cs)
///                                      pn532[@&lt;a card&gt;]  an NFC reader and what it is held to (Pn532.cs)
///                                      ht16k33[@&lt;rows|matrix|digits&gt;[-k&lt;line&gt;:&lt;key&gt;]...]  an LED driver with key scan
///                                                (Ht16k33.cs): its memory as COM lines, an 8x8 matrix backpack or a
///                                                4-digit backpack, and keys held from the start
///                                      ssd1309[=&lt;file.png&gt;], ssd1327[=&lt;file.png&gt;]  a 128x64 OLED and a 128x128 greyscale
///                                                one (Oleds.cs): their state and rows of text, and a file for the
///                                                picture at the end of the run
/// --spi &lt;bus&gt;=&lt;device&gt;[@&lt;pin&gt;][=&lt;file or values&gt;]   a device on an SPI bus:
///                                      74hc595@&lt;latch pin&gt;   a shift register (SpiBus.cs)
///                                      loopback[@&lt;chip select pin&gt;]   RX wired to TX; with a pin, only while the
///                                      program holds that pin low
///                                      w25q16|w25q32|w25q64|w25q128@&lt;chip select pin&gt;[=&lt;file&gt;]   a serial NOR flash
///                                      (W25q.cs), its bytes from the file and back to it at the end
///                                      ws2812|sk6812rgbw   a chain of RGB (RGBW) LEDs on TX (Ws2812Spi.cs): the colours
///                                      of each frame, from the bus's bits
///                                      apa102   a chain of APA102 or SK9822 LEDs on the clock and TX (Apa102.cs): the
///                                      colours and brightness of each frame
///                                      &lt;memory&gt;@&lt;chip select pin&gt;[=&lt;file&gt;]   a memory chip (SpiMemory.cs lists them),
///                                      its bytes from the file and back to it at the end
///                                      mcp4822@&lt;chip select pin&gt;   a two-channel 12-bit DAC (Mcp4822.cs): each write
///                                      a line
///                                      &lt;part&gt;@&lt;pins&gt;[=&lt;values&gt;]   a part with more pins or values that change with
///                                      time (SpiParts.cs lists them)
///                                      sdcard@&lt;chip select pin&gt;=&lt;disk image&gt;   an SD card (SdCard.cs), its blocks the
///                                      file's, what the program writes back in it at the end
///                                      mcp2515@&lt;chip select pin&gt;=&lt;crystal's MHz&gt;,&lt;bitrate&gt;[,alone|,short]   a CAN
///                                      controller and a second node on its bus (Mcp2515.cs): each frame a line
///                                      sx1276@&lt;chip select pin&gt;=&lt;hertz&gt;[,&lt;spreading factor&gt;,&lt;kHz&gt;]   a LoRa radio
///                                      and a second one in the air (Sx1276.cs): each packet a line
/// --adc &lt;pin&gt;=&lt;volts&gt;V|&lt;reading&gt;[@&lt;ms&gt;ms]   the voltage on an analog input (or the reading it gives), from the
///                                      start or from a time on
/// --adc &lt;address&gt;:A&lt;n&gt;=&lt;volts&gt;V[@&lt;ms&gt;ms]    the voltage on an input of the ADS1115 at that address
/// </code>
/// Every I2C address without a device leaves the controller without an answer (a NACK), as an empty bus does. A device
/// takes the chip's time (<see cref="SimulatedChip.Nanoseconds"/>) and alarms (<see cref="SimulatedChip.CreateAlarm"/>) as
/// rp2040js's clock gives them to the Node.js devices, and prints through the chip (<see cref="SimulatedChip.Print"/>), an
/// SPI device through its bus (<see cref="SpiBus.Report"/>: "SPI0 ..."); a chip select is a pin of the chip's, watched
/// through <see cref="SimulatedChip.PinLevelChanged"/>, and a part's other pins are read from its levels and driven as an
/// --input drives them (<see cref="GpioPort.DriveFromOutside"/>).
/// </summary>
public static partial class DeviceCatalog
{
    /// <summary>The I2C devices by the names the option takes, in catalog.mjs's order.</summary>
    public static IReadOnlyList<string> I2cDevices { get; } =
    [
        "mpu6050", "bmp280", "lcd1602", "lcd2004", "stuck", "ds1307", "as5600", .. Mb85rc.Sizes.Keys, "ads1115", "qmc5883l",
        "hmc5883l", "adxl345", "ina226", "max17048", "mcp9808", "lm75", "sht4x", "bmp180", "tcs34725", "apds9960", "max30102",
        "vl53l0x", "pcf8563", "mcp4725", "mpr121", "pcf8575", "scd4x", "sgp30", "ens160", "mlx90614", "veml7700", "ltr390",
        "mpu9250", "bno055", "pn532", "ht16k33", "ssd1309", "ssd1327",
    ];

    // What the devices of catalog.mjs's I2C_AT_TAKES take after '@', for the message of one that is not valid.
    private static readonly Dictionary<string, (Func<string, bool> Valid, string Takes)> I2cAtTakes = new(StringComparer.Ordinal)
    {
        ["qmc5883l"] = (Compasses.ParseCompass, "overflow"),
        ["hmc5883l"] = (Compasses.ParseCompass, "overflow"),
        ["ina226"] = (text => text == "overflow", "overflow"),
        ["lm75"] = (text => text == "half", "half"),
        ["apds9960"] = (text => Apds9960.ParseSwipe(text) is not null, "up, down, left or right"),
        ["max30102"] = (text => Max30102.ParseRate(text) is not null, "a pulse in beats a minute (30 to 240)"),
        ["vl53l0x"] = (text => Vl53l0x.ParseRange(text) is not null, "a distance in millimetres (0 to 2000) or none"),
        ["pcf8563"] = (text => Ds1307.ParseStart(text) is not null, "a date from 2000 to 2099 (2026-12-22T18:00:00) or halted"),
        ["mpr121"] = (text => Mpr121.ParseTouched(text) is not null,
            "the touched electrodes as a number (0 to 4095: 5 for electrodes 0 and 2) or overcurrent"),
        ["pcf8575"] = (text => Pcf8575.ParsePins(text) is not null, "the pins held low as a number (0 to 65535: 32768 for P17)"),
        ["scd4x"] = (text => Air.Options["scd4x"].Contains(text), "fast or badcrc"),
        ["sgp30"] = (text => Air.Options["sgp30"].Contains(text), "badcrc"),
        ["ens160"] = (text => Air.Options["ens160"].Contains(text), "warm, new, invalid, nomisr or noise"),
        ["mlx90614"] = (text => text is "badpec" or "flag", "badpec or flag"),
        ["veml7700"] = (text => Veml7700.ParseLux(text) is not null, "a light in lux (0 to 140000)"),
        ["ltr390"] = (text => Ltr390.ParseSun(text) is not null, "a light in lux and a UV index in hundredths (200:550)"),
        ["mpu9250"] = (text => MotionFusion.Options["mpu9250"].Contains(text), "6500 or overflow"),
        ["bno055"] = (text => MotionFusion.Options["bno055"].Contains(text), "running, failed or reset"),
        ["pn532"] = (text => Pn532.Options.Contains(text), $"a card ({string.Join(", ", Pn532.Options)})"),
        ["ht16k33"] = (text => Ht16k33.Parse(text) is not null,
            "rows, matrix or digits and keys held as k<line>:<key> (k0:1), joined by - (digits-k0:1)"),
    };

    // The devices that take a file after a second '=' (the picture at the end of the run): catalog.mjs's I2C_FILES.
    private static readonly string[] I2cFiles = ["ssd1309", "ssd1327"];

    /// <summary>
    /// The usage of the two options for a chip with the buses <paramref name="buses"/> (e.g. [0, 1]), as catalog.mjs's
    /// busUsage words it.
    /// </summary>
    public static string BusUsage(IReadOnlyList<int> buses)
    {
        ArgumentNullException.ThrowIfNull(buses);
        var bus = buses.Count == 1 ? buses[0].ToString(CultureInfo.InvariantCulture) : "<bus>";
        return $"[--i2c {bus}:<address>=<mpu6050|bmp280|lcd1602|lcd2004|stuck|ds1307[@<date>]|as5600[@<angle>]|mb85rc04..mb85rc1m|ads1115|{I2cMore}>]... " +
            $"[--spi {bus}=<74hc595@<pin>|loopback[@<pin>]|w25q16..w25q128@<pin>[=<file>]|ws2812|sk6812rgbw|apa102|<memory>@<pin>[=<file>]|mcp4822@<pin>|sdcard@<pin>=<image>|mcp2515@<pin>=<MHz>,<bitrate>[,alone|,short]|sx1276@<pin>=<hertz>[,<factor>,<kHz>]>]..." +
            $"[--spi {bus}=<{SpiParts.Usage}>]...";
    }

    // The devices from Compasses.cs, MotionPower.cs, Temperature.cs, Optical.cs and IoParts.cs, and from Air.cs, LightHeat.cs,
    // MotionFusion.cs, Pn532.cs, Ht16k33.cs and Oleds.cs, for the usage (catalog.mjs's I2C_MORE).
    private const string I2cMore = "qmc5883l|hmc5883l|adxl345|ina226|max17048|mcp9808|lm75|sht4x|bmp180|tcs34725|apds9960|max30102|" +
        "vl53l0x|pcf8563|mcp4725|mpr121|pcf8575|scd4x|sgp30|ens160|mlx90614|veml7700|ltr390|mpu9250|bno055|pn532|" +
        "ht16k33[@<rows|matrix|digits>[-k<line>:<key>]]|ssd1309[=<file.png>]|ssd1327[=<file.png>]";

    /// <summary>
    /// The chip selects whose highs and lows a simulator does not print (catalog.mjs's quietPins: the W5500's, see
    /// <see cref="SpiParts.IsQuiet"/>), as the options name them.
    /// </summary>
    public static IReadOnlyList<string> QuietPins(IReadOnlyList<BusDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        return [.. devices.Where(device => device.Kind == "spi" && SpiParts.IsQuiet(device.Device)).Select(device => device.Pin!)];
    }

    /// <summary>The SPI devices by the names the option takes (but the parts, <see cref="SpiParts"/>), in catalog.mjs's order.</summary>
    public static IReadOnlyList<string> SpiDevices { get; } =
    [
        "74hc595", "loopback", .. W25q.Devices.Keys, "ws2812", "sk6812rgbw", "apa102", "mcp4822", "sdcard", "mcp2515", "sx1276",
        .. SpiMemories.Names,
    ];

    /// <summary>
    /// The device an --i2c value names, e.g. "0:0x68=mpu6050"; a <see cref="UsageException"/> when it is not valid. Its bus
    /// is checked when the devices are attached (<see cref="Attach(SimulatedChip, IReadOnlyList{BusDevice}, IReadOnlyList{AnalogInput}, IReadOnlyList{DeviceAnalogInput}, Func{string, ValueTuple{GpioPort, int}})"/>).
    /// The messages are chipsim's own (its tests read them); <see cref="ParseI2c(string, IReadOnlyList{int})"/> words them
    /// as catalog.mjs does.
    /// </summary>
    public static BusDevice ParseI2c(string value) => ParseI2c(value, null);

    /// <summary>
    /// The device an --i2c value names for a chip with the I2C buses <paramref name="buses"/> (e.g. [0, 1]), as
    /// catalog.mjs's parseI2cOption takes it, with its messages, word for word.
    /// </summary>
    public static BusDevice ParseI2c(string value, IReadOnlyList<int>? buses)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = I2cPattern().Match(value);
        var address = match.Success ? Number(match.Groups[2].Value) : -1;
        if (!match.Success || address is < 0 or > 0x7F || !I2cDevices.Contains(match.Groups[3].Value) ||
            (buses is not null && !buses.Contains(BusNumber(match.Groups[1].Value))))
        {
            throw new UsageException(buses is null
                ? $"--i2c takes a bus, an address from 0 to 0x7f and a device ({string.Join(", ", I2cDevices)}), e.g. " +
                  $"0:0x68=mpu6050, not '{value}'."
                : $"--i2c takes a bus ({BusList(buses)}), an address from 0 to 0x7f and a device " +
                  $"({string.Join(", ", I2cDevices)}), e.g. {buses[0]}:0x68=mpu6050, not '{value}'.");
        }

        var device = match.Groups[3].Value;
        var at = match.Groups[4].Success ? match.Groups[4].Value : null;
        var file = match.Groups[5].Success ? match.Groups[5].Value : null;
        if (file is not null && !I2cFiles.Contains(device))
        {
            throw new UsageException($"--i2c takes a file after a second '=' only for {string.Join(" and ", I2cFiles)}, not '{value}'.");
        }

        if (at is not null && I2cAtTakes.TryGetValue(device, out var takes) && !takes.Valid(at))
        {
            throw new UsageException($"--i2c takes after '@' for a {device} {takes.Takes}, not '{value}'.");
        }

        if (at is not null && !I2cAtTakes.ContainsKey(device) && !(device switch
        {
            "ds1307" => Ds1307.ParseStart(at) is not null,
            "as5600" => As5600.ParseMagnet(at) is not null,
            _ => false,
        }))
        {
            throw new UsageException(buses is null
                ? "--i2c takes a date after '@' only for a ds1307, from 2000 to 2099 (2026-11-27T18:00:00, or halted), and a " +
                  $"magnet only for an as5600 (a raw angle from 0 to 4095, none, weak or strong), not '{value}'."
                : "--i2c takes after '@' a date for a ds1307, from 2000 to 2099 (2026-11-27T18:00:00, or halted), or a magnet " +
                  $"for an as5600 (a raw angle from 0 to 4095, none, weak or strong), not '{value}'.");
        }

        return new BusDevice("i2c", int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), device, address, at, File: file);
    }

    /// <summary>
    /// The device an --spi value names, e.g. "0=74hc595@PC4" or "0=w25q32@PB2=flash.bin"; a <see cref="UsageException"/>
    /// when it is not valid. Its pins are names as the chip gives them (a chip that has no such pin says so when the
    /// devices are attached). The messages are chipsim's own (its tests read them);
    /// <see cref="ParseSpi(string, IReadOnlyList{int}, string, Func{string, bool})"/> words them as catalog.mjs does.
    /// </summary>
    public static BusDevice ParseSpi(string value) => ParseSpi(value, null, "PC4", null);

    /// <summary>
    /// The device an --spi value names for a chip with the SPI buses <paramref name="buses"/>, as catalog.mjs's
    /// parseSpiOption takes it, with its messages, word for word: <paramref name="example"/> is a pin as the chip names it
    /// (for the message), <paramref name="isPin"/> whether the chip has a pin of that name (or number), when the chip is
    /// known (catalog.mjs's pinOf), else null.
    /// </summary>
    public static BusDevice ParseSpi(string value, IReadOnlyList<int>? buses, string example, Func<string, bool>? isPin)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(example);
        if (SpiParts.Parse(value, buses, isPin) is { } part)
        {
            return part;
        }

        var match = SpiPattern().Match(value);
        var name = match.Success ? match.Groups[2].Value : "";
        var pin = match.Success && match.Groups[3].Success;
        var file = match.Success && match.Groups[4].Success ? match.Groups[4].Value : null;
        var flash = W25q.Devices.ContainsKey(name);
        var memory = SpiMemories.Names.Contains(name);
        var leds = name is "ws2812" or "sk6812rgbw" or "apa102";
        var card = name == "sdcard";
        var controller = name is "mcp2515" or "sx1276";
        if (!match.Success || !SpiDevices.Contains(name) || !int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var bus) ||
            (buses is not null && !buses.Contains(bus)) || (pin && isPin is not null && !isPin(match.Groups[3].Value)) ||
            ((name is "74hc595" or "mcp4822" || flash || memory || card || controller) && !pin) ||
            (file is not null && !flash && !memory && !card && !controller) || (card && file is null) ||
            (controller && (name == "mcp2515" ? Mcp2515.ParseOptions(file) is null : Sx1276.ParseOther(file) is null)) ||
            (leds && pin))
        {
            throw new UsageException((buses is null ? "--spi takes a bus and a device" : $"--spi takes a bus ({BusList(buses)}) and a device") +
                ": 74hc595@<its latch pin>, loopback, maybe @<its chip select pin>, w25q16, w25q32, w25q64 or w25q128@<its " +
                $"chip select pin>, maybe =<a file of its bytes>, a memory@<its chip select pin> ({string.Join(", ", SpiMemories.Names)}), " +
                "maybe =<a file of its bytes>, mcp4822@<its chip select pin>, sdcard@<its chip select pin>=<a disk image>, " +
                "mcp2515@<its chip select pin>=<its crystal, 8 or 16>,<the bus's bitrate>, maybe ,alone or ,short, " +
                "sx1276@<its chip select pin>=<the other radio's hertz>, maybe ,<spreading factor>,<kHz>, or ws2812, " +
                $"sk6812rgbw or apa102 (no pin: the LEDs take every byte), e.g. {(buses is null ? 0 : buses[0])}=74hc595@{example}, not '{value}'.");
        }

        if (card && SdCard.ImageError(file!) is { } unusable)
        {
            throw new UsageException($"--spi sdcard takes a disk image, and '{file}' {unusable}.");
        }

        return new BusDevice("spi", bus, name, Pin: pin ? match.Groups[3].Value.ToUpperInvariant() : null, File: file);
    }

    // catalog.mjs's busList: "0 or 1", or "0".
    private static string BusList(IReadOnlyList<int> buses) => buses.Count == 1
        ? buses[0].ToString(CultureInfo.InvariantCulture)
        : $"{string.Join(", ", buses.Take(buses.Count - 1))} or {buses[^1]}";

    // A bus number as catalog.mjs's Number(match[1]) gives it; -1 past an int's range.
    private static int BusNumber(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

    /// <summary>An --adc value, e.g. "PD3=1.65V@10ms" or "PD3=512"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static AnalogInput ParseAnalog(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = AnalogPattern().Match(value);
        if (!match.Success)
        {
            throw new UsageException("--adc takes an analog pin and volts or a reading, and maybe a time, e.g. PD3=1.65V, " +
                $"PD3=512 or PD3=1V@100ms, not '{value}'.");
        }

        var number = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var at = match.Groups[4].Success ? double.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture) : (double?)null;
        if (match.Groups[3].Success)
        {
            return new AnalogInput(match.Groups[1].Value.ToUpperInvariant(), number, null, at);
        }

        if (number != Math.Floor(number))
        {
            throw new UsageException($"--adc: a reading is a whole number, or volts end with V, not '{value}'.");
        }

        return new AnalogInput(match.Groups[1].Value.ToUpperInvariant(), null, (int)number, at);
    }

    /// <summary>
    /// An --adc value for a device's input, e.g. "0x48:A0=1.25V@10ms" (an ADS1115's); null when it names no device's
    /// input (a pin's --adc, <see cref="ParseAnalog"/>), a <see cref="UsageException"/> when it does but is not valid.
    /// </summary>
    public static DeviceAnalogInput? ParseDeviceAnalog(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!DeviceAnalogStart().IsMatch(value))
        {
            return null;
        }

        var match = DeviceAnalogPattern().Match(value);
        var address = match.Success ? Number(match.Groups[1].Value) : -1;
        var volts = match.Success ? double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : double.NaN;
        if (!match.Success || address is < 0x48 or > 0x4B || !(volts >= -0.3 && volts <= 5.5))
        {
            throw new UsageException("--adc takes an ADS1115's address (0x48 to 0x4b), an input (A0 to A3) and volts (-0.3 to " +
                $"5.5) for it, and maybe a time, e.g. 0x48:A0=1.25V or 0x48:A1=0.6V@100ms, not '{value}'.");
        }

        return new DeviceAnalogInput(address, match.Groups[2].Value[0] - '0', volts,
            match.Groups[4].Success ? double.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture) : null);
    }

    /// <summary>
    /// Puts the devices on the chip's buses, and the analog inputs on its timeline: a bus, pin or voltage the chip does
    /// not have is a <see cref="UsageException"/>. A shift register's latch, and a loopback's chip select, are pins of the
    /// chip.
    /// </summary>
    public static void Attach(SimulatedChip chip, IReadOnlyList<BusDevice> devices, IReadOnlyList<AnalogInput> analog,
        Func<string, (GpioPort Port, int Bit)> pin) => Attach(chip, devices, analog, [], pin);

    /// <summary>
    /// Puts the devices on the chip's buses, with the inputs of the devices that take them (an ADS1115's), and the analog
    /// inputs on its timeline: a bus, pin or voltage the chip does not have is a <see cref="UsageException"/>. What the
    /// devices have not printed or written at the end of the run, the buses' Finish does (<see cref="I2cBus.Finish"/>,
    /// <see cref="SpiBus.Finish"/>).
    /// </summary>
    public static void Attach(SimulatedChip chip, IReadOnlyList<BusDevice> devices, IReadOnlyList<AnalogInput> analog,
        IReadOnlyList<DeviceAnalogInput> deviceAnalog, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(analog);
        ArgumentNullException.ThrowIfNull(deviceAnalog);
        ArgumentNullException.ThrowIfNull(pin);
        foreach (var device in devices)
        {
            var buses = device.Kind == "i2c" ? chip.I2cBuses.Count : chip.SpiBuses.Count;
            if (device.Bus >= buses)
            {
                throw new UsageException(buses == 0
                    ? $"the {chip.Name} has no {device.Kind.ToUpperInvariant()} bus for --{device.Kind}."
                    : $"the {chip.Name} has {device.Kind.ToUpperInvariant()} bus{(buses == 1 ? " 0" : $"es 0 to {buses - 1}")}, " +
                      $"not {device.Bus}.");
            }

            if (device.Kind == "i2c")
            {
                AttachI2c(chip, chip.I2cBuses[device.Bus], device, deviceAnalog);
            }
            else
            {
                AttachSpi(chip, chip.SpiBuses[device.Bus], device, pin);
            }
        }

        foreach (var input in analog)
        {
            var inputs = chip.Analog ?? throw new UsageException($"the {chip.Name} has no analog inputs for --adc.");
            if (!inputs.Pins.Contains(input.Pin))
            {
                throw new UsageException($"the {chip.Name} has no analog input on {input.Pin}; it has " +
                    $"{string.Join(", ", inputs.Pins)}.");
            }

            var volts = input.Volts ?? (input.Reading!.Value + 0.5) * inputs.ReferenceVolts / inputs.FullScale;
            if (input.Volts is { } given ? !(given >= 0 && given <= inputs.ReferenceVolts)
                : input.Reading is < 0 || input.Reading >= inputs.FullScale)
            {
                throw new UsageException(string.Create(CultureInfo.InvariantCulture,
                    $"--adc: {input.Pin} reads 0 to {inputs.ReferenceVolts} V, 0 to {inputs.FullScale - 1}."));
            }

            if (input.AtMilliseconds is { } at)
            {
                OptionTime.At(chip, at, () =>
                {
                    inputs.Set(input.Pin, volts);
                    chip.Print(string.Create(CultureInfo.InvariantCulture,
                        $"input: {input.Pin} {volts:F3} V ({inputs.Reading(input.Pin)})"));
                });
            }
            else
            {
                inputs.Set(input.Pin, volts);
            }
        }
    }

    /// <summary>
    /// Calls <paramref name="latched"/> each time the chip starts driving <paramref name="pin"/> high
    /// (<see cref="SimulatedChip.DrivenHigh"/>, at a change of the pin's, where it was not at the change before): a shift
    /// register's latch, a chip select (catalog.mjs's watchLatch). On a chip that takes a pin's level for that, each time
    /// the pin goes high.
    /// </summary>
    public static void WatchLatch(SimulatedChip chip, (GpioPort Port, int Bit) pin, Action latched)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(latched);
        var (port, bit) = pin;
        var before = false;
        chip.PinLevelChanged += (changed, changedBit, _) =>
        {
            if (changed != port || changedBit != bit)
            {
                return;
            }

            var high = chip.DrivenHigh(port, bit);
            var rose = high && !before;
            before = high;
            if (rose)
            {
                latched();
            }
        };
    }

    private static void AttachI2c(SimulatedChip chip, I2cBus bus, BusDevice device, IReadOnlyList<DeviceAnalogInput> analog)
    {
        var address = device.Address!.Value;
        switch (device.Device)
        {
            case "mpu6050":
                bus.Add(address, new Mpu6050());
                break;
            case "bmp280":
                bus.Add(address, new Bmp280());
                break;
            case "lcd1602":
                bus.Add(address, new Lcd(address, 16, 2, chip, chip.Print));
                break;
            case "lcd2004":
                bus.Add(address, new Lcd(address, 20, 4, chip, chip.Print));
                break;
            case "stuck":
                bus.Add(address, new StuckDevice());
                break;
            case "ds1307":
                bus.Add(address, new Ds1307(address, chip, chip.Print, device.At));
                break;
            case "as5600":
                bus.Add(address, new As5600(address, chip.Print, device.At));
                break;
            case "ads1115":
                bus.Add(address, new Ads1115(address, chip, chip.Print, analog));
                break;
            case "qmc5883l":
                bus.Add(address, new Qmc5883l(address, chip, chip.Print, device.At));
                break;
            case "hmc5883l":
                bus.Add(address, new Hmc5883l(address, chip, chip.Print, device.At));
                break;
            case "adxl345":
                bus.Add(address, new Adxl345(address, chip, chip.Print));
                break;
            case "ina226":
                bus.Add(address, new Ina226(address, chip, chip.Print, device.At));
                break;
            case "max17048":
                bus.Add(address, new Max17048(address, chip.Print));
                break;
            case "mcp9808":
                bus.Add(address, new Mcp9808(address, chip, chip.Print));
                break;
            case "lm75":
                bus.Add(address, new Lm75(address, chip.Print, device.At));
                break;
            case "sht4x":
                bus.Add(address, new Sht4x(address, chip, chip.Print));
                break;
            case "bmp180":
                bus.Add(address, new Bmp180(address, chip, chip.Print));
                break;
            case "tcs34725":
                bus.Add(address, new Tcs34725(address, chip, chip.Print));
                break;
            case "apds9960":
                bus.Add(address, new Apds9960(address, chip, chip.Print, device.At));
                break;
            case "max30102":
                bus.Add(address, new Max30102(address, chip, chip.Print, device.At));
                break;
            case "vl53l0x":
                bus.Add(address, new Vl53l0x(address, chip, chip.Print, device.At));
                break;
            case "pcf8563":
                bus.Add(address, new Pcf8563(address, chip, chip.Print, device.At));
                break;
            case "mcp4725":
                bus.Add(address, new Mcp4725(address, chip, chip.Print));
                break;
            case "mpr121":
                bus.Add(address, new Mpr121(address, chip, chip.Print, device.At));
                break;
            case "pcf8575":
                bus.Add(address, new Pcf8575(device.At));
                break;
            case "scd4x":
                bus.Add(address, new Scd4x(chip, chip.Print, device.At));
                break;
            case "sgp30":
                bus.Add(address, new Sgp30(chip, chip.Print, device.At));
                break;
            case "ens160":
                bus.Add(address, new Ens160(address, chip, chip.Print, device.At));
                break;
            case "mlx90614":
                bus.Add(address, new Mlx90614(address, chip, device.At));
                break;
            case "veml7700":
                bus.Add(address, new Veml7700(chip, chip.Print, device.At));
                break;
            case "ltr390":
                bus.Add(address, new Ltr390(address, chip, chip.Print, device.At));
                break;
            case "mpu9250":
                bus.Add(address, new Mpu9250(address, chip, chip.Print, device.At));
                break;
            case "bno055":
                bus.Add(address, new Bno055(address, chip, chip.Print, device.At));
                break;
            case "pn532":
                bus.Add(address, new Pn532OnI2c(chip, chip.Print, device.At));
                break;
            case "ht16k33":
                bus.Add(address, new Ht16k33(address, chip, chip.Print, device.At));
                break;
            case "ssd1309":
                bus.Add(address, new Ssd1309(address, chip, chip.Print, device.File));
                break;
            case "ssd1327":
                bus.Add(address, new Ssd1327(address, chip, chip.Print, device.File));
                break;
            default:
                // an FRAM answers several addresses (its upper address bits): a view of it at each
                foreach (var (at, view) in new Mb85rc(device.Device, address, Mb85rc.Sizes[device.Device]).Views)
                {
                    bus.Add(at, view);
                }

                break;
        }
    }

    private static void AttachSpi(SimulatedChip chip, SpiBus bus, BusDevice device, Func<string, (GpioPort Port, int Bit)> pin)
    {
        if (SpiParts.IsPart(device.Device))
        {
            SpiParts.Attach(chip, bus, device, pin);
            return;
        }

        var select = device.Pin is null ? ((GpioPort Port, int Bit)?)null : pin(device.Pin);
        switch (device.Device)
        {
            case "loopback":
                bus.Add(new Loopback(), select);
                break;
            case "apa102":
                // the LEDs take every byte on TX, a frame at a time
                bus.Add(new Apa102(bus.Report), null);
                break;
            case "ws2812" or "sk6812rgbw":
                // the LEDs take every byte on TX, and show a frame once the line has been low for the reset time
                bus.Add(new Ws2812(device.Device == "sk6812rgbw", chip, bus.Report), null);
                break;
            case "mcp4822":
                // the DAC takes the bits sent while its chip select is low and carries a write out when it goes high
                Selected(new Mcp4822(bus.Report));
                break;
            case "sdcard":
                // the card takes a command, and what follows it, while its chip select is low
                Selected(new SdCard(device.File!, chip, bus.Report));
                break;
            case "mcp2515":
                // the CAN controller takes an instruction, and what follows it, while its chip select is low
                Selected(new Mcp2515(Mcp2515.ParseOptions(device.File)!, chip, bus.Report));
                break;
            case "sx1276":
                // the radio takes an address, and what follows it, while its chip select is low
                Selected(new Sx1276(Sx1276.ParseOther(device.File)!, chip, bus.Report));
                break;
            case var memory when SpiMemories.Names.Contains(memory):
                // a memory takes the bytes sent while its chip select is low and carries out a write when it goes high
                Selected(SpiMemories.Make(memory, chip, bus.Report, device.File));
                break;
            case var flash when W25q.Devices.TryGetValue(flash, out var capacity):
                // the flash takes the bytes sent while its chip select is low and carries the instruction out when it goes high
                Selected(new W25q(capacity, device.File, chip, bus.Report));
                break;
            default:
                // the shift register takes every byte; its latch pin going high shows them
                var register = new ShiftRegister(bus);
                bus.Add(register, null);
                WatchLatch(chip, select!.Value, register.Latched);
                break;
        }

        void Selected(ISpiDevice selected)
        {
            WatchLatch(chip, select!.Value, selected.Deselect);
            bus.Add(selected, select);
        }
    }

    /// <summary>A number as the options write it, 0x68 or 104; -1 when it is neither (or too big).</summary>
    internal static int Number(string text) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : -1
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

    // catalog.mjs's: what follows a second '=' (a file) is any char but JavaScript's line terminators, as its '.' takes
    [GeneratedRegex(@"^(\d+):(0x[0-9a-fA-F]+|\d+)=([a-z0-9]+)(?:@([0-9a-zA-Z:-]+))?(?:=([^\n\r\u2028\u2029]+))?\z")]
    private static partial Regex I2cPattern();

    [GeneratedRegex(@"^(\d+)=([a-z0-9-]+)(?:@([A-Za-z]*\d+))?(?:=(.+))?\z")]
    private static partial Regex SpiPattern();

    [GeneratedRegex(@"^(P[A-Fa-f][0-7]|GPIO\d{1,2})=(\d+(?:\.\d+)?)(V)?(?:@(\d+(?:\.\d+)?)ms)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex AnalogPattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|\d+):A")]
    private static partial Regex DeviceAnalogStart();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|\d+):A([0-3])=(-?\d+(?:\.\d+)?)V(?:@(\d+(?:\.\d+)?)ms)?\z")]
    private static partial Regex DeviceAnalogPattern();
}
