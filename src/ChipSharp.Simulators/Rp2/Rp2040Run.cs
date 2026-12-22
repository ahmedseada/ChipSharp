// Ported to C# from tools/rp2040-sim/run.mjs (ChipSharp's own), the first part (W6e P1): its options, usage text and
// messages, the UF2 loading and its checks, boot2 copied to RAM, the stand-in boot ROM and its flash functions, the pins'
// lines (a PWM output's measured: pwmEdge; a quiet part's chip select not printed) and UART0's and UART1's, --input,
// --send, --send-file, --uart0, --flash-file, --ms, the main loop, its stop reasons and exit codes. Of uart-line.mjs, what every run does (a frame format other than 8N1, a break sent) and --break, as the
// UARTs' lines need them. And (W6e P2) its devices, on chipsim's shared ones through Rp2Chip: --i2c and --spi
// (devices/buses.mjs: Rp2Buses), --adc (rp2040js's ADC: GPIO26 to GPIO29, the temperature sensor; an ADS1115's inputs),
// --padauk, --pin, --lcd, --wave and --loop. And (W6e P2) the USB port: the USB host (usb-host.mjs and usb-classes.mjs: UsbHost and
// UsbClasses, whose options they parse) on rp2040js's USB controller, attached and finished as run.mjs does it, with every --usb-*
// option and --no-usb-host. And (W6e P3) the rest of uart-line.mjs (--uart-timing: the bytes sent timed, FR's BUSY, TXFE and
// TXFF), profile.mjs's --profile, --profile-from and --profile-waits (the shared Profile) and devices/i2s.mjs's --i2s
// (Devices/I2s.cs). Every other option is parsed as run.mjs parses it (the same messages and exit codes), and the
// parts that are a later phase's are marked "// later: <phase>"; a run that asks for one of those stops with a message
// (exit code 2) rather than run without it. The same lines, to the same streams, as run.mjs prints them.
//
// Numbers are written as JavaScript writes them (Devices/JsText.cs), a line ends with "\n" as Node's console.log ends it.

using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// rp2040-sim's run.mjs in C#: runs a Raspberry Pi Pico .uf2 image on the ported rp2040js and prints what the program
/// does, every change of a GPIO pin and every line written to a UART, each with the simulated time it happened at (see
/// tools/rp2040-sim/run.mjs for the options and the lines). Exit code: 0 when the program ran, 1 when the image is not
/// valid, 2 for wrong arguments, 3 when the program went wrong.
/// </summary>
public static partial class Rp2040Run
{
    private const uint UF2_MAGIC_START0 = 0x0a324655;
    private const uint UF2_MAGIC_START1 = 0x9e5d5157;
    private const uint UF2_MAGIC_END = 0x0ab16f30;
    private const uint UF2_FLAG_FAMILY_ID = 0x00002000;
    private const uint RP2040_FAMILY_ID = 0xe48bff56;
    private const uint FLASH_START = 0x10000000;
    private const int BOOT2_SIZE = 256;
    private const uint BOOT2_RAM_ADDRESS = 0x20041f00;
    private const uint ROM_STACK_TOP = BOOT2_RAM_ADDRESS; // the ROM's stack ends just below the copy of boot2

    // ---- Serial input, analog inputs and PWM outputs (--send, --adc, UART1's output, PWM measured) -------------------
    private const int FUNCTION_PWM = 4; // a GPIO's function select (IO_BANK0 GPIOn_CTRL) when its PWM slice drives it
    private const double ADC_REFERENCE = 3.3; // the Pico's: ADC_VREF is its 3.3 V supply
    private const int ADC_TEMPERATURE = 4; // the ADC input of the temperature sensor: 0.706 V at 27 C, 1.721 mV less per degree

    // ---- The stand-in boot ROM's flash functions ---------------------------------------------------------------------
    // The functions, by their ROM codes, in the order of their bkpts (ROM_BKPT + their index).
    private static readonly string[] ROM_FUNCTIONS = ["IF", "EX", "RE", "RP", "FC", "CX", "UB"];
    private const int ROM_FUNCTION_TABLE = 0x100;
    private const int ROM_DATA_TABLE = 0x140;
    private const int ROM_LOOKUP = 0x200;
    private const uint ROM_CODE = 0x300;
    private const uint ROM_BKPT = 0xc0;
    private const uint SECTOR = 4096;
    private const uint PAGE = 256;
    private const double ERASE_NANOS = 30e6;
    private const double PROGRAM_NANOS = 0.5e6;

    // ---- uart-line.mjs's (what every run does of it, --break and --uart-timing) ----------------------------------------
    private const uint UARTDR = 0x00;
    private const uint UARTLCR_H = 0x2c;
    private const uint DR_BE = 1 << 10;
    private const uint LCR_BRK = 1 << 0;
    private const uint LCR_PEN = 1 << 1;
    private const uint LCR_EPS = 1 << 2;
    private const uint LCR_STP2 = 1 << 3;
    private const uint FR_BUSY = 1 << 3;
    private const uint FR_TXFF = 1 << 5;
    private const uint FR_TXFE = 1 << 7;
    private const int FIFO_DEPTH = 32;

    // ---- The usage: run.mjs's, with the parts its modules give ---------------------------------------------------------
    // devices/catalog.mjs's I2C_MORE, busUsage([0, 1]) (devices/buses.mjs's USAGE)
    private const string I2C_MORE = "qmc5883l|hmc5883l|adxl345|ina226|max17048|mcp9808|lm75|sht4x|bmp180|tcs34725|apds9960|max30102|vl53l0x|" +
        "pcf8563|mcp4725|mpr121|pcf8575|scd4x|sgp30|ens160|mlx90614|veml7700|ltr390|mpu9250|bno055|pn532|" +
        "ht16k33[@<rows|matrix|digits>[-k<line>:<key>]]|ssd1309[=<file.png>]|ssd1327[=<file.png>]";

    // devices/spi-parts.mjs's SPI_PARTS_USAGE
    private const string SPI_PARTS_USAGE = "max6675@<cs>[=<celsius|open>[@<ms>ms],...]|" +
        "max31855@<cs>[=<celsius|open|gnd|vcc>[/<chip celsius>][@<ms>ms],...]|" +
        "xpt2046@<cs>[,<irq>][=<x>/<y>/<ohms>|up[@<ms>ms],...]|pcd8544@<cs>,<dc>[,<reset>][=<file.png>]|" +
        "gc9a01@<cs>,<dc>[,<reset>][=<file.png>]|pn532@<ss>[=<ntag|none|classic|bank|long|blank|evil|records|badsum|mute>]|" +
        "w5500@<cs>[,<reset>][=<port>:<PC port>|lease:<s>|nodhcp|dhcp|taken|unplug|plug|restart|any[@<ms>ms],...]|" +
        "ili9488@<cs>,<dc>[,<reset>][=<file.png>]|ili9488-ips@<cs>,<dc>[,<reset>][=<file.png>]|" +
        "st7796@<cs>,<dc>[,<reset>][=<file.png>]|st7796-ips@<cs>,<dc>[,<reset>][=<file.png>]|" +
        "st7796-mirrored@<cs>,<dc>[,<reset>][=<file.png>]|" +
        "sx1262@<cs>,<busy>[,<reset>[,<dio1>]]=<hertz>[,<factor>,<kHz>][,tcxo<millivolts>]|" +
        "ssd1680-213@<cs>,<dc>,<reset>,<busy>[=<file.png>]|ssd1680-290@<cs>,<dc>,<reset>,<busy>[=<file.png>]";

    private const string BUS_USAGE = "[--i2c <bus>:<address>=<mpu6050|bmp280|lcd1602|lcd2004|stuck|ds1307[@<date>]|as5600[@<angle>]|" +
        "mb85rc04..mb85rc1m|ads1115|" + I2C_MORE + ">]... " +
        "[--spi <bus>=<74hc595@<pin>|loopback[@<pin>]|w25q16..w25q128@<pin>[=<file>]|ws2812|sk6812rgbw|apa102|<memory>@<pin>[=<file>]|" +
        "mcp4822@<pin>|sdcard@<pin>=<image>|mcp2515@<pin>=<MHz>,<bitrate>[,alone|,short]|sx1276@<pin>=<hertz>[,<factor>,<kHz>]>]..." +
        "[--spi <bus>=<" + SPI_PARTS_USAGE + ">]...";

    private const string PIN_USAGE = "[--pin <pin>=<ws2812|ws2812-classic|sk6812rgbw>]..."; // devices/ws2812-pin.mjs's
    private const string LCD_USAGE = "[--lcd <rs>,<e>,<d4>,<d5>,<d6>,<d7>[,<backlight>]=<lcd1602|lcd2004>]"; // devices/lcd-pins.mjs's
    private const string TM1638_USAGE = "[--tm1638 <stb>,<clk>,<dio>[=<buttons>[@<ms>ms],...]]"; // devices/tm1638.mjs's
    private const string I2S_USAGE = "[--i2s <mic|mic-right|speaker>@<sck>,<ws>,<data>[=<hertz>|=<file>]]..."; // devices/i2s.mjs's
    private const string WAVE_USAGE = "[--wave <pin>=<hertz>[@<milliseconds>ms]]... [--loop <pin>,<pin>=<hertz>[@<milliseconds>ms]]..."; // devices/pin-waves.mjs's

    // devices/padauk-socket.mjs's
    private const string PADAUK_USAGE = "[--padauk <chip|empty>,pa3=<pin>,pa6=<pin>[,pa4=<pin>],vdd=<pin>x<gain>|<volts>V," +
        "vpp=<pin>x<gain>|<volts>V[,boost=<pin>][,rc=<ms>][,vdd-sense=<input>/<divider>[-<volts>]]" +
        "[,vpp-sense=<input>/<divider>[-<volts>]][,file=<file>]]";

    private const string SERIAL_USAGE = "[--serial <uart>=<dfplayer|tmc2209|modbus|pms5003|mhz19|espat|hc12>[@<option>]]..."; // devices/serial-devices.mjs's

    private const string UART_LINE_USAGE = "[--uart-timing] [--break <uart>[@<milliseconds>ms]]..."; // uart-line.mjs's

    private const string USAGE = "Usage: node run.mjs <image.uf2> [--ms <simulated milliseconds>] [--uart0 <output file>] " +
        "[--input <pin>=<high|low>[@<milliseconds>ms]]... " + BUS_USAGE + " " + PIN_USAGE + " " + LCD_USAGE + " " + TM1638_USAGE + " " + I2S_USAGE + " " +
        WAVE_USAGE + " " + PADAUK_USAGE + " " + SERIAL_USAGE + " " +
        "[--send <uart>=<text>[@<milliseconds>ms]]... [--send-file <uart>=<file>[@<milliseconds>ms]]... [--flash-file <file>] " +
        "[--adc <pin|temp|<address>:A<n>>=<volts>V|<celsius>C|<reading>[@<milliseconds>ms]]... " + UsbHost.USB_USAGE + " " + UART_LINE_USAGE;

    // the options' sets (profile.mjs's PROFILE_OPTIONS, run.mjs's SERIAL_ANALOG_OPTIONS, uart-line.mjs's UART_LINE_OPTIONS;
    // usb-host.mjs's USB_OPTIONS are UsbHost's)
    private static readonly string[] PROFILE_OPTIONS = ["--profile", "--profile-from", "--profile-waits"];
    private static readonly string[] SERIAL_ANALOG_OPTIONS = ["--send", "--send-file", "--adc"];
    private static readonly string[] UART_LINE_OPTIONS = ["--uart-timing", "--break"];

    // ---- the devices the options name (their modules' tables, for the parsing) ----------------------------------------
    // devices/catalog.mjs's I2C_DEVICES, in its order
    private static readonly string[] I2C_DEVICES =
    [
        "mpu6050", "bmp280", "lcd1602", "lcd2004", "stuck", "ds1307", "as5600", "mb85rc04", "mb85rc16", "mb85rc64", "mb85rc256",
        "mb85rc512", "mb85rc1m", "ads1115", "qmc5883l", "hmc5883l", "adxl345", "ina226", "max17048", "mcp9808", "lm75", "sht4x",
        "bmp180", "tcs34725", "apds9960", "max30102", "vl53l0x", "pcf8563", "mcp4725", "mpr121", "pcf8575", "scd4x", "sgp30", "ens160",
        "mlx90614", "veml7700", "ltr390", "mpu9250", "bno055", "pn532", "ht16k33", "ssd1309", "ssd1327",
    ];

    // devices/catalog.mjs's I2C_FILES: the devices that take a file after a second '=' (the picture at the end of the run)
    private static readonly string[] I2C_FILES = ["ssd1309", "ssd1327"];

    // devices/pn532.mjs's PN532_OPTIONS
    private static readonly string[] PN532_OPTIONS = ["none", "classic", "bank", "long", "blank", "evil", "records", "badsum", "mute"];

