// Ported to C# from tools/rp2040-sim/pio.mjs (ChipSharp's own): the RP2040's PIO in simulated time, for run.mjs.
// rp2040js 1.4.1 models PIO's instructions, FIFOs, side-set and pins (Rp2040/Pio.cs, its pio.ts), but runs its state
// machines from setTimeout, outside the simulated time (which run.mjs's loop never yields to), one instruction a step
// whatever the instruction's delay, and leaves the clock dividers out ("clkDivRestart not implemented"). So the harness
// runs them itself, on rp2040js's own StateMachine, cycle by cycle of clk_sys as the chip does (RP2040 datasheet 3.5.5:
// a state machine runs on the cycles its divider lets through, here a whole divider's; 3.4: an instruction takes one
// cycle and then its delay's, after a stall when it stalls):
//
//   - each enabled state machine counts clk_sys's cycles through its divider (CLKDIV's INT and FRAC, in 256ths, as a
//     phase: a fractional divider lets a cycle through as the phase passes the divider, as the chip's does on average)
//   - a cycle it gets runs the instruction at its PC, or the delay of the one before, or tries a stalled one again
//     (rp2040js's checkWait); a stalled instruction's delay comes after it completes, from the cycle it completes in,
//     whether the state machine's try or the program's FIFO write (which rp2040js completes at once) ended the stall
//   - the pins change when an instruction drives them (OUT, SET, MOV, side-set), and the GPIOs see it in that cycle
//
// A state machine that waits for its TX FIFO with nothing in it (an OUT with autopull, or a PULL, stalled) does nothing
// until the program writes it, and one whose WAIT waits for a pin's level the pin does not have does nothing until the
// pin changes (rp2040js's setInputValue then completes the WAIT itself, in that moment: a pulse counter's state machine,
// waiting for its pin's next edge); so run.mjs runs the PIOs cycle by cycle only while one has something to do (Busy),
// and ticks the clock in one step otherwise, so that a program with no PIO, or a PIO at rest, runs as fast as before.

using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// rp2040-sim's pio.mjs (createPio): runs the chip's PIO state machines cycle by cycle of clk_sys through their clock
/// dividers, and says when one has something to do (<see cref="Busy"/>), so that the core may sleep through the rest.
/// Creating it takes the PIOs' own runner out (their run does nothing) and wraps each state machine's restart.
/// </summary>
public sealed class Rp2040Pio
{
    private const WaitType WAIT_PIN = WaitType.Pin; // rp2040js's WaitType.Pin: a WAIT on a pin or a GPIO stalled
    private const WaitType WAIT_TX_FIFO = WaitType.TxFIFO; // WaitType.txFIFO: a PULL stalled
    private const WaitType WAIT_OUT = WaitType.Out; // WaitType.Out: an OUT with autopull stalled

    private readonly RP2040 _mcu;
    private readonly List<MachineState> _machines = [];

    public Rp2040Pio(RP2040 mcu)
    {
        ArgumentNullException.ThrowIfNull(mcu);
        _mcu = mcu;
        foreach (var pio in mcu.Pio)
        {
            // never rp2040js's own runner, which would run the state machines out of simulated time (and keep node running)
            pio.ReplacedRun = () => { };
            foreach (var machine in pio.Machines)
            {
                var state = new MachineState(machine, pio);
                var restart = machine.ReplacedRestart ?? machine.Restart; // machine.restart.bind(machine)
                machine.ReplacedRestart = () =>
                {
                    restart();
                    state.Phase = 0;
                    state.Delay = 0;
                    state.Stalled = null;
                };
                _machines.Add(state);
            }
        }
    }

    // The delay of an instruction, in cycles after its own: the delay/side-set field's bits below the side-set's
    // (datasheet 3.4.1; PINCTRL's SIDESET_COUNT, which counts EXECCTRL's SIDE_EN bit too), as rp2040js reads it.
    private static int DelayOf(StateMachine machine, uint opcode) =>
        (int)((opcode >> 8) & 0x1f) & unchecked((1 << (5 - machine.SidesetCount)) - 1);

    // One cycle of clk_sys for one state machine.
    private static void Step(MachineState state)
    {
        var machine = state.Machine;
        var pio = state.Pio;
        var divider = (machine.ClockDivInt == 0 ? 65536 : machine.ClockDivInt) * 256 + machine.ClockDivFrac;
        state.Phase += 256;
        if (state.Phase < divider)
        {
            return;
        }

        state.Phase -= divider;
        if (state.Delay > 0)
        {
            state.Delay--;
            return;
        }

        if (machine.Waiting)
        {
            machine.CheckWait();
            if (machine.Waiting)
            {
                return;
            }
        }

        if (state.Stalled is { } stalled)
        {
            // the stalled instruction completed: this cycle, then its delay
            state.Delay = stalled;
            state.Stalled = null;
            return;
        }

        var opcode = pio.Instructions[machine.Pc];
        machine.UpdatePC = true;
        machine.ExecuteInstruction(opcode);
        if (machine.Waiting)
        {
            state.Stalled = DelayOf(machine, opcode);
            return;
        }

        if (machine.UpdatePC)
        {
            machine.NextPC();
        }

        state.Delay = DelayOf(machine, opcode);
    }

    /// <summary>
    /// True while a state machine runs and has something to do: not one stalled on an empty TX FIFO with no delay left.
    /// </summary>
    public bool Busy()
    {
        // no state machine enabled (rp2040js's PIO is stopped until CTRL enables one): every program without PIO
        if (_mcu.Pio[0].Stopped && _mcu.Pio[1].Stopped)
        {
            return false;
        }

        foreach (var state in _machines)
        {
            var machine = state.Machine;
            var resting = machine.Waiting && state.Delay == 0 && state.Stalled is not null
                && (((machine.WaitType == WAIT_OUT || machine.WaitType == WAIT_TX_FIFO) && machine.TxFIFO.Empty)
                    // mcu.gpio[machine.waitIndex]?.inputValue !== machine.waitPolarity: past the pins, undefined
                    || (machine.WaitType == WAIT_PIN && (machine.WaitIndex >= _mcu.Gpio.Length
                        || _mcu.Gpio[machine.WaitIndex].InputValue != machine.WaitPolarity)));
            if (machine.Enabled && !resting)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One cycle of clk_sys: every enabled state machine's, then the pins they changed.</summary>
    public void Cycle()
    {
        foreach (var state in _machines)
        {
            if (state.Machine.Enabled)
            {
                Step(state);
            }
        }

        foreach (var pio in _mcu.Pio)
        {
            pio.CheckChangedPins();
        }
    }

    // pio.mjs's state of a state machine: its divider's phase, the delay left, and a stalled instruction's delay (null
    // when none is stalled)
    private sealed class MachineState(StateMachine machine, RPPIO pio)
    {
        public StateMachine Machine { get; } = machine;

        public RPPIO Pio { get; } = pio;

        public int Phase { get; set; }

        public int Delay { get; set; }

        public int? Stalled { get; set; }
    }
}
