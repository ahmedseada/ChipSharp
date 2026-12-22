using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.StLink;

/// <summary>The STM32 families whose flash ChipSharp's ST-LINK client writes, each with its own flash controller.</summary>
public enum StmFamily
{
    /// <summary>STM32F1 (and its GD32F1, CKS32F1 clones): the FPEC, 1 or 2 KB pages, written half-word by half-word (PM0075).</summary>
    Stm32F1,

    /// <summary>STM32F4: sectors of 16, 64 and 128 KB, written word by word (RM0383 for the STM32F411).</summary>
    Stm32F4,

    /// <summary>STM32H742/H743/H750/H753: two banks of 128 KB sectors, written 32 bytes (a flash word) at a time (RM0433).</summary>
    Stm32H7,
}

/// <summary>
/// What the flasher "stlink" needs of a target: its chip (for messages and the check of what is on the wires), the chip's
/// family (which flash controller), whether to connect with the reset pin held, and the flash (its region).
/// </summary>
/// <param name="Chip">The chip, as messages name it: "STM32F103C8".</param>
/// <param name="Family">Its family, whose flash controller writes it.</param>
/// <param name="ConnectUnderReset">True to hold the chip's reset pin while connecting (the ST-LINK's RST wired to the board's).</param>
/// <param name="FlashName">The name of the flash's memory region ("flash").</param>
/// <param name="Flash">The flash's region: where a .bin goes, and where every byte of a program must be.</param>
public sealed record StLinkSettings(string Chip, StmFamily Family, bool ConnectUnderReset, string FlashName, MemoryRegion Flash)
{
    /// <summary>
    /// The settings of <paramref name="target"/>. None is needed beyond what the STM32 boards have for probe-rs: the chip
    /// is "stlink.chip", else the chip target the board inherits (stm32f103c8), else "probeRs.chip"; the family is
    /// "stlink.family" ("stm32f1", "stm32f4", "stm32h7"), else follows from the chip's name; the reset pin is held when
    /// "stlink.connectUnderReset", else "probeRs.connectUnderReset", is true; the flash is the region "link.code" names,
    /// else the region "flash". Messages name the flasher <paramref name="flasher"/> ("stlink", "cmsis-dap") and its
    /// client <paramref name="client"/> ("ChipSharp's ST-LINK client").
    /// </summary>
    public static StLinkSettings Read(TargetDescription target, string flasher = StLinkFlasher.FlasherName,
        string client = "ChipSharp's ST-LINK client")
    {
        ArgumentNullException.ThrowIfNull(target);

        var chip = target.Setting("stlink.chip") is { Length: > 0 } named ? named
            : target.InheritanceChain.FirstOrDefault(name => FamilyOf(name) is not null) is { } inherited
                ? inherited.ToUpperInvariant()
                : target.Setting("probeRs.chip") is { Length: > 0 } probe ? probe
                : throw new ChipSharpException(
                    $"Target '{target.Name}' is flashed with {flasher} but does not say which chip it is (\"stlink\": " +
                    "{ \"chip\": \"STM32F103C8\" }).");

        var family = target.Setting("stlink.family") switch
        {
            null => FamilyOf(chip) ?? throw new ChipSharpException(
                $"Target '{target.Name}' is flashed with {flasher}, but {client} does not know the flash of " +
                $"its chip, the {chip}: it writes the STM32F1 (and its GD32F1 clones), the STM32F4 and the STM32H742, " +
                "H743, H750 and H753. Flash it with --flasher probe-rs."),
            var text => ParseFamily(text) ?? throw new ChipSharpException(
                $"Target '{target.Name}': \"stlink.family\" must be \"stm32f1\", \"stm32f4\" or \"stm32h7\", not '{text}'."),
        };

        var underReset = Flag(target, "stlink.connectUnderReset") ?? Flag(target, "probeRs.connectUnderReset") ?? false;
        var (flashName, flash) = FlashOf(target, flasher);
        return new StLinkSettings(chip, family, underReset, flashName, flash);
    }

