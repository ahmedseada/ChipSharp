namespace ChipSharp.Simulators.Stm32.Peripherals;

/// <summary>
/// What the STM32F103's flash interface (<see cref="Stm32F103FlashInterface"/>) writes its erase through: the chip's system
/// bus, as ChipSharp's overlay of Renode's STM32F103 writes it (tests/ChipSharp.Tests/Renode/RenodeMachine.cs, BluePill's
/// <c>flashController</c>: <c>bus.WriteDoubleWord(address, 0xFFFFFFFF)</c> for each word of the page, on the machine's
/// SystemBus). An address in the flash reaches the flash's bytes: on the Blue Pill's platform the flash is one memory of
/// 512 MB from address 0 (Renode's platforms/cpus/stm32f103.repl), so the program's flash at its own address is in it.
/// Any other address reaches whatever the bus has there, as in Renode.
/// </summary>
public interface IStm32F103FlashBus
{
    /// <summary>Writes the 32 bits of <paramref name="value"/> at <paramref name="address"/>, little-endian, as the system bus does.</summary>
    void WriteDoubleWord(ulong address, uint value);
}
