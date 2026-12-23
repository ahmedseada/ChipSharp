using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Usb;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d phase 1: <c>chipsharp flash --flasher &lt;name&gt;</c>, another registered flasher in place of the target's, so that
/// every board whose own flasher is ChipSharp's keeps its outside tool (its "tools.fallback": --flasher esptool, probe-rs,
/// avrdude, ...): the flasher chosen gets the same image, target and options; a name no flasher has lists the registered
/// ones; --programmer goes only to the flashers that take one; and the board's own flasher is used when --flasher is not
/// given. Each board's fallback is a flasher of the registry, and each USB flasher's programmer names it, so that its
/// failure messages can say --flasher with it. Also Linux's sysfs listing of the USB layer, read from a folder.
/// </summary>
public sealed class FlasherChoiceTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public async Task The_targets_own_flasher_runs_unless_flasher_names_another_which_gets_the_same_image_and_options()
    {
        var (registry, own, fallback) = Registry("stlink", "probe-rs");
        var bluepill = Shipped.Load("bluepill");
        var elf = File(".elf");

        await ChipSharpFlasher.FlashAsync(elf, bluepill, new FlashOptions("066DFF"), registry);
        Assert.Equal([(elf, "bluepill", "066DFF")], own.Calls);
        Assert.Empty(fallback.Calls);

        await ChipSharpFlasher.FlashAsync(elf, bluepill, new FlashOptions("066DFF", Flasher: " probe-rs "), registry);
        Assert.Equal([(elf, "bluepill", "066DFF")], fallback.Calls);
        Assert.Single(own.Calls);
    }

    [Fact]
    public async Task A_flasher_name_no_flasher_has_lists_the_registered_ones()
    {
        var registry = DefaultComponents.CreateFlasherRegistry();
        var hex = File(".hex");

        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            ChipSharpFlasher.FlashAsync(hex, Shipped.Load("uno"), new FlashOptions("COM5", Flasher: "nosuch"), registry));

        Assert.Equal("--flasher nosuch names no flasher, so the uno cannot be flashed with it (its own is avr-serial): Flasher " +
            $"'nosuch' is not registered. Registered: {string.Join(", ", registry.Names<IFlasher>())}.", error.Message);
        foreach (var name in (string[])["avr-serial", "avrdude", "esp-rom", "esptool", "stlink", "probe-rs", "wch-link", "wlink",
                     "minichlink", "micronucleus-usb", "micronucleus", "usbasp", "stlink-swim", "stm8flash", "cmsis-dap",
                     "easypdk-client", "easypdkprog", "uf2-copy"])
        {
            Assert.Contains(name, registry.Names<IFlasher>());
        }

        // a target whose own flasher is not registered says so without --flasher's words
        var (bare, _, _) = Registry("probe-rs");
        Assert.Equal("Target 'bluepill' cannot be flashed: Flasher 'stlink' is not registered. Registered: probe-rs.",
            (await Assert.ThrowsAsync<ChipSharpException>(() =>
                ChipSharpFlasher.FlashAsync(File(".elf"), Shipped.Load("bluepill"), new FlashOptions(), bare))).Message);
    }

    [Theory]
    [InlineData("avr-serial")]
    [InlineData("avrdude")]
    [InlineData("usbasp")]
    public async Task Programmer_usbasp_goes_to_the_flashers_that_take_an_ISP_programmer(string flasher)
    {
        var (registry, _, _) = Registry("avr-serial", "avrdude", "usbasp");
        var attiny85 = Shipped.Load("attiny85");

        await ChipSharpFlasher.FlashAsync(File(".hex"), attiny85, new FlashOptions(Programmer: "usbasp", Flasher: flasher), registry);

        Assert.Equal(new[] { "avr-serial", "avrdude", "usbasp" }.Select(name => name == flasher ? 1 : 0),
            registry.Names<IFlasher>().Select(name => ((Recording)registry.Get<IFlasher>(name)).Calls.Count));
    }

    [Fact]
    public async Task Programmer_is_refused_for_a_flasher_that_has_none_to_choose_and_the_image_must_be_the_targets()
    {
        var (registry, _, _) = Registry("stlink", "probe-rs", "avr-serial");

        Assert.Equal("--programmer chooses the ISP programmer avrdude writes a chip through (-t attiny85 --programmer usbasp); the " +
            "target 'bluepill' is flashed with probe-rs, which has none to choose: leave it out.",
            (await Assert.ThrowsAsync<ChipSharpException>(() => ChipSharpFlasher.FlashAsync(File(".elf"), Shipped.Load("bluepill"),
                new FlashOptions(Programmer: "usbasp", Flasher: "probe-rs"), registry))).Message);

        var bin = File(".bin");
        Assert.Equal($"'{bin}' is not a .hex file, which is what the target 'uno' flashes: give the program's .dll (chipsharp flash " +
            "builds it for the target first) or the .hex chipsharp build -t uno wrote.",
            (await Assert.ThrowsAsync<ChipSharpException>(() =>
                ChipSharpFlasher.FlashAsync(bin, Shipped.Load("uno"), new FlashOptions(), registry))).Message);
        var missing = Path.Combine(_scratch, "None.hex");
        Assert.Equal($"'{missing}' was not found.", (await Assert.ThrowsAsync<ChipSharpException>(() =>
            ChipSharpFlasher.FlashAsync(missing, Shipped.Load("uno"), new FlashOptions(), registry))).Message);
    }

    [Fact]
    public void Each_boards_fallback_is_a_registered_flasher_and_each_USB_flashers_programmer_names_its_own()
    {
        FlasherRegistry.AssertEachNamesItself(DefaultComponents.CreateFlasherRegistry());

        // the boards whose own flasher replaced an outside tool, and the tool --flasher runs instead
        foreach (var (board, own, fallback) in (ValueTuple<string, string, string>[])
                 [
                     ("uno", "avr-serial", "avrdude"), ("promicro", "avr-serial", "avrdude"), ("attiny85", "avr-serial", "avrdude"),
                     ("esp32-devkitc", "esp-rom", "esptool"), ("esp32c3-supermini", "esp-rom", "esptool"),
                     ("bluepill", "stlink", "probe-rs"), ("blackpill-f411", "stlink", "probe-rs"), ("weact-h743", "stlink", "probe-rs"),
                     ("ch32v003-evt", "wch-link", "wlink"), ("digispark", "micronucleus-usb", "micronucleus"),
                     ("stm8s103-board", "stlink-swim", "stm8flash"), ("pfs154-bare", "easypdk-client", "easypdkprog"),
                 ])
        {
            var target = Shipped.Load(board);
            Assert.Equal(own, target.Flasher);
            Assert.Contains(fallback, ChipSharp.Setup.TargetTools.Read(target).Fallback);
        }

        Assert.Equal("probe-rs", ChipSharp.Flasher.StLink.StLinkFlasher.Programmer.Fallback);
        Assert.Equal("micronucleus", ChipSharp.Flasher.Micronucleus.MicronucleusUsbFlasher.Bootloader.Fallback);
        Assert.Equal("avrdude", ChipSharp.Flasher.UsbAsp.UsbAspFlasher.Programmer.Fallback);
    }

