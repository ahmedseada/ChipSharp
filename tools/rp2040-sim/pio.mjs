// The RP2040's PIO in simulated time, for run.mjs. rp2040js 1.4.1 models PIO's instructions, FIFOs, side-set and pins
// (peripherals/pio.js), but runs its state machines from setTimeout, outside the simulated time (which run.mjs's loop
// never yields to), one instruction a step whatever the instruction's delay, and leaves the clock dividers out
// ("clkDivRestart not implemented"). So the harness runs them itself, on rp2040js's own StateMachine, cycle by cycle of
// clk_sys as the chip does (RP2040 datasheet 3.5.5: a state machine runs on the cycles its divider lets through, here
// a whole divider's; 3.4: an instruction takes one cycle and then its delay's, after a stall when it stalls):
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
// waiting for its pin's next edge); so run.mjs runs the PIOs cycle by cycle only while one has something to do (busy()),
// and ticks the clock in one step otherwise, so that a program with no PIO, or a PIO at rest, runs as fast as before.

const WAIT_PIN = 1; // rp2040js's WaitType.Pin: a WAIT on a pin or a GPIO stalled
const WAIT_TX_FIFO = 3; // WaitType.txFIFO: a PULL stalled
const WAIT_OUT = 5; // WaitType.Out: an OUT with autopull stalled

export function createPio(mcu) {
  const machines = [];
  for (const pio of mcu.pio) {
    // never rp2040js's own runner, which would run the state machines out of simulated time (and keep node running)
    pio.run = () => {};
    for (const machine of pio.machines) {
      const state = { machine, pio, phase: 0, delay: 0, stalled: null };
      const restart = machine.restart.bind(machine);
      machine.restart = () => {
        restart();
        state.phase = 0;
        state.delay = 0;
        state.stalled = null;
      };
      machines.push(state);
    }
  }

  // The delay of an instruction, in cycles after its own: the delay/side-set field's bits below the side-set's
  // (datasheet 3.4.1; PINCTRL's SIDESET_COUNT, which counts EXECCTRL's SIDE_EN bit too), as rp2040js reads it.
  const delayOf = (machine, opcode) => ((opcode >> 8) & 0x1f) & ((1 << (5 - machine.sidesetCount)) - 1);

  // One cycle of clk_sys for one state machine.
  function step(state) {
    const { machine, pio } = state;
    const divider = (machine.clockDivInt === 0 ? 65536 : machine.clockDivInt) * 256 + machine.clockDivFrac;
    state.phase += 256;
    if (state.phase < divider) {
      return;
    }

    state.phase -= divider;
    if (state.delay > 0) {
      state.delay--;
      return;
    }

    if (machine.waiting) {
      machine.checkWait();
      if (machine.waiting) {
        return;
      }
    }

    if (state.stalled !== null) {
      // the stalled instruction completed: this cycle, then its delay
      state.delay = state.stalled;
      state.stalled = null;
      return;
    }

    const opcode = pio.instructions[machine.pc];
    machine.updatePC = true;
    machine.executeInstruction(opcode);
    if (machine.waiting) {
      state.stalled = delayOf(machine, opcode);
      return;
    }

    if (machine.updatePC) {
      machine.nextPC();
    }

    state.delay = delayOf(machine, opcode);
  }

  return {
    // True while a state machine runs and has something to do: not one stalled on an empty TX FIFO with no delay left.
    busy() {
      // no state machine enabled (rp2040js's PIO is stopped until CTRL enables one): every program without PIO
      if (mcu.pio[0].stopped && mcu.pio[1].stopped) {
        return false;
      }

      for (const state of machines) {
        const { machine } = state;
        const resting = machine.waiting && state.delay === 0 && state.stalled !== null
          && (((machine.waitType === WAIT_OUT || machine.waitType === WAIT_TX_FIFO) && machine.txFIFO.empty)
            || (machine.waitType === WAIT_PIN && mcu.gpio[machine.waitIndex]?.inputValue !== machine.waitPolarity));
        if (machine.enabled && !resting) {
          return true;
        }
      }

      return false;
    },

    // One cycle of clk_sys: every enabled state machine's, then the pins they changed.
    cycle() {
      for (const state of machines) {
        if (state.machine.enabled) {
          step(state);
        }
      }

      for (const pio of mcu.pio) {
        pio.checkChangedPins();
      }
    },
  };
}
