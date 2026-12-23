using ChipSharp.Simulators.Renode.Peripherals.CPU;
using ChipSharp.Simulators.Renode.Exceptions;

namespace ChipSharp.Simulators.Renode.Peripherals.Bus;

/// <summary>
/// ChipSharp's own (not a port): what Renode's system bus tells a model, the little the ported models ask of it. The chip
/// maps addresses to the models itself; this says which CPUs there are, whether an access comes from one of them now
/// (<see cref="CurrentCPU"/>: Renode tells a CPU's access from the monitor's this way, and the NVIC answers some registers
/// differently), and which peripherals are switched off (Renode's EnablePeripheral and DisablePeripheral, which the
/// STM32F4's RCC uses for its RTC).
/// </summary>
public sealed class SystemBus : IBusController
{
    private readonly List<ICPU> _cpus = [];
    private readonly HashSet<IPeripheral> _disabled = [];

    /// <summary>
    /// The CPU whose access runs now, or null when the access is not a CPU's (a test's, as Renode's monitor's): the chip
    /// sets it to its core while the core runs.
    /// </summary>
    public ICPU? CurrentCPU { get; set; }

    /// <summary>Adds a CPU, as Renode's platform registers one on its bus.</summary>
    public void RegisterCPU(ICPU cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpus.Add(cpu);
    }

    public IEnumerable<ICPU> GetCPUs() => _cpus;

    public ICPU GetCurrentCPU() =>
        CurrentCPU ?? throw new RecoverableException("Couldn't find a CPU running this access (Renode: the access is the monitor's).");

    public bool TryGetCurrentCPU(out ICPU cpu)
    {
        cpu = CurrentCPU!;
        return CurrentCPU is not null;
    }

    public void EnablePeripheral(IPeripheral peripheral) => _disabled.Remove(peripheral);

    public void DisablePeripheral(IPeripheral peripheral) => _disabled.Add(peripheral);

    public bool IsPeripheralEnabled(IPeripheral peripheral) => !_disabled.Contains(peripheral);
}
