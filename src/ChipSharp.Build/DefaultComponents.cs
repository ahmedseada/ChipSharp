using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Backend.Padauk;
using ChipSharp.Backend.Llvm;
using ChipSharp.Backend.Vm;
using ChipSharp.Bytecode;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.CmsisDap;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.ProbeRs;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Micronucleus;
using ChipSharp.Flasher.StLink;
using ChipSharp.Flasher.Stm8Flash;
using ChipSharp.Flasher.Uf2Copy;
using ChipSharp.Flasher.UsbAsp;
using ChipSharp.Flasher.WchLink;
using ChipSharp.Image.Bin;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Hex;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Attiny85;
using ChipSharp.Runtime.Avr;
using ChipSharp.Runtime.Ch32v003;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.EspIdf;
using ChipSharp.Runtime.Esp8266;
using ChipSharp.Runtime.Linux;
using ChipSharp.Runtime.Nrf52840;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Runtime.Pdk14;
using ChipSharp.Runtime.Riscv32;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Runtime.Stm32f103;
using ChipSharp.Runtime.Stm32f411;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Runtime.Stm8;
using ChipSharp.Runtime.Stm8s103;
using ChipSharp.Runtime.Windows;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Toolchain.Clang;
using ChipSharp.Toolchain.EspIdf;
using ChipSharp.Toolchain.Padauk;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Build;

