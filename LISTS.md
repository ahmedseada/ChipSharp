
######## spi-frames-api
## Existing tests this breaks (by reading)
- `Pico/BusLibraryTests.The_buses_are_I2c_and_Spi_with_ints_and_spans_and_no_Set_names`: three more methods in the list. Its "spans of bytes only" assertion must also allow `ushort`.
- `Pico/BusLibraryTests.On_dotnet_every_method_says_it_runs_on_a_chip`: its count of calls grows by three. Each new method throws the usual message on .NET.
- `Analysis/WholeProgram.cs`, the details text: the `ChipSharp.Hardware.Spi` line ends with `WriteFrames(int, int, System.ReadOnlySpan<ushort>), WriteFrames(int, int, System.ReadOnlySpan<ushort>, ChipSharp.Hardware.SpareBits), TransferFrames(int, int, System.ReadOnlySpan<ushort>, System.Span<ushort>, ChipSharp.Hardware.SpareBits)`. The summary text is unchanged.

`LibrarySubstituteTests` needs no more than piece 1's two rows.

## TESTS TO WRITE
- The Library's internal `SpiFrames.Unpack` on .NET: `Pack` then `Unpack` gives the frames back, for every size, 0 to 16 frames, both spare places.
- Both calls on a simulated chip at 0, 1, 15, 16, 17, 31, 32, 33 and 50 frames, both spare places, against reference bytes.
- `TransferFrames`: in place, the unused upper bits 0, and what comes back with the spare bits dropped.
- Two lengths and a run-time size of 0 and 17: the messages, and nothing sent.
- No frames on a bus that is not open: that bus's message.
- `check`: constants 0, 17 and 24 in all three forms; 1 and 16 accepted.
- Overload binding with constant zeros.
- A handler that calls both.

######## stack-check-first
## TESTS TO WRITE
- **`.ll`:**
  - 255 bytes of arrays: one function, no check. 256: `@F` with the check, and `@F.frame` with `noinline`.
  - The limit is `getelementptr (i8, ptr @__chipsharp_stack_limit, i32 256)`; an exported function keeps its symbol on the checking part.
  - Recursive with small slots: as before. Struct of 256 bytes or more by value: check first, then the `slots:` block.
  - A 63-byte array and numbers do not count. AVR: from 64 bytes, i16; with stack-passed arguments it stays one function.
- **Simulators:** the static-below-the-stack program on the Pico, C3, ESP32, CH32V003 and Uno, for a method, `Main` with a heap, `try` and a handler. Expect `start`, the count, `Stack overflow.`, and the static intact.
- **Uno:** an array larger than the RAM (2896 bytes), and an endless recursion.
- **Still fits:** `sk-valover.cs` with a 500-byte struct on the CH32V003 prints `41` and `end`.
- **Existing tests, by reading only:** I expect none to break. Worth watching are the Uno size budgets (`UnoDriverSizeTests`) and the language programs on the Uno, which grow or may now stop with the message.

######## AVR struct fix (b06b544)
## TESTS TO WRITE
- **`.ll` for the Uno:**
  - 31 bytes stays a value. 32 bytes is `ptr noalias` as a parameter, and `void` with `ptr noalias %result` as a result.
  - 63 bytes on the stack passes as before; 64 bytes and more passes one `ptr %call.arguments`. An external function never does.
  - A load followed directly by its store is one `memmove`. With a write in between, there is a copy at the load.
- **Runs on the Uno against .NET:** `src\red6-.cs`; `src\args.cs` in its 8 parts (`argp1-` to `argp8-`); `src\trap.cs` parts P1 to P8 at 40 and 96 bytes; `ind.cs` for calls through addresses.
- **Pro Micro and ATtiny85:** `src\redm.cs` and `src\redt-.cs`.
- **The `.s`:** no `std` or `ldd` displacement above 63 (`badstd.mjs`).
- **Existing tests, by reading:** `AvrCallTests` uses small structs only and should not break.

No test suite was run. SIMULATOR CHANGES: none. README and docs index: nothing to add. `chipsharp setup`: nothing new. Nothing to restart.

**Next, when you say so:** the big copies on all chips, on the same branch.

