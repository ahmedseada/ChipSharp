# Tests to write: r/memcpy-256

Word for word from the implementing agent's report.

## 1. Tests on main to change
- **`AvrBigStructTests`, line 68** expects `ptr noalias %p.x`; it is now `ptr noalias readonly captures(none) %p.x`.
- **`AvrStructStackTests`, line 151**: the same for `%p.block`.
- **`StackCheckFirstTests.On_the_CH32V003_a_500_byte_struct_taken_and_returned_still_fits`**: I built and ran its program; it now says `Stack overflow.`
  - The stack frame is the same as before (532 bytes). The baseline drops the static `Kept.Two`, because only one of its bytes is read. The fence after the copy now keeps its 500 bytes of RAM, and the stack ends 28 bytes short of its margin.
  - When the program reads the whole static, it is the other way round: at 400 bytes the baseline overflows (8.0 KB of flash) and the new build runs (2.9 KB). It also runs at 460 and 480.
  - I suggest 400 bytes and reading the whole struct in that test.
- `BigStructCopyTests` only has an outdated comment ("a kilobyte or more"). `LargeZeroTests` names 1,024 bytes for arrays, which stays; from reading, it holds.

## 7. Tests to write
- `.ll` on the Pico: 127 bytes stay a value, 128 go by address.
- .NET's output at 128 and 256 bytes through a try block, a delegate, an interface and a list.
- One handler shape at 128 bytes on the ESP32-C3.
- `mid` at 384 bytes builds for the ESP32.

Simulator changes, setup, restart: none. None of my programs are running and I hold no lock.

## Since then (the merged code wins)

- Section 1 is DONE: the four classes were corrected on the branch and pass (88 tests). Only section 7 is left.
- `mid` is in programs/, a line of text in a struct; its size is a constant at the top or in its name.