/// <summary>
/// Every plug-in ChipSharp builds with: its code generators, toolchains, architecture runtimes, image formats and
/// flashers, all registered in one place.
/// </summary>
public static class DefaultComponents
{
    /// <summary>
    /// A registry with every plug-in, made for one build: some plug-ins take per-build settings (the clang toolchain
    /// works in <see cref="BuildContext.WorkFolder"/> and names the program), so each build gets its own registry.
    /// </summary>
    public static ComponentRegistry CreateRegistry(BuildContext build)
    {
        ArgumentNullException.ThrowIfNull(build);

        var clang = new ClangToolchainOptions
        {
            OutputFolder = build.WorkFolder,
            ProgramName = build.ProgramName,
            ClangPath = build.Options.ClangPath,
            LlvmBinFolder = build.Options.LlvmBinFolder,
            ExtraFlags = build.Options.VerifyHeap ? [ClangToolchainOptions.VerifyHeapFlag] : [],
            UseCache = build.Options.UseCache,
        };
        var sdcc = new SdccToolchainOptions
        {
            OutputFolder = build.WorkFolder,
            ProgramName = build.ProgramName,
            SdccPath = build.Options.SdccPath,
            UseCache = build.Options.UseCache,
        };
        // a program that uses Wifi on an ESP32 chip, built as an ESP-IDF app (src/ChipSharp.Abstractions/EspIdfBuild.cs):
        // esp-clang's compile step as the clang toolchain's, and the ESP-IDF runtimes the toolchain takes its glue from
        var espIdf = new EspIdfToolchainOptions
        {
            OutputFolder = build.WorkFolder,
            ProgramName = build.ProgramName,
            ClangPath = build.Options.ClangPath,
            LlvmBinFolder = build.Options.LlvmBinFolder,
            ExtraFlags = clang.ExtraFlags,
            UseCache = build.Options.UseCache,
        };
        var espIdfXtensa = new EspIdfXtensaRuntime();
        var espIdfRiscv = new EspIdfRiscvRuntime();

        // Register new plug-ins here, one line each, and reference their project from ChipSharp.Build.csproj.
        // A target file names its parts ("backend", "toolchain", "runtime", "image", "flasher"); each part is found by
        // the name it gives itself.
        return RegisterFlashers(new ComponentRegistry()
            .Register(new LlvmCodeGenerator())      // backend "llvm"
            .Register(new CCodeGenerator())         // backend "c": portable C99, for SDCC's chips (and clang's)
            .Register(new PadaukCodeGenerator())    // backend "padauk": ChipSharp's own Padauk code generator (--backend own)
            .Register(new VmCodeGenerator())        // engine "interpreter": bytecode, and the VM that runs it
            .Register(new BytecodeCodeGenerator())  // backend "bytecode": ChipSharp bytecode, for the interpreter engine
            .Register(new ClangToolchain(clang))    // toolchain "clang"
            .Register(new ClangToolchain(clang with { Driver = ClangDriver.Zig })) // toolchain "zig": AVR
            .Register(new SdccToolchain(sdcc))      // toolchain "sdcc": Padauk (pdk14) and STM8 chips, through C
            // toolchain "padauk": ChipSharp's own Padauk assembler and linker (--backend own; docs/contributing/padauk-backend.md)
            .Register(new PadaukToolchain(new PadaukToolchainOptions { OutputFolder = build.WorkFolder, ProgramName = build.ProgramName }))
            .Register(new EspIdfToolchain(espIdf, [espIdfXtensa, espIdfRiscv])) // toolchain "esp-idf": a program that uses Wifi, as an ESP-IDF app
            .Register(new WindowsX64Runtime())      // runtime "windows-x64"
            .Register(new LinuxX64Runtime())        // runtime "linux-x64": the host target on Linux (host.json's "linux")
            .Register(new ArmV6MRuntime())          // runtime "armv6m": any Cortex-M0/M0+ chip
            .Register(new Rp2040Runtime())          // runtime "rp2040": Raspberry Pi Pico
            .Register(new ArmV7MRuntime())          // runtime "armv7m": any Cortex-M3/M4/M7 chip (and M33)
            .Register(new Stm32f103Runtime())       // runtime "stm32f103": the Blue Pill's STM32F103C8, on "armv7m"
            .Register(new Stm32f411Runtime())       // runtime "stm32f411": the Black Pill's STM32F411CE, on "armv7m"
            .Register(new Nrf52840Runtime())        // runtime "nrf52840": the nRF52840 SuperMini's nRF52840, on "armv7m"
            .Register(new Rp2350Runtime())          // runtime "rp2350": the RP2350's Arm cores (the RP2350-Zero), on "armv7m"
            .Register(new Stm32h743Runtime())       // runtime "stm32h743": the WeAct MiniSTM32H743, on "armv7m"
            .Register(new AvrRuntime())             // runtime "avr": any AVR chip (ATmega328P: Arduino Uno)
            .Register(new Atmega328pRuntime())      // runtime "atmega328p": Arduino Uno, on the runtime "avr"
            .Register(new Atmega32u4Runtime())      // runtime "atmega32u4": the Pro Micro, on the runtime "avr"
            .Register(new Attiny85Runtime())        // runtime "attiny85": the ATtiny85 and the Digispark, on the runtime "avr"
            .Register(new Riscv32Runtime())         // runtime "riscv32": any 32-bit RISC-V chip (RV32, machine mode)
            .Register(new Esp32c5Runtime())         // runtime "esp32c5": the ESP32-C5-DevKitC-1, on the runtime "riscv32"
            .Register(new Esp32c6Runtime())         // runtime "esp32c6": the ESP32-C6 SuperMini, on the runtime "riscv32"
            .Register(new Esp32c3Runtime())         // runtime "esp32c3": the ESP32-C3 SuperMini, on the runtime "riscv32"
            .Register(Riscv32Runtime.Embedded())    // runtime "riscv32e": any RV32E chip (16 registers, no M)
            .Register(new Ch32v003Runtime())        // runtime "ch32v003": WCH's CH32V003 evaluation board, on "riscv32e"
            .Register(new XtensaRuntime())          // runtime "xtensa": any Xtensa chip with the windowed ABI (LX6, LX7)
            .Register(new Esp32Runtime())           // runtime "esp32": the ESP32-DevKitC, on the runtime "xtensa"
            .Register(new Esp32s3Runtime())         // runtime "esp32s3": the ESP32-S3-DevKitC-1, on the runtime "xtensa"
            .Register(new XtensaCall0Runtime())     // runtime "xtensa-call0": any Xtensa chip with the call0 ABI (LX106)
            .Register(new Esp8266Runtime())         // runtime "esp8266": the WEMOS D1 Mini, on the runtime "xtensa-call0"
            .Register(espIdfXtensa)                 // runtime "espidf-xtensa": an ESP-IDF build's on the ESP32-S3 (EspIdfBuild)
            .Register(espIdfRiscv)                  // runtime "espidf-riscv": an ESP-IDF build's on the ESP32-C3, C6 and C5
            .Register(new Pdk14Runtime())           // runtime "pdk14": any Padauk PDK14 chip (PFS154), through SDCC
            .Register(new PadaukRuntime())          // runtime "padauk": the Padauk PDK14 chips (PFS154), on the runtime "pdk14"
            .Register(new Stm8Runtime())            // runtime "stm8": any STM8 chip, through SDCC
            .Register(new Stm8s103Runtime())        // runtime "stm8s103f3": the blue STM8S103 board, on the runtime "stm8"
            .Register(new Uf2ImageFormat())         // image "uf2"
            .Register(new IntelHexImageFormat())    // image "hex": Intel HEX (an AVR's flash; SDCC's .ihx)
            .Register(new EspImageFormat())         // image "esp": the ESP application image the ESP32-C5's ROM loads (.bin)
            .Register(new Esp8266ImageFormat())     // image "esp8266": the ESP8266's flash image, its ROM's version 1 image and the code (.bin)
            .Register(new BinImageFormat())         // image "bin": the raw bytes of the flash, from its origin (the CH32V003's)
            .Register(new EspIdfImageFormat()));    // image "esp-idf": an ESP-IDF app, its bootloader and partition table (.bin)
    }