######## avr-r0-product
## TESTS TO WRITE
- **Text level, `AvrProducts`:** a lost product inside a straight run, across a branch and across a loop; several accesses sharing one push and pop; `std Y+62, r0`; `mul r0, r18` as a reader; an interrupt prologue's `push r0` is no loss; a stack-pointer change in between cannot be repaired.
- **Uno against .NET:** `src\deep.cs` at 16 to 60 bytes, `src\far.cs`, and `src\k21.cs`, `k24.cs`, `k31.cs` and `k34.cs`.
- **Settings:** each value of `lostProducts`, and the error for any other.
- **The note:** from an empty and from a full cache.
- **Existing tests:** I ran none. By reading, the AVR toolchain and build-cache tests are the ones to watch.

SIMULATOR CHANGES: none. README and docs index: nothing to add. `chipsharp setup`: nothing new. Nothing to restart.

**Next on this branch:** Structs/Large, then the sizes, then your two test classes.

######## Structs/Large fix
**TESTS TO WRITE**
- Uno and ATtiny85: a struct by value too big for the stack, in Main and in a method, says `Stack overflow.` with the static fields intact; include 1200 bytes (past 0) on the Uno.
- Uno: Structs/Large under 6 KB of flash; a 420-byte struct passed and returned under 5 KB.
- `.ll`: on the AVR no `.frame` for a function that only copies structs; the Pico's unchanged.

######## big-copy-memcpy
**TESTS TO WRITE**
- `.ll` for the Pico: a struct of 1024 bytes goes by address, one of 1023 does not; Main is `noinline` with a heap and not without.
- Pico and ESP32-C3: a 1 KB struct through a try block, a delegate, an interface and a list prints what .NET prints.
- Pico: a 9000-byte struct in Main with a heap says `Stack overflow.`
- ESP32: Structs/Large at 2 KB builds.

######## struct-copy-barrier
**TESTS TO WRITE**
- `.ll`: a fence on both sides of a struct copy from a static, an array, an object and a `ref`; none between two locals.
- Uno at 40 bytes, and ESP32-C3 at 1 KB: the "no flag" shape and the "returned after the flag" shape with a handler, 0 wrong.
- Uno: Structs/Large under 200 bytes of stack.

######## volatile-order
**TESTS TO WRITE**
- Pico, Uno and ESP32-C3: your program, plus the read side, with a handler.
- STM8: the read side through a `ref`.
- `.ll`: a fence at a volatile field, none at a `try` block's variable.
- SDCC: no call of `cs_fence` left in the assembly, on both ports.
- **Changed and to be run:** `LlvmMemoryTests` and `PadaukCoreAssemblyTests`. I compared their new values with real output.

######## stm8-stack-copy
## Existing tests, by reading only
- I expect none to break. `Structs/Large` stays in the skip list for its stack: with the normal runtime it now builds and stops with the message.
- I built the test project and tried to call its runner from a small probe to check the skip list. It failed to load, no test program ran, and I dropped it.

## TESTS TO WRITE
- **C text, STM8:**
  - `new byte[400]` gives `cs_clear((uint8_t *)&s_..., 400);` and no `struct cs_a400_i8 t0`; 15 bytes keeps the initializer, 16 clears in place.
  - 128 bytes of locals give `F` with the check and a static `F_frame`; 127 give neither. A recursive function splits from 64.
  - An exported handler keeps its symbol on the checking part. A large struct parameter is `struct X *` in `F_frame`, and `F` passes `&p_b`.
  - One part only: a function that passes its struct on, and `(Big b, int k)` with 244 bytes or more.
  - The check's number includes a memory-to-memory copy and by-value arguments.
- **C text, others:** PDK14 clears in place only in `__reentrant` functions and never splits; `host-c` never has `cs_clear`.
- **chipsim, STM8S103:** `s8-canary2.cs` (in `src` of the scratch folder above) with a 200-byte static. METHOD 624 runs and 626 stops; MAIN 654/656; ISR 636/638; PASS 194/196; COPY 194/196; endless recursion with 100-byte arrays. Expect `Stack overflow.` and the static intact.
- **SDCC:** `Structs/Large`, and a method taking a 118-byte struct and an int and returning the struct, compile.
- **PFS173:** a recursion 4 levels deep with a 20-byte struct finishes.

