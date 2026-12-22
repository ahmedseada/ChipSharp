// Values that change with the simulated time, as the SPI parts' options write them (spi-parts.mjs): 25,open@500ms,30@1.2ms.

// "25,open@500ms": each value, as parse gives it, and the time it is from, in nanoseconds; null when one is not valid
// (parse gives null for it).
export function parseTimeline(text, parse) {
  const changes = text.split(',').map((item) => {
    const match = /^([^@]+)(?:@(\d+(?:\.\d+)?)ms)?$/.exec(item);
    const value = match === null ? null : parse(match[1]);
    return value === null ? null : { at: match[2] === undefined ? 0 : Number(match[2]) * 1e6, value };
  });
  return changes.includes(null) ? null : changes;
}

// The value at a time in nanoseconds: the last whose time has come.
export function valueAt(changes, nanos) {
  return changes.filter(({ at }) => at <= nanos).at(-1)?.value ?? changes[0].value;
}

// A number as an option writes it (-0.25); NaN for anything else.
export function parseNumber(text) {
  return /^-?\d+(?:\.\d+)?$/.test(text) ? Number(text) : NaN;
}
