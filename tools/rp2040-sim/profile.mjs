// --profile, --profile-from and --profile-waits, for run.mjs here and tools/avr-sim/run.mjs: where the CPU's cycles went,
// for the tests' measurement harness (tests/ChipSharp.Tests/Measurements). From the first time the program reaches the
// address --profile-from gives (from the start without one), every instruction's cycles are added up by its address (in
// bytes), and the stack pointer's lowest value is kept; the cycles before that address are the start-up's.
//
// --profile-waits names a JSON file of the runtime's functions that wait, [[start, end, kind], ...] (addresses in bytes,
// end one past the last; kind 1 for a wait for a peripheral, such as the console's room, 2 for a delay): from the first
// instruction of one to its return, with everything it calls, the cycles are counted as that kind of wait, not by
// address. Its return is the first instruction outside it with the stack pointer back where it was at its entry (or
// above: a return that pops the return address); a call from it leaves the stack pointer below.
//
// When the run stops, the file --profile names gets it all as JSON:
//
//     { "started": true, "startupCycles": 1234, "windowCycles": 56789, "ioCycles": 300, "delayCycles": 0,
//       "minStackPointer": 536993536, "startNanos": 1000, "endNanos": 2000000, "sleptNanos": 0,
//       "cycles": [[268436000, 120], ...] }
//
// windowCycles has every cycle of the window, the waits' too; cycles has the others, by address. startNanos is the
// simulated time the window started at, endNanos the time the run stopped at, sleptNanos the time the core slept (WFI,
// WFE) since the start of the window, when no instruction ran.

import { readFileSync, writeFileSync } from 'node:fs';

export const PROFILE_OPTIONS = new Set(['--profile', '--profile-from', '--profile-waits']);

// Parses --profile <file>, --profile-from <address> or --profile-waits <file> into options.profile, options.profileFrom,
// options.profileWaits; an error's text, or null.
export function parseProfileOption(arg, value, options) {
  if (value === undefined) {
    return `${arg} needs a value.`;
  }

  if (arg === '--profile') {
    options.profile = value;
    return null;
  }

  if (arg === '--profile-waits') {
    try {
      options.profileWaits = JSON.parse(readFileSync(value, 'utf8'));
    } catch (e) {
      return `--profile-waits: cannot read '${value}': ${e.message}`;
    }

    return null;
  }

  const address = Number(value);
  if (!Number.isInteger(address) || address < 0) {
    return `--profile-from takes an address, e.g. 0x10000234, not '${value}'.`;
  }

  options.profileFrom = address;
  return null;
}

// A profile that adds up cycles by address from the first time the address `from` runs (null: from the start), the
// cycles of the `waits` ([[start, end, kind], ...]) apart.
export function createProfile(from, waits = []) {
  const cycles = new Map();
  const entries = new Map(waits.map(([start, end, kind]) => [start, { start, end, kind }]));
  let started = from === null;
  let startupCycles = 0;
  let windowCycles = 0;
  const waited = [0, 0, 0]; // by kind
  let minStackPointer = Number.MAX_SAFE_INTEGER;
  let startNanos = started ? 0 : null;
  let sleptNanos = 0;
  let wait = null; // the wait being run: its function, and the stack pointer at its entry
  return {
    // one instruction, at `address` (bytes), took `count` cycles, and left the stack pointer at `stackPointer`; `nanos`
    // is the simulated time it started at; `entered` is the stack pointer before it ran
    executed(address, count, stackPointer, nanos, entered) {
      if (!started) {
        if (address !== from) {
          startupCycles += count;
          return;
        }

        started = true;
        startNanos = nanos;
      }

      windowCycles += count;
      if (stackPointer < minStackPointer) {
        minStackPointer = stackPointer;
      }

      if (wait !== null && (address < wait.function.start || address >= wait.function.end) && entered >= wait.stackPointer) {
        wait = null; // it has returned (or jumped on, as a tail call does)
      }

      if (wait === null && entries.has(address)) {
        wait = { function: entries.get(address), stackPointer: entered };
      }

      if (wait !== null) {
        waited[wait.function.kind] += count;
      } else {
        cycles.set(address, (cycles.get(address) ?? 0) + count);
      }
    },
    // the core slept for `nanos` of simulated time
    slept(nanos) {
      if (started) {
        sleptNanos += nanos;
      }
    },
    write(file, endNanos) {
      writeFileSync(file, JSON.stringify({
        started,
        startupCycles,
        windowCycles,
        ioCycles: waited[1],
        delayCycles: waited[2],
        minStackPointer: started && windowCycles > 0 ? minStackPointer : 0,
        startNanos: startNanos ?? 0,
        endNanos,
        sleptNanos,
        cycles: [...cycles],
      }));
    },
  };
}