#pragma warning disable CA1416 // sysfs is read as files: a folder of them is a Linux computer's listing anywhere
    [Fact]
    public void Linuxs_sysfs_lists_a_devices_usbfs_file_serial_product_and_place_and_skips_interfaces_and_other_ids()
    {
        var devices = Path.Combine(_scratch, "sys");
        Device("1-1.2", ("idVendor", "0483"), ("idProduct", "3748"), ("busnum", "1"), ("devnum", "7"), ("serial", "066DFF\n"),
            ("product", "STM32 STLink\n"));
        if (!OperatingSystem.IsWindows())
        {
            // its interface 0 (a name with a colon, which Windows' folders cannot have)
            Device("1-1.2:1.0", ("idVendor", "0483"), ("idProduct", "3748"), ("busnum", "1"), ("devnum", "7"));
        }

        Device("2-1", ("idVendor", "1a86"), ("idProduct", "8010"), ("busnum", "2"), ("devnum", "3"));
        Device("3-1", ("idVendor", "0483"), ("idProduct", "3748"), ("busnum", "x"), ("devnum", "3"));         // unreadable
        Device("4-2", ("idVendor", "0483"), ("idProduct", "3748"), ("busnum", "4"), ("devnum", "12"));

        var host = new LinuxUsbHost(devices, "/dev/bus/usb");
        var found = host.Find(new UsbId(0x0483, 0x3748));

        Assert.Equal(2, found.Count);
        var stLink = found[0];
        Assert.Equal((Path.Combine("/dev/bus/usb", "001", "007"), "066DFF", "STM32 STLink", "bus 1, device 7 (1-1.2)"),
            (stLink.Path, stLink.SerialNumber, stLink.Product, stLink.Location));
        Assert.Null(stLink.Interface);
        Assert.Equal((Path.Combine("/dev/bus/usb", "004", "012"), (string?)null), (found[1].Path, found[1].SerialNumber));
        Assert.Empty(new LinuxUsbHost(Path.Combine(_scratch, "none"), "/dev/bus/usb").Find(new UsbId(0x0483, 0x3748)));

        void Device(string name, params (string File, string Text)[] files)
        {
            var folder = Directory.CreateDirectory(Path.Combine(devices, name)).FullName;
            foreach (var (file, text) in files)
            {
                System.IO.File.WriteAllText(Path.Combine(folder, file), text);
            }
        }
    }


    // the numbers are computed, no Linux call is made
    [Fact]
    public void The_usbfs_ioctl_numbers_are_linux_usbdevice_fs_hs_for_a_64_bit_process()
    {
        if (!Environment.Is64BitProcess)
        {
            return;   // the structs' sizes are a 64-bit process's
        }

        Assert.Equal((nuint)0xC0185500, LinuxUsbLink.Control);   // _IOWR('U', 0, struct usbdevfs_ctrltransfer): 24 bytes
        Assert.Equal((nuint)0xC0185502, LinuxUsbLink.Bulk);      // _IOWR('U', 2, struct usbdevfs_bulktransfer): 24 bytes
        Assert.Equal((nuint)0x8004550F, LinuxUsbLink.Claim);     // _IOR('U', 15, unsigned int)
        Assert.Equal((nuint)0x80045510, LinuxUsbLink.Release);   // _IOR('U', 16, unsigned int)
        Assert.Equal(16384, LinuxUsbLink.MaxBulk);
    }
#pragma warning restore CA1416

    // ---- helpers ----

    private static (ComponentRegistry Registry, Recording Own, Recording Fallback) Registry(params string[] names)
    {
        var registry = new ComponentRegistry();
        var flashers = names.Select(name => new Recording(name)).ToList();
        foreach (var flasher in flashers)
        {
            registry.Register(flasher);
        }

        return (registry, flashers[0], flashers[^1]);
    }

    private string File(string extension)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "Blink" + extension);
        System.IO.File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    /// <summary>A flasher that keeps what it was asked to flash.</summary>
    private sealed class Recording(string name) : IFlasher
    {
        public string Name { get; } = name;

        public List<(string Image, string Target, string? Port)> Calls { get; } = [];

        public Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
            CancellationToken cancellationToken)
        {
            Calls.Add((imagePath, target.Name, options.Port));
            return Task.CompletedTask;
        }
    }
}
