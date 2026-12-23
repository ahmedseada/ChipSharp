// Counts the Arduino Uno's start-ups and keeps the count when the power goes: it says `boot 1` the first time, `boot 2`
// after a reset, and so on. Not yet tried on a real board.
//
// The count is kept in the chip's own 1 KB data EEPROM through Settings (ChipSharp.Components), under a number of the
// program's choice: Settings.GetInt gives 0 for a number never set, Settings.SetInt keeps the new count. Settings
// writes each value after the last in a log over the EEPROM's two halves, so the same bytes are not written at every
// start-up (an EEPROM byte lasts about 100,000 writes). Flashing a new program leaves the EEPROM as it was: the
// bootloader writes the flash only. The Uno resets whenever a terminal opens its port (the board's DTR, as for an
// upload), so each time the Arduino IDE's serial monitor opens, the count goes up; so it does at each press of RESET.
//
// The console is USART0 (D1 sends, 115200 baud). No heap: numbers, and text printed straight away. Build and flash it
// as examples/uno-blink says, with UnoStorage.dll; simulate it twice on one EEPROM file, which says boot 1, then
// boot 2:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\uno\UnoStorage.hex --ms 500 --eeprom-file chipsharp-output\uno\eeprom.bin

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Boots = 1;                        // the number Settings keeps the count under

var boots = Settings.GetInt(Boots) + 1;     // 0 the first time
if (Settings.SetInt(Boots, boots))
{
    Console.WriteLine($"boot {boots}");
}
else
{
    Console.WriteLine($"boot {boots}, but the EEPROM did not keep it");
}

while (true)
{
    Timing.DelayMilliseconds(1000);         // nothing more to do: a reset starts the next boot
}
