// Counts the ATtiny85's start-ups and keeps the count when the power goes, and blinks it: one blink after the first
// start-up, two after the next, and so on, then a pause of two seconds, over and over. Not yet tried on a real chip.
// Not yet tried on a real board.
//
// The count is one byte at the end of the chip's 512-byte data EEPROM, written with Storage (ChipSharp.Hardware) on its
// own: Settings, which spreads its writes, takes more of the flash than the Digispark's 6012 bytes leave, and an EEPROM
// byte lasts about 100,000 writes, one each start-up. A byte never written reads Storage.Erased (255): the first boot.
// The count goes back to 1 after 254. The LED is on PB1, the Digispark's own (P1, on its Model A), so the same program
// builds for both targets: "attiny85", the chip on its own at 8 MHz with an LED of your own on PB1 (the chip's pin 6,
// through a 330 ohm resistor to GND), and "digispark" at 16.5 MHz. It prints nothing, to stay small: the blinks are the
// count.
//
// Flashing through micronucleus leaves the EEPROM as it was; through ISP (the chip on its own) the chip erase that
// comes first erases it too, unless the EESAVE fuse is set, so the count starts again at 1 after each upload there.
// Build and flash it as examples/attiny85-blink (or examples/digispark-blink) says, with Attiny85Storage.dll; simulate
// it twice on one EEPROM file, which blinks once, then twice:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Storage.hex --chip attiny85 --ms 1500 --eeprom-file chipsharp-output\attiny85\eeprom.bin
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85Storage.hex --chip attiny85 --board digispark --ms 1500 --eeprom-file chipsharp-output\digispark\eeprom.bin

using System;
using ChipSharp.Hardware;

const int Led = 1;                  // PB1: the Digispark's LED (P1), lit when high

Span<byte> kept = stackalloc byte[1];
var at = Storage.Size - 1;          // the EEPROM's last byte
Storage.Read(at, kept);
var boots = kept[0] == Storage.Erased || kept[0] == 254 ? 1 : kept[0] + 1;
kept[0] = (byte)boots;
Storage.Write(at, kept);            // an EEPROM needs no erase first

Pin.Output(Led);
while (true)
{
    for (var blink = 0; blink < boots; blink++)
    {
        Pin.Write(Led, true);
        Timing.DelayMilliseconds(200);
        Pin.Write(Led, false);
        Timing.DelayMilliseconds(300);
    }

    Timing.DelayMilliseconds(2000);
}
