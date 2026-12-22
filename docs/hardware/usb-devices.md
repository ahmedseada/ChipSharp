# USB devices

A board whose console is the chip's own USB port can be more than a serial port to the PC: a keyboard, a mouse, a
gamepad, a MIDI instrument, a USB drive. The console stays beside it, on the same cable.

```csharp
using ChipSharp.Hardware;

Pin.Input(15, Pull.Up);                             // a button from GPIO 15 to GND
Timing.DelayMilliseconds(10);
while (true)
{
    while (Pin.Read(15)) { }                        // wait for the button
    UsbKeyboard.Type("Hello from ChipSharp\n");     // US layout
    UsbKeyboard.Tap(UsbKey.LeftControl, UsbKey.S);  // Ctrl+S
    while (!Pin.Read(15)) { }                       // let go
    Timing.DelayMilliseconds(20);
}
```

| Class | The board is |
|---|---|
| `UsbKeyboard` | a keyboard: `Press`, `Release`, `Tap`, `Type`, and the lights the PC sets |
| `UsbMouse` | a mouse: `Move`, `Scroll`, `Press`, `Release`, `Click` |
| `UsbGamepad` | a gamepad: 16 buttons, two sticks, a direction pad |
| `UsbMidi` | a MIDI device, in and out: `NoteOn`, `NoteOff`, `ControlChange`, `TryRead`, ... |
| `UsbDisk` | a USB drive whose blocks the program serves; `UsbDrive` in `ChipSharp.Components` serves them from RAM, a card or flash |

