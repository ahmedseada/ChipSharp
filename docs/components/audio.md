# Audio parts

Two parts in `ChipSharp.Components` on ChipSharp.Hardware's I2S bus ([I2S audio](../hardware/i2s.md)): a microphone
and an amplifier. Each is a small struct with no heap; `new` starts the chip's I2S bus for it (`I2s.Open`), and the
chip moves the samples itself, with DMA, while the program does other things. They run where `I2s` does: the ESP32 and
the ESP32-S3 (two buses: a microphone on one and an amplifier on the other at once) and the RP2040 and the RP2350 (one
bus: one part at a time, or both on one bus through `I2s` itself, `dataIn` and `dataOut` together).

| Part | What it is | Talks |
|---|---|---|
| `Inmp441` | TDK InvenSense's INMP441, a MEMS microphone with an I2S output (its breakout: VDD, GND, SCK, WS, SD, L/R) | 24-bit samples in 32-bit slots, 8 to 50 kHz |
| `Max98357a` | Analog Devices' (Maxim's) MAX98357A, a 3 W class-D amplifier with an I2S input (its breakout: LRC, BCLK, DIN, GAIN, SD, GND, VIN) and a 4 to 8 Ohm speaker | 16-bit samples, 8 to 96 kHz |

## INMP441 microphone

```csharp
var mic = new Inmp441(bus: 0, sck: 26, ws: 27, sd: 28);              // L/R to GND, 16 kHz
Span<int> sound = stackalloc int[256];                               // 16 ms
mic.Read(sound);                                                     // each -8388608 to 8388607
Console.WriteLine($"{Inmp441.Rms(sound)} {Inmp441.Peak(sound)}");    // how loud, on the same scale
var level = mic.Level(sound);                                        // reads, then the RMS
var other = new Inmp441(bus: 1, sck: 4, ws: 5, sd: 6, Inmp441Channel.Right, sampleRate: 48_000);  // L/R to VDD
```

| Member | What it does |
|---|---|
| `new Inmp441(bus, sck, ws, sd, channel, sampleRate)` | Starts the bus for the microphone: 32-bit slots, receiving its slot only. `channel` is how its L/R pin is wired: `Inmp441Channel.Left` (to GND, the default) or `Right` (to VDD). `sampleRate` 8_000 to 50_000 (16_000 by default) |
| `Read(Span<int>)` | The next samples, the oldest first, each the microphone's 24-bit value (-8388608 to 8388607); waits until that many have arrived |
| `Level(Span<int>)` | Reads the span's length of samples into it and returns their RMS |
| `Available` | How many samples wait; does not wait |
| `Inmp441.Peak(samples)`, `Inmp441.Rms(samples)` | The largest magnitude, and the root mean square, 0 to 8388608: whole numbers, no floating point, no heap; they run on .NET too |

