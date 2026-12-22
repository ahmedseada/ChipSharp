// What the differentials take from rp2350js, in one bundle. scripts/build.mjs bundles this file with esbuild over
// tools/rp2350-sim's copy of rp2350js (the commit setup.mjs pins, with its six patches), "rp2350js" naming that folder,
// into out/rp2350js-m33.mjs. No code of rp2350js is kept in this folder.

// the core, Thumb-16, exceptions and the PPB (core-*.mjs), and the random programs (programs.mjs)
export { CortexM33Core } from 'rp2350js/src/cortex-m33/core';
export { RPPPB2350 } from 'rp2350js/src/peripherals/ppb_rp2350';
export { SimulationClock } from 'rp2350js/src/clock/simulation-clock';

// Timer32 and the unimplemented peripheral (units.mjs)
export { Timer32, Timer32PeriodicAlarm } from 'rp2350js/src/utils/timer32';
export { UnimplementedPeripheral } from 'rp2350js/src/peripherals/peripheral';

// the FPU's helpers (fpu-helpers.mjs) and one Thumb-32 instruction (thumb32.mjs)
export * as fpu from 'rp2350js/src/cortex-m33/fpu-helpers';
export { floatToBits, bitsToFloat } from 'rp2350js/src/cortex-m33/execute-fpu';
export { executeThumb32 } from 'rp2350js/src/cortex-m33/execute-thumb32';

// the whole chip (chip.mjs)
export { RP2350 } from 'rp2350js/src/rp2350';
export { GPIOPinState } from 'rp2350js/src/gpio-pin';
