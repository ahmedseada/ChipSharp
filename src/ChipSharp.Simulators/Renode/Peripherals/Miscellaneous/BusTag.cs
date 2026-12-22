using ChipSharp.Simulators.Renode.Peripherals.Bus;

namespace ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;

/// <summary>
/// A tag of Renode's system bus (a platform's <c>sysbus Tag &lt;start, end&gt; "name" value</c>): an address range no
/// model answers, whose reads give the tag's value and whose writes are dropped. ChipSharp's own code, not a port: it
/// does what renode-infrastructure's SystemBus does at commit 137582ff0564c25f0bf3ea24870018c87a66f88c (Renode 1.17.1's)
/// for an access that finds a tag and no peripheral (SystemBusGenerated.cs, ReadByte to ReadDoubleWord, then
/// SystemBus.ReportNonExistingRead and ReportNonExistingWrite, with the bus's default UnhandledAccessBehaviour, Report):
/// a read of any width, at any address in the range, is the tag's value cut to that width (a byte read of RCC_CR's
/// second byte gives the value's low byte, 0x83, not 0x00), and a write changes nothing (Renode logs both). An address
/// with no tag and no peripheral reads 0 and drops writes: that is the bus's to answer, not a tag's.
/// <para>
/// The STM32F103 Blue Pill's RCC is two tags (<see cref="Stm32F103Rcc"/>): Renode has no RCC model for the STM32F1, and
/// ChipSharp's overlay replaces the platform's init (stm32f103.repl's, which would fetch an SVD file and tag RCC_CR)
/// with RCC_CR and RCC_CFGR as the start-up waits for them; the rest of the RCC's 1 KB is unmapped.
/// </para>
/// </summary>
public sealed class BusTag : IBytePeripheral, IWordPeripheral, IDoubleWordPeripheral, IKnownSize
{
    /// <summary>A tag named <paramref name="name"/>, <paramref name="size"/> bytes long, that reads <paramref name="defaultValue"/>.</summary>
    public BusTag(string name, long size, ulong defaultValue)
    {
        if (size <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "A tag covers at least one byte.");
        }

        Name = name;
        Size = size;
        DefaultValue = defaultValue;
    }

    /// <summary>
    /// The STM32F103's RCC as the Blue Pill's Renode machine has it (tests/ChipSharp.Tests/Renode/RenodeMachine.cs,
    /// BluePill's overlay: <c>Tag &lt;0x40021000, 0x40021003&gt; "RCC_CR" 0x0A020083</c> and <c>Tag &lt;0x40021004,
    /// 0x40021007&gt; "RCC_CFGR" 0x0000000A</c>): RCC_CR with HSION, HSIRDY, HSITRIM 16, HSERDY, PLLRDY and bit 27 (the
    /// connectivity line's PLL2RDY) set, HSEON and PLLON clear; RCC_CFGR with SW and SWS both PLL. The start-up's writes
    /// (HSEON, PLLON, SW) change nothing, and its waits end at once. Each with the address of its first byte.
    /// </summary>
    // Kept from Renode: the STM32F103's RCC is not modelled, only these two tags (ChipSharp's overlay); the rest of the
    // RCC reads 0, so the start-up's clock settings change nothing.
    public static IReadOnlyList<(ulong Address, BusTag Tag)> Stm32F103Rcc { get; } =
    [
        (0x40021000, new BusTag("RCC_CR", 4, 0x0A020083)),
        (0x40021004, new BusTag("RCC_CFGR", 4, 0x0000000A)),
    ];

    /// <summary>The tag's name, as the platform gives it.</summary>
    public string Name { get; }

    /// <summary>How many bytes it covers.</summary>
    public long Size { get; }

    /// <summary>What every read gives, cut to the read's width.</summary>
    public ulong DefaultValue { get; }

    /// <inheritdoc/>
    public byte ReadByte(long offset) => (byte)DefaultValue;

    /// <inheritdoc/>
    public ushort ReadWord(long offset) => (ushort)DefaultValue;

    /// <inheritdoc/>
    public uint ReadDoubleWord(long offset) => (uint)DefaultValue;

    /// <summary>Dropped.</summary>
    public void WriteByte(long offset, byte value)
    {
    }

    /// <summary>Dropped.</summary>
    public void WriteWord(long offset, ushort value)
    {
    }

    /// <summary>Dropped.</summary>
    public void WriteDoubleWord(long offset, uint value)
    {
    }

    /// <summary>Nothing to reset: a tag keeps no state.</summary>
    public void Reset()
    {
    }
}
