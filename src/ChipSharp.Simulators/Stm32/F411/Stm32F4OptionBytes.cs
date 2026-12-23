using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Peripherals.MTD;

namespace ChipSharp.Simulators.Stm32.F411;

/// <summary>
/// The option bytes of the STM32F4's flash interface on the system bus: the second region of its entry in Renode's
/// stm32f4.repl (<c>sysbus new Bus.BusMultiRegistration { address: 0x1FFFC000; size: 0x100; region: "optionBytes" }</c>),
/// which Renode serves through the controller's two region methods (ReadDoubleWordFromOptionBytes and
/// WriteDoubleWordToOptionBytes), a byte or a word through a double word as the controller's AllowedTranslations allow.
/// ChipSharp's own code, as tools/chipsim-diff/renode's differential checked it (pwr_flash_f4).
/// </summary>
[AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
internal sealed class Stm32F4OptionBytes(STM32F4_FlashController controller) : IDoubleWordPeripheral
{
    public uint ReadDoubleWord(long offset) => controller.ReadDoubleWordFromOptionBytes(offset);

    public void WriteDoubleWord(long offset, uint value) => controller.WriteDoubleWordToOptionBytes(offset, value);

    /// <summary>Nothing of its own: the registers are the controller's, reset with it.</summary>
    public void Reset()
    {
    }
}
