using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Simulators.Stm8;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The simulators and the chips' target files (every Padauk chip's, targets/chip/pfs154.json, ...; stm8s103f3.json) say
/// the same: the memories, the ports and their pins, the I/O registers and peripherals' addresses, the interrupts and the
/// vectors, so a change to one that the other does not follow fails here. A Padauk chip's simulator is chipsim's chip of
/// its name (Simulation.Chips), a model of src/ChipSharp.Simulators/Pdk14/Models.
/// </summary>
public sealed class SimulatorTargetTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Chips), MemberType = typeof(PadaukBoards))]
    public void Every_Padauk_chips_simulator_has_its_chip_files_memories_ports_registers_and_interrupts(string chipName,
        string board)
    {
        var target = SdccPrograms.Shipped.Load(chipName);
        Assert.True(Simulation.Chips.ContainsKey(chipName), $"chipsim has no chip '{chipName}' for {board} (Simulation.Chips)");
        Directory.CreateDirectory(_scratch);
        var image = Path.Combine(_scratch, chipName + ".ihx");
        File.WriteAllText(image, ":02000000760088\n:00000001FF\n"); // stopsys at word 0
        var chip = Assert.IsType<Pdk14Chip>(Simulation.Chips[chipName](image));
        var model = chip.Model;

        Assert.Equal(chipName, model.Name.ToLowerInvariant());
        // the target's program memory is what a program may use of the chip's (no more), its RAM the chip's
        Assert.InRange(Size(target, "program"), 2, model.RomWords * 2);
        Assert.Equal(model.RamBytes, Size(target, "ram"));
        var ports = target.Settings["ports"]!.AsObject();
        Assert.Equal(ports.Select(port => port.Key), chip.Ports.Select(port => port.Letter.ToString()));
        foreach (var port in chip.Ports)
        {
            var pins = ports[port.Letter.ToString()]!["pins"]!.AsArray().Select(pin => (int)pin!);
            Assert.Equal(pins, Enumerable.Range(0, 8).Where(bit => (port.Pins & (1 << bit)) != 0));
            Assert.Equal(Number(ports[port.Letter.ToString()]!["data"]!), model.IoRegisters[$"p{char.ToLowerInvariant(port.Letter)}"]);
        }

        var registers = target.Settings["ioRegisters"]!.AsObject();
        foreach (var (name, address) in model.IoRegisters)
        {
            Assert.True(Number(registers[name]!) == address, $"{name}: the simulator has 0x{address:x2}, the chip file {registers[name]}");
        }

        var sources = target.Settings["interruptSources"]!.AsObject();
        foreach (var (name, bit) in model.InterruptBits)
        {
            Assert.Equal((int)sources[name]!, bit);
        }

        Assert.Equal(Pdk14Cpu.InterruptVector, Number(target.Settings["vectorAddresses"]!["interrupt"]!));
        var reserved = target.Settings["programReserved"]!.AsObject().Select(word => Number(JsonValue.Create(word.Key)!)).ToList();
        // the factory's trims, the runtime's (padauk.factoryIhrcTrim) and the simulator's, each a ret k a program calls
        Assert.Equal(PadaukRuntime.FactoryIhrcTrim(target), model.IhrcTrimWord);
        foreach (var word in new[] { model.IhrcTrimWord, model.BandgapTrimWord }.OfType<int>())
        {
            Assert.Contains(word, reserved);
            Assert.True(word < model.RomWords, $"0x{word:x3}");
            Assert.Equal(model.Core.Encode(PdkOp.RetK, model.FactoryTrim), chip.Cpu.Rom[word]); // ret k, in the core's code
        }

        Assert.Equal(model.HasTm3, target.Setting("ioRegisters.tm3c") is not null);
        Assert.Equal(model.Rop, target.Setting("ioRegisters.rop") is { } rop ? (int?)Number(JsonValue.Create(rop)!) : null);
        var pinNames = target.Settings["pinNames"]!.AsArray().Select(name => (string)name!).ToList();
        foreach (var port in chip.Ports)
        {
            foreach (var bit in Enumerable.Range(0, 8).Where(bit => (port.Pins & (1 << bit)) != 0))
            {
                Assert.Equal(pinNames[(port.Letter - 'A') * 8 + bit], port.PinName(bit));
            }
        }

        var clocks = target.Settings["clocks"]!;
        Assert.Equal(SimulatedChip.TicksPerSecond, (long)clocks["ihrcHz"]!);
        Assert.InRange(SimulatedChip.TicksPerSecond / (double)model.TicksPerIlrc, 0.99 * (double)clocks["ilrcHz"]!,
            1.01 * (double)clocks["ilrcHz"]!);
    }

    /// <summary>
    /// Each Padauk chip's simulator runs the core its target's arch says ("pdk": the PDK13's, PDK14's or PDK15's widths),
    /// and puts every register of its model in that core's I/O space.
    /// </summary>
    [Theory]
    [MemberData(nameof(PadaukBoards.Chips), MemberType = typeof(PadaukBoards))]
    public void Every_Padauk_chips_simulator_runs_the_core_its_targets_arch_says(string chipName, string board)
    {
        var target = SdccPrograms.Shipped.Load(chipName);
        Directory.CreateDirectory(_scratch);
        var image = Path.Combine(_scratch, chipName + ".ihx");
        File.WriteAllText(image, ":02000000760088\n:00000001FF\n"); // a word, to load
        var model = Assert.IsType<Pdk14Chip>(Simulation.Chips[chipName](image)).Model;

        Assert.True(int.Parse(target.Setting("pdk.core")!, CultureInfo.InvariantCulture) == model.Core.Number, $"{board}: {model.Core}");
        Assert.Equal(
            (target.Setting("pdk.ioSpace"), target.Setting("pdk.programWords"), target.Setting("pdk.ramBytes")),
            (Text(model.Core.IoSpace), Text(model.Core.ProgramWords), Text(model.Core.RamBytes)));
        Assert.All(model.IoRegisters, register => Assert.True(register.Value < model.Core.IoSpace,
            $"{board}: {register.Key} at 0x{register.Value:x2}, past the {model.Core}'s I/O space"));
        Assert.InRange(model.RomWords, 1, model.Core.ProgramWords);
        Assert.InRange(model.RamBytes, 1, model.Core.RamBytes);

        static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    [Fact]
    public void The_STM8S103_simulator_has_the_chip_files_memories_ports_peripherals_and_interrupts()
    {
        var target = SdccPrograms.Shipped.Load("stm8s103f3");
        var chip = new Stm8s103(IntelHexImage.FromBytes(Stm8s103.FlashStart, new byte[Stm8s103.FlashSize], new bool[Stm8s103.FlashSize], 0));

        Assert.Equal((Number(target.Settings["memory"]!["flash"]!["origin"]!), Size(target, "flash")), (Stm8s103.FlashStart, Stm8s103.FlashSize));
        Assert.Equal(Stm8s103.RamSize, Size(target, "ram"));
        Assert.Equal((Number(target.Settings["memory"]!["eeprom"]!["origin"]!), Size(target, "eeprom")), (Stm8s103.EepromStart, Stm8s103.EepromSize));
        var ports = target.Settings["ports"]!.AsObject();
        foreach (var (letter, port) in ports)
        {
            var simulated = chip.Port(letter[0])!;
            Assert.Equal(port!["pins"]!.AsArray().Select(pin => (int)pin!), Enumerable.Range(0, 8).Where(bit => (simulated.Pins & (1 << bit)) != 0));
            Assert.Equal(Number(port["address"]!), Stm8s103.PortAddress(letter[0]));
        }

        Assert.All(chip.Ports.Where(port => port.Pins != 0), port => Assert.True(ports.ContainsKey(port.Letter.ToString())));
        var irqs = target.Settings["irqs"]!.AsObject();
        foreach (var (name, irq) in Stm8s103.Interrupts)
        {
            Assert.True((int)irqs[name]! == irq, $"{name}: the simulator has {irq}, the chip file {irqs[name]}");
        }

        var peripherals = target.Settings["peripherals"]!.AsObject();
        foreach (var (name, address) in Stm8s103.Peripherals)
        {
            Assert.True(Number(peripherals[name]!) == address, $"{name}: the simulator has 0x{address:x4}, the chip file {peripherals[name]}");
        }

        // the vectors: reset, trap, then interrupt n at 0x8000 + 4 * (2 + n)
        Assert.Equal(Stm8s103.FlashStart + 4 * 2, Stm8s103.FirstVector);
        Assert.Equal(32, (int)target.Settings["vectors"]!);
    }

    private static int Number(JsonNode node) => node.GetValueKind() == System.Text.Json.JsonValueKind.Number
        ? (int)node
        : int.Parse(((string)node!)[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static int Size(TargetDescription target, string memory) =>
        (int)ChipSharp.Targets.SizeParser.Parse((string)target.Settings["memory"]![memory]!["size"]!);
}