    /// <summary>The family a chip's name says: STM32F1.. (and GD32F1.., CKS32F1.., APM32F1..), STM32F4.., STM32H742/743/750/753; null for another.</summary>
    internal static StmFamily? FamilyOf(string chip)
    {
        var name = chip.ToUpperInvariant();
        return name.StartsWith("STM32F1", StringComparison.Ordinal) || name.StartsWith("GD32F1", StringComparison.Ordinal)
                || name.StartsWith("CKS32F1", StringComparison.Ordinal) || name.StartsWith("APM32F1", StringComparison.Ordinal)
            ? StmFamily.Stm32F1
            : name.StartsWith("STM32F4", StringComparison.Ordinal) ? StmFamily.Stm32F4
            : name.StartsWith("STM32H742", StringComparison.Ordinal) || name.StartsWith("STM32H743", StringComparison.Ordinal)
                || name.StartsWith("STM32H750", StringComparison.Ordinal) || name.StartsWith("STM32H753", StringComparison.Ordinal)
                ? StmFamily.Stm32H7
                : null;
    }

    private static StmFamily? ParseFamily(string text) => text.Trim().ToLowerInvariant() switch
    {
        "stm32f1" => StmFamily.Stm32F1,
        "stm32f4" => StmFamily.Stm32F4,
        "stm32h7" => StmFamily.Stm32H7,
        _ => null,
    };

    private static bool? Flag(TargetDescription target, string path) => target.Setting(path) switch
    {
        null => null,
        var text when bool.TryParse(text, out var flag) => flag,
        var text => throw new ChipSharpException($"Target '{target.Name}': \"{path}\" must be true or false, not '{text}'."),
    };

    /// <summary>The flash: the memory region "link.code" names, else the region "flash"; else an error that says what to give.</summary>
    private static (string Name, MemoryRegion Region) FlashOf(TargetDescription target, string flasher)
    {
        if (target.Setting("link.code") is { } code && target.Memory.TryGetValue(code, out var named))
        {
            return (code, named);
        }

        return target.Memory.TryGetValue("flash", out var flash)
            ? ("flash", flash)
            : throw new ChipSharpException(
                $"Target '{target.Name}' is flashed with {flasher} but has no flash region (\"memory\": {{ \"flash\": " +
                "{ \"origin\": ..., \"size\": ... } }).");
    }
}

/// <summary>
/// An STM32 as its debug unit names it: the device id in DBGMCU_IDCODE's bits 11-0 (RM0008 31.6.1: 0x410 the medium
/// density STM32F10x; RM0383 23.6.1: 0x431 the STM32F411; RM0433 60.5.8: 0x450 the STM32H742/743/750/753; the others from
/// stlink-org's inc/stm32.h, BSD-3-Clause), the family whose flash ChipSharp writes (null for one it does not), what
/// messages call it, and for an STM32F1 its page size (1 KB up to 128 KB of flash, 2 KB above: RM0008 3.3.3).
/// </summary>
internal sealed record StmDevice(int Id, StmFamily? Family, string Name, int PageSize = 0)
{
    /// <summary>Where DBGMCU_IDCODE is on the STM32F1 and F4 (RM0008 31.6.1, RM0383 23.6.1): the PPB's 0xE0042000.</summary>
    public const uint IdCodeAddress = 0xE0042000;

    /// <summary>Where the STM32H7's DBGMCU_IDC is for the core (and the ST-LINK's access port 0): 0x5C001000 (RM0433 60.5.8).</summary>
    public const uint H7IdCodeAddress = 0x5C001000;