######## avr-old-workarounds
## TESTS TO WRITE
- **Uno against .NET:** `probe\late1.cs`, `src\shp38.cs`, `src\shp354.cs` (wrong before the fix) and `probe\rec1.cs` (all 59 lines).
- **`.ll` for the Uno:** in a function that copies big structs and passes arguments on the stack, `%avr.frame = alloca i8` is in the first block, before `llvm.stacksave`, and its volatile store comes after the check.
- **The slower way:** `src\shp310.cs` builds with the note and is right; so does a program with `"lostProducts": "withoutCoalescer"`.
- **When the open faults are fixed:** `probe\carry2.cs`, and no `ldi`, `cpi`, `subi`, `sbci`, `andi` or `ori` on r0 to r15.
- **Existing tests:** by reading, AvrCallTests still fits. In UnoProgramTests only a comment changed.

######## pack B
## For the test agent
**Static logic, runs on .NET**
- `Max6675.Decode`:
  - 0339h gives 103 quarters; 7FFDh is open; bit 15 or bit 1 set is no chip; bit 0 is ignored.
- `Max31855.Decode`:
  - the datasheet's table 4 and 5 values and each fault bit;
  - false for all zeros, for bit 17 or 3 set, and for a fault bit that disagrees with the three faults.
- `Xpt2046.Command`: 90h, B0h, C0h, D0h, plus 1 for stay-on. Also `Decode` and `Middle`.
- `TouchPoint.Press` and `Ohms`:
  - 0 when Z1 is 0, when Z1 is not below Z2, or when the two are within 32 of no press.
- `TouchCalibration.Map` and `FromTaps`: reversed and swapped axes, clamping, equal ends.
- `Pcd8544.Init` (A1 B8 pattern: 21 B8 04 13 20 08 for contrast 56) and `Address`.
- `Ssd1680.Init` (18 bytes), `PixelOf` in four rotations, `FirstBandOf` (-6 only for 122x250 in rotation 1).
- `Gc9a01.InitTable` (43 commands), and `MemoryAccessFor` giving 08h, 68h, C8h, A8h.

**Simulator scenarios I ran**
- `max6675@17=25.75,200@300ms,open@700ms,1023.75@1000ms`: reads sooner than 221 ms repeat the last answer.
- `max31855@17=100.75/25.0625,-0.25/-20@350ms,open@450ms,gnd/-0.0625@550ms,vcc@650ms,-250/-55@750ms`, and no chip.
- `xpt2046@17,22=up,1200/3000/400@50ms,...,up@650ms`: light, firm, two corners, a press too light, and no chip with T_IRQ low.
- PCD8544: text cut at both edges, a picture, contrast, inverse.
- SSD1680: both panels in four rotations, each whole, in 8-row bands and in 24-row bands, giving the same pixels. A wrong `top` or a short band is refused. With no panel, `Open` is false after 1 s and `Refresh` after 30 s.
- GC9A01: four rotations, and a rectangle cut at the edge.

**Not run:** a MISO line stuck high, and `default` structs.

**Check messages:** I added none. The simulators' new usage error reads: `--spi takes for a ssd1680-213 <bus>=ssd1680-213@<cs>,<dc>,<reset>,<busy>[=<file.png>], not '0=ssd1680-213@17'.`

**Existing tests likely to break (read, not run)**
- `TestMapTests`: `tools/test-map.json` needs a rule for each of the three new examples.
- `Rp2350ExampleTests.The_RP2350_Zero_has_the_Picos_examples...`: wants an RP2350 twin for every `pico-*` example.
- `BytecodeEmitterTests` and `LiveExampleTests`: probably need the three in `LiveExamples.NativeOnly`.
- Main's `pico-usb-keyboard`, `-midi` and `-drive` look exposed to the same rules already.

######## pack C
## For the test agent
Each `XxxCore<T>` runs on .NET over a fake `ISerialLine` or `ISpiDevice`.