**How it talks** (TDK InvenSense's datasheet DS-INMP441-00, "I2S Data Interface"): a slave of the bus, 64 SCK cycles a
frame, SCK 0.5 to 3.2 MHz (7.8 to 50 kHz). In the slot its L/R pin picks it sends a 24-bit two's-complement sample, the
most significant bit first, one SCK after WS changes, then leaves SD at rest for the other 8 bits and the other slot;
`Read` keeps each slot's top 24 bits. Its datasheet asks for 100 kOhm from SD to GND, which most breakouts have. At
power-up and whenever SCK has stopped it sends zeros for its start-up (2^18 SCK cycles: about a quarter of a second at
16 kHz). Its high-pass filter keeps silence near 0; a voice at arm's length is an RMS of a few thousand.

**Two microphones** on one bus, one with L/R to GND and one to VDD, share SCK, WS and SD: open the bus with
`I2s.Open(..., bits: 32, I2sChannels.Stereo)` and each frame's left and right samples are the two microphones'
(`sample >> 8` each for the 24-bit value).

## MAX98357A amplifier

```csharp
var amp = new Max98357a(bus: 0, bclk: 26, lrclk: 27, din: 22, sampleRate: 16_000, sd: 21);
amp.Tone(Note.A4, milliseconds: 500, volume: 4000);   // a square wave at 440 Hz
amp.Silence(100);                                     // a pause
amp.Write(samples);                                   // a ReadOnlySpan<short>: the sound itself
amp.Mute();                                           // SD low: the amplifier off
amp.Unmute();
```

| Member | What it does |
|---|---|
| `new Max98357a(bus, bclk, lrclk, din, sampleRate, sd)` | Starts the bus for the amplifier: 16-bit slots, sending only, each sample in both slots. `sampleRate` 8_000 to 96_000 (16_000 by default); `sd` the pin on its SD, driven high (on), or -1 (the default) for SD left to the breakout |
| `Write(ReadOnlySpan<short>)` | Plays the samples after what was written before; waits while the bus's ring is full |
| `Tone(hertz, milliseconds, volume)` | A square wave between +volume and -volume (0 to 32767) for that long; `Note`'s pitches suit (`Note.C5`) |
| `Silence(milliseconds)` | That long of silence after what was written |
| `Mute()`, `Unmute()` | SD low (off, under 1 uA) and high again; nothing without an SD pin |
| `Bus`, `SampleRate` | The bus and the rate it was made with |

**How it listens** (MAX98357A/MAX98357B datasheet, 19-7258, "Digital Audio Interface"): a slave of the bus, 32, 48 or
64 BCLK cycles a frame at 8 to 96 kHz, the data one BCLK after LRCLK changes (the MAX98357A: I2S; the MAX98357B is
left-justified and does not suit). Every sample goes in both slots, so it plays at full level whichever the amplifier
takes.

**SD** (SD_MODE, its Table 5) is shutdown and channel select by its voltage: below 0.16 V off, 0.16 to 0.77 V (left +
right) / 2, 0.77 to 1.4 V the right, above 1.4 V the left. The breakout's resistor to VIN picks the mix; a pin driven
high picks the left, which holds the sample. **GAIN** (its Table 8) is wired, not driven: 100 kOhm to GND 15 dB, GND
12 dB, unconnected 9 dB (as sold), VDD 6 dB, 100 kOhm to VDD 3 dB. Start with small volumes (a few thousand) and turn
up: at 9 dB full scale is about 2.5 V peak on the speaker.

What was written plays once and then silence follows, the clocks running; on the ESP32s that silence needs the program
to go on calling `I2s` (any method of the amplifier will do) or to `Mute` or `I2s.Close` it
([I2S audio](../hardware/i2s.md#the-rings)).

## Wiring on the boards

| Part pin | ESP32-S3 (`esp32s3-devkitc`, `esp32s3-n16r8`) | Raspberry Pi Pico (`pico`) |
|---|---|---|
| INMP441 SCK / MAX98357A BCLK | GPIO 4 | GPIO 26 |
| INMP441 WS / MAX98357A LRC | GPIO 5 | GPIO 27 (on the RP2040 WS is the GPIO after SCK) |
| INMP441 SD | GPIO 6 | GPIO 14 |
| MAX98357A DIN | GPIO 7 | GPIO 15 |
| MAX98357A SD (optional) | GPIO 8 | GPIO 16 |
| INMP441 L/R | GND (left) | GND (left) |
| VDD / VIN, GND | 3V3 (INMP441: 1.8 to 3.3 V); MAX98357A VIN 3.3 or 5 V | 3V3(OUT); MAX98357A VIN from VBUS (5 V) for more power |

On the ESP32-S3 the INMP441 and the MAX98357A may each have a bus of their own (bus 0 and bus 1, any pins but GPIO
26-32); on the Pico one part at a time on its one bus, or both through `I2s.Open` with `dataIn` and `dataOut`.

**How they are proven, so far:** `Inmp441.Peak` and `Rms` are whole-number C# that runs on .NET; both parts pass
`chipsharp check` and build for `esp32-devkitc`, `esp32s3-devkitc`, `esp32s3-n16r8`, `pico` and `rp2350-zero`, and are
refused on the Uno; on the Pico in rp2040js, with tools/rp2040-sim's INMP441 and MAX98357A (`--i2s`), the microphone's
sine is read back bit for bit and the amplifier hears the tones at their pitch. Not yet tried on a real board.