    /// <summary>
    /// A registry with the flashers alone, for <c>chipsharp flash</c> of an image already built: they take no per-build
    /// settings (the target they flash is passed to each).
    /// </summary>
    public static ComponentRegistry CreateFlasherRegistry() => RegisterFlashers(new ComponentRegistry());

    /// <summary>
    /// The chip runtimes with the live loader (<c>chipsharp run --live</c>): each one's files for an interpreter firmware,
    /// and where it keeps an uploaded program.
    /// </summary>
    public static IReadOnlyList<IArchRuntime> LiveLoaderRuntimes { get; } =
        [new Rp2040Runtime(), new Atmega328pRuntime(), new Esp32c5Runtime(), new Ch32v003Runtime(), new Stm8s103Runtime()];

    /// <summary>The live loader of the runtime <paramref name="runtime"/> (a target's "runtime"); null when it has none.</summary>
    public static ILiveLoaderRuntime? LiveLoader(string? runtime) =>
        LiveLoaderRuntimes.FirstOrDefault(r => string.Equals(r.Name, runtime, StringComparison.OrdinalIgnoreCase))
            as ILiveLoaderRuntime;

    /// <summary>The file extension of the image format <paramref name="name"/> (without the dot): its name unless it says another.</summary>
    public static string ImageExtension(string name) =>
        new IImageFormat[] { new Uf2ImageFormat(), new IntelHexImageFormat(), new EspImageFormat(), new Esp8266ImageFormat(), new BinImageFormat(),
            new EspIdfImageFormat() }
            .FirstOrDefault(format => string.Equals(format.Name, name, StringComparison.OrdinalIgnoreCase))?.Extension ?? name;

    private static ComponentRegistry RegisterFlashers(ComponentRegistry registry) => registry
        .Register(new Uf2CopyFlasher())             // flasher "uf2-copy": the .uf2 onto the Pico's RPI-RP2 drive (or a nice!nano's NICENANO)
        .Register(new AvrSerialFlasher())           // flasher "avr-serial": the same, with ChipSharp's own STK500 and AVR109 clients
        .Register(new AvrdudeFlasher())             // flasher "avrdude": the .hex through an Arduino's USB port
        .Register(new UsbAspFlasher())              // flasher "usbasp": the .hex into an ATtiny85 or ATmega328P through a USBASP, ChipSharp's own client
        .Register(new MicronucleusFlasher())        // flasher "micronucleus": the .hex into a Digispark through its bootloader
        .Register(new MicronucleusUsbFlasher())     // flasher "micronucleus-usb": the same, with ChipSharp's own micronucleus client
        .Register(new EasyPdkProgFlasher())         // flasher "easypdkprog": the .hex into a PFS154 in the Easy PDK programmer
        .Register(new EasyPdkClientFlasher())       // flasher "easypdk-client": ChipSharp's own Easy PDK client (the PMS150G)
        .Register(new Stm8FlashFlasher())           // flasher "stm8flash": the .hex into an STM8 through an ST-LINK's SWIM
        .Register(new StLinkSwimFlasher())          // flasher "stlink-swim": the same, with ChipSharp's own ST-LINK client
        .Register(new EspRomFlasher())              // flasher "esp-rom": the same, with ChipSharp's own client of the ROM loader
        .Register(new EsptoolFlasher())             // flasher "esptool": the .bin into an ESP32 board through its USB port
        .Register(new WlinkFlasher())               // flasher "wlink": the .bin into a CH32V003 through a WCH-LinkE's SWIO
        .Register(new MinichlinkFlasher())          // flasher "minichlink": the same, with ch32v003fun's minichlink
        .Register(new WchLinkFlasher())             // flasher "wch-link": the same, with ChipSharp's own WCH-LinkE client
        .Register(new ProbeRsFlasher())             // flasher "probe-rs": the .elf into an Arm chip (the Blue Pill) through SWD
        .Register(new StLinkFlasher())              // flasher "stlink": the .elf into an STM32 through an ST-LINK, ChipSharp's own client
        .Register(new CmsisDapFlasher());           // flasher "cmsis-dap": the same, through a CMSIS-DAP v2 probe (Pi Debug Probe, WCH-LinkE, DAPLink)
}
