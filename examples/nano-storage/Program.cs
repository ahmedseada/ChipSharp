// Counts the Arduino Nano's start-ups and keeps the count when the power goes: it says `boot 1` the first time,
// `boot 2` after a reset, and so on. Not yet tried on a real board.
//
// The count is kept in the chip's own 1 KB data EEPROM through Settings (ChipSharp.Components), under a number of the
// program's choice: Settings.GetInt gives 0 for a number never set, Settings.SetInt keeps the new count. Settings
// writes each value after the last in a log over the EEPROM's two halves, so the same bytes are not written at every
// start-up. Flashing a new program leaves the EEPROM as it was: the bootloader, the new one or the old, writes the
// flash only. The Nano resets whenever a terminal opens its port (DTR, as for an upload), so each time the serial
// monitor opens, the count goes up; so it does at each press of the reset button. It is examples/uno-storage's
// program, line for line.
//
// The console is USART0 (D1 sends, 115200 baud). Build it with ChipSharp for the target "nano", as examples/nano-blink
// says, with NanoStorage.dll; simulate it twice on one EEPROM file, which says boot 1, then boot 2:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoStorage.hex --ms 500 --eeprom-file chipsharp-output\nano\eeprom.bin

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
