using System.Runtime.CompilerServices;

using ChipSharp.Simulators.Renode.Time;

namespace ChipSharp.Simulators.Renode.Core.USB;

/// <summary>
/// ChipSharp's own code, not a port: the Renode time source the USB models queue actions on, for one machine
/// (renode-infrastructure at commit 137582ff0564c25f0bf3ea24870018c87a66f88c). USBHost's delays and the USB pipes'
/// packet times (IUSBPipeRead's WrapReadCallbackInDelay) take the emulation's master time source
/// (<c>EmulationManager.Instance.CurrentEmulation.MasterTimeSource</c>, here <see cref="Master"/>); USB_UART queues the
/// bytes typed into it on the machine's own (<c>machine.LocalTimeSource</c>, here <see cref="Local"/>). They are one:
/// the monitor's <c>mach create</c> makes a machine without a time source of its own
/// (src/Emulator/Extensions/UserInterface/Commands/MachCommand.cs: <c>new Machine()</c>, whose createLocalTimeSource is
/// false), and Emulation.AddMachine gives it the master as its local one (src/Emulator/Main/Core/Emulation.cs:
/// <c>machine.LocalTimeSource = MasterTimeSource</c>). So both queue on one time source, in one order (their time, then
/// their queueing), and it reaches its sync points at the end of each quantum (<see cref="Quantum"/>, counted from the
/// start of each RunFor) and at the end of each RunFor. Renode keeps one master for the emulation; a chip here has one
/// machine, so each machine has its own, found by <see cref="Of"/>, reading the machine's time
/// (<see cref="IMachine.ElapsedVirtualTime"/>). The chip calls <see cref="SyncPoint"/> at each sync point.
/// </summary>
public sealed class USBTimeSources
{
    private static readonly ConditionalWeakTable<IMachine, USBTimeSources> Sources = [];

    private USBTimeSources(IMachine machine)
    {
        Master = new SyncedStateTimeSource(() => machine.ElapsedVirtualTime);
    }

    /// <summary>
    /// Renode's default quantum (TimeSourceBase's DefaultQuantum, 100 microseconds), the emulation's in ChipSharp's runs
    /// (tests/scenarios/armv7m/README.md: neither the overlays nor the script set it).
    /// </summary>
    public static TimeInterval Quantum { get; } = TimeInterval.FromMicroseconds(100);

    /// <summary>The emulation's master time source, as the USB models of the machine see it.</summary>
    public SyncedStateTimeSource Master { get; }

    /// <summary>The machine's local time source: the master (above).</summary>
    public SyncedStateTimeSource Local => Master;

    /// <summary>The time source of <paramref name="machine"/>, made at the first call.</summary>
    public static USBTimeSources Of(IMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return Sources.GetValue(machine, m => new USBTimeSources(m));
    }

    /// <summary>A sync point of the machine: the master time source's actions whose time has come.</summary>
    public void SyncPoint() => Master.SyncPoint();
}
