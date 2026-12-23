// Counts the Pro Micro's start-ups and keeps the count when the power goes: `boot 1` the first time, `boot 2` after a
// reset, and so on, said on the USB console once a second. Not yet tried on a real board.
//
// The count is kept in the chip's own 1 KB data EEPROM through Settings (ChipSharp.Components), under a number of the
// program's choice: Settings.GetInt gives 0 for a number never set, Settings.SetInt keeps the new count. Settings
// writes each value after the last in a log over the EEPROM's two halves, so the same bytes are not written at every
// start-up. Flashing a new program leaves the EEPROM as it was: Caterina writes the flash only.
//
// What is written before a terminal opens the USB port is dropped (as the Leonardo's Serial drops it), and opening the
// port does not reset the board, so the count is said again every second: open the port whenever you like. A new boot
// is a power cycle (unplug the board and plug it in again) or a single touch of RST to GND; a double touch starts
// Caterina instead, for an upload. No heap: numbers, and text printed straight away.
//
// Build and flash it as examples/promicro-blink says, with ProMicroStorage.dll; simulate it twice on one EEPROM file,
// which says boot 1, then boot 2:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroStorage.hex --chip atmega32u4 --ms 2500 --eeprom-file chipsharp-output\promicro\eeprom.bin

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Boots = 1;                        // the number Settings keeps the count under

var boots = Settings.GetInt(Boots) + 1;     // 0 the first time
var kept = Settings.SetInt(Boots, boots);
while (true)
{
    if (kept)
    {
        Console.WriteLine($"boot {boots}");
    }
    else
    {
        Console.WriteLine($"boot {boots}, but the EEPROM did not keep it");
    }

    Timing.DelayMilliseconds(1000);
}
