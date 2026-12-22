using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Flasher.Stm8Flash;
using ChipSharp.Flasher.Uf2Copy;
using ChipSharp.Flasher.WchLink;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// Runs the real <c>chipsharp flash</c>: what it needs (a board whose target names a flasher, the target's image or a
/// .dll), a .hex through a stand-in avrdude, easypdkprog and stm8flash (<see cref="FakeTool"/>), a .bin through a stand-in
/// esptool, wlink and minichlink, a .uf2 onto a folder that stands for the Pico's drive, and a .dll built for the Uno, the
/// PFS154 and the STM8S103, then flashed.
/// </summary>
public sealed class FlashCliTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public async Task Flash_needs_a_board_whose_target_names_a_flasher_and_that_boards_image()
    {
        var hex = Write("Blink.hex", ":00000001FF\r\n");
        // the boards by name, and the Padauk boards from their files (each Padauk chip's board adds one), in name order:
        // each board with ChipSharp's own flasher (wave 6: avr-serial, stlink, wch-link, esp-rom, micronucleus-usb,
        // easypdk-client; stlink-swim, the STM8S103's) but the Picos' and the nRF52840's drive copy
        (string Board, string Flasher)[] named =
        [
            ("atmega328p-bare", "avr-serial"), ("atmega328p-bare-16mhz", "avr-serial"), ("attiny85", "avr-serial"),
            ("blackpill-f411", "stlink"), ("blackpill-f411-usb", "stlink"), ("bluepill", "stlink"), ("bluepill-usb", "stlink"),
            ("ch32v003-core", "wch-link"), ("ch32v003-evt", "wch-link"),
            ("d1-mini", "esp-rom"), ("digispark", "micronucleus-usb"), ("esp32-cam", "esp-rom"), ("esp32-devkitc", "esp-rom"),
            ("esp32c3-supermini", "esp-rom"), ("esp32c5-devkitc", "esp-rom"), ("esp32c5-mini", "esp-rom"),
            ("esp32c6-supermini", "esp-rom"), ("esp32s3-devkitc", "esp-rom"), ("esp32s3-n16r8", "esp-rom"),
            ("nano", "avr-serial"), ("nano-old-bootloader", "avr-serial"), ("nrf52840-supermini", "uf2-copy"),
            ("nrf52840-supermini-usb", "uf2-copy"), ("olimex-esp32-poe", "esp-rom"), ("pico", "uf2-copy"),
            ("pico-plus2", "uf2-copy"), ("pico-usb", "uf2-copy"), ("pico-w", "uf2-copy"), ("promicro", "avr-serial"),
            ("rp2040-w25q128", "uf2-copy"), ("rp2040-w25q128-usb", "uf2-copy"),
            ("rp2350-zero", "uf2-copy"), ("rp2350-zero-usb", "uf2-copy"), ("stm8s103-board", "stlink-swim"), ("uno", "avr-serial"),
            ("weact-h743", "stlink"), ("weact-h743-usb", "stlink"), ("wt32-eth01", "esp-rom"),
            ("nucleo-h743zi2", "stlink"), ("weact-h743-lan8720", "stlink"),
        ];
        Assert.Contains("pfs154-bare", PadaukBoards.Names);
        var boards = "the boards with a flasher: " + string.Join(", ", named
            .Concat(PadaukBoards.Names.Select(board => (Board: board, Flasher: PadaukBoards.Targets.Load(board).Flasher!)))
            .OrderBy(board => board.Board, StringComparer.OrdinalIgnoreCase)
            .Select(board => $"{board.Board} ({board.Flasher})")) + ".";

        Assert.Equal((1, $"error: chipsharp flash needs the board to flash, with -t (e.g. -t uno): {boards}"),
            await Error("flash", hex));
        Assert.Equal((1, "error: Target 'host' has no flasher (\"flasher\" in its file names what puts a program onto " +
                $"the board): {boards}"),
            await Error("flash", hex, "-t", "host"));
        Assert.Equal((1, $"error: Target 'rp2040' is not a board (memory.flash.size is for a board's file to give): " +
                $"flash a board, {boards}"),
            await Error("flash", hex, "-t", "rp2040"));
        Assert.Equal((1, $"error: '{hex}' is not a .uf2 file, which is what the target 'pico' flashes: give the program's " +
                ".dll (chipsharp flash builds it for the target first) or the .uf2 chipsharp build -t pico wrote."),
            await Error("flash", hex, "-t", "pico"));
        var missing = Path.Combine(_scratch, "Missing.hex");
        Assert.Equal((1, $"error: '{missing}' was not found."), await Error("flash", missing, "-t", "uno", "--port", "COM5"));
        Assert.Equal((1, "error: --port needs a value."), await Error("flash", hex, "-t", "uno", "--port"));
    }

    [Fact]
    public async Task Flash_of_a_hex_runs_avrdude_on_the_port_given_and_prints_each_stage()
    {
        var hex = Write("Blink.hex", ":00000001FF\r\n");
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude");

        var (exitCode, printed, error) = await Run(avrdude, "flash", hex, "-t", "uno", "--port", "COM42", "--flasher", "avrdude");

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        var commandLine = AvrdudeFlasher.CommandLine(
            AvrdudeFlasher.Arguments(new AvrdudeSettings("arduino", "atmega328p", 115200), "COM42", hex));
        Assert.Equal(commandLine, avrdude.CommandLine);
        Assert.Equal([$"COM42: avrdude {commandLine}", "COM42: written and verified; the uno runs it"], Lines(printed));
    }

    [Fact]
    public async Task Flash_of_a_hex_for_either_Nano_runs_avrdude_at_its_bootloaders_speed()
    {
        var hex = Write("Knob.hex", ":00000001FF\r\n");
        foreach (var (target, baud) in new[] { ("nano", 115200), ("nano-old-bootloader", 57600) })
        {
            var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude-" + target), "avrdude");

            var (exitCode, printed, error) = await Run(avrdude, "flash", hex, "-t", target, "--port", "COM42", "--flasher",
                "avrdude");

            Assert.Equal("", error);
            Assert.Equal(0, exitCode);
            var commandLine = AvrdudeFlasher.CommandLine(
                AvrdudeFlasher.Arguments(new AvrdudeSettings("arduino", "atmega328p", baud), "COM42", hex));
            Assert.Equal(commandLine, avrdude.CommandLine);
            Assert.Equal([$"COM42: avrdude {commandLine}", $"COM42: written and verified; the {target} runs it"], Lines(printed));
        }
    }

    [Fact]
    public async Task Flash_with_programmer_usbasp_runs_avrdude_through_the_USBASP_with_no_port()
    {
        var hex = Write("Blink.hex", ":00000001FF\r\n");
        foreach (var target in new[] { "attiny85", "atmega328p-bare", "atmega328p-bare-16mhz" })
        {
            var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude-" + target), "avrdude");

            // (avrdude through the USBASP: --flasher avrdude; the USBASP's own flasher is ChipSharp's client)
            var (exitCode, printed, error) = await Run(avrdude, "flash", hex, "-t", target, "--programmer", "usbasp",
                "--flasher", "avrdude");

            Assert.Equal("", error);
            Assert.Equal(0, exitCode);
            var part = target == "attiny85" ? "attiny85" : "atmega328p";
            var commandLine = AvrdudeFlasher.CommandLine(
                AvrdudeFlasher.UsbaspArguments(new AvrdudeSettings("stk500v1", part, 19200, Isp: true), hex));
            Assert.Equal($"-c usbasp -p {part} -B 10 -U flash:w:{hex}:i", commandLine);
            Assert.Equal(commandLine, avrdude.CommandLine);
            Assert.Equal([$"USBASP: avrdude {commandLine}", $"USBASP: written and verified; the {target} runs it"],
                Lines(printed));
        }

        // a board with a bootloader, and a flasher with no ISP programmer to choose, refuse it
        var unused = new FakeTool(Path.Combine(_scratch, "avrdude-unused"), "avrdude");
        var uno = await Run(unused, "flash", hex, "-t", "uno", "--programmer", "usbasp");
        Assert.Equal(1, uno.ExitCode);
        Assert.StartsWith("error: chipsharp flash -t uno writes the program through the board's bootloader", uno.Error);
        Assert.Null(unused.CommandLine);
        var uf2 = Write("Blink.uf2", "");
        Assert.Equal((1, "error: --programmer chooses the ISP programmer avrdude writes a chip through (-t attiny85 " +
                "--programmer usbasp); the target 'pico' is flashed with uf2-copy, which has none to choose: leave it out."),
            await Error("flash", uf2, "-t", "pico", "--programmer", "usbasp"));
    }

    [Fact]
    public async Task A_failed_flash_ends_with_avrdudes_error_and_exit_code_1()
    {
        var hex = Write("Blink.hex", ":00000001FF\r\n");
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude", 1,
            "avrdude: stk500_getsync() attempt 10 of 10: not in sync: resp=0x00");

        var (exitCode, printed, error) = await Run(avrdude, "flash", hex, "-t", "uno", "--port", "COM42", "--flasher", "avrdude");

        Assert.Equal(1, exitCode);
        Assert.Single(Lines(printed)); // the command line it ran
        Assert.StartsWith("error: avrdude could not flash 'Blink.hex' to the board on COM42 (exit code 1). The board on " +
            "COM42 did not answer as its bootloader should", error);
        Assert.EndsWith("avrdude said:\n  avrdude: stk500_getsync() attempt 10 of 10: not in sync: resp=0x00",
            error.ReplaceLineEndings("\n").TrimEnd());
    }

    [Fact]
    public async Task Flash_of_a_uf2_copies_it_to_the_Picos_drive()
    {
        var uf2 = Write("Blink.uf2", "UF2 blocks");
        var drive = Directory.CreateDirectory(Path.Combine(_scratch, "RPI-RP2")).FullName;
        File.WriteAllText(Path.Combine(drive, Uf2CopyFlasher.InfoFile), "UF2 Bootloader v3.0\r\n");

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("flash", uf2, "-t", "pico", "--port", drive);

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        Assert.Equal("UF2 blocks", File.ReadAllText(Path.Combine(drive, "Blink.uf2")));
        Assert.Equal(
            [$"{drive}: copying Blink.uf2 (10 bytes)", $"{drive}: copied; the pico writes it into its flash, restarts and runs it"],
            Lines(printed));
    }

    [AvrFact]
    public async Task Flash_of_a_dll_builds_it_for_the_Uno_as_build_does_then_flashes_the_hex()
    {
        var dll = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "UnoBlink.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            using ChipSharp.Hardware;

            Pin.Output(13);
            while (true)
            {
                Pin.Toggle(13);
                Timing.DelayMilliseconds(500);
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "UnoBlink"));
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude");
        var output = Path.Combine(_scratch, "uno");

        var (exitCode, printed, error) = await Run(avrdude, "flash", dll, "-t", "uno", "--port", "COM42", "--flasher", "avrdude",
            "-o", output, "--no-cache");

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        var hex = Path.Combine(output, "UnoBlink.hex");
        var lines = Lines(printed);
        Assert.Equal(4, lines.Count);
        Assert.Equal(hex, lines[0]);
        Assert.Matches(@"^flash \d\.\d KB of 31\.5 KB \(\d\.\d%\), RAM \d+ bytes of 2 KB \(stack 512 bytes reserved\)$", lines[1]);
        Assert.Equal($"COM42: avrdude {avrdude.CommandLine}", lines[2]);
        Assert.Contains($"flash:w:{hex}:i", avrdude.CommandLine);
        Assert.Equal("COM42: written and verified; the uno runs it", lines[3]);
        Assert.StartsWith(":", File.ReadAllText(hex));
    }

    [Fact]
    public async Task Flash_of_a_hex_for_the_pfs154_bare_runs_easypdkprog_on_the_programmers_port()
    {
        var hex = Write("Blink.hex", ":00000001FF\r\n");
        var easypdkprog = new FakeTool(Path.Combine(_scratch, "easypdkprog"), "easypdkprog", 0,
            "Writing IC (174 words)... done.", "Calibrating IC",
            "* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration result: 1998750Hz (0x84)  done.");

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch,
            new Dictionary<string, string> { [EasyPdkProgFlasher.EasyPdkProgVariable] = easypdkprog.Path },
            "flash", hex, "-t", "pfs154-bare", "--port", "COM42", "--flasher", "easypdkprog");

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        Assert.Equal($@"-n PFS154 -p \\.\COM42 write {hex}", easypdkprog.CommandLine);
        Assert.Equal(
            [
                $@"COM42: easypdkprog -n PFS154 -p \\.\COM42 write {ChipSharpCli.Quoted(hex)}",
                "COM42: IHRC calibrated: 1998750 Hz for 2000000 Hz at 5.00 V (IHRCR 0x84)",
                @"COM42: written and verified; the pfs154-bare runs it out of the programmer's socket (in it: " +
                    @"easypdkprog -p \\.\COM42 start)",
            ],
            Lines(printed));
    }

    [Fact]
    public async Task Flash_of_a_hex_for_the_stm8s103_board_runs_stm8flash_and_a_locked_chip_gets_the_unlock_command()
    {
        var hex = Write("Blink.hex", ":01800000AAD5\r\n:00000001FF\r\n");
        var stm8flash = new FakeTool(Path.Combine(_scratch, "stm8flash"), "stm8flash", -1, "Determine FLASH area", "Tries exceeded");

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch,
            new Dictionary<string, string> { [Stm8FlashFlasher.Stm8FlashVariable] = stm8flash.Path },
            "flash", hex, "-t", "stm8s103-board", "--flasher", "stm8flash");   // stlink-swim's fallback

        // the board's ST-LINK (stlinkv2), unless this computer has another kind plugged in alone
        var programmer = StLinks.Programmer("stlinkv2",
            UsbDevices.List(StLinks.VendorId) is { } devices ? StLinks.Among(devices) : null);
        Assert.Equal(1, exitCode);
        Assert.Equal($"-c {programmer} -p stm8s103f3 -s flash -w {hex}", stm8flash.CommandLine);
        Assert.Equal(
            [$"{StLinks.Name(programmer)}: stm8flash -c {programmer} -p stm8s103f3 -s flash -w {ChipSharpCli.Quoted(hex)}"],
            Lines(printed));
        Assert.StartsWith($"error: stm8flash could not write 'Blink.hex' into the stm8s103f3 through the " +
            $"{StLinks.Name(programmer)} (exit code -1). The stm8s103f3 is most likely read-out protected", error);
        Assert.Contains($"unlock it, which erases it, with stm8flash -c {programmer} -p stm8s103f3 -u, then flash it again.",
            error);
    }

    [SdccBoardsFact]
    public async Task Flash_of_a_dll_builds_it_for_the_PFS154_and_the_STM8S103_then_flashes_the_hex()
    {
        var dll = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "Count.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            static class Program
            {
                static int Main()
                {
                    int sum = 0;
                    for (int i = 0; i < 10; i++)
                    {
                        sum += i;
                    }

                    return sum;
                }
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Count"));
        var easypdkprog = new FakeTool(Path.Combine(_scratch, "easypdkprog"), "easypdkprog");
        var stm8flash = new FakeStm8Flash(Path.Combine(_scratch, "stm8flash"));
        var tools = new Dictionary<string, string>
        {
            [EasyPdkProgFlasher.EasyPdkProgVariable] = easypdkprog.Path,
            [Stm8FlashFlasher.Stm8FlashVariable] = stm8flash.Path,
        };

        // the write's command line: easypdkprog's one run, stm8flash's first of two (the second reads the flash back)
        foreach (var (board, (name, written), port, memory) in new (string, (string, Func<string?>), string[], string)[]
        {
            ("pfs154-bare", ("easypdkprog", () => easypdkprog.CommandLine), ["--port", "COM42", "--flasher", "easypdkprog"], @"^program \d+ words of 2016 words \(\d+\.\d%\), RAM \d+ bytes of 128 bytes"),
            ("stm8s103-board", ("stm8flash", () => stm8flash.Calls[^2].Arguments), ["--flasher", "stm8flash"], @"^flash [\d.]+ (bytes|KB) of 8 KB \(\d+\.\d%\), RAM \d+ bytes of 1 KB"),
        })
        {
            var output = Path.Combine(_scratch, board);
            var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch, tools,
                ["flash", dll, "-t", board, .. port, "-o", output, "--no-cache"]);

            Assert.True(exitCode == 0, error);
            var hex = Path.Combine(output, "Count.hex");
            var lines = Lines(printed);
            Assert.Equal(hex, lines[0]);
            Assert.Matches(memory, lines[1]);
            Assert.EndsWith(hex, written());
            Assert.EndsWith($": {name} {written()}", lines[2]);
            Assert.Contains($"the {board} runs it", lines[^1]);
            Assert.StartsWith(":", File.ReadAllText(hex));
        }
    }

    [Fact]
    public async Task Flash_of_a_bin_for_the_C5_runs_esptool_at_0x2000_on_the_port_given()
    {
        var bin = Write("Blink.bin", "");
        File.WriteAllBytes(bin, EsptoolFlasherTests.RomImage());
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.0.2");

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch,
            new Dictionary<string, string> { [EsptoolFlasher.EsptoolVariable] = esptool.Path },
            "flash", bin, "-t", "esp32c5-devkitc", "--port", "COM42", "--flasher", "esptool");

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        Assert.Equal($"--chip esp32c5 -p COM42 -b 460800 write-flash 0x2000 {bin}", esptool.CommandLine);
        Assert.Equal(
            [
                $"COM42: esptool.cmd --chip esp32c5 -p COM42 -b 460800 write-flash 0x2000 {ChipSharpCli.Quoted(bin)}",
                "COM42: written and verified; the esp32c5-devkitc runs it",
            ],
            Lines(printed));
        Assert.Equal((1, $"error: '{Write("Blink.hex", "")}' is not a .bin file, which is what the target 'esp32c5-devkitc' " +
                "flashes: give the program's .dll (chipsharp flash builds it for the target first) or the .bin chipsharp " +
                "build -t esp32c5-devkitc wrote."),
            await Error("flash", Path.Combine(_scratch, "Blink.hex"), "-t", "esp32c5-devkitc"));
    }

    [Fact]
    public async Task Flash_of_the_C5s_ESP_IDF_app_image_is_refused_naming_the_ROM_direct_image()
    {
        var app = Write("Blink.bin", "");
        File.WriteAllBytes(app, EsptoolFlasherTests.AppImage());
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.0.2");

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch,
            new Dictionary<string, string> { [EsptoolFlasher.EsptoolVariable] = esptool.Path },
            "flash", app, "-t", "esp32c5-devkitc", "--port", "COM42");

        Assert.Equal(1, exitCode);
        Assert.Equal("", printed);
        Assert.Equal("error: 'Blink.bin' is the ESP-IDF app image (for flash offset 0x10000, behind ESP-IDF's bootloader: " +
            "Wokwi, or a board that keeps its factory bootloader), not the image the esp32c5's ROM boots at 0x2000: flash " +
            "'Blink.rom.bin', the ROM-direct image chipsharp build wrote beside it, or the program's .dll (chipsharp flash " +
            "builds it and writes the ROM-direct image).", error.TrimEnd());
        Assert.Null(esptool.CommandLine);
    }

    [Esp32c5Theory]
    [InlineData("C5Count")]
    public async Task Flash_of_a_dll_builds_the_ESP_image_for_the_C5_then_flashes_the_bin(string name)
    {
        var dll = Path.Combine(Directory.CreateDirectory(_scratch).FullName, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile(["""
            static class Program
            {
                static int Main()
                {
                    int sum = 0;
                    for (int i = 0; i < 10; i++)
                    {
                        sum += i;
                    }

                    return sum;
                }
            }
            """], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var esptool = new FakeTool(Path.Combine(_scratch, "esptool"), "esptool", 0, "esptool v5.0.2");
        var output = Path.Combine(_scratch, "c5");

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch,
            new Dictionary<string, string> { [EsptoolFlasher.EsptoolVariable] = esptool.Path },
            "flash", dll, "-t", "esp32c5-devkitc", "--port", "COM42", "--flasher", "esptool", "-o", output, "--no-cache");

        Assert.True(exitCode == 0, error);
        // two images: the ESP-IDF app (Wokwi, 0x10000) and the ROM-direct one, which is what flash writes at 0x2000
        var app = Path.Combine(output, name + ".bin");
        var bin = Path.Combine(output, name + ".rom.bin");
        var lines = Lines(printed);
        // D2: a board with an "espIdf" block says which build it picked, after the two images
        Assert.StartsWith("esp32c5-devkitc: the freestanding build, as the program uses no ESP-IDF feature (the CPU at ", lines[2]);
        lines = [.. lines.Where((_, index) => index != 2)];
        Assert.Equal([app, bin], lines[..2]);
        Assert.Matches(@"^SRAM \d+(\.\d)? (bytes|KB) of 369\.4 KB \(\d+\.\d%\) \(stack 16 KB reserved\)$", lines[2]);
        Assert.Equal($"{name}.bin: the ESP-IDF app: upload it to Wokwi, or flash it at 0x10000 behind ESP-IDF's bootloader; " +
            $"{name}.rom.bin: the ROM-direct image: chipsharp flash writes it at 0x2000, no bootloader", lines[3]);
        Assert.EndsWith(bin, esptool.CommandLine);
        Assert.Contains("write-flash 0x2000", esptool.CommandLine);
        var image = ChipSharp.Image.Esp.EspImage.Read(File.ReadAllBytes(bin));
        Assert.Equal(23, image.ChipId);
        Assert.Equal([], ChipSharp.Image.Esp.EspIdfBootloaderRules.Check(File.ReadAllBytes(app)));
        Assert.DoesNotContain(image.Segments, s => ChipSharp.Image.Esp.EspIdfBootloaderRules.IsMapped(s.Address));
        Assert.Equal("COM42: written and verified; the esp32c5-devkitc runs it", lines[^1]);
    }

    [Fact]
    public async Task Flash_of_a_bin_for_a_CH32V003_board_runs_wlink_at_the_flash_origin()
    {
        var bin = Write("Blink.bin", "image");
        var targets = WchLinkTestBoard.Write(Path.Combine(_scratch, "targets"));
        var wlink = new FakeTool(Path.Combine(_scratch, "wlink"), "wlink", 0, "14:02:12 [INFO] Flash done");
        var minichlink = new FakeTool(Path.Combine(_scratch, "minichlink"), "minichlink", 0, "Image written.");
        var tools = new Dictionary<string, string>
        {
            [WlinkFlasher.WlinkVariable] = wlink.Path,
            [MinichlinkFlasher.MinichlinkVariable] = minichlink.Path,
        };

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch, tools,
            "flash", bin, "-t", WchLinkTestBoard.Name, "--targets", targets);

        Assert.Equal("", error);
        Assert.Equal(0, exitCode);
        Assert.Equal($"--chip CH32V003 flash --address 0x08000000 {bin}", wlink.CommandLine);
        Assert.Equal(
            [
                $"WCH-LinkE: wlink --chip CH32V003 flash --address 0x08000000 {ChipSharpCli.Quoted(bin)}",
                "WCH-LinkE: written, and the CH32V003 restarted; the ch32-test-board runs it",
            ],
            Lines(printed));

        // a board file that names minichlink; --port is the WCH-LinkE's serial number
        (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch, tools,
            "flash", bin, "-t", "ch32-test-minichlink", "--targets", targets, "--port", "F93D8F067E10");
        Assert.True(exitCode == 0, error);
        Assert.Equal($"-l F93D8F067E10 -w {bin} flash -b", minichlink.CommandLine);
        Assert.Equal("WCH-LinkE F93D8F067E10: written, and the chip restarted; the ch32-test-minichlink runs it",
            Lines(printed)[^1]);

        // the board's image is a .bin
        Assert.Equal((1, $"error: '{Write("Blink.hex", "")}' is not a .bin file, which is what the target 'ch32-test-board' " +
                "flashes: give the program's .dll (chipsharp flash builds it for the target first) or the .bin chipsharp " +
                "build -t ch32-test-board wrote."),
            await Error("flash", Path.Combine(_scratch, "Blink.hex"), "-t", WchLinkTestBoard.Name, "--targets", targets));
    }

    [Fact]
    public async Task A_failed_wlink_ends_with_its_error_and_exit_code_1()
    {
        var bin = Write("Blink.bin", "image");
        var wlink = new FakeTool(Path.Combine(_scratch, "wlink"), "wlink", 1,
            "Error: WCH-Link not found, please check your connection");

        var (exitCode, printed, error) = await ChipSharpCli.RunWithAsync(_scratch,
            new Dictionary<string, string> { [WlinkFlasher.WlinkVariable] = wlink.Path },
            "flash", bin, "-t", WchLinkTestBoard.Name, "--targets", WchLinkTestBoard.Write(Path.Combine(_scratch, "targets")));

        // what the hint says depends on the WCH-Links this computer has plugged in
        Assert.Equal(1, exitCode);
        Assert.Single(Lines(printed));
        Assert.StartsWith("error: wlink could not write 'Blink.bin' into the CH32V003 through the WCH-LinkE (exit code 1). ",
            error);
        Assert.EndsWith("wlink said:\n  Error: WCH-Link not found, please check your connection",
            error.ReplaceLineEndings("\n").TrimEnd());
    }

    [Fact]
    public async Task The_usage_shows_flash_and_its_port()
    {
        var (exitCode, printed, _) = await ChipSharpCli.RunAsync("flash");

        Assert.Equal(2, exitCode);
        Assert.Contains("chipsharp flash <assembly.dll | image.hex | image.uf2 | image.bin> -t|--target <board> [--port <port>]", printed);
        Assert.Contains("--port <port>           flash: the board's serial port (an AVR or ESP board: COM5) or boot drive", printed);
        Assert.Contains("[--programmer usbasp] [--flasher <name>] [build's options, for a .dll]", printed);
        Assert.Contains("--flasher <name>        flash: another flasher in place of the target's: the outside tool its own", printed);
        Assert.Contains("--programmer usbasp     flash: write a chip with no bootloader (attiny85, atmega328p-bare,", printed);
    }

    /// <summary>chipsharp with <paramref name="avrdude"/> as its avrdude (CHIPSHARP_AVRDUDE).</summary>
    private Task<(int ExitCode, string Output, string Error)> Run(FakeTool avrdude, params string[] arguments) =>
        ChipSharpCli.RunWithAsync(_scratch, new Dictionary<string, string> { [AvrdudeFlasher.AvrdudeVariable] = avrdude.Path },
            arguments);

    /// <summary>The exit code and standard error of chipsharp, which must print nothing else.</summary>
    private async Task<(int ExitCode, string Error)> Error(params string[] arguments)
    {
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync(arguments);
        Assert.Equal("", printed);
        return (exitCode, error.TrimEnd());
    }

    private string Write(string name, string content)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static List<string> Lines(string text) => [.. text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)];
}