- **Crc16:** `Modbus(2, 7)` = 4673; "123456789" = 19255; a message followed by its own CRC gives 0.
- **DfPlayer:**
  - "Play track 1" with no answer wanted is `7E FF 06 03 00 00 01 FE F7 EF`. The driver asks for an answer, so its fifth byte is 1 and the checksum is one lower.
  - `Open` cases: `@boot`, already on (asks after 2 s), `@nocard` gives `NoSource`, `@silent` gives `NoAnswer`.
  - Volume 31 and -1 give `Argument`. A missing file returns true, then `Poll` gives `Failed` with value 6. A track's end gives `Finished` with its number.
  - An empty folder gives -1; an announcement while stopped gives `Insertion`; a command while asleep gives `Asleep`.
- **Tmc2209:**
  - `Crc(5, 0, 2)` = 143.
  - 600 mA sets the fine range with IRUN 18 (581 mA). 1767 and 31 mA are accepted; 1768 and 30 are refused.
  - Microsteps 3 and 0 are refused; a stall threshold of 256 is refused.
  - `@noisy` and `@deaf` succeed on the retry. A wrong address gives false, -1 and `NoAnswer`.
- **Mcp2515:**
  - All 9 bitrates at 16 MHz and 7 at 8 MHz; 400_000 and a 12 MHz crystal are refused.
  - Standard, extended and remote frames; five frames sent in order; overflow makes `Lost` go up and the two oldest frames stay.
  - Filters 292/2047 and 512/2040 with extended 100_001; 293 is rejected in software.
  - `,alone`: three sends true, then false, TEC 128, `Passive`. `,short`: `BusOff`, then back by itself. Loopback works; listen-only sends nothing.
- **Sx1276:**
  - `TimeOnAir(10)` = 41_216, `TimeOnAir(255)` = 399_616; 1_187_840 for 10 bytes at SF12 with coding rate 8.
  - "bad" and "bare" packets each add one to `Damaged`. 200 bytes into a 100-byte span gives 100.
  - 600 MHz, SF 6 and 13, coding rate 9 and 20 dBm are refused.
- **ModbusMaster** (use `--uart-timing`):
  - The specification's examples for functions 1 to 6, 15 and 16; the 125-register and 123-register limits.
  - Refusal 2 gives `IllegalAddress`. Unit 0 returns true after 100 ms. Units 0 (read) and 248, 126 registers, an empty span and 65535+2 give `Argument`.
  - `@echo`, `@junk`, `@other` and `@fast` succeed. `@echoless` gives `Timeout` even for a write. `@wrong` gives `Answer` or `Checksum`. `@cut` gives `Timeout`; `@noise` gives `Noise`.
  - Driver-enable falls within 1 µs of the last stop bit.
- **Check message, ESP8266 with the full constructor:** `Uart.DriverEnable needs a transmit-complete interrupt, and the target 'd1-mini' has none ("uartDriverEnable": false): 1 place in ChipSharp.Components.ModbusMaster..ctor(...) (IL_001d). Switch the driver-enable pin in C#: Pin.Write(pin, true) before Uart.Write, then Uart.WaitSent(port) and Pin.Write(pin, false).`
- **LoRa example with no frequency:** `Set the frequency in Program.cs to one you may use in your country (see README.md)`
- **Examples:** none does anything before its button is pressed; the simulator command is in each README.

**Existing tests this breaks** (by reading, not run): `LiveExampleTests` and `BytecodeEmitterTests` compile every `pico-*` example for the interpreter, which refuses `pico-modbus-can` and `pico-lora-button`. Add both to `LiveExamples.NativeOnly`. `pico-usb-midi`, already on main, is refused on `pico` too, so those tests may be failing already. `pico-music-box` does build for the interpreter.

######## pack D
## Test coverage to write
- **Conversions:** each static method, with the values above and its ends.
  - `Pec` and `Misr`.
  - `Sgp30.ToAbsoluteHumidity`: clamps at -10 and 60 °C.
  - `Veml7700.ToMilliLux`: 140658325 for a full count at 1/8 and 25 ms.
- **Cores with fake lines:**
  - `Pms5003Core`: false start, wrong sum, frame in two halves, true from 30 s on.
  - `MhZ19Core`: true from 180 s, zero allowed from 1200 s, a flooded line ends in about 0.5 s; request bytes FF 01 86 .. 79.
  - `Pn532Core`.
