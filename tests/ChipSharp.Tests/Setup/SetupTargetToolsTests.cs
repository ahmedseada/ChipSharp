using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// The target files' "tools", inherited arch -> chip -> board: the build's from the architecture (or the chip), the flash's
/// and the drivers' from the board; every id one of setup/tools.json's; and each list what the target's toolchain and
/// flasher run: nothing to flash for a board whose flasher is ChipSharp's own (wave 6: avr-serial, esp-rom, stlink,
/// wch-link, micronucleus-usb, easypdk-client), the outside tool it replaced under "fallback".
/// </summary>
public sealed class SetupTargetToolsTests
{
    /// <summary>The tools of setup/tools.json (and nothing else may a target name).</summary>
    private static readonly string[] ToolIds =
    [
        "llvm", "zig", "esp-clang", "esptool", "avrdude", "probe-rs", "wlink", "sdcc", "7zr", "7zip", "micronucleus", "stm8flash",
        "easypdkprog", "node", "arduino-avr-core", "esp-qemu", "renode", "esp-idf", "xtensa-esp-elf", "riscv32-esp-elf", "cmake",
        "ninja", "esp-idf-python", "lwip", "rp2350-bootrom",
        "esp-zigbee-lib", "openthread", "mbedtls", "ot-nrf528xx",
    ];

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void The_Uno_builds_with_Zig_from_avr_flashes_with_avrdude_and_names_its_clones_driver()
    {
        var uno = TargetTools.Read(Shipped.Load("uno"));

        // its own flasher is ChipSharp's (avr-serial): avrdude is the fallback, --with-fallback's
        Assert.Equal(["zig"], uno.Build);
        Assert.Empty(uno.Flash);
        Assert.Equal(["avrdude"], uno.Fallback);
        Assert.Equal(["arduino-avr-core"], uno.Emulate);
        Assert.Equal(["CH340 USB-serial of a clone, USB 1a86:7523: WCH's driver, which Windows Update installs"], uno.Drivers);
        Assert.Equal(["zig"], uno.Needed(withEmulators: false));
        Assert.Equal(["zig", "arduino-avr-core"], uno.Needed(withEmulators: true));
        Assert.Equal(["zig", "avrdude"], uno.Needed(withEmulators: false, withWifi: false, withFallback: true));

        // avr's own file names only the build's; the Digispark's flash replaces the ATtiny85's
        var avr = TargetTools.Read(Shipped.Load("avr"));
        Assert.Equal(["zig"], avr.Build);
        Assert.Empty(avr.Flash);
        Assert.Equal(["arduino-avr-core"], avr.Emulate);
        Assert.Equal(["avrdude"], TargetTools.Read(Shipped.Load("attiny85")).Fallback);
        Assert.Empty(TargetTools.Read(Shipped.Load("attiny85")).Flash);
        Assert.Equal(["micronucleus"], TargetTools.Read(Shipped.Load("digispark")).Fallback);
        Assert.Empty(TargetTools.Read(Shipped.Load("digispark")).Flash);
    }

    [Fact]
    public void The_Pico_builds_with_LLVM_and_needs_nothing_to_flash()
    {
        var pico = TargetTools.Read(Shipped.Load("pico"));

        Assert.Equal(["llvm"], pico.Build);
        Assert.Empty(pico.Flash);
        Assert.Empty(pico.Emulate);                   // chipsim rp2040, built with ChipSharp
        Assert.Empty(pico.Drivers);
    }

    [Fact]
    public void The_ESP32_builds_with_esp_clang_flashes_with_esptool_and_runs_in_QEMU()
    {
        var esp32 = TargetTools.Read(Shipped.Load("esp32-devkitc"));

        Assert.Equal(["esp-clang"], esp32.Build);
        Assert.Empty(esp32.Flash);                    // esp-rom, ChipSharp's own
        Assert.Equal(["esptool"], esp32.Fallback);
        Assert.Equal(["esp-qemu"], esp32.Emulate);
        // the DevKitC's CP2102 and CH9102, and the CH340 of the DevKit V1-type clones
        Assert.Equal([("10C4", "EA60"), ("1A86", "55D4"), ("1A86", "7523")],
            esp32.Drivers.Select(hint => DriverCheck.UsbIds(hint).Single()));
        Assert.Equal("esp-clang", TargetLlvm.Read(Shipped.Load("esp32-devkitc"))!.Tool);
    }

    [Fact]
    public void The_ESP32_CAM_builds_as_the_ESP32_and_names_its_MBs_CH340_driver()
    {
        var cam = TargetTools.Read(Shipped.Load("esp32-cam"));

        Assert.Equal(["esp-clang"], cam.Build);
        Assert.Empty(cam.Flash);
        Assert.Equal(["esptool"], cam.Fallback);
        Assert.Equal(["esp-qemu"], cam.Emulate);
        Assert.Equal([("1A86", "7523")], DriverCheck.UsbIds(Assert.Single(cam.Drivers)));
    }

