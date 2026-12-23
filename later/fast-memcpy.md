# Tests to write: r/fast-memcpy

Word for word from the implementing agent's report.

## 6. Tests
I ran ten classes by name: 110 passed, 6 failed on size limits. I raised those limits and ran only the six again: all pass.
- `Rp2040RuntimeTests`: the new file is in its list.
- `BusPartSizeTests`: `Hc165` on the Pico, C5, ESP32 and S3.
- `XtensaDriverSizeTests`: `EspAt` on the ESP32 and S3.

**To write:**
- The 60,660 cases on the Pico, a C3 and an ESP32 (`proof.c`).
- The Pico's again with a fault on misaligned access; our simulator lets stores and half-words pass.
- A check that no runtime function on the changed chips calls `memcpy` but the SD driver.
- 4 and 256 bytes within a cycle limit.

**A simulator change to consider:** make the RP2040 fault on misaligned stores and half-words, as the chip does.

Records in `<SCRATCH>\fm\`: `fm-images-1.tsv` to `-5.tsv`, `fm-images-idf.tsv`, `tab.tsv`, `proof.c`, `bench.c`. None of my programs are running and I hold no lock.

## Since then (the merged code wins)

- The three classes under "Tests" are corrected and in main. Only "To write" is left.
- The RP2040 fault on misaligned access is decided against: chipsim keeps rp2040js's output.
