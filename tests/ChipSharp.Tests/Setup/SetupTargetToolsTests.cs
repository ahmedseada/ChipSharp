using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// The target files' "tools", inherited arch -> chip -> board: the build's from the architecture (or the chip), the flash's
/// and the drivers' from the board; every id one of setup/tools.json's; and each list what the target's toolchain and
/// flasher run.
/// </summary>
public sealed class SetupTargetToolsTests
{
    /// <summary>The tools of setup/tools.json (and nothing else may a target name).</summary>
    private static readonly string[] ToolIds =
    [
        "llvm", "zig", "esp-clang", "esptool", "avrdude", "probe-rs", "wlink", "sdcc", "7zr", "7zip", "micronucleus", "stm8flash",
        "easypdkprog", "node", "esp-qemu", "renode", "esp-idf", "xtensa-esp-elf", "cmake", "ninja", "esp-idf-python",
    ];

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void The_Uno_builds_with_Zig_from_avr_flashes_with_its_own_client_avrdude_its_fallback_and_names_its_clones_driver()
    {
        var uno = TargetTools.Read(Shipped.Load("uno"));

        Assert.Equal(["zig"], uno.Build);
        // no tool to flash: ChipSharp's own STK500 client (avr-serial); avrdude is its fallback (--with-fallback)
        Assert.Empty(uno.Flash);
        Assert.Equal(["avrdude"], uno.Fallback);
        Assert.Equal(["node"], uno.Emulate);
        Assert.Equal(["CH340 USB-serial of a clone, USB 1a86:7523: WCH's driver, which Windows Update installs"], uno.Drivers);
        Assert.Equal(["zig"], uno.Needed(withEmulators: false));
        Assert.Equal(["zig", "node"], uno.Needed(withEmulators: true));
        Assert.Equal(["zig", "avrdude"], uno.Needed(withEmulators: false, withWifi: false, withFallback: true));
        Assert.Equal("fallback", uno.Use("avrdude"));

        // avr's own file names only the build's; the Digispark's fallback replaces the ATtiny85's
        var avr = TargetTools.Read(Shipped.Load("avr"));
        Assert.Equal(["zig"], avr.Build);
        Assert.Empty(avr.Flash);
        Assert.Equal(["node"], avr.Emulate);
        Assert.Empty(TargetTools.Read(Shipped.Load("attiny85")).Flash);
        Assert.Equal(["avrdude"], TargetTools.Read(Shipped.Load("attiny85")).Fallback);
        Assert.Empty(TargetTools.Read(Shipped.Load("digispark")).Flash);
        Assert.Equal(["micronucleus"], TargetTools.Read(Shipped.Load("digispark")).Fallback);
    }

    [Fact]
    public void The_Pico_builds_with_LLVM_and_needs_nothing_to_flash()
    {
        var pico = TargetTools.Read(Shipped.Load("pico"));

        Assert.Equal(["llvm"], pico.Build);
        Assert.Empty(pico.Flash);
        Assert.Equal(["node"], pico.Emulate);
        Assert.Empty(pico.Drivers);
    }

    [Fact]
    public void The_ESP32_builds_with_esp_clang_flashes_with_its_own_client_esptool_its_fallback_and_runs_in_QEMU()
    {
        var esp32 = TargetTools.Read(Shipped.Load("esp32-devkitc"));

        Assert.Equal(["esp-clang"], esp32.Build);
        // no tool to flash: ChipSharp's own client of the ROM loader (esp-rom); esptool is its fallback
        Assert.Empty(esp32.Flash);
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
    public void The_Blue_Pill_flashes_through_an_ST_LINK_with_ChipSharps_own_client_probe_rs_its_fallback_and_runs_in_Renode()
    {
        var bluepill = TargetTools.Read(Shipped.Load("bluepill"));

        Assert.Equal(["llvm"], bluepill.Build);
        Assert.Empty(bluepill.Flash);
        Assert.Equal(["probe-rs"], bluepill.Fallback);
        Assert.Equal("stlink", Shipped.Load("bluepill").Flasher);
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
            Assert.All(tools.Build.Concat(tools.Wifi).Concat(tools.Flash).Concat(tools.Emulate), id =>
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
                "clang" => [TargetLlvm.Read(target)?.Tool ?? "llvm"],
                _ => [],
            };
            // a flasher that is an outside tool (stm8flash) needs it; ChipSharp's own clients (avr-serial, esp-rom, stlink,
            // wch-link, micronucleus-usb, easypdk-client) need none, and name the outside tool each replaced as the fallback
            // (but the PMS150G's, which no outside tool writes)
            string[] flash = target.Flasher switch
            {
                null or "uf2-copy" => [],
                var flasher when !ToolIds.Contains(flasher) => [],
                var flasher => [flasher],
            };

            Assert.True(build.SequenceEqual(tools.Build), $"Target '{name}': \"tools.build\" is [{string.Join(", ", tools.Build)}].");
            Assert.True(flash.SequenceEqual(tools.Flash), $"Target '{name}': \"tools.flash\" is [{string.Join(", ", tools.Flash)}].");
            if (target.Flasher is { } own && own != "uf2-copy" && !ToolIds.Contains(own) && target.IsComplete
                && !name.StartsWith("pms150g", StringComparison.Ordinal))
            {
                Assert.True(tools.Fallback.Count == 1 && ToolIds.Contains(tools.Fallback[0]),
                    $"Target '{name}': its flasher {own} names no outside tool in \"tools.fallback\".");
            }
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
