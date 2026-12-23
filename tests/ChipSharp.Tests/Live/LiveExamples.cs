using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Live;

/// <summary>
/// The examples of the chips whose interpreter firmware takes uploads (chipsharp build --engine interpreter
/// --live-loader, then chipsharp run --live): each example's C# compiled as its project builds it (its files, the
/// implicit usings, ChipSharp.Hardware and ChipSharp.Components, which is put next to the program, where the build finds
/// it).
/// </summary>
internal static class LiveExamples
{
    /// <summary>The boards a firmware for live upload is built for, and the prefix of their examples' folders.</summary>
    public static IReadOnlyList<(string Board, string Prefix)> Boards { get; } =
    [
        ("pico", "pico-"),
        ("esp32c5-devkitc", "esp32c5-"),
    ];

    /// <summary>
    /// The examples the interpreter does not run: they call functions of the native code alone (ChipSharp.Hardware's
    /// Bitstream, PIO's and the AVR's loop counted in cycles: the hardware contract's Interpreter false), or ones the
    /// interpreter's stable list, frozen since ABI 3, never had (pico-sd-log's SD card reads and writes through
    /// SpiTransfer), which no firmware of the interpreter has; the USB classes' examples (pico-usb's, and the classes are the
    /// native code's alone), the parts' examples whose drivers use the inline arrays the interpreter has not (the
    /// SX1276's, the MCP2515's and Modbus's), and those that read the SPI bus alone (Spi.Read: the MAX6675's, the
    /// XPT2046's) or the chip's temperature (Adc.Temperature: pico-displays, pico-large-tft, pico-oleds), functions of the
    /// stable list no example called before, so that the frozen table of their signatures (src/ChipSharp.Bytecode's
    /// BytecodeAbiSignatures, which a firmware for live upload makes its thunks from) has none. Since the networking and
    /// the packs D and E: the parts' examples with inline arrays (the ESP-AT modem's, the W5500's, the PN532's, the
    /// SX1262's, the air sensors', DMX's and LIN's), and those that call Pin.Release (open drain: the HC-12's, the
    /// TM1638's), Pin.Input(pin), Spi.Transfer, Uart.Watch or the clock's frequency, which the frozen table has not either.
    /// The ESP32-C5's Wi-Fi, web and Bluetooth LE examples (ESP-IDF apps: Wifi, Net, Ble and BleSerial are the native
    /// code's alone, the hardware contract's Interpreter false), and wave 7's examples that count their start-ups with
    /// Storage or Settings (Storage is the native code's alone too): a firmware for live upload refuses each, as its
    /// functions are not in the stable list (BytecodeEmitterTests' sweep of the examples leaves such functions out by the
    /// contract, so it would take them either way).
    /// </summary>
    public static IReadOnlySet<string> NativeOnly { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "pico-ws2812", "pico-sd-log", "uno-ws2812-ring", "pico-usb-drive", "pico-usb-keyboard", "pico-usb-midi",
        "pico-lora-button", "pico-modbus-can", "pico-thermocouple", "pico-touch-paint", "pico-displays",
        "pico-air-quality", "pico-dmx-sender", "pico-espat-web", "pico-ethernet-page", "pico-hc12-radio", "pico-large-tft",
        "pico-led-keys", "pico-lin", "pico-lora-sx1262", "pico-nfc-reader", "pico-oleds",
        "esp32c5-wifi", "esp32c5-web-get", "esp32c5-ble-serial",
        "pico-storage", "stm8-storage", "ch32v003-storage", "esp32c5-storage", "uno-storage",
    };

    /// <summary>The examples of <paramref name="board"/>: examples/&lt;prefix&gt;*, by name, but the <see cref="NativeOnly"/> ones.</summary>
    public static IReadOnlyList<string> Of(string board) =>
    [
        .. Directory.GetDirectories(Repository.Examples, Boards.Single(b => b.Board == board).Prefix + "*")
            .Select(Path.GetFileName).Where(name => !NativeOnly.Contains(name!)).Order(StringComparer.Ordinal)!,
    ];

    /// <summary>
    /// The devices the circuits of <paramref name="examples"/> have on the simulator's buses and analog inputs (as their
    /// own tests give them; the text a serial example is sent is left out: the console is the live loader's line too).
    /// </summary>
    public static IReadOnlyList<string> Devices(params string[] examples) =>
    [
        .. examples.SelectMany(example => example switch
        {
            "pico-adc-pwm" => new[] { "--adc", "26=1.65V" },
            "pico-clock" => ["--i2c", "1:0x27=lcd1602", "--i2c", "1:0x68=ds1307@2026-11-27T18:00:00"],
            "pico-i2c-lcd1602" => ["--i2c", "1:0x27=lcd1602"],
            "pico-i2c-mpu6050" => ["--i2c", "0:0x68=mpu6050"],
            "pico-spi-shift-register" => ["--spi", "0=74hc595@17"],
            "esp32c5-lcd-clock" => ["--i2c", "0:0x27=lcd1602", "--i2c", "0:0x68=ds1307@2026-11-27T18:00:00"],
            "esp32c5-lcd-traffic-light" => ["--i2c", "0:0x27=lcd1602"],
            "esp32c5-adc-pwm" => ["--adc", "GPIO1=1.65V"],
            "esp32c5-spi-shift-register" => ["--spi", "0=74hc595@GPIO10"],
            _ => [],
        }).Chunk(2).DistinctBy(pair => pair[1]).SelectMany(pair => pair),
    ];

    /// <summary>The usings an example project has without writing them (Directory.Build.props: ImplicitUsings).</summary>
    private const string ImplicitUsings = """
        global using global::System;
        global using global::System.Collections.Generic;
        global using global::System.IO;
        global using global::System.Linq;
        global using global::System.Threading;
        global using global::System.Threading.Tasks;
        """;

    /// <summary>The example's program, compiled into <paramref name="folder"/>: its .dll's path.</summary>
    public static string Compile(string example, string folder)
    {
        Directory.CreateDirectory(folder);
        var name = example.Replace('-', '_');
        var dll = Path.Combine(folder, name + ".dll");
        var sources = Directory.GetFiles(Path.Combine(Repository.Examples, example), "*.cs").Order(StringComparer.Ordinal)
            .Select(File.ReadAllText);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([.. sources, ImplicitUsings],
            [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], name));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)), overwrite: true);
        return dll;
    }
}