    /// <summary>The device ids known here.</summary>
    public static readonly IReadOnlyList<StmDevice> Known =
    [
        new(0x412, StmFamily.Stm32F1, "STM32F10x of low density (16 or 32 KB of flash)", 1024),
        new(0x410, StmFamily.Stm32F1, "STM32F10x of medium density (64 or 128 KB of flash, the Blue Pill's STM32F103C8)", 1024),
        new(0x414, StmFamily.Stm32F1, "STM32F10x of high density (256 to 512 KB of flash)", 2048),
        new(0x430, StmFamily.Stm32F1, "STM32F10x of XL density (768 KB or 1 MB of flash)", 2048),
        new(0x418, StmFamily.Stm32F1, "STM32F105 or F107 (connectivity line)", 2048),
        new(0x420, StmFamily.Stm32F1, "STM32F100 (value line, low or medium density)", 1024),
        new(0x428, StmFamily.Stm32F1, "STM32F100 (value line, high density)", 2048),
        new(0x413, StmFamily.Stm32F4, "STM32F405, F407, F415 or F417"),
        new(0x419, null, "STM32F427, F429, F437 or F439"),
        new(0x423, StmFamily.Stm32F4, "STM32F401xB or xC"),
        new(0x433, StmFamily.Stm32F4, "STM32F401xD or xE"),
        new(0x431, StmFamily.Stm32F4, "STM32F411 (the Black Pill's STM32F411CE)"),
        new(0x441, StmFamily.Stm32F4, "STM32F412"),
        new(0x421, StmFamily.Stm32F4, "STM32F446"),
        new(0x458, StmFamily.Stm32F4, "STM32F410"),
        new(0x463, StmFamily.Stm32F4, "STM32F413 or F423"),
        new(0x450, StmFamily.Stm32H7, "STM32H742, H743, H750 or H753 (the WeAct board's STM32H743VI)"),
        new(0x480, null, "STM32H7A3, H7B3 or H7B0"),
        new(0x483, null, "STM32H723, H725, H730, H733 or H735"),
        new(0x411, null, "STM32F2"),
        new(0x440, null, "STM32F030x8 or F05x"),
        new(0x444, null, "STM32F03x"),
        new(0x445, null, "STM32F04x"),
        new(0x448, null, "STM32F07x"),
        new(0x442, null, "STM32F09x"),
        new(0x422, null, "STM32F302 or F303"),
        new(0x438, null, "STM32F334"),
        new(0x449, null, "STM32F74x or F75x"),
        new(0x451, null, "STM32F76x or F77x"),
        new(0x452, null, "STM32F72x or F73x"),
        new(0x415, null, "STM32L47x or L48x"),
        new(0x435, null, "STM32L43x or L44x"),
        new(0x460, null, "STM32G07x or G08x"),
        new(0x466, null, "STM32G03x or G04x"),
        new(0x468, null, "STM32G43x or G44x"),
        new(0x469, null, "STM32G47x or G48x"),
        new(0x495, null, "STM32WB55"),
    ];

    /// <summary>The device with id <paramref name="id"/> (DBGMCU_IDCODE's bits 11-0); null for one not known here.</summary>
    public static StmDevice? Of(int id) => Known.FirstOrDefault(device => device.Id == id);

    /// <summary>
    /// The device ids the chip named <paramref name="chip"/> may answer with: for an STM32F4 or H7 the one of its line
    /// (STM32F411 0x431; STM32F401 0x423 with up to 256 KB of flash, 0x433 above; STM32H743 0x450), or every one of its
    /// family when its line is not known here; for an STM32F1, any STM32F1's, as PM0075 writes them all the same way (and a
    /// clone answers with one of them, or with none).
    /// </summary>
    public static IReadOnlyList<int> Expected(string chip, StmFamily family)
    {
        var name = chip.ToUpperInvariant();
        string Line(int length) => name.Length >= length ? name[..length] : name;
        var size = name.Length > 10 ? name[10] : ' ';
        int? id = family switch
        {
            StmFamily.Stm32F4 => Line(9) switch
            {
                "STM32F401" => size is 'B' or 'C' ? 0x423 : 0x433,
                "STM32F405" or "STM32F407" or "STM32F415" or "STM32F417" => 0x413,
                "STM32F410" => 0x458,
                "STM32F411" => 0x431,
                "STM32F412" => 0x441,
                "STM32F413" or "STM32F423" => 0x463,
                "STM32F446" => 0x421,
                _ => null,
            },
            StmFamily.Stm32H7 => 0x450,
            _ => null,
        };

        return id is { } one ? [one] : [.. Known.Where(device => device.Family == family).Select(device => device.Id)];
    }
}