Nothing is set up first: a program that uses a class has it. One that uses none is built exactly as before. No class
needs a heap. **None has been tried on a real board yet** ([what was checked](#what-was-checked)).

**Be careful with a program that acts on the PC.** What a keyboard types goes to whatever window has the focus. Let the
program type, move or click only when someone asks for it (a button, a command on the console), never on its own at
power-up: a board that types as soon as it is plugged in is hard to stop, and to flash again.

## Which boards

| Board | Console, and one class | All of them together |
|---|---|---|
| `pico-usb`, `rp2040-w25q128-usb`, `rp2350-zero-usb` | yes | yes |
| `bluepill-usb`, `weact-h743-usb`, `nrf52840-supermini-usb` | yes | yes |
| `blackpill-f411-usb` | yes | no: one of keyboard/mouse/gamepad, MIDI, or the drive |

The STM32F411's USB port has three endpoints beside endpoint 0 (RM0383, 22.2), and the console takes most of them. A
keyboard, a mouse and a gamepad share one endpoint, so those three fit together everywhere.

`chipsharp check` refuses the rest:

```
ChipSharp.Hardware.UsbKeyboard needs a USB port whose device classes ChipSharp runs, and the target 'uno' has none: 1 place in the top-level statements (IL_0006). Build the program for a board that has one: pico-usb, rp2040-w25q128-usb, rp2350-zero-usb, bluepill-usb, blackpill-f411-usb, weact-h743-usb or nrf52840-supermini-usb.
ChipSharp.Hardware.UsbKeyboard needs a USB port whose device classes ChipSharp runs, and the target 'pico' leaves its chip's USB port off (its console is on a UART): 1 place in the top-level statements (IL_0006). Build the program for 'pico-usb', the chip's board with its console on the USB port.
UsbMidi does not fit beside UsbKeyboard and UsbMouse on the target 'blackpill-f411-usb': its chip has 3 USB endpoints beside endpoint 0, the console's serial port takes most of them, and UsbKeyboard and UsbMouse the last: 2 places in the top-level statements (IL_003b and IL_0043). Use one of them in the program, or build it for a chip with more endpoints (pico-usb, rp2040-w25q128-usb, rp2350-zero-usb, bluepill-usb, weact-h743-usb and nrf52840-supermini-usb have room for all). UsbKeyboard, UsbMouse and UsbGamepad share one endpoint: they fit together on every one of these boards.
```

The boards whose USB socket is a serial bridge (the Uno, the Nano, most ESP32 boards) cannot do it. The ESP32-S3's own
USB controller could; ChipSharp does not drive it. The Pro Micro's console is on USB too, and has no classes yet. The
classes are the native code's alone: the interpreter has none.

## The USB ids: for testing only

The device says vendor 1209, product 0001. That is [pid.codes' test id](https://pid.codes/1209/0001/), and pid.codes'
rule is that it must not be used on any device that is redistributed, sold or manufactured. **Before you give a board
away, sell it or make more of them, get ids of your own** (pid.codes gives them to open-source projects; the USB-IF sells
vendor ids) and put them in a target file of your own beside the names the PC shows:

```json
"usb": { "vid": "...", "pid": "...", "manufacturer": "Your name", "product": "Your device" }
```

The device's version number (`bcdDevice`) says which classes it has, 1.00 to 1.31, because Windows remembers a device by
its ids and version, and would otherwise use what it learned about another program's classes.

The device has no serial number. Two boards with the same program are told apart by the port they are in.

## Keyboard

| Member | What it does |
|---|---|
| `Press(key)`, `Release(key)`, `ReleaseAll()` | Hold a key, let it go, let all go |
| `Tap(key)`, `Tap(modifier, key)` | Press a key once; a shortcut such as Ctrl+S |
| `Type(text)` | Types a string or a span of characters |
| `NumLock`, `CapsLock`, `ScrollLock` | The lights, as the PC sets them |
| `IsConnected` | True while a PC has set the device up |

- **`Type` assumes the US English (QWERTY) layout on the PC.** USB sends keys, not letters; which letter a key gives is
  the PC's choice. On another layout other letters come (on a German one Y and Z change places, and most signs are
  elsewhere). `UsbKey`'s names are the US layout's too.
- `Type` takes the printable ASCII characters, `\n` (Enter) and `\t` (Tab), and leaves `\r` out. Any other character is
  an `ArgumentException`, before a key is pressed. With Caps Lock on, letters come out in the other case.
- About 125 characters a second: the PC looks every 4 ms, and each letter is a press and a release.
- Six keys at once, beside Ctrl, Shift, Alt and Windows. A seventh is left out.
- `Tap` and `Type` of a key that `Press` holds let it go.
- When the program ends or fails, every key is let go.
- A PC's firmware set-up (BIOS) may not see it: it is not a boot keyboard.

## Mouse and gamepad

`UsbMouse.Move(x, y)` moves by that much, right and down; how far that is on the screen is the PC's choice (its pointer
speed). `Scroll(steps)` turns the wheel, up. `Press`, `Release` and `Click` take a `UsbMouseButton`: `Left`, `Right`,
`Middle`, `Back`, `Forward`.

`UsbGamepad.Press(1)` to `Press(16)` hold a button, `LeftStick(x, y)` and `RightStick(x, y)` take -127 to 127 (0 the
middle; up is negative), `DirectionPad(UsbDirection.UpRight)` turns the pad. The PC sees a plain HID gamepad; a game that
knows Xbox controllers only does not see it.

## MIDI

```csharp
UsbMidi.NoteOn(MidiNote.C4);                        // middle C; velocity 100, channel 1
UsbMidi.NoteOff(MidiNote.C4);
UsbMidi.ControlChange(MidiController.Volume, 90);
while (UsbMidi.TryRead(out var message))            // what the PC plays
{
    if (message.Kind == MidiMessageKind.NoteOn) { Console.WriteLine((int)message.Note); }
}
```

The board makes no sound: a music program on the PC does, with the board as its MIDI input.

- Channels are 1 to 16. `MidiNote.C4` is middle C, note 60; some programs call that key C3.
- A message goes at once. When the PC takes nothing, 16 wait, and a call waits 0.1 s at most, then drops its message.
- 16 messages from the PC wait for `TryRead`; the PC waits meanwhile, so none is lost.
- Channel messages only: the clock, System Exclusive and the other system messages are skipped.
- A note-on with velocity 0 is read as a `NoteOff`, as MIDI means it.
- When the program ends or fails, All Notes Off goes to each channel it played on.

## A USB drive

`UsbDrive<TDevice>` in `ChipSharp.Components` shows any block device to the PC: an SD card (`SdCard`), the flash the
program leaves free (`StorageBlocks`), an FRAM or EEPROM (`MemoryBlocks`), or RAM.

```csharp
using ChipSharp.Components;
using ChipSharp.Hardware;

var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);
card.Open();
Span<byte> sector = stackalloc byte[512];
var drive = new UsbDrive<SdCard>(card, sector);
drive.Open(writable: false);                        // the PC may read the card, not change it
while (true)
{
    drive.Poll();                                   // one block at most
}
```

| Member | What it does |
|---|---|
| `Open(writable)` | The PC sees the disk. False when the device has no blocks |
| `Poll()` | Serves one block the PC waits for, and says what happened: `None`, `Read`, `Written`, `Flush`, `Ejected` |
| `FlushFailed()` | Tells the PC that the flush it asked for did not work |
| `Close()` | Takes the disk out |

**What a PC can reach.** The device's blocks and nothing else of the chip. Every block number and length the PC sends
is checked before it is used, and the device checks again. With `writable: false` a write is refused before a byte of it
arrives. Open a drive for writing only over memory that is there to be written: `StorageBlocks` never leaves the area
[Storage](storage.md) has, which is the flash after the program, never the program's own. A `UsbDisk` program of your own
chooses where a block goes, so it has to keep to that itself.

**The PC or the program, not both.** A PC keeps what it knows of a disk in its memory. While the drive is open, leave
the files alone; a change the program makes is not seen, and may be overwritten with what the PC remembers. Take turns:

1. The program writes its files with `Fat`, then calls `Open`.
2. The PC uses the disk, and the user ejects it. `Poll` says `Ejected`.
3. The program makes a new `Fat` over the device, and reads what the PC saved.

**Call `Poll` often.** Each call serves one block. A PC shows a disk that does not answer as hung, and gives up after
some seconds. A program that ended leaves an empty drive.

**Flush.** `StorageBlocks` and `W25qBlocks` keep the last blocks written in RAM. When `Poll` says `Flush`, flush them:

```csharp
switch (drive.Poll())
{
    case UsbDriveEvent.Flush:                       // the PC asked, or wrote nothing for half a second
        if (!blocks.Flush()) { drive.FlushFailed(); }
        break;
}
```

FAT on flash has no wear levelling, and a PC writes the same few blocks often (the FAT, the directory). Use it for files
that change now and then. A PC may also write to a disk by itself (Windows keeps a `System Volume Information` there).

**A RAM disk** needs a struct over an array of the program's: `examples/pico-usb-drive` has one of 32 KB, formatted by
`Fat.Format`, with the button that opens it. A FAT volume has at least 4 blocks. The STM32F411 and the STM32H743 have no
`StorageBlocks` (their flash erases 128 KB at a time): RAM or a card there.

`UsbDisk` is the same without a device: `NextRequest` says what the PC waits for, `GiveBlock` answers a read, `TakeBlock`
and `Complete` a write. None of them waits. When the PC gives a request up, `GiveBlock` and `TakeBlock` say false, so that
a late block never lands in another's place.

## How it works

The device is one composite device: the console's two CDC interfaces first, unchanged, then the classes'. Each chip's
USB driver runs them in its interrupt; the class code is the same C files on every chip, added only to a program that
uses them (`src/ChipSharp.Runtime.Shared/chipsharp_usb_class.c`, `_hid.c`, `_midi.c`, `_disk.c`).

| Part | On the bus | Written from |
|---|---|---|
| Keyboard, mouse, gamepad | one HID interface, a report ID each, one interrupt IN endpoint of 16 bytes every 4 ms | [HID 1.11](https://www.usb.org/sites/default/files/hid1_11.pdf) 6.2.2 (report descriptor), 7.2 (requests); [HID Usage Tables 1.5](https://www.usb.org/sites/default/files/hut1_5.pdf) 4, 10, 11, 12 |
| MIDI | an AudioControl and a MIDIStreaming interface, bulk IN and OUT of 16 bytes, one cable | [USB MIDI 1.0](https://www.usb.org/sites/default/files/midi10.pdf) 4 (events), Appendix B (descriptors) |
| Drive | one Mass Storage interface, SCSI over Bulk-Only Transport, bulk IN and OUT of 64 bytes | [Bulk-Only Transport 1.0](https://www.usb.org/sites/default/files/usbmassbulk_10.pdf) 3 (requests), 5 (wrappers), 6 (the thirteen cases); [Seagate's SCSI Commands Reference, Rev. K](https://www.seagate.com/files/staticfiles/support/docs/manual/Interface%20manuals/100293068k.pdf) 3; [UFI 1.0](https://www.usb.org/sites/default/files/usbmass-ufi10.pdf) 4.10 |
| All | requests, halts, data toggles | USB 2.0, chapters 8 and 9 (in [usb_20.zip](https://www.usb.org/document-library/usb-20-specification)) |

Three things differ from those documents on purpose:

- the keyboard takes `SET_IDLE` with the duration 0 only (a report when something changes), which is what PCs send;
- the drive has no serial number, which Bulk-Only Transport 4.1.1 asks for;
- the drive answers a SCSI command it does not know with "invalid command", as SCSI says, and has the ones PCs send:
  INQUIRY, TEST UNIT READY, REQUEST SENSE, READ CAPACITY, READ FORMAT CAPACITIES, MODE SENSE, READ, WRITE, VERIFY,
  SYNCHRONIZE CACHE, START STOP UNIT, PREVENT ALLOW MEDIUM REMOVAL (each in its 6- or 10-byte form).

## What was checked

| Chip | Checked |
|---|---|
| RP2040, RP2350 | in the simulators, with a scripted USB host: every class, all of them together, and wrong requests ([Simulator](simulator.md)). On the RP2040 a writable drive over `StorageBlocks` too: the blocks the PC wrote were in the area, blocks past its end were refused, and the program's flash was unchanged |
| STM32F411, STM32H743 | in Renode, with a scripted host of the project's own: each class alone. Renode's model has no STALL and drops the data of a request to endpoint 0, so the keyboard's lights are not checked there |
| STM32F103, nRF52840 | built only: Renode has no model that fits the F103's USB, and its nRF52840 one has no OUT endpoints |

A simulator with a host written by the same hand is weak evidence for what Windows, macOS or Linux do with the device.
On a real board, look first at whether the PC lists the device without a warning; then the keyboard's `Type` in a text
editor, a note in a MIDI monitor, and a file copied to the drive, ejected, and read again after plugging in.
