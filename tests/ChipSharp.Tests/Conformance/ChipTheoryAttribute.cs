using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Conformance;

/// <summary>Every chip the conformance suite runs on, by target: those with a simulator, and the slots of those to come.</summary>
internal static class ChipSimulators
{
    /// <summary>
    /// The adapters, one per chip and simulator: the Pico (rp2040js), the Uno and the Nano (avr8js, one chip on two
    /// boards), and the slots of the SDCC chips (the PFS154's and the STM8S103's simulators), the ESP32-C5's, and the
    /// CH32V003's, whose simulator and target came with M5's wave 0, its runtime's hardware contract with wave 1; the
    /// ESP32's and the ESP32-S3's (chipsim's Xtensa core), skipped until their targets and runtimes come; and the same two
    /// boards in Espressif's QEMU, the simulator ChipSharp did not write, for the cases that see only the console
    /// ("esp32-devkitc+qemu", "esp32s3-devkitc+qemu"); the ESP32-C6 SuperMini in chipsim's esp32c6 and in Espressif's
    /// QEMU for RISC-V ("esp32c6-supermini+qemu", its console's output alone: QEMU's C6 USB port takes no input); the
    /// ESP32-C3 SuperMini in chipsim's esp32c3 and in Espressif's QEMU ("esp32c3-supermini+qemu", built with its console on
    /// UART0, both ways: QEMU's C3 USB port is a stub); the Blue Pill (the STM32F103C8), the Black Pill (the STM32F411CE),
    /// the nRF52840 SuperMini and the WeAct MiniSTM32H743 (the STM32H743VI) in Renode, the emulator ChipSharp did not write
    /// either, for the chips it has no simulator of its own for; the RP2350-Zero (the RP2350's Arm cores) in rp2350js,
    /// which runs the chip's own bootrom; and the D1 Mini (the ESP8266) in chipsim's esp8266, for the storage case.
    /// </summary>
    public static IReadOnlyList<ChipSimulator> All { get; } =
    [
        new PicoChipSimulator(), Atmega328pChipSimulator.Uno, Atmega328pChipSimulator.Nano, new Pfs154ChipSimulator(),
        new Stm8ChipSimulator(), new Esp32c5ChipSimulator(), new Ch32v003ChipSimulator(), EspXtensaChipSimulator.Esp32,
        EspXtensaChipSimulator.Esp32s3,
        new QemuChipSimulator(Qemu.QemuMachine.Esp32, EspXtensaChipSimulator.Esp32),
        new QemuChipSimulator(Qemu.QemuMachine.Esp32s3, EspXtensaChipSimulator.Esp32s3),
        RenodeChipSimulator.BluePill,
        new Esp32c6ChipSimulator(),
        new QemuChipSimulator(Qemu.QemuMachine.Esp32c6, new Esp32c6ChipSimulator()),
        RenodeChipSimulator.BlackPill,
        RenodeChipSimulator.Nrf52840SuperMini,
        new Rp2350ChipSimulator(),
        new Esp32c3ChipSimulator(),
        new QemuChipSimulator(Qemu.QemuMachine.Esp32c3, new Esp32c3ChipSimulator()),
        RenodeChipSimulator.WeactH743,
        new Esp8266ChipSimulator(),
    ];

    /// <summary>The adapter called <paramref name="name"/>: its target's name, or more (<see cref="ChipSimulator.CaseName"/>).</summary>
    public static ChipSimulator Get(string name) => All.Single(chip => chip.CaseName == name);
}

/// <summary>
/// A test of the conformance suite: it runs once on every chip whose target has what it needs (<see cref="Needs"/>: the
/// hardware contract's guards, "chip" for every chip), with the adapter's name as its one argument; on a chip whose
/// simulator cannot run here, or is still to come, the case is skipped with the adapter's reason.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Conformance.ChipTheoryDiscoverer", "ChipSharp.Tests")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ChipTheoryAttribute(params string[] needs) : TheoryAttribute
{
    /// <summary>What a target must have: e.g. "uart", "interrupts.pin", "clock"; "chip" (or nothing) for every chip.</summary>
    public IReadOnlyList<string> Needs { get; } = needs;
}

/// <summary>
/// Finds a <see cref="ChipTheoryAttribute"/> test's cases: one per chip that has what it needs, each in a test collection of
/// its own (see <see cref="OwnCollection"/>), skipped when the chip's adapter says it cannot run.
/// </summary>
public sealed class ChipTheoryDiscoverer(IMessageSink diagnosticMessageSink) : TheoryDiscoverer(diagnosticMessageSink)
{
    public override IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute)
    {
        var needs = theoryAttribute is IReflectionAttributeInfo { Attribute: ChipTheoryAttribute theory }
            ? theory.Needs
            : theoryAttribute.GetConstructorArguments().FirstOrDefault() as string[] ?? [];
        foreach (var chip in ChipSimulators.All.Where(chip => needs.All(chip.Has) && chip.Runs(testMethod.Method.Name)))
        {
            object[] row = [chip.CaseName];
            var method = OwnCollection.For(testMethod, OwnCollection.Key(row));
            if (chip.MissingFor(testMethod.Method.Name, needs) is { } reason)
            {
                foreach (var skipped in base.CreateTestCasesForSkippedDataRow(discoveryOptions, method, theoryAttribute, row,
                    reason))
                {
                    yield return skipped;
                }
            }
            else
            {
                foreach (var testCase in base.CreateTestCasesForDataRow(discoveryOptions, method, theoryAttribute, row))
                {
                    yield return testCase;
                }
            }
        }
    }
}