    // devices/catalog.mjs's I2C_AT_TAKES (what the devices but the DS1307 and the AS5600 take after '@'), with I2C_AT's tests
    private static readonly Dictionary<string, (Func<string, bool> Valid, string Takes)> I2C_AT_TAKES = new(StringComparer.Ordinal)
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
        // devices/air.mjs's AIR_OPTIONS, devices/light-heat.mjs's parseLux and parseSun, devices/motion-fusion.mjs's FUSION_OPTIONS
        ["scd4x"] = (text => text is "fast" or "badcrc", "fast or badcrc"),
        ["sgp30"] = (text => text == "badcrc", "badcrc"),
        ["ens160"] = (text => text is "warm" or "new" or "invalid" or "nomisr" or "noise", "warm, new, invalid, nomisr or noise"),
        ["mlx90614"] = (text => text is "badpec" or "flag", "badpec or flag"),
        ["veml7700"] = (text => LuxPattern().IsMatch(text) && JsNumber(text) <= 140_000, "a light in lux (0 to 140000)"),
        ["ltr390"] = (text => SunPattern().IsMatch(text), "a light in lux and a UV index in hundredths (200:550)"),
        ["mpu9250"] = (text => text is "6500" or "overflow", "6500 or overflow"),
        ["bno055"] = (text => text is "running" or "failed" or "reset", "running, failed or reset"),
        ["pn532"] = (text => PN532_OPTIONS.Contains(text), $"a card ({string.Join(", ", PN532_OPTIONS)})"),
        ["ht16k33"] = (ValidHt16k33, "rows, matrix or digits and keys held as k<line>:<key> (k0:1), joined by - (digits-k0:1)"),
    };

    // devices/ht16k33.mjs's parseHt16k33, as a test: a view (rows, matrix or digits) and keys held (k<line>:<key>), joined by -
    private static bool ValidHt16k33(string text) => text.Split('-').All(part =>
        Ht16k33KeyPattern().Match(part) is { Success: true } key && JsNumber(key.Groups[2].Value) is >= 1 and <= 13
        || part is "rows" or "matrix" or "digits");

    // devices/spi-parts.mjs's PARTS: each part's pins after '@' (one that ends with '?' may be left out), whether its value
    // is a timeline that must parse (Parse; null: a file's name, or words of the part's own that Valid takes), the value it
    // starts from, its usage, and whether its chip select goes unprinted (Quiet)
    private static readonly Dictionary<string, (string[] Pins, Func<string, bool>? Parse, string Initial, string Usage, bool Quiet,
        Func<string?, bool>? Valid)> SPI_PARTS = new(StringComparer.Ordinal)
        {
            ["max6675"] = (["cs"], text => Timeline.Parse(text, Max6675.Parse) is not null, "25", "max6675@<cs>[=<celsius|open>[@<ms>ms],...]",
                false, null),
            ["max31855"] = (["cs"], text => Timeline.Parse(text, Max31855.Parse) is not null, "25",
                "max31855@<cs>[=<celsius|open|gnd|vcc>[/<chip celsius>][@<ms>ms],...]", false, null),
            ["xpt2046"] = (["cs", "irq?"], text => Timeline.Parse(text, Xpt2046.ParseTouch) is not null, "up",
                "xpt2046@<cs>[,<irq>][=<x>/<y>/<ohms>|up[@<ms>ms],...]", false, null),
            ["pcd8544"] = (["cs", "dc", "reset?"], null, "", "pcd8544@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["gc9a01"] = (["cs", "dc", "reset?"], null, "", "gc9a01@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["pn532"] = (["ss"], text => Timeline.Parse(text, card => card == "ntag" || PN532_OPTIONS.Contains(card) ? card : null) is not null,
                "ntag", $"pn532@<ss>[=<ntag|{string.Join('|', PN532_OPTIONS)}>]", false, null),
            ["w5500"] = (["cs", "reset?"], null, "",
                "w5500@<cs>[,<reset>][=<port>:<PC port>|lease:<s>|nodhcp|dhcp|taken|unplug|plug|restart|any[@<ms>ms],...]", true,
                ValidW5500),
            // devices/large-tft.mjs's TFTs (a file's name), devices/sx1262.mjs's radio (its words, which parseSx1262 takes)
            ["ili9488"] = (["cs", "dc", "reset?"], null, "", "ili9488@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["ili9488-ips"] = (["cs", "dc", "reset?"], null, "", "ili9488-ips@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["st7796"] = (["cs", "dc", "reset?"], null, "", "st7796@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["st7796-ips"] = (["cs", "dc", "reset?"], null, "", "st7796-ips@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["st7796-mirrored"] = (["cs", "dc", "reset?"], null, "", "st7796-mirrored@<cs>,<dc>[,<reset>][=<file.png>]", false, null),
            ["sx1262"] = (["cs", "busy", "reset?", "dio1?"], null, "",
                "sx1262@<cs>,<busy>[,<reset>[,<dio1>]]=<hertz>[,<factor>,<kHz>][,tcxo<millivolts>]", false, ValidSx1262),
            ["ssd1680-213"] = (["cs", "dc", "reset", "busy"], null, "", "ssd1680-213@<cs>,<dc>,<reset>,<busy>[=<file.png>]", false, null),
            ["ssd1680-290"] = (["cs", "dc", "reset", "busy"], null, "", "ssd1680-290@<cs>,<dc>,<reset>,<busy>[=<file.png>]", false, null),
        };

    // devices/w5500.mjs's parseW5500(words) !== null: the words of a W5500 (ports mapped, the lease, the timed events)
    private static bool ValidW5500(string? text)
    {
        foreach (var word in string.IsNullOrEmpty(text) ? [] : text.Split(','))
        {
            var map = W5500MapPattern().Match(word);
            var lease = W5500LeasePattern().Match(word);
            if (W5500TimedPattern().IsMatch(word))
            {
                continue;
            }

            if (map.Success && new[] { map.Groups[1].Value, map.Groups[2].Value }.All(port => JsNumber(port) >= 1 && JsNumber(port) <= 65535))
            {
                continue;
            }

            if (lease.Success && JsNumber(lease.Groups[1].Value) >= 1 && JsNumber(lease.Groups[1].Value) <= 0xffffffff)
            {
                continue;
            }

            if (word is "taken" or "any")
            {
                continue;
            }

            return false;
        }

        return true;
    }

    // devices/sx1262.mjs's parseSx1262(words) !== null: the other radio's frequency, maybe its spreading factor and bandwidth
    // (devices/sx1276.mjs's parseSx1276), and maybe the TCXO's voltage in millivolts, one of the chip's
    private static bool ValidSx1262(string? text)
    {
        var match = Sx1262Pattern().Match(text ?? "");
        var tcxo = match.Groups[2].Success ? JsNumber(match.Groups[2].Value) : 0;
        return Sx1276.ParseOther(match.Groups[1].Value) is not null && (tcxo == 0 || SX1262_MILLIVOLTS.Contains(tcxo));
    }

    // devices/sx1262.mjs's MILLIVOLTS: the TCXO voltages SetDIO3AsTcxoCtrl takes
    private static readonly double[] SX1262_MILLIVOLTS = [1600, 1700, 1800, 2200, 2400, 2700, 3000, 3300];

    // devices/catalog.mjs's parseSpiOption's names
    private static readonly string[] SPI_NAMES =
    [
        "74hc595", "loopback", "w25q16", "w25q32", "w25q64", "w25q128", "ws2812", "sk6812rgbw", "apa102", "mcp4822", "sdcard", "mcp2515",
        "sx1276", .. SpiMemories.Names,
    ];

    private static readonly Regex SpiPattern = new(
        "^([0-9]+)=(" + string.Join('|', SPI_NAMES) + ")(?:@([A-Za-z]*[0-9]+))?(?:=(" + Dot + "+))?\\z", RegexOptions.CultureInvariant);

    // devices/padauk-socket.mjs's KINDS: which kinds are flash chips
    private static readonly Dictionary<string, bool> PADAUK_FLASH_KINDS = new(StringComparer.Ordinal)
    {
        ["FLASH_1"] = true, ["FLASH_2"] = true, ["OTP1_2"] = false, ["OTP2_1"] = false, ["OTP2_2"] = false,
    };

    // devices/ws2812-pin.mjs's PIN_DEVICES, devices/lcd-pins.mjs's SIZES, devices/serial-devices.mjs's DEVICES' options
    private static readonly string[] PIN_DEVICES = ["ws2812", "ws2812-classic", "sk6812rgbw"];
    private static readonly string[] LCD_SIZES = ["lcd1602", "lcd2004"];

    // (devices/air-serial.mjs's PMS5003_OPTIONS and MHZ19_OPTIONS, devices/espat.mjs's ESPAT_USAGE, which its parseEspAt reads)
    private static readonly (string Name, string[] Options, bool Parse)[] SERIAL_DEVICES =
    [
        ("dfplayer", ["boot", "nocard", "silent"], false),
        ("tmc2209", ["1", "2", "3", "noisy", "deaf"], false),
        ("modbus", ["8n1", "echo", "echoless", "junk", "wrong", "cut", "other", "fast", "slow", "noise"], false),
        ("pms5003", ["settled", "asleep", "noise", "silent"], false),
        ("mhz19", ["settled", "noise", "silent"], false),
        ("espat", ["1.6", "1.7", "2.2", "3.3", "silent", "any", "restart=<ms>", "<name>=<address>[:<port>]"], true),
        ("hc12", ["<set pin>[c<channel>][none]"], true), // devices/hc12.mjs's parseHc12 reads its option
    ];

    // devices/espat.mjs's FIRMWARE and HERE
    private static readonly string[] ESPAT_FIRMWARE = ["1.6", "1.7", "2.2", "3.3"];
    private const string ESPAT_HERE = "127.0.0.1";

    private const double MAX_HERTZ = 8_000_000; // devices/pin-waves.mjs's

    // JavaScript's '.' without the s flag: any character but a line terminator
    private const string Dot = @"[^\n\r\u2028\u2029]";

    /// <summary>
    /// Runs run.mjs's command line (without the script's name): the image and the options, printing to stdout and stderr
    /// what run.mjs prints to standard output and error; returns its exit code.
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            return new Session(stdout, stderr).Execute(args);
        }
        catch (ExitException exit)
        {
            return exit.Code;
        }
    }

    /// <summary>run.mjs's process.exit: the run ends there with this code.</summary>
    private sealed class ExitException(int code) : Exception
    {
        public int Code { get; } = code;
    }

    // ---- options -------------------------------------------------------------------------------------------------------

    private sealed record InputOption(int Pin, bool High, double? At);

    private sealed record SendOption(int Port, IReadOnlyList<byte> Bytes, double? At, string? Label = null);

    private sealed record AdcOption(int Input, string What, double Reading, double? At);

    private sealed record BusOption(string Kind, int Bus, string Device, double? Address = null, string? At = null, int? Pin = null,
        string? File = null, IReadOnlyList<int?>? Pins = null, string? Values = null);

    private sealed record DeviceAnalogOption(double Address, int Channel, double Volts, double? At);

    private sealed record PinOption(int Pin, string Device);

    private sealed record LcdOption(IReadOnlyList<int> Pins, string Device);

    private sealed record Tm1638Option(IReadOnlyList<int> Pins, IReadOnlyList<(double At, object Value)> Changes);

    private sealed record I2sOption(string Kind, IReadOnlyList<int> Pins, double? Hertz, string? File);

    private sealed record WaveOption(int Pin, double Hertz, double At);

    private sealed record LoopOption(int Clock, int Sample, double Hertz, double At);

    private sealed record SerialOption(int Port, string Device, string? Option);

    private sealed record PadaukSenseOption(double? Address, int? Channel, int? Adc, double Divider, double Offset, string Text);

    private sealed record PadaukSupplyOption(double? Volts, int? Pin, double Gain);

    private sealed record PadaukOption(PadaukChip? Chip, Dictionary<string, int> Pins, double Rc, Dictionary<string, PadaukSenseOption> Senses,
        int? Boost, string? File, PadaukSupplyOption? Vdd, PadaukSupplyOption? Vpp);

    private sealed record BreakOption(int Port, double At);

    private sealed class Options
    {
        public string? Image { get; set; }

        public double Ms { get; set; } = 1000;

        public string? Uart0 { get; set; }

        public string? FlashFile { get; set; }

        public List<InputOption> Inputs { get; } = [];

        public List<object> Buses { get; } = [];

        public List<SendOption> Sends { get; } = [];

        public List<AdcOption> Adc { get; } = [];

        public List<PinOption> Pins { get; } = [];

        public List<I2sOption> I2s { get; } = [];

        public List<WaveOption> Waves { get; } = [];

        public List<LoopOption> Loops { get; } = [];

        public string? Profile { get; set; }

        public PadaukOption? Padauk { get; set; }

        public List<SerialOption> Serial { get; } = [];

        public double? ProfileFrom { get; set; }

        public JsonDocument? ProfileWaits { get; set; }

        public UsbOptions Usb { get; } = new(); // usb-host.mjs's usbOptions()

        public bool UartTiming { get; set; }

        public List<BreakOption> Breaks { get; } = [];

        public LcdOption? Lcd { get; set; }

        public Tm1638Option? Tm1638 { get; set; }
    }

    /// <summary>One run: run.mjs's module state (its options, the chip, the flags its ROM functions set).</summary>
    private sealed class Session(TextWriter stdout, TextWriter stderr)
    {
        private RP2040 _mcu = null!;
        private SimulationClock _clock = null!;
        private CortexM0Core _core = null!;

        // reset_usb_boot ('UB') was called: its arguments (the activity LED's pins, the interfaces left out), and the run stops.
        private (uint Pins, uint Interfaces)? _bootsel;

        // XIP is off from connect_internal_flash or flash_exit_xip until flash_flush_cache or flash_enter_cmd_xip (the
        // boot2 run after them, from RAM, sets up the fast mode again).
        private bool _xipOff;

        private uint? _breakpoint;
        private string? _romFailure;

        // the bytes of flash the image's blocks filled (Rp2Chip's ImageBytes)
        private int _imageBytes;

        // console.log: a line to standard output
        private void Log(string line)
        {
            stdout.Write(line);
            stdout.Write('\n');
        }

        // console.error: a line to standard error
        private void Error(string line)
        {
            stderr.Write(line);
            stderr.Write('\n');
        }

        private ExitException Usage(string message)
        {
            Error($"run.mjs: {message}");
            Error(USAGE);
            return new ExitException(2);
        }

        private ExitException Fail(string message)
        {
            Error($"run.mjs: {message}");
            return new ExitException(1);
        }

        // ---- the options --------------------------------------------------------------------------------------------

        private Options ParseArguments(IReadOnlyList<string> args)
        {
            var options = new Options();
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                string? Next()
                {
                    i++;
                    return i < args.Count ? args[i] : null;
                }

                if (PROFILE_OPTIONS.Contains(arg))
                {
                    var error = ParseProfileOption(arg, Next(), options);
                    if (error is not null)
                    {
                        throw Usage(error);
                    }
                }
                else if (SERIAL_ANALOG_OPTIONS.Contains(arg))
                {
                    ParseSerialAnalogOption(arg, Next(), options);
                }
                else if (UART_LINE_OPTIONS.Contains(arg))
                {
                    // the UARTs' frame formats, breaks and sending times (uart-line.mjs)
                    var error = ParseUartLineOption(arg, arg == "--uart-timing" ? null : Next(), options);
                    if (error is not null)
                    {
                        throw Usage(error);
                    }
                }
                else if (UsbHost.USB_OPTIONS.Contains(arg))
                {
                    var error = UsbHost.ParseUsbOption(arg, arg == "--no-usb-host" ? null : Next(), options.Usb, Unescape, Escaped);
                    if (error is not null)
                    {
                        throw Usage(error);
                    }
                }
                else if (arg is "--ms" or "--uart0" or "--input" or "--flash-file")
                {
                    var value = Next() ?? throw Usage($"{arg} needs a value.");
                    if (arg == "--ms")
                    {
                        options.Ms = JsNumber(value);
                        if (!double.IsFinite(options.Ms) || options.Ms <= 0)
                        {
                            throw Usage($"--ms must be a positive number of milliseconds, not '{value}'.");
                        }
                    }
                    else if (arg == "--input")
                    {
                        var match = InputPattern().Match(value);
                        if (!match.Success || JsNumber(match.Groups[1].Value) > 29)
                        {
                            throw Usage("--input takes a pin from 0 to 29, a level and maybe a time, e.g. 3=high or 3=high@100ms, " +
                                $"not '{value}'.");
                        }

                        double? at = match.Groups[3].Success ? JsNumber(match.Groups[3].Value) : null;
                        options.Inputs.Add(new InputOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Value == "high", at));
                    }
                    else if (arg == "--flash-file")
                    {
                        options.FlashFile = value;
                    }
                    else
                    {
                        options.Uart0 = value;
                    }
                }
                else if (arg is "--i2c" or "--spi")
                {
                    // a simulated device on a bus (devices/buses.mjs)
                    options.Buses.Add(ParseBusOption(arg, Next() ?? ""));
                }
                else if (arg == "--serial")
                {
                    // a simulated device on a UART (devices/serial-devices.mjs)
                    options.Serial.Add(ParseSerialOption(Next()));
                }
                else if (arg == "--pin")
                {
                    // a simulated device on a pin (devices/ws2812-pin.mjs)
                    options.Pins.Add(ParsePinOption(Next(), 30));
                }
                else if (arg == "--lcd")
                {
                    // a character LCD on pins of its own (devices/lcd-pins.mjs)
                    options.Lcd = ParseLcdOption(Next(), text => DigitsPattern().IsMatch(text) && JsNumber(text) < 30 ? (int)JsNumber(text) : null);
                }
                else if (arg == "--tm1638")
                {
                    // a TM1638 LED and key board on three pins (devices/tm1638.mjs)
                    options.Tm1638 = ParseTm1638Option(Next(), text => DigitsPattern().IsMatch(text) && JsNumber(text) < 30 ? (int)JsNumber(text) : null);
                }
                else if (arg == "--i2s")
                {
                    // an I2S part on three pins (devices/i2s.mjs)
                    options.I2s.Add(ParseI2sOption(Next(), 30));
                }
                else if (arg == "--padauk")
                {
                    // a Padauk chip in a programmer's socket (devices/padauk-socket.mjs)
                    options.Padauk = ParsePadaukOption(Next(),
                        text => DigitsPattern().IsMatch(text) && JsNumber(text) <= 29 ? (int)JsNumber(text) : null,
                        text => AnalogPinPattern().IsMatch(text) ? (int)JsNumber(text) - 26 : null);
                }
                else if (arg is "--wave" or "--loop")
                {
                    // a signal driven on pins (devices/pin-waves.mjs)
                    if (arg == "--wave")
                    {
                        options.Waves.Add(ParseWaveOption(Next(), 30));
                    }
                    else
                    {
                        options.Loops.Add(ParseLoopOption(Next(), 30));
                    }
                }
                else if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    throw Usage($"unknown option '{arg}'.");
                }
                else if (options.Image is null)
                {
                    options.Image = arg;
                }
                else
                {
                    throw Usage($"only one image, please ('{options.Image}' and '{arg}').");
                }
            }

            if (options.Image is null)
            {
                throw Usage("which .uf2 image?");
            }

            return options;
        }

        // Parses one --send or --adc into options.sends or options.adc.
        private void ParseSerialAnalogOption(string arg, string? value, Options options)
        {
            if (value is null)
            {
                throw Usage($"{arg} needs a value.");
            }

            if (arg == "--send")
            {
                var match = SendPattern().Match(value);
                if (!match.Success)
                {
                    throw Usage("--send takes a UART (0 or 1), text and maybe a time, e.g. \"0=led on\\r\" or \"1=hello\\n@100ms\", " +
                        $"not '{value}'.");
                }

                options.Sends.Add(new SendOption((int)JsNumber(match.Groups[1].Value), Unescape(match.Groups[2].Value), TimeOf(match.Groups[3])));
                return;
            }

            if (arg == "--send-file")
            {
                var match = SendFilePattern().Match(value);
                if (!match.Success)
                {
                    throw Usage($"--send-file takes a UART (0 or 1), a file and maybe a time, e.g. \"0=upload.bin@100ms\", not '{value}'.");
                }

                byte[] bytes;
                try
                {
                    bytes = File.ReadAllBytes(match.Groups[2].Value);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw Usage($"--send-file: cannot read '{match.Groups[2].Value}': {FsError(e, match.Groups[2].Value)}");
                }

                options.Sends.Add(new SendOption((int)JsNumber(match.Groups[1].Value), bytes, TimeOf(match.Groups[3]),
                    $"{bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes of {match.Groups[2].Value}"));
                return;
            }

            // a device's input (an ADS1115's: 0x48:A0=1.25V) goes to the device with the bus options
            var device = ParseDeviceAnalog(value);
            if (device is not null)
            {
                options.Buses.Add(device);
                return;
            }

            var adc = AdcPattern().Match(value);
            if (!adc.Success || (adc.Groups[1].Value == "temp") != (adc.Groups[3].Success && adc.Groups[3].Value == "C"))
            {
                throw Usage("--adc takes an analog pin (26 to 29) and volts or a reading (0 to 4095), or temp and degrees Celsius, and " +
                    $"maybe a time, e.g. 26=1.65V, 27=2048, temp=30C or 26=0.5V@100ms, not '{value}'.");
            }

            var number = JsNumber(adc.Groups[2].Value);
            double? volts = adc.Groups[1].Value == "temp" ? 0.706 - (number - 27) * 0.001721
                : adc.Groups[3].Success && adc.Groups[3].Value == "V" ? number : null;
            var reading = volts is null ? number : JsText.Round((volts.Value / ADC_REFERENCE) * 4096);
            if (!IsInteger(reading) || reading < 0 || reading > 4096)
            {
                throw Usage($"--adc: '{value}' is outside what the ADC reads: 0 to 3.3 V, 0 to 4095.");
            }

            var shown = volts ?? (reading * ADC_REFERENCE) / 4096;
            options.Adc.Add(new AdcOption(
                adc.Groups[1].Value == "temp" ? ADC_TEMPERATURE : (int)JsNumber(adc.Groups[1].Value) - 26,
                adc.Groups[1].Value == "temp" ? $"temperature {JsText.Number(number)} C" : $"GPIO{adc.Groups[1].Value} {JsText.Fixed(shown, 3)} V",
                Math.Min(reading, 4095),
                TimeOf(adc.Groups[4])));
        }

        private static double? TimeOf(Group milliseconds) => milliseconds.Success ? JsNumber(milliseconds.Value) : null;

        // The bytes of --send's text: its UTF-8, with \r, \n, \t, \\ and \xHH as those bytes.
        private List<byte> Unescape(string text)
        {
            var bytes = new List<byte>();
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\' || i + 1 == text.Length)
                {
                    // Buffer.from(text[i], 'utf8'): one UTF-16 unit, so half a surrogate pair is U+FFFD's bytes
                    bytes.AddRange(char.IsSurrogate(text[i]) ? [0xef, 0xbf, 0xbd] : Encoding.UTF8.GetBytes(text[i].ToString()));
                    continue;
                }

                var next = text[++i];
                int? simple = next switch { 'r' => 0x0d, 'n' => 0x0a, 't' => 0x09, '\\' => 0x5c, _ => null };
                if (simple is not null)
                {
                    bytes.Add((byte)simple.Value);
                }
                else if (next == 'x' && i + 3 <= text.Length && HexPairPattern().IsMatch(text.Substring(i + 1, 2)))
                {
                    bytes.Add(byte.Parse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    i += 2;
                }
                else
                {
                    throw Usage($"--send: '\\{next}' is not one of \\r, \\n, \\t, \\\\ and \\xHH.");
                }
            }

            return bytes;
        }

        // The bytes as --send takes them: printable ASCII as it is, the rest escaped.
        private static string Escaped(IEnumerable<byte> bytes) => string.Concat(bytes.Select(value => value switch
        {
            0x0d => "\\r",
            0x0a => "\\n",
            0x09 => "\\t",
            0x5c => "\\\\",
            >= 0x20 and < 0x7f => ((char)value).ToString(),
            _ => $"\\x{value.ToString("x2", CultureInfo.InvariantCulture)}",
        }));

        // ---- the options of the devices and the parts of later phases, parsed as their modules parse them -------------

        // devices/buses.mjs's parseBusOption: the device an --i2c or --spi value names
        private object ParseBusOption(string option, string value)
        {
            int[] buses = [0, 1];
            if (option == "--i2c")
            {
                return ParseI2cOption(value, buses);
            }

            return ParseSpiOption(value, buses, text => DigitsPattern().IsMatch(text) && JsNumber(text) <= 29 ? (int)JsNumber(text) : null, "17");
        }

        // "0 or 1", or "0" (devices/catalog.mjs's busList)
        private static string BusList(int[] buses) =>
            buses.Length == 1 ? $"{buses[0]}" : $"{string.Join(", ", buses[..^1])} or {buses[^1]}";

        // devices/catalog.mjs's parseI2cOption
        private BusOption ParseI2cOption(string value, int[] buses)
        {
            var match = I2cPattern().Match(value);
            var address = match.Success ? JsNumber(match.Groups[2].Value) : double.NaN;
            if (!match.Success || !buses.Contains(BusNumber(match.Groups[1].Value)) || !(address >= 0 && address <= 0x7f) ||
                !I2C_DEVICES.Contains(match.Groups[3].Value))
            {
                throw Usage($"--i2c takes a bus ({BusList(buses)}), an address from 0 to 0x7f and a device " +
                    $"({string.Join(", ", I2C_DEVICES)}), e.g. {buses[0]}:0x68=mpu6050, not '{value}'.");
            }

            var device = match.Groups[3].Value;
            if (match.Groups[5].Success && !I2C_FILES.Contains(device))
            {
                throw Usage($"--i2c takes a file after a second '=' only for {string.Join(" and ", I2C_FILES)}, not '{value}'.");
            }

            var at = match.Groups[4].Success ? match.Groups[4].Value : null;
            if (at is not null && I2C_AT_TAKES.TryGetValue(device, out var takes) && !takes.Valid(at))
            {
                throw Usage($"--i2c takes after '@' for a {device} {takes.Takes}, not '{value}'.");
            }

            if (at is not null && !(device switch
            {
                "ds1307" => Ds1307.ParseStart(at) is not null,
                "as5600" => As5600.ParseMagnet(at) is not null,
                _ => I2C_AT_TAKES.TryGetValue(device, out var test) && test.Valid(at),
            }))
            {
                throw Usage("--i2c takes after '@' a date for a ds1307, from 2000 to 2099 (2026-11-27T18:00:00, or halted), " +
                    $"or a magnet for an as5600 (a raw angle from 0 to 4095, none, weak or strong), not '{value}'.");
            }

            return new BusOption("i2c", BusNumber(match.Groups[1].Value), device, address, at,
                File: match.Groups[5].Success ? match.Groups[5].Value : null);
        }

        // Number(text) of a bus's digits, as an int when it is one of the buses (else -1: no bus)
        private static int BusNumber(string digits)
        {
            var number = JsNumber(digits);
            return number is >= 0 and <= 1 ? (int)number : -1;
        }

        // devices/catalog.mjs's parseSpiOption
        private BusOption ParseSpiOption(string value, int[] buses, Func<string, int?> pinOf, string example)
        {
            var part = ParseSpiPart(value, buses, pinOf);
            if (part is not null)
            {
                return part;
            }

            var match = SpiPattern.Match(value);
            var name = match.Success ? match.Groups[2].Value : "";
            var pin = !match.Success || !match.Groups[3].Success ? null : pinOf(match.Groups[3].Value);
            var flash = match.Success && W25q.Devices.ContainsKey(name);
            var memory = match.Success && SpiMemories.Names.Contains(name);
            var leds = match.Success && name is "ws2812" or "sk6812rgbw" or "apa102";
            var card = match.Success && name == "sdcard";
            var controller = match.Success && name is "mcp2515" or "sx1276";
            var file = match.Success && match.Groups[4].Success ? match.Groups[4].Value : null;
            if (!match.Success || !buses.Contains(BusNumber(match.Groups[1].Value)) || (match.Groups[3].Success && pin is null) ||
                ((name is "74hc595" or "mcp4822" || flash || memory || card || controller) && pin is null) ||
                (file is not null && !flash && !memory && !card && !controller) || (card && file is null) ||
                (controller && (name == "mcp2515" ? Mcp2515.ParseOptions(file) is null : Sx1276.ParseOther(file) is null)) ||
                (leds && match.Groups[3].Success))
            {
                throw Usage($"--spi takes a bus ({BusList(buses)}) and a device: 74hc595@<its latch pin>, loopback, maybe " +
                    "@<its chip select pin>, w25q16, w25q32, w25q64 or w25q128@<its chip select pin>, maybe =<a file of its " +
                    $"bytes>, a memory@<its chip select pin> ({string.Join(", ", SpiMemories.Names)}), maybe =<a file of its bytes>, " +
                    "mcp4822@<its chip select pin>, sdcard@<its chip select pin>=<a disk image>, mcp2515@<its chip select pin>=<its crystal, 8 or 16>," +
                    "<the bus's bitrate>, maybe ,alone or ,short, sx1276@<its chip select pin>=<the other radio's hertz>, maybe " +
                    ",<spreading factor>,<kHz>, or ws2812, sk6812rgbw or apa102 " +
                    $"(no pin: the LEDs take every byte), e.g. {buses[0]}=74hc595@{example}, not '{value}'.");
            }

            var unusable = card ? SdCard.ImageError(file!) : null;
            if (unusable is not null)
            {
                throw Usage($"--spi sdcard takes a disk image, and '{file}' {unusable}.");
            }

            return new BusOption("spi", BusNumber(match.Groups[1].Value), name, Pin: pin, File: file);
        }

        // devices/catalog.mjs's quietPins: the chip selects whose highs and lows a simulator does not print (devices/spi-parts.mjs
        // says of which parts: isQuietSpiPart), as pinOf gave them
        private static IEnumerable<int> QuietPins(List<object> options) =>
            options.OfType<BusOption>().Where(option => option.Kind == "spi" && SPI_PARTS.TryGetValue(option.Device, out var part) && part.Quiet)
                .Select(option => option.Pin!.Value);

        // devices/spi-parts.mjs's parseSpiPart: null when the value names another device
        private BusOption? ParseSpiPart(string value, int[] buses, Func<string, int?> pinOf)
        {
            var match = SpiPartPattern().Match(value);
            if (!match.Success || !SPI_PARTS.TryGetValue(match.Groups[2].Value, out var part))
            {
                return null;
            }

            var pins = (match.Groups[3].Success ? match.Groups[3].Value : "").Split(',')
                .Select(text => LettersDigitsPattern().IsMatch(text) ? pinOf(text) : null).ToList();
            var needed = part.Pins.Count(name => !name.EndsWith('?'));
            var text = match.Groups[4].Success ? match.Groups[4].Value : null;
            var changes = part.Parse is null || part.Parse(text ?? part.Initial);
            if (!buses.Contains(BusNumber(match.Groups[1].Value)) || pins.Count < needed || pins.Count > part.Pins.Length ||
                pins.Contains(null) || !changes || (part.Valid is not null && !part.Valid(text)))
            {
                throw Usage($"--spi takes for a {match.Groups[2].Value} <bus>={part.Usage}, not '{value}'.");
            }

            return new BusOption("spi", BusNumber(match.Groups[1].Value), match.Groups[2].Value, Pin: pins[0],
                File: part.Parse is null ? text : null, Pins: [.. part.Pins.Select((_, i) => i < pins.Count ? pins[i] : null)], Values: text);
        }

        // devices/ads1115.mjs's parseDeviceAnalog: null when the value names no device's input
        private DeviceAnalogOption? ParseDeviceAnalog(string value)
        {
            if (!DeviceAnalogStartPattern().IsMatch(value))
            {
                return null;
            }

            var match = DeviceAnalogPattern().Match(value);
            var address = match.Success ? JsNumber(match.Groups[1].Value) : double.NaN;
            var volts = match.Success ? JsNumber(match.Groups[3].Value) : double.NaN;
            if (!match.Success || !(address >= 0x48 && address <= 0x4b) || !(volts >= -0.3 && volts <= 5.5))
            {
                throw Usage("--adc takes an ADS1115's address (0x48 to 0x4b), an input (A0 to A3) and volts (-0.3 to 5.5) for " +
                    $"it, and maybe a time, e.g. 0x48:A0=1.25V or 0x48:A1=0.6V@100ms, not '{value}'.");
            }

            return new DeviceAnalogOption(address, (int)JsNumber(match.Groups[2].Value), volts, TimeOf(match.Groups[4]));
        }

        // devices/serial-devices.mjs's parseSerialOption, for the RP2040's UARTs (0 and 1); a device with options of a kind of its
        // own (the ESP-AT modem) reads them itself
        private SerialOption ParseSerialOption(string? value)
        {
            int[] uarts = [0, 1];
            var match = SerialPattern().Match(value ?? "");
            var device = match.Success && uarts.Contains(BusNumber(match.Groups[1].Value))
                ? Array.FindIndex(SERIAL_DEVICES, entry => entry.Name == match.Groups[2].Value) : -1;
            var option = match.Success && match.Groups[3].Success ? match.Groups[3].Value : null;
            if (device >= 0 && SERIAL_DEVICES[device].Parse)
            {
                var error = SERIAL_DEVICES[device].Name == "hc12" ? ParseHc12(option) : ParseEspAt(option);
                return error is not null ? throw Usage($"--serial {value}: {error}")
                    : new SerialOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Value, option);
            }

            if (device < 0 || (option is not null && !SERIAL_DEVICES[device].Options.Contains(option)))
            {
                throw Usage($"--serial takes a UART ({string.Join(" or ", uarts)}), a device and maybe an option of its own: " +
                    $"{string.Join(", ", SERIAL_DEVICES.Select(entry => $"{entry.Name}[@{string.Join('|', entry.Options)}]"))}, " +
                    $"e.g. {uarts[^1]}=dfplayer, not '{Str(value)}'.");
            }

            return new SerialOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Value, option);
        }

        // devices/hc12.mjs's parseHc12: the SET pin (0 to 29), maybe c and the other module's channel (1 to 127), maybe none;
        // its error's text, or null
        private static string? ParseHc12(string? text)
        {
            var match = Hc12Pattern().Match(text ?? "");
            return !match.Success || JsNumber(match.Groups[1].Value) > 29
                || (match.Groups[2].Success ? JsNumber(match.Groups[2].Value) : 1) is < 1 or > 127
                ? "an hc12 takes its SET pin after '@' (0 to 29), maybe c and the other module's channel (1 to 127), " +
                    "and maybe none for no other module: 1=hc12@6, 1=hc12@6c3, 1=hc12@6none"
                : null;
        }

        // devices/espat.mjs's parseEspAt: the modem's options (a firmware, silent, any, restart=<ms>, names), with commas
        // between them; its error's text, or null
        private static string? ParseEspAt(string? text)
        {
            var any = false;
            var names = new List<string>();
            foreach (var part in text is null ? [] : text.Split(','))
            {
                var name = EspAtNamePattern().Match(part);
                if (ESPAT_FIRMWARE.Contains(part) || EspAtRestartPattern().IsMatch(part))
                {
                    continue;
                }

                if (part is "silent" or "any")
                {
                    any |= part == "any";
                }
                else if (name.Success && name.Groups[2].Value.Split('.').All(n => JsNumber(n) < 256) &&
                    (name.Groups[3].Success ? JsNumber(name.Groups[3].Value) : 1) is > 0 and < 65536)
                {
                    names.Add(name.Groups[2].Value);
                }
                else
                {
                    return $"espat takes a firmware ({string.Join(", ", ESPAT_FIRMWARE)}), silent, any, restart=<milliseconds> and names " +
                        $"(example.com=127.0.0.1:8080), with commas between them, not '{part}'.";
                }
            }

            var other = names.FirstOrDefault(address => address != ESPAT_HERE);
            return other is not null && !any
                ? $"espat reaches {ESPAT_HERE} alone, the PC itself, unless the option any is given: not {other}." : null;
        }

        // devices/ws2812-pin.mjs's parsePinOption
        private PinOption ParsePinOption(string? value, int pinCount)
        {
            var match = PinPattern().Match(value ?? "");
            if (!match.Success || JsNumber(match.Groups[1].Value) >= pinCount || !PIN_DEVICES.Contains(match.Groups[2].Value))
            {
                throw Usage($"--pin takes a pin (0 to {pinCount - 1}) and a device on it ({string.Join(", ", PIN_DEVICES)}), " +
                    $"e.g. 16=ws2812, not '{Str(value)}'.");
            }

            return new PinOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Value);
        }

        // devices/lcd-pins.mjs's parseLcdOption
        private LcdOption ParseLcdOption(string? value, Func<string, int?> pinOf)
        {
            var match = LcdPattern().Match(value ?? "");
            var pins = match.Success ? match.Groups[1].Value.Split(',').Select(pinOf).ToList() : [];
            if (!match.Success || !LCD_SIZES.Contains(match.Groups[2].Value) || pins.Count < 6 || pins.Count > 7 || pins.Contains(null) ||
                pins.Distinct().Count() != pins.Count)
            {
                throw Usage("--lcd takes the pins of RS, E, D4, D5, D6, D7 and maybe the backlight, all different, and a display " +
                    $"({string.Join(", ", LCD_SIZES)}), e.g. 12,11,5,4,3,2=lcd1602, not '{Str(value)}'.");
            }

            return new LcdOption([.. pins.Select(pin => pin!.Value)], match.Groups[2].Value);
        }

        // devices/tm1638.mjs's parseTm1638Option: the pins of STB, CLK and DIO, and the buttons pressed (0 to 255) from times on
        private Tm1638Option ParseTm1638Option(string? value, Func<string, int?> pinOf)
        {
            var match = Tm1638Pattern().Match(value ?? "");
            var pins = match.Success ? new[] { match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value }.Select(pinOf).ToList() : [];
            var changes = match.Success ? Timeline.Parse(match.Groups[4].Success ? match.Groups[4].Value : "0",
                text => DigitsPattern().IsMatch(text) && JsNumber(text) <= 255 ? (object)JsNumber(text) : null) : null;
            if (!match.Success || pins.Contains(null) || pins.Distinct().Count() != 3 || changes is null)
            {
                throw Usage("--tm1638 takes the pins of STB, CLK and DIO, all different, and maybe the buttons pressed as a " +
                    $"number (bit 0 for S1), each from a time on, e.g. 10,11,12=0,1@500ms,0@600ms, not '{Str(value)}'.");
            }

            return new Tm1638Option([.. pins.Select(pin => pin!.Value)], changes);
        }

        // devices/i2s.mjs's parseI2sOption
        private I2sOption ParseI2sOption(string? value, int pinCount)
        {
            var match = I2sPattern().Match(value ?? "");
            List<double> pins = match.Success ? [JsNumber(match.Groups[2].Value), JsNumber(match.Groups[3].Value), JsNumber(match.Groups[4].Value)] : [];
            if (!match.Success || pins.Any(pin => pin >= pinCount) || pins.Distinct().Count() != 3)
            {
                throw Usage($"--i2s takes a device (mic, mic-right or speaker), its SCK, WS and data pins (0 to {pinCount - 1}, " +
                    $"three of them), and for a microphone a frequency or a file, e.g. mic@14,15,16=440, not '{Str(value)}'.");
            }

            var kind = match.Groups[1].Value;
            var extra = match.Groups[5].Success ? match.Groups[5].Value : null;
            List<int> pinNumbers = [.. pins.Select(pin => (int)pin)];
            if (kind != "speaker" && extra is not null && DecimalPattern().IsMatch(extra))
            {
                return new I2sOption(kind, pinNumbers, JsNumber(extra), null);
            }

            return new I2sOption(kind, pinNumbers, kind == "speaker" || extra is not null ? null : 1000, extra);
        }

        private static double? HertzOf(string text)
        {
            var hertz = JsNumber(text);
            return double.IsFinite(hertz) && hertz >= 0 && hertz <= MAX_HERTZ ? hertz : null;
        }

        // devices/pin-waves.mjs's parseWaveOption
        private WaveOption ParseWaveOption(string? value, int pinCount)
        {
            var match = WavePattern().Match(value ?? "");
            var hertz = match.Success ? HertzOf(match.Groups[2].Value) : null;
            if (!match.Success || JsNumber(match.Groups[1].Value) >= pinCount || hertz is null)
            {
                throw Usage($"--wave takes a pin (0 to {pinCount - 1}), a frequency in hertz up to {JsText.Number(MAX_HERTZ)} and maybe a time, " +
                    $"e.g. 16=286000 or 16=1000@10ms (0 stops it), not '{Str(value)}'.");
            }

            return new WaveOption((int)JsNumber(match.Groups[1].Value), hertz.Value, match.Groups[3].Success ? JsNumber(match.Groups[3].Value) : 0);
        }

        // devices/pin-waves.mjs's parseLoopOption
        private LoopOption ParseLoopOption(string? value, int pinCount)
        {
            var match = LoopPattern().Match(value ?? "");
            var hertz = match.Success ? HertzOf(match.Groups[3].Value) : null;
            if (!match.Success || JsNumber(match.Groups[1].Value) >= pinCount || JsNumber(match.Groups[2].Value) >= pinCount || hertz is null)
            {
                throw Usage($"--loop takes the clock pin and the sample pin (0 to {pinCount - 1}), the part's clock in hertz up to " +
                    $"{JsText.Number(MAX_HERTZ)} and maybe a time, e.g. 16,17=2000000 (0 stops it), not '{Str(value)}'.");
            }

            return new LoopOption((int)JsNumber(match.Groups[1].Value), (int)JsNumber(match.Groups[2].Value), hertz.Value,
                match.Groups[4].Success ? JsNumber(match.Groups[4].Value) : 0);
        }

        // devices/padauk-socket.mjs's parsePadaukOption
        private PadaukOption ParsePadaukOption(string? value, Func<string, int?> pinOf, Func<string, int?> adcOf)
        {
            var parts = (value ?? "").Split(',');
            var name = parts[0].ToLowerInvariant();
            ExitException Wrong(string why) => Usage($"--padauk {why}, e.g. pfs154,pa3=10,pa6=11,pa4=12,vdd=3x2,vpp=2x3.94,boost=7," +
                $"vdd-sense=26/6,vpp-sense=27/6 (the chips: {string.Join(", ", PadaukSocket.Chips.Keys.Append("empty"))}), not '{Str(value)}'.");
            if (name != "empty" && !PadaukSocket.Chips.ContainsKey(name))
            {
                throw Wrong("takes a chip first");
            }

            var config = new PadaukOption(name == "empty" ? null : PadaukSocket.Chips[name], new Dictionary<string, int>(StringComparer.Ordinal),
                0.47, new Dictionary<string, PadaukSenseOption>(StringComparer.Ordinal), null, null, null, null);
            foreach (var part in parts.Skip(1))
            {
                var match = PadaukKeyPattern().Match(part);
                if (!match.Success)
                {
                    throw Wrong($"takes key=value after the chip ('{part}')");
                }

                var key = match.Groups[1].Value;
                var text = match.Groups[2].Value;
                if (key is "pa3" or "pa6" or "pa4" or "boost")
                {
                    var pin = pinOf(text) ?? throw Wrong($"has no pin '{text}' for {key}");
                    if (key == "boost")
                    {
                        config = config with { Boost = pin };
                    }
                    else
                    {
                        config.Pins[key] = pin;
                    }
                }
                else if (key is "vdd" or "vpp")
                {
                    var fixedVolts = PadaukFixedPattern().Match(text);
                    var driven = PadaukDrivenPattern().Match(text);
                    var pin = driven.Success ? pinOf(driven.Groups[1].Value) : null;
                    PadaukSupplyOption supply;
                    if (fixedVolts.Success)
                    {
                        supply = new PadaukSupplyOption(JsNumber(fixedVolts.Groups[1].Value), null, 1);
                    }
                    else if (pin is not null)
                    {
                        supply = new PadaukSupplyOption(null, pin, JsNumber(driven.Groups[2].Value));
                    }
                    else
                    {
                        throw Wrong($"takes {key}=<pin>x<gain> or {key}=<volts>V ('{text}')");
                    }

                    config = key == "vdd" ? config with { Vdd = supply } : config with { Vpp = supply };
                }
                else if (key == "rc")
                {
                    var ms = JsNumber(text);
                    if (!(ms >= 0 && ms <= 100))
                    {
                        throw Wrong($"takes rc=<milliseconds> from 0 to 100 ('{text}')");
                    }

                    config = config with { Rc = ms };
                }
                else if (key is "vdd-sense" or "vpp-sense")
                {
                    var sense = PadaukSensePattern().Match(text);
                    var device = sense.Success ? PadaukSenseDevicePattern().Match(sense.Groups[1].Value) : Match.Empty;
                    var adc = !sense.Success || device.Success ? null : adcOf(sense.Groups[1].Value);
                    if (!sense.Success || (!device.Success && adc is null) || !(JsNumber(sense.Groups[2].Value) > 0))
                    {
                        throw Wrong($"takes {key}=<analog input or ADS1115 channel, e.g. 26 or 0x48:A0>/<divider>[-<volts>] ('{text}')");
                    }

                    config.Senses[key[..3]] = new PadaukSenseOption(
                        device.Success ? JsNumber(device.Groups[1].Value) : null,
                        device.Success ? (int)JsNumber(device.Groups[2].Value) : null,
                        device.Success ? null : adc,
                        JsNumber(sense.Groups[2].Value),
                        sense.Groups[3].Success ? JsNumber(sense.Groups[3].Value) : 0,
                        sense.Groups[1].Value);
                }
                else if (key == "file")
                {
                    config = config with { File = text };
                }
                else
                {
                    throw Wrong($"has no key '{key}'");
                }
            }

            if (!config.Pins.ContainsKey("pa3") || !config.Pins.ContainsKey("pa6") || config.Vdd is null || config.Vpp is null)
            {
                throw Wrong("needs pa3, pa6, vdd and vpp");
            }

            if (config.Chip is not null && !PADAUK_FLASH_KINDS[config.Chip.Kind] && !config.Pins.ContainsKey("pa4"))
            {
                throw Wrong($"needs pa4 for an OTP chip ({config.Chip.Name})");
            }

            return config;
        }

        // profile.mjs's parseProfileOption: an error's text, or null
        private static string? ParseProfileOption(string arg, string? value, Options options)
        {
            if (value is null)
            {
                return $"{arg} needs a value.";
            }

            if (arg == "--profile")
            {
                options.Profile = value;
                return null;
            }

            if (arg == "--profile-waits")
            {
                try
                {
                    options.ProfileWaits = JsonDocument.Parse(File.ReadAllText(value, Encoding.UTF8));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return $"--profile-waits: cannot read '{value}': {FsError(e, value)}";
                }
                catch (JsonException e)
                {
                    // (JSON.parse's message is V8's own, which this does not have word for word)
                    return $"--profile-waits: cannot read '{value}': {e.Message}";
                }

                return null;
            }

            var address = JsNumber(value);
            if (!IsInteger(address) || address < 0)
            {
                return $"--profile-from takes an address, e.g. 0x10000234, not '{value}'.";
            }

            options.ProfileFrom = address;
            return null;
        }

        // --profile-from's address as the shared Profile takes it (profile.mjs compares it with the PC as it is): one past
        // 32 bits, which no PC reaches, as -1
        private static long? ProfileFrom(double? from) => from is { } address ? (address <= uint.MaxValue ? (long)address : -1) : null;

        // --profile-waits' list ([[start, end, kind], ...]) as the shared Profile takes it; none for null (profile.mjs's
        // `?? []`). A start that is not a whole number never meets a PC, so its wait is left out; an end is the first whole
        // address it reaches; a kind other than 1 and 2 is counted apart from both, as profile.mjs counts it. (Only a list of
        // [start, end, kind] numbers is read as profile.mjs reads it: anything else stops the run here.)
        private static List<ProfileWait> ProfileWaits(JsonDocument? waits)
        {
            if (waits is null || waits.RootElement.ValueKind == JsonValueKind.Null)
            {
                return [];
            }

            var list = new List<ProfileWait>();
            foreach (var wait in waits.RootElement.EnumerateArray())
            {
                var start = wait[0].GetDouble();
                var kind = wait[2].GetDouble();
                if (IsInteger(start))
                {
                    list.Add(new ProfileWait((long)start, (long)Math.Ceiling(wait[1].GetDouble()), kind is 1 or 2 ? (int)kind : 0));
                }
            }

            return list;
        }

        // uart-line.mjs's parseUartLineOption: an error's text, or null
        private static string? ParseUartLineOption(string arg, string? value, Options options)
        {
            if (arg == "--uart-timing")
            {
                options.UartTiming = true;
                return null;
            }

            var match = BreakPattern().Match(value ?? "");
            if (!match.Success)
            {
                return $"--break takes a UART (0 or 1) and maybe a time, e.g. 1 or 1@10ms, not '{Str(value)}'.";
            }

            options.Breaks.Add(new BreakOption((int)JsNumber(match.Groups[1].Value), match.Groups[2].Success ? JsNumber(match.Groups[2].Value) : 0));
            return null;
        }

        // ---- the image -------------------------------------------------------------------------------------------------

        // Writes every block's payload into flash; returns how many blocks there were.
        private int LoadUf2(string path, byte[] flash)
        {
            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw Fail($"cannot read '{path}': {FsError(e, path)}");
            }

            if (data.Length == 0 || data.Length % 512 != 0)
            {
                throw Fail($"'{path}' is {data.Length.ToString(CultureInfo.InvariantCulture)} bytes long; a UF2 file is made of 512-byte blocks.");
            }

            var blocks = data.Length / 512;
            for (var block = 0; block < blocks; block++)
            {
                var at = block * 512;
                uint Word(int offset) => BitConverter.ToUInt32(data, at + offset); // little-endian, as getUint32(..., true)
                if (Word(0) != UF2_MAGIC_START0 || Word(4) != UF2_MAGIC_START1 || Word(508) != UF2_MAGIC_END)
                {
                    throw Fail($"block {block.ToString(CultureInfo.InvariantCulture)} of '{path}' does not have the UF2 magic numbers.");
                }

                var flags = Word(8);
                var address = Word(12);
                var size = Word(16);
                if ((flags & UF2_FLAG_FAMILY_ID) != 0 && Word(28) != RP2040_FAMILY_ID)
                {
                    throw Fail($"block {block.ToString(CultureInfo.InvariantCulture)} is for family 0x{JsHex(Word(28))}, not the RP2040 " +
                        $"(0x{JsHex(RP2040_FAMILY_ID)}).");
                }

                if (size > 476 || address < FLASH_START || (long)address + size > FLASH_START + (long)flash.Length)
                {
                    throw Fail($"block {block.ToString(CultureInfo.InvariantCulture)} writes {size.ToString(CultureInfo.InvariantCulture)} bytes at " +
                        $"0x{JsHex(address)}, which is not in flash.");
                }

                Array.Copy(data, at + 32, flash, address - FLASH_START, size);
                _imageBytes += (int)size;
            }

            return blocks;
        }

        // ---- the stand-in boot ROM -----------------------------------------------------------------------------------

        // The ROM's start as the real one has it (datasheet 2.8.3): 'M', 'u', its version at 0x10; the 16-bit pointers to its
        // function table, its data table (empty here) and rom_table_lookup (with the Thumb bit) at 0x14, 0x16 and 0x18; the
        // function table's (code, function) pairs ending with a 0; each function a bkpt and a bx lr.
        private void InstallRom()
        {
            var rom = MemoryMarshal.AsBytes(_mcu.Bootrom.AsSpan());
            void Half(int at, int value)
            {
                MemoryMarshal.AsBytes(_mcu.Bootrom.AsSpan())[at] = (byte)(value & 0xff);
                MemoryMarshal.AsBytes(_mcu.Bootrom.AsSpan())[at + 1] = (byte)((value >> 8) & 0xff);
            }

            rom[0x10] = 0x4d;
            rom[0x11] = 0x75;
            rom[0x12] = 0x01;
            Half(0x14, ROM_FUNCTION_TABLE);
            Half(0x16, ROM_DATA_TABLE);
            Half(0x18, ROM_LOOKUP | 1);
            for (var i = 0; i < ROM_FUNCTIONS.Length; i++)
            {
                var code = ROM_FUNCTIONS[i];
                Half(ROM_FUNCTION_TABLE + 4 * i, code[0] | (code[1] << 8));
                Half(ROM_FUNCTION_TABLE + 4 * i + 2, ((int)ROM_CODE + 4 * i) | 1);
                Half((int)ROM_CODE + 4 * i, 0xbe00 | ((int)ROM_BKPT + i));
                Half((int)ROM_CODE + 4 * i + 2, 0x4770);
            }

            Half(ROM_FUNCTION_TABLE + 4 * ROM_FUNCTIONS.Length, 0);
            // rom_table_lookup(table, code): ldrh r2,[r0]; cmp r2,#0; beq none; cmp r2,r1; beq found; adds r0,#4; b loop;
            // found: ldrh r0,[r0,#2]; bx lr; none: movs r0,#0; bx lr
            int[] lookup = [0x8802, 0x2a00, 0xd005, 0x428a, 0xd001, 0x3004, 0xe7f8, 0x8840, 0x4770, 0x2000, 0x4770];
            for (var i = 0; i < lookup.Length; i++)
            {
                Half(ROM_LOOKUP + 2 * i, lookup[i]);
            }
        }

        // Runs the stand-in ROM function with that index on the core's registers; null, or why the run stops.
        private string? RomFunction(int index)
        {
            var (r0, r1, r2) = (_core.Registers[0], _core.Registers[1], _core.Registers[2]);
            var flash = _mcu.Flash;
            switch (ROM_FUNCTIONS[index])
            {
                case "IF":
                case "EX":
                    _xipOff = true;
                    return null;
                case "FC":
                case "CX":
                    _xipOff = false;
                    return null;
                case "UB":
                    _bootsel = (r0, r1);
                    Log($"{Milliseconds(_clock.Nanos)} reboot: reset_usb_boot({Hex(r0)}, {Hex(r1)}): the chip restarts in " +
                        "BOOTSEL mode, as the drive RPI-RP2");
                    return null;
                case "RE":
                    if (r0 % SECTOR != 0 || r1 % SECTOR != 0 || (double)r0 + r1 > flash.Length)
                    {
                        return $"flash_range_erase(0x{JsHex(r0)}, {r1.ToString(CultureInfo.InvariantCulture)}) was given an offset or count that is not a multiple of " +
                            "4096 bytes in the flash";
                    }

                    flash.AsSpan((int)r0, (int)r1).Fill(0xff);
                    Log($"{Milliseconds(_clock.Nanos)} flash: erased {r1.ToString(CultureInfo.InvariantCulture)} bytes at {Hex(FLASH_START + r0)}");
                    _clock.Tick((r1 / (double)SECTOR) * ERASE_NANOS);
                    return null;
                case "RP":
                    if (r0 % PAGE != 0 || r2 % PAGE != 0 || (double)r0 + r2 > flash.Length)
                    {
                        return $"flash_range_program(0x{JsHex(r0)}, {r2.ToString(CultureInfo.InvariantCulture)}) was given an offset or count that is not a multiple " +
                            "of 256 bytes in the flash";
                    }

                    if (r1 >= FLASH_START && r1 < 0x20000000)
                    {
                        return $"flash_range_program was given bytes in flash (0x{JsHex(r1)}), which cannot be read with XIP off";
                    }

                    for (var i = 0u; i < r2; i++)
                    {
                        flash[r0 + i] &= (byte)_mcu.ReadUint8(unchecked(r1 + i));
                    }

                    Log($"{Milliseconds(_clock.Nanos)} flash: programmed {r2.ToString(CultureInfo.InvariantCulture)} bytes at {Hex(FLASH_START + r0)}");
                    _clock.Tick((r2 / (double)PAGE) * PROGRAM_NANOS);
                    return null;
                default:
                    return null;
            }
        }

        // What each PWM output did last: its last rising and falling edges, the last line printed, and the alarm that says it
        // is steady when no edge comes.
        private sealed class PwmOutput
        {
            public double? Rise { get; set; }

            public double? Fall { get; set; }

            public string? Printed { get; set; }

            public IAlarm Steady { get; set; } = null!;
        }

        private readonly Dictionary<int, PwmOutput> _pwmOutputs = [];

        // Called for every change of a GPIO's level: true when the pin is a PWM output, whose edges are measured rather than
        // printed. A whole period (rising edge to rising edge, high until the falling edge between) is printed when it
        // differs from the one before; no edge for 2.5 of the slice's periods is printed as steady low or high.
        private bool PwmEdge(int index, GPIOPinState state)
        {
            var clock = _clock;
            var pin = _mcu.Gpio[index];
            _pwmOutputs.TryGetValue(index, out var output);
            if (pin.FunctionSelect != FUNCTION_PWM)
            {
                output?.Steady.Cancel();
                _pwmOutputs.Remove(index);
                return false;
            }

            void Print(PwmOutput printing, string text)
            {
                if (text != printing.Printed)
                {
                    Log($"{Milliseconds(clock.Nanos)} GPIO{index.ToString(CultureInfo.InvariantCulture)} PWM {text}");
                    printing.Printed = text;
                }
            }

            if (output is null)
            {
                var created = output = new PwmOutput();
                output.Steady = clock.CreateAlarm(() =>
                {
                    Print(created, $"steady {(pin.OutputValue ? "high" : "low")}");
                    created.Rise = null; // the next period starts with the next rising edge
                    created.Fall = null;
                });
                _pwmOutputs[index] = output;
            }

            var now = clock.Nanos;
            var high = state == GPIOPinState.High;
            if (high && output.Rise is { } rise && output.Fall is { } fall && fall > rise)
            {
                var period = now - rise;
                var highTime = fall - rise;
                Print(output, $"{JsText.Fixed(1e9 / period, 2)} Hz, duty {JsText.Fixed((100 * highTime) / period, 2)}% " +
                    $"({JsText.Fixed(highTime / 1000, 2)} us high)");
            }

            if (high)
            {
                output.Rise = now;
            }
            else
            {
                output.Fall = now;
            }

            // the slice's period: its counter's wraps, through its divider
            var slice = _mcu.Pwm.Channels[(index >> 1) & 7];
            output.Steady.Schedule((2.5 * (slice.Timer.Top + 1) * slice.Timer.Prescaler * 1e9) / _mcu.ClkSys);
            return true;
        }

        // The first option of a later phase's part that the run asks for, or null.
        private static string? LaterOption(Options options)
        {
            // later: P3 (devices/serial-devices.mjs); a catalog part the shared devices do not have waits in MissingDevice
            return options.Serial.Count > 0 ? "--serial"
                : null;
        }

        // run.mjs's TM1638_STATES: a pin's state as the TM1638 board takes it (a bus keeper's input as an input)
        private static Simulators.PinState Tm1638State(GPIOPinState state) => state switch
        {
            GPIOPinState.Low => Simulators.PinState.Low,
            GPIOPinState.High => Simulators.PinState.High,
            GPIOPinState.InputPullUp => Simulators.PinState.InputPullUp,
            GPIOPinState.InputPullDown => Simulators.PinState.InputPullDown,
            _ => Simulators.PinState.Input,
        };

        // A pin's number as the shared devices take it ("17": Rp2Chip.FindPin; not "GPIO17", which the shared Padauk socket
        // would take for the ESP32's DAC on GPIO25 and GPIO26)
        private static string PinText(int pin) => pin.ToString(CultureInfo.InvariantCulture);

        // An --i2c or --spi option of devices/buses.mjs's parseBusOption as the shared devices take it (DeviceCatalog's
        // BusDevice): a part's values (spi-parts.mjs's changes) or file in File, as SpiParts.Attach reads them.
        private static BusDevice SharedDevice(BusOption option) => option.Kind == "i2c"
            ? new BusDevice("i2c", option.Bus, option.Device, (int)option.Address!.Value, option.At, File: option.File)
            : new BusDevice("spi", option.Bus, option.Device, Pin: option.Pin is { } pin ? PinText(pin) : null,
                File: option.Pins is null ? option.File : option.Values,
                Pins: option.Pins?.Select(part => part is { } number ? PinText(number) : null).ToList());

        // devices/padauk-socket.mjs's attachPadaukRp2, on the shared PadaukSocket: the socket on its pins (each watched at the
        // changes of its level, Rp2Chip.LevelPins), and each measurement on the ADC set as a conversion starts (rp2040js's
        // onADCRead wrapped: the measurement's volts, against the ADC's 3.3 V, as a reading of 4096, at most 4095)
        private PadaukSocket AttachPadauk(Rp2Chip chip, PadaukOption padauk)
        {
            string? Pin(int? pin) => pin is { } number ? PinText(number) : null;
            PadaukSupply Supply(PadaukSupplyOption supply) => new(Pin(supply.Pin), supply.Gain, supply.Volts);
            // an analog input of the chip (26 to 29), or an ADS1115's channel (padauk-socket.mjs's analog-source entries)
            PadaukSense? Sense(string name) => !padauk.Senses.TryGetValue(name, out var sense) ? null
                : sense.Adc is { } adc ? new PadaukSense($"GPIO{(26 + adc).ToString(CultureInfo.InvariantCulture)}", sense.Divider, sense.Offset)
                : new PadaukSense("", sense.Divider, sense.Offset) { Ads1115 = ((int)sense.Address!.Value, sense.Channel!.Value) };
            int? pa4 = padauk.Pins.TryGetValue("pa4", out var pin4) ? pin4 : null;
            foreach (var watched in new[] { padauk.Pins["pa3"], pa4, padauk.Vdd!.Pin, padauk.Vpp!.Pin, padauk.Boost })
            {
                if (watched is { } pin)
                {
                    chip.LevelPins.Add(pin);
                }
            }

            var socket = PadaukSocket.Attach(chip, new PadaukSocketOption(padauk.Chip, PinText(padauk.Pins["pa3"]), PinText(padauk.Pins["pa6"]),
                Pin(pa4), Supply(padauk.Vdd), Supply(padauk.Vpp), Pin(padauk.Boost), padauk.Rc, Sense("vdd"), Sense("vpp"), padauk.File)
                { VppSenseFirst = padauk.Senses.Keys.FirstOrDefault() == "vpp" },
                chip.Pin)!;
            var adcSenses = padauk.Senses.Where(sense => sense.Value.Adc is not null).ToList();
            if (adcSenses.Count > 0)
            {
                var adc = _mcu.Adc;
                var start = adc.OnADCRead;
                adc.OnADCRead = channel =>
                {
                    foreach (var (name, sense) in adcSenses)
                    {
                        adc.ChannelValues[sense.Adc!.Value] = Math.Min(4095, JsText.Round((socket.Sense(name) / 3.3) * 4096));
                    }

                    start(channel);
                };
            }

            return socket;
        }

        // A device the run asks for that chipsim's shared devices do not have yet (catalog.mjs's I2C devices from air.mjs,
        // light-heat.mjs, motion-fusion.mjs and pn532.mjs; spi-parts.mjs's pn532, w5500, large-tft.mjs's TFTs and
        // sx1262.mjs's radio), or a Padauk socket's measurement on an ADS1115, which the shared socket does not take: its
        // option and name, or null.
        private static string? MissingDevice(Options options)
        {
            foreach (var option in options.Buses.OfType<BusOption>())
            {
                if (option.Kind == "i2c" ? !DeviceCatalog.I2cDevices.Contains(option.Device)
                    : !DeviceCatalog.SpiDevices.Contains(option.Device) && !SpiParts.IsPart(option.Device))
                {
                    return $"--{option.Kind} {option.Device}";
                }
            }

            return null;
        }

        // ---- the run ----------------------------------------------------------------------------------------------------

        public int Execute(IReadOnlyList<string> args)
        {
            var options = ParseArguments(args);
            _clock = new SimulationClock();
            var clock = _clock;
            var mcu = _mcu = new RP2040(clock);
            // errors only (the peripherals rp2040js does not model warn on every access); an error stops the run
            mcu.Logger = new ConsoleLogger(LogLevel.Error, stdout, stderr, true);
            mcu.ConsoleWarn = stderr;
            if (options.FlashFile is not null && File.Exists(options.FlashFile))
            {
                var saved = File.ReadAllBytes(options.FlashFile);
                Array.Copy(saved, mcu.Flash, Math.Min(saved.Length, mcu.Flash.Length));
            }

            var blocks = LoadUf2(options.Image!, mcu.Flash);
            // the PIOs, run in simulated time (pio.mjs)
            var pio = new Rp2040Pio(mcu);

            var boot2 = mcu.Flash.AsSpan(0, BOOT2_SIZE);
            var expected = BitConverter.ToUInt32(mcu.Flash, 252);
            var actual = BootRomCrc(boot2[..252]);
            if (actual != expected)
            {
                throw Fail("the boot ROM would not start this image: the CRC of boot2 (the first 252 bytes of flash) is " +
                    $"0x{JsHex(actual)}, but bytes 252-255 say 0x{JsHex(expected)}.");
            }

            if (LaterOption(options) is { } later)
            {
                // not run.mjs's: chipsim's port has not got this part yet, and a run without it would print other lines
                Error($"run.mjs: {later} is not in chipsim's RP2040 simulator yet (a later phase of its port).");
                return 2;
            }

            if (MissingDevice(options) is { } missing)
            {
                // not run.mjs's: chipsim's shared devices have not got this one yet
                Error($"run.mjs: {missing} is not in chipsim's RP2040 simulator yet (chipsim's shared devices do not have it).");
                return 2;
            }

            Log($"booting {options.Image} ({blocks.ToString(CultureInfo.InvariantCulture)} UF2 blocks), running {JsText.Number(options.Ms)} ms of simulated time");

            var core = _core = mcu.Core;

            // rp2040js starts a handler at its vector's address with bit 0 still set, which the core drops (Armv6-M Architecture
            // Reference Manual, ExceptionTaken: the bit is the Thumb state); a jump table there, whose base is the PC, read a byte
            // off (docs/contributing/chipsim-rp2.md's kept table: run.mjs clears it as the handler starts, so this does too)
            var exceptionEntry = core.ExceptionEntry;
            core.ExceptionEntry = number =>
            {
                exceptionEntry(number);
                core.PC &= ~1u;
            };

            // the chip on chipsim's shared devices (Rp2Chip): their time is the clock's, their pins the GPIOs, their lines run.mjs's
            var chip = new Rp2Chip(new Rp2040Model(mcu), _imageBytes, Log);

            // the devices on pins (--pin: devices/ws2812-pin.mjs's chains, the shared Ws2812Pin): each takes its pin's highs and
            // lows, which are not printed
            var finishPins = Ws2812Pin.Attach(chip, [.. options.Pins.Select(pin => new PinDevice(PinText(pin.Pin), pin.Device))], chip.Pin);
            options.Pins.ForEach(pin => chip.DevicePins.Add(pin.Pin));
            // a character LCD's pins (--lcd: devices/lcd-pins.mjs, the shared LcdOnPins): their edges are the display's, not printed
            var finishLcd = LcdOnPins.Attach(chip, options.Lcd is { } lcd ? new LcdPinsOption([.. lcd.Pins.Select(PinText)], lcd.Device) : null,
                chip.Pin);
            options.Lcd?.Pins.ToList().ForEach(pin => chip.DevicePins.Add(pin));

            // the pins an --input drives (from its time on): the others follow their pad's pull, as the chip's pads do (a pin with
            // a pull-up and nothing attached reads high, with a pull-down or none low; rp2040js leaves an undriven input low)
            var driven = chip.Driven;
            // the I2S parts (--i2s: devices/i2s.mjs, Devices/I2s.cs): each takes its pins' highs and lows, which are not printed; a
            // microphone drives its data pin
            var i2sDevices = options.I2s.Select(option => I2sDevice.Create(new Devices.I2sOption(option.Kind, option.Pins, option.Hertz, option.File),
                chip, text => Log($"{Milliseconds(clock.Nanos)} {text}"), chip.Drive)).ToList();
            var i2sPins = new Dictionary<int, List<I2sDevice>>();
            for (var n = 0; n < options.I2s.Count; n++)
            {
                foreach (var i2sPin in options.I2s[n].Pins)
                {
                    if (!i2sPins.TryGetValue(i2sPin, out var parts))
                    {
                        i2sPins[i2sPin] = parts = [];
                    }

                    parts.Add(i2sDevices[n]);
                }
            }

            // a TM1638 board (--tm1638: devices/tm1638.mjs, the shared Tm1638OnPins): its three pins' states are the board's, not
            // printed; it drives DIO's level from outside
            var tm1638 = options.Tm1638 is { } board
                ? new Tm1638OnPins(new Devices.Tm1638Option([.. board.Pins.Select(PinText)], [.. board.Changes.Select(change => (change.At, (int)(double)change.Value))]),
                    chip, text => Log($"{Milliseconds(clock.Nanos)} {text}"), high => chip.Drive(board.Pins[2], high))
                : null;
            int[] tm1638Pins = [.. options.Tm1638?.Pins ?? []];
            var quiet = new HashSet<int>(QuietPins(options.Buses)); // (chip selects that would drown the rest)
            for (var index = 0; index < mcu.Gpio.Length; index++)
            {
                var pinIndex = index;
                var pin = mcu.Gpio[index];
                pin.AddListener((state, _) =>
                {
                    if (tm1638 is not null && Array.IndexOf(tm1638Pins, pinIndex) is var role and >= 0)
                    {
                        tm1638.Pin(role, Tm1638State(state));
                        return; // a TM1638 board's pin: its states are the board's
                    }

                    if (!driven.Contains(pinIndex) && (state == GPIOPinState.Input || state == GPIOPinState.InputPullUp ||
                        state == GPIOPinState.InputPullDown))
                    {
                        pin.SetInputValue(state == GPIOPinState.InputPullUp);
                    }

                    if (PwmEdge(pinIndex, state))
                    {
                        return; // a PWM output: measured below, not printed edge by edge
                    }

                    if (i2sPins.TryGetValue(pinIndex, out var i2sParts) && (state == GPIOPinState.High || state == GPIOPinState.Low))
                    {
                        i2sParts.ForEach(part => part.Level(pinIndex, state == GPIOPinState.High));
                        return; // an I2S part's pin: its edges are the part's
                    }

                    if (chip.DevicePins.Contains(pinIndex) && (state == GPIOPinState.High || state == GPIOPinState.Low))
                    {
                        return; // a device's pin (--pin, --lcd): its edges are the device's (Rp2Chip.ListenToPins hands them on)
                    }

                    if (quiet.Contains(pinIndex))
                    {
                        return;
                    }

                    Log($"{Milliseconds(clock.Nanos)} GPIO{pinIndex.ToString(CultureInfo.InvariantCulture)} {PinState(state)}");
                });
            }

            // each pin's changes to the devices that watch it (the devices on pins above, the Padauk socket's and the buses' below:
            // padauk-socket.mjs's and buses.mjs's listeners, which come after run.mjs's own)
            chip.ListenToPins();

            var uartBytes = new List<byte>();
            var uartLine = new List<byte>();
            mcu.Uart[0].OnByte = value =>
            {
                uartBytes.Add((byte)value);
                if (value == 0x0a)
                {
                    Log($"{Milliseconds(clock.Nanos)} UART0: {StripCr(Latin1(uartLine))}");
                    uartLine.Clear();
                }
                else
                {
                    uartLine.Add((byte)value);
                }
            };
            mcu.Uart[0].OnBaudRateChange = baud => Log($"{Milliseconds(clock.Nanos)} UART0 baud {JsText.Number(baud)}");

            // the USB host on the USB controller (usb-host.mjs: UsbHost): a program whose console is the USB port meets it once its
            // pull-up is on; any other never does
            var usbHost = new UsbHost(new UsbHostIo(
                mcu.UsbCtrl,
                mcu.UsbDPRAM,
                () => clock.Nanos,
                clock.CreateAlarm,
                (endpoint, bytes) => mcu.UsbCtrl.EndpointReadDone(endpoint, [.. bytes.Select(value => unchecked((byte)value))]),
                text => Log($"{Milliseconds(clock.Nanos)} {text}")), options.Usb);

            // a Padauk chip in a programmer's socket (--padauk: devices/padauk-socket.mjs, the shared PadaukSocket): the pins it
            // drives are driven as an --input drives them; its supplies' measurements on the ADC are set as each conversion starts
            var socket = options.Padauk is { } padauk ? AttachPadauk(chip, padauk) : null;

            // the simulated devices on the I2C and SPI buses (--i2c, --spi: devices/buses.mjs, Rp2Buses), and what the buses do
            var finishBuses = Rp2Buses.Attach(chip, [.. options.Buses.OfType<BusOption>().Select(SharedDevice)],
                [.. options.Buses.OfType<DeviceAnalogOption>().Select(input =>
                    new DeviceAnalogInput((int)input.Address, input.Channel, input.Volts, input.At))]);
            // the Padauk socket's supplies measured on an ADS1115 (its sources, which run.mjs adds to the bus options): the buses
            // come after the socket here, so the ADS1115s take them now (PadaukSocket.Sources)
            foreach (var source in socket?.Sources ?? [])
            {
                foreach (var bus in chip.I2cBuses)
                {
                    if (bus.Devices.GetValueOrDefault(source.Address) is Ads1115 converter)
                    {
                        converter.Source(source.Channel, source.Volts);
                    }
                }
            }

            // the levels from the start, then the changes at their times, as alarms of the simulated clock: a core asleep until
            // one of them wakes up for it, as the chip would
            foreach (var (pinNumber, high, at) in options.Inputs)
            {
                if (at is null)
                {
                    chip.Drive(pinNumber, high);
                }
                else
                {
                    clock.CreateAlarm(() =>
                    {
                        Log($"{Milliseconds(clock.Nanos)} input: GPIO{pinNumber.ToString(CultureInfo.InvariantCulture)} {(high ? "high" : "low")}");
                        chip.Drive(pinNumber, high);
                    }).Schedule(at.Value * 1e6);
                }
            }

            StartSerialAnalog(options);
            AttachUartLine(options);
            // later: P3 (devices/serial-devices.mjs): the devices on the UARTs (--serial)

            // the waves and loops on pins (--wave, --loop: devices/pin-waves.mjs, the shared PinWaves): their pins driven as an
            // --input drives them, their edges not printed
            PinWaves.Attach(chip, [.. options.Waves.Select(wave => new PinWave(PinText(wave.Pin), wave.Hertz, wave.At))],
                [.. options.Loops.Select(loop => new PinLoop(PinText(loop.Clock), PinText(loop.Sample), loop.Hertz, loop.At))], chip.Pin);

            // the boot ROM's part: boot2 copied to the top of RAM and run from there, as if called with lr = 0
            boot2.CopyTo(mcu.Sram.AsSpan((int)(BOOT2_RAM_ADDRESS - 0x20000000)));
            core.SP = ROM_STACK_TOP;
            core.LR = 0;
            core.PC = BOOT2_RAM_ADDRESS;

            InstallRom();

            mcu.OnBreak = code =>
            {
                // a stand-in ROM function's bkpt (the core is past it, at its bx lr), or the program's own
                var at = core.PC - 2;
                if (at >= ROM_CODE && at < ROM_CODE + 4 * ROM_FUNCTIONS.Length && code == ROM_BKPT + (at - ROM_CODE) / 4.0)
                {
                    _romFailure = RomFunction((int)(code - ROM_BKPT));
                    return;
                }

                _breakpoint = code;
            };

            // --profile: the cycles of each instruction (profile.mjs, the shared Profile)
            var profile = options.Profile is null ? null : new Profile(chip, ProfileFrom(options.ProfileFrom), ProfileWaits(options.ProfileWaits));

            var end = options.Ms * 1e6;
            var reason = $"{JsText.Number(options.Ms)} ms of simulated time have passed";
            var exitCode = 0;
            var cycleNanos = 1e9 / mcu.ClkSys;
            while (clock.Nanos < end)
            {
                if (core.Waiting && pio.Busy())
                {
                    // asleep while a PIO has bits to send: its cycles until the next alarm (or the end), or until it rests
                    var until = Math.Min(clock.NextAlarm is null ? end : clock.Nanos + clock.NanosToNextAlarm, end);
                    do
                    {
                        pio.Cycle();
                        clock.Tick(cycleNanos);
                    }
                    while (clock.Nanos < until && core.Waiting && pio.Busy());
                }
                else if (core.Waiting)
                {
                    if (clock.NextAlarm is null || OnlySignals(clock))
                    {
                        if (core.IPSR == 0)
                        {
                            reason = "the program has finished: the core sleeps and nothing is scheduled to wake it";
                        }
                        else
                        {
                            reason = $"the program is stuck in the {ExceptionName(core.IPSR)} handler: the core sleeps there and " +
                                "nothing is scheduled to wake it";
                            exitCode = 3;
                        }

                        break;
                    }

                    var nanos = Math.Min(clock.NanosToNextAlarm, end - clock.Nanos);
                    profile?.Slept(nanos);
                    clock.Tick(nanos);
                }
                else
                {
                    var pc = core.PC;
                    try
                    {
                        var nanos = clock.Nanos;
                        var entered = profile is null ? 0 : core.SP;
                        var cycles = core.ExecuteInstruction();
                        profile?.Executed(pc, cycles, core.SP, nanos, entered);
                        if (pio.Busy())
                        {
                            // a PIO with bits to send: cycle by cycle, so each edge has its cycle's time
                            for (var cycle = 0; cycle < cycles; cycle++)
                            {
                                pio.Cycle();
                                clock.Tick(cycleNanos);
                            }
                        }
                        else
                        {
                            clock.Tick((cycles * 1e9) / mcu.ClkSys);
                        }
                    }
                    catch (Exception e) when (e is not ExitException)
                    {
                        reason = $"the simulator stopped at pc {Hex(pc)}: {e.Message}";
                        exitCode = 3;
                        break;
                    }

                    if (_breakpoint is { } breakpoint)
                    {
                        // the runtime stops this way on a division by zero
                        reason = $"the program hit a breakpoint (bkpt #{breakpoint.ToString(CultureInfo.InvariantCulture)}) at pc {Hex(pc)}, e.g. a division by zero";
                        exitCode = 3;
                        break;
                    }

                    if (_romFailure is not null)
                    {
                        reason = $"the program called the ROM wrongly (from {Hex(core.LR & ~1u)}): {_romFailure}";
                        exitCode = 3;
                        break;
                    }

                    if (_bootsel is not null)
                    {
                        reason = "the program rebooted the chip into BOOTSEL (the boot ROM's reset_usb_boot), as the 1200-baud touch asks";
                        break;
                    }

                    if (_xipOff && core.PC >= FLASH_START && core.PC < 0x20000000)
                    {
                        reason = $"the program ran code in flash (pc {Hex(core.PC)}, after {Hex(pc)}) while XIP was off: the code that " +
                            "writes flash must run from RAM, with interrupts off";
                        exitCode = 3;
                        break;
                    }
                }
            }

            // what the USB controller had already sent when the run stopped (the model hands an IN packet to the host 10
            // microseconds after the program makes it AVAILABLE), for a program whose USB port is attached
            if (usbHost.Attached)
            {
                var settled = clock.Nanos + 100e3;
                while (clock.NextAlarm is not null && clock.Nanos + clock.NanosToNextAlarm <= settled)
                {
                    clock.Tick(clock.NanosToNextAlarm);
                }
            }

            usbHost.Finish();
            if (options.Usb.File is not null)
            {
                File.WriteAllBytes(options.Usb.File, [.. usbHost.ConsoleBytes]);
            }

            if (usbHost.Errors > 0 && exitCode == 0)
            {
                exitCode = 3;
            }

            // what the devices have not printed yet (an LCD that has not settled, a frame of LEDs)
            finishBuses();
            finishPins();
            finishLcd();
            tm1638?.Finish();
            i2sDevices.ForEach(device => device.Finish());
            socket?.Finish();

            if (uartLine.Count > 0)
            {
                Log($"{Milliseconds(clock.Nanos)} UART0: {Latin1(uartLine)} (no line ending)");
            }

            if (options.FlashFile is not null)
            {
                File.WriteAllBytes(options.FlashFile, mcu.Flash);
            }

            if (options.Uart0 is not null)
            {
                File.WriteAllBytes(options.Uart0, [.. uartBytes]);
            }

            profile?.Write(options.Profile!, clock.Nanos);

            Log($"{Milliseconds(clock.Nanos)} stopped: {reason}");
            return exitCode;
        }

        // UART1's output, as UART0's; the sends, byte after byte at the port's speed; the analog inputs' voltages.
        private void StartSerialAnalog(Options options)
        {
            var clock = _clock;
            var uart1Line = new List<byte>();
            _mcu.Uart[1].OnByte = value =>
            {
                if (value == 0x0a)
                {
                    Log($"{Milliseconds(clock.Nanos)} UART1: {StripCr(Latin1(uart1Line))}");
                    uart1Line.Clear();
                }
                else
                {
                    uart1Line.Add((byte)value);
                }
            };
            _mcu.Uart[1].OnBaudRateChange = baud => Log($"{Milliseconds(clock.Nanos)} UART1 baud {JsText.Number(baud)}");

            foreach (var port in new[] { 0, 1 })
            {
                var queue = new Queue<SendOption>(options.Sends.Where(send => send.Port == port));
                if (queue.Count == 0)
                {
                    continue;
                }

                // one send after the other, in the order given, each from its time (or once the one before is done)
                var uart = _mcu.Uart[port];
                SendOption? send = null;
                var next = 0;
                IAlarm alarm = null!;
                alarm = clock.CreateAlarm(() =>
                {
                    if (send is null)
                    {
                        send = queue.Dequeue();
                        next = 0;
                        Log($"{Milliseconds(clock.Nanos)} input: UART{port.ToString(CultureInfo.InvariantCulture)} {send.Label ?? $"\"{Escaped(send.Bytes)}\""}");
                    }

                    if (next < send.Bytes.Count)
                    {
                        uart.FeedByte(send.Bytes[next++]);
                    }

                    var baudRate = uart.BaudRate;
                    var byteNanos = (10 * 1e9) / (baudRate == 0 || double.IsNaN(baudRate) ? 115200 : baudRate);
                    if (next < send.Bytes.Count)
                    {
                        alarm.Schedule(byteNanos);
                    }
                    else if (queue.Count > 0)
                    {
                        send = null;
                        alarm.Schedule(Math.Max(byteNanos, (queue.Peek().At ?? 0) * 1e6 - clock.Nanos));
                    }
                });
                alarm.Schedule((queue.Peek().At ?? 0) * 1e6);
            }

            // the temperature sensor reads 27 C unless an --adc says otherwise (rp2040js starts every input at 0 V)
            _mcu.Adc.ChannelValues[ADC_TEMPERATURE] = JsText.Round((0.706 / ADC_REFERENCE) * 4096);
            foreach (var (input, what, reading, at) in options.Adc)
            {
                if (at is null)
                {
                    _mcu.Adc.ChannelValues[input] = reading;
                }
                else
                {
                    clock.CreateAlarm(() =>
                    {
                        Log($"{Milliseconds(clock.Nanos)} input: {what} ({JsText.Number(reading)})");
                        _mcu.Adc.ChannelValues[input] = reading;
                    }).Schedule(at.Value * 1e6);
                }
            }
        }

        // uart-line.mjs's attachUartLine: a frame format other than the one printed last (8N1 to begin with) and a break
        // sent, each printed; with --uart-timing the bytes sent timed as the PL011 sends them (FR's BUSY, TXFE and TXFF; each
        // run of them printed once its last stop bit has gone); and --break's breaks into a receiver. (Its onStart, which
        // only two-chips.mjs's uart-wire.mjs gives, is not here.)
        private void AttachUartLine(Options options)
        {
            var clock = _clock;
            for (var port = 0; port < _mcu.Uart.Length; port++)
            {
                var uart = _mcu.Uart[port];
                var name = $"UART{port.ToString(CultureInfo.InvariantCulture)}";
                var shown = "8N1"; // the format last printed: 8N1 to begin with
                double? breakSince = null;
                // --uart-timing: when each byte waiting starts (nanos), when the last one ends, and the bytes of the run
                var starts = new Queue<double>();
                var end = 0.0;
                var run = new List<uint>();
                IAlarm idle = null!;
                idle = clock.CreateAlarm(() =>
                {
                    if (clock.Nanos < end)
                    {
                        idle.Schedule(end - clock.Nanos);
                        return;
                    }

                    var shownBytes = string.Join(' ', run.Take(16).Select(value => JsText.Hex((int)value)));
                    var more = run.Count > 16 ? $" and {(run.Count - 16).ToString(CultureInfo.InvariantCulture)} more" : "";
                    Log($"{Milliseconds(clock.Nanos)} {name} sent {run.Count.ToString(CultureInfo.InvariantCulture)} byte{(run.Count == 1 ? "" : "s")}: " +
                        $"{shownBytes}{more}, the last stop bit at {JsText.Fixed(end / 1e6, 3)} ms");
                    run.Clear();
                });

                uart.ReplacedWriteUint32 = (offset, value) =>
                {
                    if (offset == UARTLCR_H)
                    {
                        var format = FormatOf(unchecked((uint)value));
                        if (format != shown)
                        {
                            shown = format;
                            Log($"{Milliseconds(clock.Nanos)} {name} format {format}");
                        }

                        if ((value & LCR_BRK) != 0 && breakSince is null)
                        {
                            breakSince = clock.Nanos;
                            Log($"{Milliseconds(clock.Nanos)} {name} break");
                        }
                        else if ((value & LCR_BRK) == 0 && breakSince is not null)
                        {
                            Log($"{Milliseconds(clock.Nanos)} {name} break ended, {JsText.Fixed((clock.Nanos - breakSince.Value) / 1e3, 3)} us low");
                            breakSince = null;
                        }
                    }
                    else if (offset == UARTDR && options.UartTiming)
                    {
                        // the byte starts once the one before has ended, and takes its frame's bits (LCR_H's, as it was before
                        // this write) at 16 * the divisor clk_peri cycles a bit
                        var bitNanos = (16 * uart.BaudDivider * 1e9) / _mcu.ClkPeri;
                        var start = Math.Max(clock.Nanos, end);
                        starts.Enqueue(start);
                        end = start + BitsOf(uart.LineCtrlRegister) * bitNanos;
                        if (run.Count == 0)
                        {
                            idle.Schedule(end - clock.Nanos);
                        }

                        run.Add(unchecked((uint)value) & 0xff);
                    }

                    uart.WriteUint32(offset, value);
                };

                if (options.UartTiming)
                {
                    // FR as the PL011 has it while it sends, in place of the class's (uart-line.mjs defines its own flags on the
                    // object, which readUint32 reads): BUSY until the last stop bit has gone, TXFE only when no byte waits to
                    // start, TXFF when 32 do
                    uart.ReplacedFlags = () =>
                    {
                        while (starts.Count > 0 && starts.Peek() <= clock.Nanos)
                        {
                            starts.Dequeue();
                        }

                        var sending = clock.Nanos < end;
                        return (uart.Flags & ~(FR_TXFE | FR_TXFF)) | (sending ? FR_BUSY : 0) | (starts.Count == 0 ? FR_TXFE : 0) |
                            (starts.Count >= FIFO_DEPTH ? FR_TXFF : 0);
                    };
                }
            }

            foreach (var (port, at) in options.Breaks)
            {
                clock.CreateAlarm(() =>
                {
                    Log($"{Milliseconds(clock.Nanos)} input: UART{port.ToString(CultureInfo.InvariantCulture)} break");
                    _mcu.Uart[port].FeedByte(DR_BE);
                }).Schedule(at * 1e6);
            }
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------------

    // The frame format LCR_H says, e.g. "8E1" (uart-line.mjs's formatOf).
    private static string FormatOf(uint lcr)
    {
        var parity = (lcr & LCR_PEN) == 0 ? 'N' : (lcr & LCR_EPS) != 0 ? 'E' : 'O';
        return $"{5 + ((lcr >> 5) & 3)}{parity}{((lcr & LCR_STP2) != 0 ? 2 : 1)}";
    }

    // The bits of a character in LCR_H's format: start, data, parity, stop (uart-line.mjs's bitsOf).
    private static uint BitsOf(uint lcr) => 1 + 5 + ((lcr >> 5) & 3) + ((lcr & LCR_PEN) != 0 ? 1u : 0) + ((lcr & LCR_STP2) != 0 ? 2u : 1);

    // CRC-32/MPEG-2 (polynomial 0x04c11db7, not reflected, starting at 0xffffffff, not inverted): the boot ROM's.
    private static uint BootRomCrc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xffffffffu;
        foreach (var value in bytes)
        {
            crc ^= (uint)value << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04c11db7 : crc << 1;
            }
        }

        return crc;
    }

    private static string Milliseconds(double nanos) => $"[{JsText.Fixed(nanos / 1e6, 3).PadLeft(10)} ms]";

    private static string Hex(uint value) => $"0x{value.ToString("x8", CultureInfo.InvariantCulture)}";

    // value.toString(16) of an unsigned value
    private static string JsHex(uint value) => value.ToString("x", CultureInfo.InvariantCulture);

    private static string ExceptionName(uint number) => number switch
    {
        2 => "NMI",
        3 => "HardFault",
        11 => "SVCall",
        14 => "PendSV",
        15 => "SysTick",
        >= 16 => $"IRQ {(number - 16).ToString(CultureInfo.InvariantCulture)}",
        _ => $"exception {number.ToString(CultureInfo.InvariantCulture)}",
    };

    private static string PinState(GPIOPinState state) => state switch
    {
        GPIOPinState.Low => "low",
        GPIOPinState.High => "high",
        GPIOPinState.Input => "input",
        GPIOPinState.InputPullUp => "input pull-up",
        GPIOPinState.InputPullDown => "input pull-down",
        GPIOPinState.InputBusKeeper => "input bus-keeper",
        _ => $"state {((int)state).ToString(CultureInfo.InvariantCulture)}",
    };

    // True when every alarm of the clock still to come is a wave's or a loop's (devices/pin-waves.mjs's onlySignals).
    private static bool OnlySignals(SimulationClock clock)
    {
        for (var alarm = clock.NextAlarm; alarm is not null; alarm = alarm.Next)
        {
            if (!alarm.Signal)
            {
                return false;
            }
        }

        return true;
    }

    // Buffer.from(bytes).toString('latin1')
    private static string Latin1(List<byte> bytes) => string.Create(bytes.Count, bytes, (span, list) =>
    {
        for (var i = 0; i < list.Count; i++)
        {
            span[i] = (char)list[i];
        }
    });

    // .replace(/\r$/, '')
    private static string StripCr(string text) => text.EndsWith('\r') ? text[..^1] : text;

    // String(value) of a value that may be undefined
    private static string Str(string? value) => value ?? "undefined";

    // Number.isInteger
    private static bool IsInteger(double value) => double.IsFinite(value) && Math.Floor(value) == value;

    // fs's error message for a file that cannot be read, as Node words it ("ENOENT: no such file or directory, open 'x'")
    private static string FsError(Exception e, string path) =>
        Directory.Exists(path) ? "EISDIR: illegal operation on a directory, read"
        : e is FileNotFoundException or DirectoryNotFoundException ? $"ENOENT: no such file or directory, open '{path}'"
        : e is UnauthorizedAccessException ? $"EACCES: permission denied, open '{path}'"
        : e.Message;

    /// <summary>
    /// JavaScript's Number(text) (ECMA-262 StringToNumber): the text without the white space around it, a decimal number
    /// (with a sign, a fraction, an exponent), Infinity, or 0x, 0o, 0b digits; 0 for nothing; NaN for anything else.
    /// </summary>
    internal static double JsNumber(string text)
    {
        var s = text.AsSpan();
        var start = 0;
        var end = s.Length;
        while (start < end && IsJsSpace(s[start]))
        {
            start++;
        }

        while (end > start && IsJsSpace(s[end - 1]))
        {
            end--;
        }

        var trimmed = s[start..end].ToString();
        if (trimmed.Length == 0)
        {
            return 0;
        }

        if (trimmed.Length > 2 && trimmed[0] == '0' && trimmed[1] is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            var radix = trimmed[1] is 'x' or 'X' ? 16 : trimmed[1] is 'o' or 'O' ? 8 : 2;
            var value = BigInteger.Zero;
            foreach (var c in trimmed.AsSpan(2))
            {
                var digit = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : 99;
                if (digit >= radix)
                {
                    return double.NaN;
                }

                value = value * radix + digit;
            }

            // the nearest double, ties to even (as the decimal text's parse rounds it)
            return double.Parse(value.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        switch (trimmed)
        {
            case "Infinity":
            case "+Infinity":
                return double.PositiveInfinity;
            case "-Infinity":
                return double.NegativeInfinity;
        }

        return DecimalLiteralPattern().IsMatch(trimmed)
            ? double.Parse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture)
            : double.NaN;
    }

    // ECMA-262's WhiteSpace and LineTerminator
    private static bool IsJsSpace(char c) =>
        c is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or '\u00a0' or '\u1680' or '\u2028' or '\u2029' or '\u202f' or '\u205f'
            or '\u3000' or '\ufeff' || (c >= '\u2000' && c <= '\u200a');

    // ---- the patterns: run.mjs's and its modules' regular expressions, as JavaScript reads them ([0-9] for \d, \z for $,
    // Dot for '.' without the s flag) --------------------------------------------------------------------------------------

    [GeneratedRegex(@"^([^\n\r\u2028\u2029]*?)(?:,tcxo([0-9]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sx1262Pattern();

    [GeneratedRegex(@"^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalLiteralPattern();

    [GeneratedRegex(@"^([0-9]+)=(high|low)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"^([01])=([\s\S]*?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SendPattern();

    [GeneratedRegex(@"^([01])=([\s\S]+?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SendFilePattern();

    [GeneratedRegex(@"^(26|27|28|29|temp)=(-?[0-9]+(?:\.[0-9]+)?)(V|C)?(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex AdcPattern();

    [GeneratedRegex(@"^[0-9a-fA-F]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexPairPattern();

    [GeneratedRegex(@"^[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex DigitsPattern();

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"^(26|27|28|29)\z", RegexOptions.CultureInvariant)]
    private static partial Regex AnalogPinPattern();

    [GeneratedRegex(@"^([0-9]+):(0x[0-9a-fA-F]+|[0-9]+)=([a-z0-9]+)(?:@([0-9a-zA-Z:-]+))?(?:=(" + Dot + @"+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex I2cPattern();

    [GeneratedRegex(@"^k([0-2]):([0-9]{1,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Ht16k33KeyPattern();

    [GeneratedRegex(@"^([A-Za-z0-9]+),([A-Za-z0-9]+),([A-Za-z0-9]+)(?:=(" + Dot + @"+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Tm1638Pattern();

    [GeneratedRegex(@"^([0-9]{1,2})(?:c([0-9]{1,3}))?(none)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Hc12Pattern();

    [GeneratedRegex(@"^([0-9]+)=([a-z0-9-]+)(?:@([A-Za-z0-9,]+))?(?:=(" + Dot + @"+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SpiPartPattern();

    [GeneratedRegex(@"^[A-Za-z]*[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex LettersDigitsPattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceAnalogStartPattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A([0-3])=(-?[0-9]+(?:\.[0-9]+)?)V(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceAnalogPattern();

    [GeneratedRegex(@"^([01])=([a-z0-9]+)(?:@(" + Dot + @"+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SerialPattern();

    [GeneratedRegex(@"^([a-z0-9.-]+)=([0-9]{1,3}(?:\.[0-9]{1,3}){3})(?::([0-9]+))?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EspAtNamePattern();

    [GeneratedRegex(@"^restart=([0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex EspAtRestartPattern();

    [GeneratedRegex(@"^[0-9]{1,6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LuxPattern();

    [GeneratedRegex(@"^([0-9]{1,6}):([0-9]{1,4})\z", RegexOptions.CultureInvariant)]
    private static partial Regex SunPattern();

    [GeneratedRegex(@"^(nodhcp|dhcp|unplug|plug|restart)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex W5500TimedPattern();

    [GeneratedRegex(@"^([0-9]+):([0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex W5500MapPattern();

    [GeneratedRegex(@"^lease:([0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex W5500LeasePattern();

    [GeneratedRegex(@"^([0-9]+)=([a-z0-9-]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PinPattern();

    [GeneratedRegex(@"^([A-Za-z0-9,]+)=([a-z0-9]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex LcdPattern();

    [GeneratedRegex(@"^(mic|mic-right|speaker)@([0-9]+),([0-9]+),([0-9]+)(?:=(" + Dot + @"+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex I2sPattern();

    [GeneratedRegex(@"^([0-9]+)=([0-9]+(?:\.[0-9]+)?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex WavePattern();

    [GeneratedRegex(@"^([0-9]+),([0-9]+)=([0-9]+(?:\.[0-9]+)?)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LoopPattern();

    [GeneratedRegex(@"^([a-z0-9-]+)=(" + Dot + @"+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukKeyPattern();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)V\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukFixedPattern();

    [GeneratedRegex(@"^(" + Dot + @"+)x([0-9]+(?:\.[0-9]+)?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukDrivenPattern();

    [GeneratedRegex(@"^(" + Dot + @"+)/([0-9]+(?:\.[0-9]+)?)(?:-([0-9]+(?:\.[0-9]+)?))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukSensePattern();

    [GeneratedRegex(@"^(0x[0-9a-fA-F]+|[0-9]+):A([0-3])\z", RegexOptions.CultureInvariant)]
    private static partial Regex PadaukSenseDevicePattern();

    [GeneratedRegex(@"^([01])(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex BreakPattern();
}
