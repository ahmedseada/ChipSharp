using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The flasher "stlink-swim": ChipSharp's own ST-LINK client for the STM8, with no outside tool. It writes a program into an
/// STM8S (the blue STM8S103F3 board's chip) through the SWIM pin of an ST-LINK V2 (a clone will do; or an STLINK-V3SET with
/// its adapter board), then restarts the chip, which runs it. It replaces the flasher "stm8flash" for that board, which stays
/// registered: <c>--flasher stm8flash</c> runs stm8flash instead. What a flash does:
/// <list type="number">
/// <item>The ST-LINK found by its USB ids (<see cref="Programmer"/>; <see cref="FlashOptions.Port"/> its serial number when
/// more than one is plugged in) and opened through ChipSharp's own USB access (usbfs on Linux, WinUSB on Windows).</item>
/// <item>Out of the mode it is in; its firmware must have SWIM (an ST-LINK/V2-1 has none); the target voltage read; into its
/// SWIM mode (<see cref="StLinkClient"/>'s SWIM commands).</item>
/// <item>The chip reached as PM0051 4.6.1 orders it (<see cref="Stm8Swim.Connect"/>): its reset pin held, the SWIM entry
/// sequence, SWIM_CSR given the whole memory with the chip's own resets masked, the reset pin let go, the SWIM's SRST, the
/// CPU stalled by the debug module (DM_CSR2's STALL), the high speed bit format when the chip allows it.</item>
/// <item>The protections read: read-out protection (ROP) must be off, and the user boot code area (UBC) must not cover the
/// program's blocks; ChipSharp does not take either off, which for ROP erases the chip, unasked.</item>
/// <item>The program memory unlocked (FLASH_PUKR's two keys), each 64-byte block the program has bytes in written by standard
/// block programming (erased and written in one go), its end waited for, the memory locked again
/// (<see cref="Stm8FlashController"/>).</item>
/// <item>The flash read back and compared, byte for byte, with the program.</item>
/// <item>The chip reset with its SWIM off, so that it runs the program, and the ST-LINK out of SWIM.</item>
/// </list>
/// The program is the .hex the build writes (<see cref="Stm8Image"/>). Every failure is a <see cref="ChipSharpException"/>
/// that says what is wrong and what to do: no ST-LINK, one that cannot be opened (<see cref="UsbProgrammer.Open"/>), one
/// with no SWIM, no chip answering on the SWIM pin, read-out protection, write protection, a block the flash controller did
/// not finish, a read-back that differs, a USB timeout.
/// </summary>
public sealed class StLinkSwimFlasher : IFlasher
{
    /// <summary>The flasher's name, a target's "flasher".</summary>
    public const string FlasherName = "stlink-swim";

    /// <summary>The flasher that does the same with stm8flash, for messages.</summary>
    internal const string FallbackName = "stm8flash";

    /// <summary>ST's ST-LINK firmware upgrade, for messages.</summary>
    internal const string Upgrade =
        "ST's ST-LINK upgrade (STSW-LINK007, https://www.st.com/en/development-tools/stsw-link007.html, which updates a " +
        "clone too)";

    /// <summary>
    /// How the ST-LINK is wired to the board, for messages: the board's 4-pin SWIM header (3V3, SWIM, GND, NRST) to the
    /// ST-LINK's pins of the same names (ST's UM1075, Table 2: the ST-LINK/V2's SWIM connector, VDD, DATA, GND, RESET).
    /// </summary>
    internal const string SwimWiring =
        "its SWIM pin to the board's SWIM pin (PD1), GND to GND, RST to the board's NRST, and 3.3V to 3V3 (the board's 4-pin " +
        "SWIM header; or power the board through its USB port instead)";

    /// <summary>
    /// The ST-LINKs, by USB id (TN1235; stlink-org's stlink_hw.c, BSD-3-Clause): the V2 0483:3748, the V2-1 0483:374b and
    /// 3752, the V3 0483:374e, 374f, 3753 and 3754; their debug protocol on interface 0. A V2-1, or a V3 other than the
    /// V3SET, has no SWIM, which the flasher says when it finds one. On Windows they need WinUSB, which ST's own driver is
    /// built on.
    /// </summary>
    public static UsbProgrammer Programmer { get; } = new("ST-LINK",
        [
            new UsbId(0x0483, 0x3748), new UsbId(0x0483, 0x374b), new UsbId(0x0483, 0x3752), new UsbId(0x0483, 0x374e),
            new UsbId(0x0483, 0x374f), new UsbId(0x0483, 0x3753), new UsbId(0x0483, 0x3754),
        ], 0)
    {
        Fallback = FallbackName,
        Wiring = SwimWiring,
        OtherKinds = "Any ST-LINK V2 will do, a clone too (the USB stick with a 10-pin header); the ST-LINK/V2-1 of a Nucleo " +
            "board has no SWIM.",
        Others = "ST Visual Programmer, STVD, stm8flash, OpenOCD, STM32CubeProgrammer",
        WindowsDriver = "ST's ST-LINK driver (STSW-LINK009, https://www.st.com/en/development-tools/stsw-link009.html) or " +
            "WinUSB through Zadig (https://zadig.akeo.ie: Options > List All Devices, the ST-LINK, WinUSB)",
    };

    private readonly IUsbHost _host;
    private readonly Action<int> _sleep;

    public StLinkSwimFlasher()
        : this(UsbHost.System, Thread.Sleep)
    {
    }

