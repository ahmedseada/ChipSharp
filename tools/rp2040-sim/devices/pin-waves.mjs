// Signals driven on a chip's pins from outside, for its pulse counters (ChipSharp.Hardware.PulseCounter), for run.mjs's
// --wave and --loop options in tools/rp2040-sim and tools/rp2350-sim alike, as chipsim has them
// (src/ChipSharp.Simulators/Devices/PinWaves.cs). Plain JavaScript, with no simulator's package:
//
//     --wave <pin>=<hertz>[@<ms>ms]            a square wave on the pin, half high and half low, from the start or from a
//                                              time on (a rising edge then); 0 stops it, the pin low. Up to 8 MHz
//     --loop <pin>,<pin>=<hertz>[@<ms>ms]      a part in a Padauk chip's calibration loop on a clock of that many hertz:
//                                              each pass of 7 cycles drives the first pin high for 4 and low for 3 (a
//                                              signal of hertz / 7), and reads the second 2 cycles after the rising edge;
//                                              0 stops it. Each run of passes that saw the second pin high is printed
//                                              once it ends: "loop: GPIO17 high in 16 passes"
//
// The edges are alarms of the simulation's clock (time: { now() in nanoseconds, alarm(callback) an alarm that
// schedule(nanos) from now }, rp2040js's createAlarm(callback) or rp2350js's createAlarm({ fire })), each at its time to
// the nanosecond (an edge whose time is no whole number of nanoseconds
// is rounded, never drifting); a pin is driven as an --input drives it (drive(pin, high)), and the second pin of a loop
// is read as the chip drives it (level(pin)). They are not what keeps a sleeping core's run going: onlySignals(clock)
// is true when every alarm still to come is theirs, and then a program that sleeps has finished, while a wave goes on.

// Marks an alarm as a signal's.
function signal(alarm) {
  alarm.signal = true;
  return alarm;
}

// True when every alarm of the clock still to come is a wave's or a loop's (its list, rp2040js's and rp2350js's alike:
// nextAlarm, then each alarm's next).
export function onlySignals(clock) {
  for (let alarm = clock.nextAlarm; alarm; alarm = alarm.next) {
    if (!alarm.signal) {
      return false;
    }
  }

  return true;
}

export const WAVE_USAGE = '[--wave <pin>=<hertz>[@<milliseconds>ms]]... [--loop <pin>,<pin>=<hertz>[@<milliseconds>ms]]...';

const MAX_HERTZ = 8_000_000;
const PASS_CYCLES = 7;
const HIGH_CYCLES = 4;
const SAMPLE_CYCLE = 2;

function hertzOf(text) {
  const hertz = Number(text);
  return Number.isFinite(hertz) && hertz >= 0 && hertz <= MAX_HERTZ ? hertz : null;
}

// The wave a --wave value names, e.g. "16=286000@10ms", for a chip with pins 0 to pinCount - 1; { error } when it is
// not valid.
export function parseWaveOption(value, pinCount) {
  const match = /^(\d+)=(\d+(?:\.\d+)?)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(value ?? '');
  const hertz = match === null ? null : hertzOf(match[2]);
  if (match === null || Number(match[1]) >= pinCount || hertz === null) {
    return { error: `--wave takes a pin (0 to ${pinCount - 1}), a frequency in hertz up to ${MAX_HERTZ} and maybe a time, ` +
      `e.g. 16=286000 or 16=1000@10ms (0 stops it), not '${value}'.` };
  }

  return { pin: Number(match[1]), hertz, at: match[3] === undefined ? 0 : Number(match[3]) };
}

// The loop a --loop value names, e.g. "16,17=2000000"; { error } when it is not valid.
export function parseLoopOption(value, pinCount) {
  const match = /^(\d+),(\d+)=(\d+(?:\.\d+)?)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(value ?? '');
  const hertz = match === null ? null : hertzOf(match[3]);
  if (match === null || Number(match[1]) >= pinCount || Number(match[2]) >= pinCount || hertz === null) {
    return { error: `--loop takes the clock pin and the sample pin (0 to ${pinCount - 1}), the part's clock in hertz up to ` +
      `${MAX_HERTZ} and maybe a time, e.g. 16,17=2000000 (0 stops it), not '${value}'.` };
  }

  return { clock: Number(match[1]), sample: Number(match[2]), hertz, at: match[4] === undefined ? 0 : Number(match[4]) };
}

// Starts the waves and loops on the clock's time: drive(pin, high) drives a pin from outside, level(pin) reads one,
// report(text) prints a line with the simulated time.
export function startWaves(time, waves, loops, drive, level, report) {
  const clock = { get nanos() { return time.now(); }, createAlarm: (callback) => time.alarm(callback) };
  const groups = (items, key) => {
    const map = new Map();
    for (const item of items) {
      const name = key(item);
      map.set(name, [...(map.get(name) ?? []), item]);
    }

    return map;
  };

  for (const parts of groups(waves, (wave) => wave.pin).values()) {
    const pin = parts[0].pin;
    let version = 0;
    for (const part of parts) {
      signal(clock.createAlarm(() => {
        const mine = ++version;
        if (part.hertz === 0) {
          drive(pin, false);
          return;
        }

        const start = clock.nanos;
        const half = 1e9 / (2 * part.hertz);
        let edge = 0;
        const alarm = signal(clock.createAlarm(() => next()));
        const next = () => {
          if (mine !== version) {
            return;
          }

          drive(pin, edge % 2 === 0);
          edge++;
          alarm.schedule(Math.max(0, start + Math.round(edge * half) - clock.nanos));
        };
        next();
      })).schedule(part.at * 1e6);
    }
  }

  for (const parts of groups(loops, (loop) => `${loop.clock},${loop.sample}`).values()) {
    const { clock: pin, sample } = parts[0];
    let version = 0;
    let seen = 0;
    for (const part of parts) {
      signal(clock.createAlarm(() => {
        const mine = ++version;
        if (part.hertz === 0) {
          drive(pin, false);
          return;
        }

        const start = clock.nanos;
        const cycle = 1e9 / part.hertz;
        let pass = 0;
        const at = (offset) => Math.max(0, start + Math.round((pass * PASS_CYCLES + offset) * cycle) - clock.nanos);
        let step = 'rise';
        const alarm = signal(clock.createAlarm(() => run()));
        const run = () => {
          if (mine !== version) {
            return;
          }

          if (step === 'rise') {
            drive(pin, true);
            step = 'sample';
            alarm.schedule(at(SAMPLE_CYCLE));
          } else if (step === 'sample') {
            if (level(sample)) {
              seen++;
            } else if (seen > 0) {
              report(`loop: GPIO${sample} high in ${seen} pass${seen === 1 ? '' : 'es'}`);
              seen = 0;
            }

            step = 'fall';
            alarm.schedule(at(HIGH_CYCLES));
          } else {
            drive(pin, false);
            pass++;
            step = 'rise';
            alarm.schedule(at(0));
          }
        };
        run();
      })).schedule(part.at * 1e6);
    }
  }
}
