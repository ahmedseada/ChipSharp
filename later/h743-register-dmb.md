# Tests to write: r/h743-register-dmb

Word for word from the implementing agent's report.

## TESTS TO WRITE
- **`ArmV7MRuntime.ConfigHeader`:** `weact-h743` and `nucleo-h743zi2` have `#define CHIPSHARP_ARMV7M_REORDERS_MEMORY 1`; `bluepill`, `blackpill-f411`, `nrf52840-supermini` and `rp2350-zero` do not.
- **Machine code, `weact-h743`:** `ChipSharp_Runtime_RegisterWrite` is `dmb sy`, `str`, `bx lr`; `ChipSharp_Runtime_RegisterRead` is `ldr`, `dmb sy`, `bx lr`. On the Blue Pill and Black Pill neither has a `dmb`.
- **Renode, `weact-h743`:** `src\hd-regs.cs` in the scratch folder above prints `85792`, three times `8 0`, then `end`.
- **The page's example** (`src\hd-dma.cs`) builds for `weact-h743`.

## Since then (the merged code wins)

- Paths: src\ means programs/ here. Renode does not model the reordering: its run shows only that nothing broke.