    /// <summary>For proofs: the ST-LINKs of <paramref name="host"/>, and <paramref name="sleep"/> for each wait (so many milliseconds).</summary>
    internal StLinkSwimFlasher(IUsbHost host, Action<int> sleep)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(sleep);
        _host = host;
        _sleep = sleep;
    }

    public string Name => FlasherName;

    public Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(() => Flash(imagePath, target, options, progress, cancellationToken), cancellationToken);
    }

    /// <summary><see cref="FlashAsync"/>, on the caller's thread.</summary>
    public void Flash(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        // everything about the target and the program before the ST-LINK is looked for
        var settings = StLinkSwimSettings.Read(target);
        var image = Stm8Image.Read(Path.GetFullPath(imagePath), target, settings);
        using var link = Programmer.Open(_host, options.Port);
        new StLinkSwimSession(link, _sleep, settings, image, target, Path.GetFileName(imagePath), progress, cancellationToken).Run();
    }
}

/// <summary>
/// What the flasher "stlink-swim" needs of a target: the chip (for messages), its flash (the region "flash"), the flash's
/// block size, whether to try the SWIM's high speed bit format, and how stm8flash names the ST-LINK and the chip (for the
/// command that unlocks a protected chip, in messages).
/// </summary>
/// <param name="Chip">The chip, as messages name it: "STM8S103F3".</param>
/// <param name="Flash">The flash's region: where every byte of a program must be.</param>
/// <param name="BlockSize">The flash's block, in bytes: 64 on a low density STM8S (8 KB of flash), 128 on the others (PM0051 Table 9).</param>
/// <param name="HighSpeed">True to switch to the SWIM's high speed bit format once the chip allows it (UM0470 3.3).</param>
/// <param name="Stm8FlashProgrammer">The ST-LINK as stm8flash's -c names it ("stlinkv2").</param>
/// <param name="Stm8FlashPart">The chip as stm8flash's -p names it ("stm8s103f3").</param>
public sealed record StLinkSwimSettings(string Chip, MemoryRegion Flash, int BlockSize, bool HighSpeed, string Stm8FlashProgrammer,
    string Stm8FlashPart)
{
    /// <summary>
    /// True for a low density STM8S (8 KB of flash), whose blocks are its pages of 64 bytes, the unit of its user boot code
    /// area (PM0051 2.1; DS6120 Table 12, UBC).
    /// </summary>
    public bool LowDensity => BlockSize == 64;

    /// <summary>The stm8flash command that writes the option bytes' factory values: ROP off (which erases the chip) and no UBC.</summary>
    public string UnlockCommand => $"stm8flash -c {Stm8FlashProgrammer} -p {Stm8FlashPart} -u";

    /// <summary>
    /// The settings of <paramref name="target"/>. None is needed beyond what the STM8 board has for stm8flash: the chip is
    /// "stlinkSwim.chip", else "stm8flash.part" (stm8s103f3), else the STM8S chip target the board inherits; the flash is the
    /// region "flash"; the block size follows from the chip's family and its flash's size; "stlinkSwim.highSpeed" false keeps
    /// the SWIM at the low speed bit format (for long wires).
    /// </summary>
    public static StLinkSwimSettings Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var part = target.Setting("stm8flash.part") is { Length: > 0 } named ? named : null;
        var chip = target.Setting("stlinkSwim.chip") is { Length: > 0 } own ? own.ToUpperInvariant()
            : part is not null ? part.ToUpperInvariant()
            : target.InheritanceChain.FirstOrDefault(name => IsStm8S(name) && name.All(char.IsLetterOrDigit)) is { } inherited
                ? inherited.ToUpperInvariant()
            : throw new ChipSharpException($"Target '{target.Name}' is flashed with {StLinkSwimFlasher.FlasherName} but does not " +
                "say which chip it is (\"stlinkSwim\": { \"chip\": \"STM8S103F3\" }).");

        if (!IsStm8S(chip))
        {
            throw new ChipSharpException($"Target '{target.Name}' is flashed with {StLinkSwimFlasher.FlasherName}, but its chip, " +
                $"the {chip}, is not an STM8S or STM8AF, whose flash controller ChipSharp's SWIM client writes (ST's RM0016). " +
                $"Flash it with --flasher {StLinkSwimFlasher.FallbackName}.");
        }

        if (!target.Memory.TryGetValue("flash", out var flash))
        {
            throw new ChipSharpException($"Target '{target.Name}' is flashed with {StLinkSwimFlasher.FlasherName} but has no " +
                "flash region (\"memory\": { \"flash\": { \"origin\": ..., \"size\": ... } }).");
        }

        var highSpeed = target.Setting("stlinkSwim.highSpeed") switch
        {
            null => true,
            var text when bool.TryParse(text, out var flag) => flag,
            var text => throw new ChipSharpException(
                $"Target '{target.Name}': \"stlinkSwim.highSpeed\" must be true or false, not '{text}'."),
        };

        // PM0051 2.1 to 2.5 and Table 9: the low density STM8S (8 KB) has blocks of 64 bytes; the medium and high density
        // STM8S and the STM8AF (from 8 KB) blocks of 128
        var lowDensity = chip.StartsWith("STM8S", StringComparison.Ordinal) && flash.Size <= 8 * 1024;
        return new StLinkSwimSettings(chip, flash, lowDensity ? 64 : 128, highSpeed,
            target.Setting("stm8flash.programmer") is { Length: > 0 } programmer ? programmer : "stlinkv2",
            part ?? chip.ToLowerInvariant());
    }

    private static bool IsStm8S(string name) =>
        name.StartsWith("STM8S", StringComparison.OrdinalIgnoreCase) || name.StartsWith("STM8AF", StringComparison.OrdinalIgnoreCase);
}
