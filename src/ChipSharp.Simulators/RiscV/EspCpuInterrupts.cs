using System.Numerics;

namespace ChipSharp.Simulators.RiscV;

/// <summary>
/// The controller of an Espressif RISC-V core's 32 interrupt lines, outside the core: the ESP32-C6's PLIC_MX at
/// 0x2000_1000 (and the H2's), whose registers the ESP32-C3's INTC has at 0x104 further into its interrupt matrix
/// (0x600C_2104: ESP-IDF's soc/esp32c3 interrupt_core0_reg.h, CPU_INT_ENABLE 0x104 to CPU_INT_THRESH 0x194), so that a
/// chip maps this window where it has it. The registers (ESP-IDF's soc/esp32c6 plic_reg.h), from the window's start:
/// ENABLE +0x0 (a bit per line), TYPE +0x4 (1 edge, 0 level), CLEAR +0x8 (a 1 clears that edge-triggered line's
/// pending edge), EIP_STATUS +0xC (the lines asking, read only), the priority of line n at +0x10 + 4 * n (4 bits) and
/// THRESH +0x90 (8 bits). A line asks while its input from the interrupt matrix is high (level), or from its rising edge
/// until it is cleared (edge). The core may take a line that asks, is enabled here and in its own mask (mie: the core's,
/// <see cref="RiscVCpu.Mie"/>) and whose priority is 1 or more and at least the threshold (esp_private/interrupt_plic.h:
/// "all interrupt priority levels strictly less than the threshold level are masked"; 0 never interrupts), while
/// mstatus.MIE is on: the highest priority, the lowest line of those. Nothing changes the threshold when a line is
/// taken (ESP-IDF's trap handler raises it itself): the core's mstatus.MIE keeps handlers from nesting. Other registers of
/// the window keep what is written.
/// </summary>
public sealed class EspCpuInterrupts
{
    /// <summary>The CPU's interrupt lines.</summary>
    public const int Lines = 32;

    /// <summary>The registers' offsets in the window.</summary>
    public const uint EnableOffset = 0x0, TypeOffset = 0x4, ClearOffset = 0x8, StatusOffset = 0xC, Priority0Offset = 0x10,
        ThresholdOffset = 0x90;

    private readonly uint[] _priority = new uint[Lines];
    private readonly Dictionary<uint, uint> _other = [];
    private uint _enable, _type, _levels, _edges, _threshold;

    /// <summary>Called when what may interrupt has changed (a register written, a line's input changed).</summary>
    public Action? Changed { get; set; }

    /// <summary>The lines asking: a level-triggered line's input, an edge-triggered line's edge not yet cleared.</summary>
    public uint Pending => (_levels & ~_type) | (_edges & _type);

    /// <summary>ENABLE: the lines that may interrupt.</summary>
    public uint Enabled => _enable;

    /// <summary>THRESH.</summary>
    public uint Threshold => _threshold;

    /// <summary>A line's priority.</summary>
    public uint Priority(int line) => _priority[line];

    /// <summary>The input of <paramref name="line"/> from the interrupt matrix (the OR of the sources routed to it).</summary>
    public void SetLine(int line, bool on)
    {
        var bit = 1u << line;
        var was = (_levels & bit) != 0;
        if (on == was)
        {
            return;
        }

        _levels = on ? _levels | bit : _levels & ~bit;
        if (on)
        {
            _edges |= bit; // kept for an edge-triggered line until CLEAR
        }

        Changed?.Invoke();
    }

    /// <summary>Whether <paramref name="line"/> could interrupt when it asks: enabled here and in <paramref name="mie"/>, its priority high enough.</summary>
    public bool CouldWake(int line, uint mie) =>
        line is >= 0 and < Lines && ((_enable & mie) >> line & 1) != 0 && _priority[line] >= Math.Max(1u, _threshold);

    /// <summary>The line to take now, given the core's mask <paramref name="mie"/>: the highest priority, the lowest line of those; null for none.</summary>
    public int? Best(uint mie)
    {
        var asking = Pending & _enable & mie;
        int? best = null;
        while (asking != 0)
        {
            var line = BitOperations.TrailingZeroCount(asking);
            asking &= asking - 1;
            var priority = _priority[line];
            if (priority >= Math.Max(1u, _threshold) && (best is not { } b || priority > _priority[b]))
            {
                best = line;
            }
        }

        return best;
    }

    public uint Read(uint offset) => offset switch
    {
        EnableOffset => _enable,
        TypeOffset => _type,
        ClearOffset => 0,
        StatusOffset => Pending,
        >= Priority0Offset and < Priority0Offset + 4 * Lines when offset % 4 == 0 => _priority[(offset - Priority0Offset) / 4],
        ThresholdOffset => _threshold,
        _ => _other.GetValueOrDefault(offset),
    };

    public void Write(uint offset, uint value)
    {
        switch (offset)
        {
            case EnableOffset:
                _enable = value;
                break;
            case TypeOffset:
                _type = value;
                break;
            case ClearOffset:
                _edges &= ~value;
                break;
            case >= Priority0Offset and < Priority0Offset + 4 * Lines when offset % 4 == 0:
                _priority[(offset - Priority0Offset) / 4] = value & 0xF;
                break;
            case ThresholdOffset:
                _threshold = value & 0xFF;
                break;
            case StatusOffset:
                return; // read only
            default:
                _other[offset] = value;
                return;
        }

        Changed?.Invoke();
    }
}
