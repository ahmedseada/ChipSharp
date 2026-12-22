using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk chips of the cores that came after the PDK14, until their target files ship: the PMS150C (PDK13, wave 2's
/// C2) and the PFS173 (PDK15, C3), with a board of each at 2 MHz and at 8 MHz, as the padauk-cores handoff's data gives
/// them (sections 4.1, 4.2 and 8.1; C1a's scratch files of wave 1). The tests of the runtime's cores hold these to the
/// same rules as the shipped boards, in a targets folder of their own: the shipped targets, and each of these that the
/// repository does not ship yet. Once C2 or C3 adds a chip's real files, that chip's are the shipped ones, and the same
/// tests take them without an edit (so they check C2's and C3's data, not these).
/// </summary>
internal static class PadaukScratchChips
{
    /// <summary>The scratch target files: (folder in targets, name, JSON).</summary>
    private static readonly (string Folder, string Name, string Json)[] Files =
    [
        ("chip", "pms150c", """
            {
              "name": "pms150c", "inherits": "pdk13", "runtime": "padauk",
              "padauk": { "padier": "0xf9", "pwmOutputs": { "3": "tm2.2", "4": "tm2.3" } },
              "memory": {
                "program": { "origin": "0x0", "size": "2016", "wordSize": 2, "otp": true },
                "ram": { "origin": "0x0", "size": "64" }
              },
              "programReserved": { "0x3f6": "factory bandgap trim", "0x3ff": "fuse" },
              "vectors": 2,
              "vectorAddresses": { "reset": "0x000", "interrupt": "0x010" },
              "interruptSources": { "pa0": 0, "t16": 2, "comparator": 4, "tm2": 6 },
              "ioRegisters": {
                "flag": "0x00", "sp": "0x02", "clkmd": "0x03", "inten": "0x04", "intrq": "0x05", "t16m": "0x06",
                "tm2b": "0x09", "eoscr": "0x0a", "ihrcr": "0x0b", "integs": "0x0c", "padier": "0x0d",
                "pa": "0x10", "pac": "0x11", "paph": "0x12", "tm2s": "0x17", "bgtr": "0x19", "gpcc": "0x1a", "misc": "0x1b",
                "tm2c": "0x1c", "tm2ct": "0x1d", "gpcs": "0x1e", "ilrcr": "0x1f"
              },
              "ports": {
                "A": { "data": "0x10", "control": "0x11", "pullHigh": "0x12", "digitalInput": "0x0d", "pins": [0, 3, 4, 5, 6, 7] }
              },
              "pinNames": ["PA0", "", "", "PA3", "PA4", "PA5", "PA6", "PA7"],
              "clocks": { "ihrcHz": 16000000, "ilrcHz": 59000, "ihrcDividers": [2, 4, 8, 16, 32, 64] },
              "interrupts": { "pin": { "irq": 0 }, "timer": { "irq": 6 } },
              "capabilities": {
                "heap": false, "pullDown": false, "console": true, "consoleInput": false, "uart": 0, "adc": 0, "pwm": 1,
                "timers": 2, "comparator": true, "clock": false, "wifi": false, "pulseIn": false, "ble": false
              },
              "consoleTx": { "pin": 7 },
              "pinFunctions": { "pwm": [3, 4], "pinEvent": [0] },
              "link": { "stack": "36" }
            }
            """),
        ("chip", "pfs173", """
            {
              "name": "pfs173", "inherits": "pdk15", "runtime": "padauk",
              "padauk": {
                "factoryIhrcTrim": "0xbed", "rop": "0x00",
                "pwmOutputs": { "3": "tm2.2", "10": "tm2.1", "12": "tm2.3", "13": "tm3.1", "14": "tm3.2", "15": "tm3.3" }
              },
              "memory": {
                "program": { "origin": "0x0", "size": "6016", "wordSize": 2 },
                "ram": { "origin": "0x0", "size": "256" }
              },
              "programReserved": { "0xbed": "factory IHRC trim", "0xbee": "factory bandgap trim", "0xbff": "fuse" },
              "vectors": 2,
              "vectorAddresses": { "reset": "0x000", "interrupt": "0x010" },
              "interruptSources": { "pa0": 0, "pb0": 1, "t16": 2, "adc": 3, "comparator": 4, "pwmg": 5, "tm2": 6, "tm3": 7 },
              "ioRegisters": {
                "flag": "0x00", "sp": "0x02", "clkmd": "0x03", "inten": "0x04", "intrq": "0x05", "t16m": "0x06",
                "eoscr": "0x0a", "ihrcr": "0x0b", "integs": "0x0c", "padier": "0x0d", "pbdier": "0x0e", "pcdier": "0x0f",
                "pa": "0x10", "pac": "0x11", "paph": "0x12", "pb": "0x13", "pbc": "0x14", "pbph": "0x15",
                "misc": "0x26", "misc2": "0x27", "misclvr": "0x28", "gpcc": "0x2b", "gpcs": "0x2c",
                "tm2c": "0x30", "tm2ct": "0x31", "tm2s": "0x32", "tm2b": "0x33", "tm3c": "0x34", "tm3ct": "0x35", "tm3s": "0x36",
                "tm3b": "0x37", "ilrcr": "0x60", "bgtr": "0x63", "rop": "0x67"
              },
              "ports": {
                "A": { "data": "0x10", "control": "0x11", "pullHigh": "0x12", "digitalInput": "0x0d", "pins": [0, 3, 4, 5, 6, 7] },
                "B": { "data": "0x13", "control": "0x14", "pullHigh": "0x15", "digitalInput": "0x0e", "pins": [0, 1, 2, 3, 4, 5, 6, 7] }
              },
              "pinNames": ["PA0", "", "", "PA3", "PA4", "PA5", "PA6", "PA7", "PB0", "PB1", "PB2", "PB3", "PB4", "PB5", "PB6", "PB7"],
              "clocks": { "ihrcHz": 16000000, "ilrcHz": 93000, "ihrcDividers": [2, 4, 8, 16, 32, 64] },
              "interrupts": { "pin": { "irq": 0 }, "timer": { "irq": 6 } },
              "capabilities": {
                "heap": false, "pullDown": false, "console": true, "consoleInput": false, "uart": 0, "adc": 0, "pwm": 2,
                "timers": 3, "comparator": true, "clock": true, "wifi": false, "pulseIn": false, "ble": false
              },
              "consoleTx": { "pin": 7 },
              "pinFunctions": { "pwm": [3, 10, 12, 13, 14, 15], "pinEvent": [0, 8] }
            }
            """),
        ("board", "pms150c-bare", """
            {
              "name": "pms150c-bare", "inherits": "pms150c", "clockHz": 2000000, "clock": { "source": "ihrc", "divider": 8 },
              "pins": { "LED": 4 }, "consoleTx": { "baud": 57600 }, "flasher": "easypdkprog",
              "tools": { "flash": ["easypdkprog"] }, "easypdkprog": { "ic": "PMS150C" }
            }
            """),
        ("board", "pms150c-bare-8mhz", """
            {
              "name": "pms150c-bare-8mhz", "inherits": "pms150c-bare", "clockHz": 8000000,
              "clock": { "source": "ihrc", "divider": 2 }, "consoleTx": { "baud": 115200 }
            }
            """),
        ("board", "pfs173-bare", """
            {
              "name": "pfs173-bare", "inherits": "pfs173", "clockHz": 2000000, "clock": { "source": "ihrc", "divider": 8 },
              "pins": { "LED": 4 }, "consoleTx": { "baud": 57600 }, "flasher": "easypdkprog",
              "tools": { "flash": ["easypdkprog"] }, "easypdkprog": { "ic": "PFS173" }
            }
            """),
        ("board", "pfs173-bare-8mhz", """
            {
              "name": "pfs173-bare-8mhz", "inherits": "pfs173-bare", "clockHz": 8000000,
              "clock": { "source": "ihrc", "divider": 2 }, "consoleTx": { "baud": 115200 }
            }
            """),
    ];

    private static readonly string Shipped = Path.Combine(AppContext.BaseDirectory, "targets");

    private static readonly Lazy<TargetLoader> Loader = new(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "padauk-scratch-chips-" + Guid.NewGuid().ToString("N"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Scratch.Delete(folder);
        foreach (var file in Directory.GetFiles(Shipped, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(Shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        WriteUnshipped(folder);
        return new TargetLoader(folder);
    });

    /// <summary>Writes the scratch chips and boards the repository does not ship yet into the targets folder <paramref name="folder"/>.</summary>
    public static void WriteUnshipped(string folder)
    {
        foreach (var (kind, name, json) in Files.Where(file => !IsShipped(file.Folder, file.Name)))
        {
            Directory.CreateDirectory(Path.Combine(folder, kind));
            File.WriteAllText(Path.Combine(folder, kind, name + ".json"), json);
        }
    }

    /// <summary>The shipped targets, and the scratch chips and boards the repository does not ship yet.</summary>
    public static TargetLoader Targets => Loader.Value;

    /// <summary>The scratch boards, shipped or not: pms150c-bare, pms150c-bare-8mhz, pfs173-bare, pfs173-bare-8mhz.</summary>
    public static IReadOnlyList<string> BoardNames { get; } = [.. Files.Where(file => file.Folder == "board").Select(file => file.Name)];

    /// <summary>
    /// Every Padauk board the shipped targets have (<see cref="PadaukBoards"/>) and the scratch ones that are not shipped
    /// yet, sorted: every core's boards, the PDK13's and the PDK15's included.
    /// </summary>
    public static IReadOnlyList<string> AllBoards { get; } =
        [.. PadaukBoards.Names.Union(BoardNames, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary><see cref="AllBoards"/>, one case each.</summary>
    public static TheoryData<string> Boards
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var board in AllBoards)
            {
                data.Add(board);
            }

            return data;
        }
    }

    /// <summary>Whether targets/&lt;folder&gt;/&lt;name&gt;.json ships (C2's or C3's real file).</summary>
    public static bool IsShipped(string folder, string name) => File.Exists(Path.Combine(Shipped, folder, name + ".json"));
}