    [Fact]
    public void The_ESP32_S3_boards_drivers_are_the_DevKitC_1s_CP2102N_and_the_USB_C_clones_CH343P()
    {
        var esp32s3 = TargetTools.Read(Shipped.Load("esp32s3-devkitc"));

        Assert.Equal([("10C4", "EA60"), ("1A86", "55D3")], esp32s3.Drivers.Select(hint => DriverCheck.UsbIds(hint).Single()));
    }

    [Fact]
    public void The_Blue_Pill_flashes_with_probe_rs_through_an_ST_LINK_and_runs_in_Renode()
    {
        var bluepill = TargetTools.Read(Shipped.Load("bluepill"));

        Assert.Equal(["llvm"], bluepill.Build);
        Assert.Empty(bluepill.Flash);                 // stlink, ChipSharp's own
        Assert.Equal(["probe-rs"], bluepill.Fallback);
        Assert.Equal(["renode"], bluepill.Emulate);
        Assert.Equal(["ST-LINK V2, USB 0483:3748: ST's STSW-LINK009 driver, or WinUSB with Zadig"], bluepill.Drivers);
    }

    [Fact]
    public void Every_targets_tools_are_tools_of_setup_tools_json()
    {
        var shipped = Path.Combine(Repository.Root, "setup", "tools.json");
        var ids = File.Exists(shipped) ? ToolManifest.Load(shipped).Tools.Keys.ToHashSet() : ToolIds.ToHashSet();
        Assert.Subset(ToolIds.ToHashSet(), ids);

        foreach (var name in Shipped.Names)
        {
            var tools = TargetTools.Read(Shipped.Load(name));
            Assert.All(tools.Build.Concat(tools.Wifi).Concat(tools.Flash).Concat(tools.Emulate).Concat(tools.Fallback), id =>
                Assert.True(ids.Contains(id), $"Target '{name}' names the tool '{id}', which setup/tools.json does not have."));
            Assert.All(tools.Drivers, hint => Assert.False(string.IsNullOrWhiteSpace(hint)));
        }
    }

    [Fact]
    public void Each_target_names_what_its_toolchain_and_its_flasher_run()
    {
        foreach (var name in Shipped.Names)
        {
            var target = Shipped.Load(name);
            var tools = TargetTools.Read(target);
            string[] build = target.Backend == "bytecode" ? [] : target.Toolchain switch
            {
                "zig" => ["zig"],
                "sdcc" => ["sdcc"],
                // a board with an Ethernet port of its own under lwIP (native Ethernet B) builds with lwIP's sources too, and
                // one whose chip has Thread under ChipSharp's port of OpenThread with OpenThread's, mbedTLS's and the radio's
                "clang" => [TargetLlvm.Read(target)?.Tool ?? "llvm", .. target.HasCapability("ethernet") ? ["lwip"] : (string[])[],
                    .. ThreadBuild.Available(target) ? ["openthread", "mbedtls", "ot-nrf528xx"] : (string[])[]],
                _ => [],
            };
            // an outside tool to flash with (a tool of setup/tools.json by the flasher's name), or none: ChipSharp's own
            string[] flash = target.Flasher is { } flasher && ToolIds.Contains(flasher) ? [flasher] : [];

            Assert.True(build.SequenceEqual(tools.Build), $"Target '{name}': \"tools.build\" is [{string.Join(", ", tools.Build)}].");
            Assert.True(flash.SequenceEqual(tools.Flash), $"Target '{name}': \"tools.flash\" is [{string.Join(", ", tools.Flash)}].");
            // a fallback is an outside tool a board's own flasher replaced, reached by its name (--flasher <tool>)
            Assert.All(tools.Fallback, id => Assert.True(ToolIds.Contains(id) && id != target.Flasher,
                $"Target '{name}': \"tools.fallback\" names '{id}'."));
        }
    }

    [Fact]
    public void A_wrong_tools_object_says_so()
    {
        var target = Shipped.Load("uno");
        var settings = target.Settings.DeepClone().AsObject();
        settings["tools"] = new System.Text.Json.Nodes.JsonObject { ["flash"] = "avrdude" };
        var wrong = new TargetDescription
        {
            Name = "wrong", InheritanceChain = ["wrong"], Backend = "llvm", PointerSize = 2, Endian = Endianness.Little,
            Settings = settings,
        };

        Assert.Equal("Target 'wrong': \"tools.flash\" must be a list of texts, e.g. [\"llvm\"].",
            Assert.Throws<ChipSharpException>(() => TargetTools.Read(wrong)).Message);
    }
}
