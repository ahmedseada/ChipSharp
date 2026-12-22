// The Raspberry Pi Pico as a USB MIDI instrument: a button plays middle C on the PC, and the notes the PC plays light the
// Pico's LED. Not yet tried on a real board.
//
// Wire a push button between GPIO 15 and GND: the pad's pull-up (Pull.Up) holds the pin high, and pressing the button
// takes it low. A music program on the PC (a DAW, or a synthesizer in the browser) lists the board as a MIDI device, in
// and out. The console's serial port stays beside it, on the same cable. Build and flash it with ChipSharp for the target
// "pico-usb", as README.md says.

using ChipSharp.Hardware;

const int Button = 15;
const int Led = 25;                  // the Pico's LED, lit while high

Pin.Input(Button, Pull.Up);          // the button: high until pressed
Timing.DelayMilliseconds(10);        // the pull-up takes a moment to raise the pin
Pin.Output(Led);
var held = false;
var sounding = 0;                    // the PC's notes that are on
while (true)
{
    if (!Pin.Read(Button) != held)
    {
        held = !held;
        if (held)
        {
            UsbMidi.NoteOn(MidiNote.C4);
        }
        else
        {
            UsbMidi.NoteOff(MidiNote.C4);
        }

        Timing.DelayMilliseconds(10);    // the contacts bounce
    }

    while (UsbMidi.TryRead(out var message))
    {
        if (message.Kind == MidiMessageKind.NoteOn)
        {
            sounding++;
        }
        else if (message.Kind == MidiMessageKind.NoteOff && sounding > 0)
        {
            sounding--;
        }

        Pin.Write(Led, sounding > 0);
    }
}