- **`Ndef.Next`:** short and long records, an id, a chunk, UTF-16 as `Other`, lengths beyond the message, a negative start. `UriPrefix(7)` is null.
- **Simulator scenarios:** each option in the table, every part missing, and address hints.
- **Hints, word for word:**
  - `0x53 is Ens160Address.AddrHigh: ... Pass Ens160Address.AddrHigh in its place.`
  - `0x69 is Mpu9250Address.Ad0High: ... Pass Mpu9250Address.Ad0High in its place.`
  - `0x29 is Bno055Address.Com3High: ... Pass Bno055Address.Com3High in its place.`
  - No hint for the defaults or for `Mlx90614(0, 0x5B)`.

## Existing tests this likely breaks (read, not run)
- **`TestMapTests.Every_project_example_target_chip_sample_tool_and_test_folder_has_a_rule`:** `tools/test-map.json` has no rule for the four new example folders. I saw none for pack A's `pico-compass` either, so it probably fails already.
- **`Live/LiveExamples.cs`:** it takes every `pico-*` example. `pico-air-quality` and `pico-nfc-reader` use inline arrays, which the interpreter refuses (checked), so they belong in `NativeOnly`. The other two build for it.

######## pack E2
## Test coverage for the test agent

**Logic on .NET**
- `St7796.MemoryAccessFor` and `Ili9488.MemoryAccessFor`: rotations 0 to 3 give 48, 28, 88, E8 (hex). `Mirrored` flips MX (08, 68, C8, A8); `RedFirst` flips bit 3.
- Both `InitTable`s parse to 10 and 12 commands, and both notices are kept in the files.
- `Rgb.FromRgb565`: FFFF gives 255,255,255; F800 gives 255,0,0; 0 gives 0,0,0. `ToRgb565(FromRgb565(x)) == x` should hold for all x (not run).
- `Ili9488.TextRow`: 18 × scale bytes; 0 when the span is short or scale is below 1.
- `Sx1262Core` over a fake `ISx1262Device`:
  - Sync word 18 is written 14 24; 52 is 34 44.
  - Image calibration bytes per band: 6B 6F, 75 81, C1 C5, D7 DB, E1 E9.
  - `SetPaConfig` is 04 07 00 01.
  - `TimeOnAir` at defaults: 10 bytes 41216, 255 bytes 399616, 0 bytes 0.
  - Everything before `Open` says false or 0.
  - A device that is always busy gives `Busy`; a wrong read-back gives `NoAnswer`.

**Simulator**
- **Displays:** rotations 0 and 2 give the same PNG, as do 1 and 3. The small picture is the same on Pico and Uno and with both chips. Without a reset pin SWRESET is used. `new Ili9488()` and `dc: -1` draw nothing. Off-screen parts are not drawn.
- **Radio:** one program prints the same with `Sx1276` and `Sx1262`, on the Pico and on the Uno:
  - "hello": `back 5 o at -57 dBm 9 dB`
  - "far": -63 dBm, -6 dB
  - "bad" and "bare": counted in `Damaged` (1, then 2)
  - 100 bytes into a 64-byte span: cut to 64
  - Sync word 52: not heard
  - After `Sleep`, sending works again
- **Clock and wiring errors:** module `tcxo1800` with `None` or 1600 gives `Clock`; with 1800 it opens. `(Sx1262Tcxo)9` gives `Argument`. BUSY held high gives `Busy` in 117 ms (Pico) or 215 ms (Uno). An empty bus gives `NoAnswer` in 11 ms.
- **Example messages, word for word:**
  - `Set the frequency in Program.cs to one you may use in your country (see README.md)`
  - `This radio cannot use this frequency or power`
  - `The radio's clock does not start: is the TCXO's voltage right?`
  - `No radio answers`
  - `Listening: press the button to send`
  - `Sent 1`
  - `Packet 1, 11 bytes, -57 dBm, SNR 9 dB`

## Existing tests this affects (read, not run)
- `Rp2350ExampleTests` wants an rp2350zero twin for every `pico-*` example. The packs' earlier examples have none either, so two more names are missing.
- `BytecodeEmitterTests` and `LiveExamples` pick up every `pico-*` folder, so both new examples enter them.
- `tests/scenarios/avr/expected/0266.stderr.txt` holds the old usage text.
- `tools/test-map.json` has no rule for `examples/pico-large-tft/**` or `examples/pico-lora-sx1262/**`. I left it for the test agent; `PartsPackExampleTests` fits.

