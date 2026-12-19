# Padauk next cores: the research's scratch programs, stack meter and reference hashes

Copied 2026-12-19 from the laptop's scratch folder (`...\scratchpad\padauk-cores\`) for `padauk-cores-handoff.md`.
Each program was a console project (`<OutputType>Exe</OutputType>`, net10.0) referencing ChipSharp.Hardware, built
with `chipsharp build <dll> -t <board> --no-cache`. `SoftFade2` and `TinyLights2` are the two new tiny examples the
handoff proposes (`examples/padauk-soft-fade`, `examples/padauk-tiny-lights`). Note: since the console merged, PA7 is
the console's pin; TinyLights2 drives it as a plain pin (it never writes to the console), which is allowed.

## Programs

### ButtonPoll

```csharp
using ChipSharp.Hardware;
const int Led = 4, Button = 0;
Pin.Output(Led);
Pin.Input(Button, Pull.Up);
while (true)
{
    Pin.Write(Led, !Pin.Read(Button));
}
```

### Empty

```csharp
class Program { static void Main() { } }
```

### FadeByte

```csharp
using ChipSharp.Hardware;
const int Led = 3;
Pwm.Output(Led, 1000);
byte step = 0;
bool up = true;
while (true)
{
    Pwm.PulseMicroseconds(Led, step * 20);
    Timing.DelayMilliseconds(20);
    if (up) { step++; if (step == 50) up = false; }
    else { step--; if (step == 0) up = true; }
}
```

### FadeLoop

```csharp
using ChipSharp.Hardware;
const int Led = 3;
Pwm.Output(Led, 1000);
while (true)
{
    for (int pulse = 0; pulse < 1000; pulse += 20) { Pwm.PulseMicroseconds(Led, pulse); Timing.DelayMilliseconds(20); }
    for (int pulse = 1000; pulse > 0; pulse -= 20) { Pwm.PulseMicroseconds(Led, pulse); Timing.DelayMilliseconds(20); }
}
```

### FadeShift

```csharp
using ChipSharp.Hardware;
const int Led = 3;
Pwm.Output(Led, 1000);
int pulse = 0, step = 16;
while (true)
{
    Pwm.PulseMicroseconds(Led, pulse);
    Timing.DelayMilliseconds(16);
    pulse += step;
    if (pulse >= 992 || pulse <= 0) step = -step;
}
```

### SoftBlink

```csharp
using ChipSharp.Hardware;
// blink with a busy loop: no T16 delay
Pin.Output(4);
while (true)
{
    Pin.Toggle(4);
    Timing.DelayMicroseconds(1000);
}
```

### SoftFade

```csharp
using ChipSharp.Hardware;
// a fade without a timer: the LED on for "level" of 16 slices of 1 ms, off for the rest
const int Led = 3;
Pin.Output(Led);
while (true)
{
    for (int level = 0; level <= 16; level++) Show(level);
    for (int level = 16; level >= 0; level--) Show(level);
}
static void Show(int level)
{
    for (int repeat = 0; repeat < 2; repeat++)
    {
        for (int slice = 0; slice < 16; slice++)
        {
            Pin.Write(3, slice < level);
            Timing.DelayMicroseconds(1000);
        }
    }
}
```

### SoftFade2

```csharp
using ChipSharp.Hardware;
// a fade by hand: each round of 16 slices of 0.5 ms (8 ms, 125 rounds a second), the LED on for "level" of them
const int Led = 3;
Pin.Output(Led);
byte level = 0, rounds = 0;
bool up = true;
while (true)
{
    for (byte slice = 0; slice < 16; slice++)
    {
        Pin.Write(Led, slice < level);
        Timing.DelayMicroseconds(500);
    }
    if (++rounds == 4)
    {
        rounds = 0;
        if (up) { if (++level == 16) up = false; }
        else if (--level == 0) up = true;
    }
}
```

### TinyFade

```csharp
using ChipSharp.Hardware;
const int Led = 3;
Pwm.Output(Led, 1000);
while (true)
{
    for (int pulse = 0; pulse < 1000; pulse += 50) { Pwm.PulseMicroseconds(Led, pulse); Timing.DelayMilliseconds(20); }
    for (int pulse = 1000; pulse > 0; pulse -= 50) { Pwm.PulseMicroseconds(Led, pulse); Timing.DelayMilliseconds(20); }
}
```

### TinyLights

```csharp
using ChipSharp.Hardware;
// a tiny state machine: red, green, yellow on PA3, PA6, PA7; a press on PA0 (polled) skips to the next light
const int Red = 3, Yellow = 7, Green = 6, Button = 0;
Pin.Output(Red); Pin.Output(Yellow); Pin.Output(Green);
Pin.Input(Button, Pull.Up);
byte state = 0;
while (true)
{
    Pin.Write(Red, state == 0);
    Pin.Write(Green, state == 1);
    Pin.Write(Yellow, state == 2);
    for (int i = 0; i < 100 && Pin.Read(Button); i++) Timing.DelayMilliseconds(10);
    state = (byte)(state == 2 ? 0 : state + 1);
}
```

### TinyLights2

```csharp
using ChipSharp.Hardware;
// a tiny traffic light: red, green, yellow on PA3, PA6, PA7, each for about a second; a press on PA0 (to GND) ends
// the light early. A state machine in one byte, the button read each 10 ms (no interrupt)
const int Red = 3, Green = 6, Yellow = 7, Button = 0;
Pin.Output(Red);
Pin.Output(Green);
Pin.Output(Yellow);
Pin.Input(Button, Pull.Up);
byte state = 0;
while (true)
{
    Pin.Write(Red, state == 0);
    Pin.Write(Green, state == 1);
    Pin.Write(Yellow, state == 2);
    for (byte tick = 0; tick < 100; tick++)
    {
        Timing.DelayMilliseconds(10);
        if (!Pin.Read(Button)) break;
    }
    state++;
    if (state == 3) state = 0;
}
```

### ToggleOnly

```csharp
using ChipSharp.Hardware;
Pin.Output(4);
while (true)
{
    Pin.Toggle(4);
}
```

## tools/StackMeter

Runs an image in the repo's built chipsim.dll (the PDK14 models) with a hook on every instruction and reports the
deepest stack (handoff section 11.2). Its HintPaths point at the laptop's checkout (`D:\Projects\ChipSharp`): change them to
yours, after a Release build of `src\ChipSharp.Simulators`.

### StackMeter.csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="chipsim"><HintPath>D:\Projects\ChipSharp\src\ChipSharp.Simulators\bin\Release\net10.0\chipsim.dll</HintPath></Reference>
    <Reference Include="ChipSharp.Abstractions"><HintPath>D:\Projects\ChipSharp\src\ChipSharp.Simulators\bin\Release\net10.0\ChipSharp.Abstractions.dll</HintPath></Reference>
  </ItemGroup>
</Project>
```

### Program.cs

```csharp
// StackMeter <chip> <image.ihx> <ms> <stackStart> [press-every-ms]: runs the image in ChipSharp's PDK14 chip model and
// reports the deepest stack: Main's (with interrupts on) plus the deepest interrupt, an upper bound.
using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;

var model = args[0] switch
{
    "pfs154" => Pdk14Models.Pfs154, "pms152" => Pdk14Models.Pms152, "pms154c" => Pdk14Models.Pms154c,
    _ => throw new ArgumentException(args[0]),
};
var chip = Pdk14Chip.Load(model, args[1]);
var ms = double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
var stackStart = int.Parse(args[3]);
int maxAll = 0, maxMainOn = 0, isrDepth = 0, entry = -1, isrs = 0;
bool inIsr = false;
var hooks = new Dictionary<int, Action<SimulatedChip>>();
for (var a = 0; a < 4096; a += 2)
{
    var address = a;
    hooks[a] = c =>
    {
        var cpu = ((Pdk14Chip)c).Cpu;
        int sp = cpu.Sp;
        if (address == 0x20 && !inIsr) { inIsr = true; entry = sp - 2; isrs++; }
        else if (inIsr && sp <= entry) inIsr = false;
        maxAll = Math.Max(maxAll, sp);
        if (inIsr) isrDepth = Math.Max(isrDepth, sp - entry);
        else if (cpu.InterruptsEnabled) maxMainOn = Math.Max(maxMainOn, sp);
    };
}
chip.Hooks = hooks;
if (args.Length > 4)
{
    var every = (long)(double.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture) * SimulatedChip.TicksPerSecond / 1000);
    var port = chip.Port('A')!;
    for (long t = every, i = 0; t < ms * SimulatedChip.TicksPerSecond / 1000; t += every, i++)
    {
        var high = i % 2 == 1;
        chip.At(t, () => port.DriveFromOutside(0, high), external: true);
    }
}
chip.Run((long)(ms * SimulatedChip.TicksPerSecond / 1000));
var worst = Math.Max(maxAll, maxMainOn + isrDepth);
Console.WriteLine($"stop={chip.StopReason ?? "time"} failed={chip.Failed} isrs={isrs} maxSP={maxAll} mainOnSP={maxMainOn} isrDepth={isrDepth} " +
    $"observed={maxAll - stackStart} worstBound={worst - stackStart} (stack from {stackStart})");
```

## Reference hashes (main 8eb5ad9b; unchanged on 0bc4e040)

`chipsharp build <dll> -t <board> --no-cache` with SDCC 4.6.0; SHA-256 of the .hex and the memory report.

| Board | Program | SHA-256 | Report |
|---|---|---|---|
| `pfs154-bare` | padauk-blink | `50db931f2535f400d12e5e046d1c39d5b8009319306041ce8953fc0b9f1f6011` | program 266 words of 2016 words (13.2%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs154-bare` | padauk-button | `c5cce91b7b542fbfc70c7b9c442303e6696c512a83ee6ac4f66692a9e4af7659` | program 425 words of 2016 words (21.1%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs154-bare` | padauk-timer-blink | `dc49a792e8a3b6acc644246d0582bd63db9d7c3c98976250cfcc8df373848b3c` | program 602 words of 2016 words (29.9%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs154-bare` | padauk-pwm-fade | `f9711abb25b4e5bae8a568f2ef4d8fc9b6224f613c06b1948d22a164f7916b33` | program 868 words of 2016 words (43.1%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs154-bare` | padauk-traffic-light | `c06f79ebcfbc1846f14f8c614417c7ee2297896506cb6e732005ad3978ebd1d4` | program 1422 words of 2016 words (70.5%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs154-bare` | Empty | `2a83bcd004e59994a3f2c9fed0a5409f2e8d56f8308d6369b61baffd0f800949` | program 112 words of 2016 words (5.6%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs172-bare` | padauk-blink | `4cb41431c68102fcf900f477384633b5f05233cbab76bf0f37f44571d5e53ae1` | program 268 words of 2016 words (13.3%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs172-bare` | padauk-button | `3887e717a574ee113a1f5a59e3fc3cf508d2b1bb8afc3b06a9e7d6603c1e0a62` | program 427 words of 2016 words (21.2%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs172-bare` | padauk-timer-blink | `e3465ec6d40268c3d665c99a97ffe5037eebe2c465bc62241f90d96c52546268` | program 604 words of 2016 words (30.0%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs172-bare` | padauk-pwm-fade | `940074e5e96652f9b4f45b8929f6451200965759efefdc0c8708d16e86e4049b` | program 870 words of 2016 words (43.2%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs172-bare` | padauk-traffic-light | `2b109aa3b90e5b3be2a617fe02b743302a1992dec3e969f5794f6fc7ddd5587a` | program 1424 words of 2016 words (70.6%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs172-bare` | Empty | `630bf6da7bb120ca60683022097968fa15598f9a718b1df5c4c12c177780002d` | program 114 words of 2016 words (5.7%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs122-bare` | padauk-blink | `4cb41431c68102fcf900f477384633b5f05233cbab76bf0f37f44571d5e53ae1` | program 268 words of 2016 words (13.3%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs122-bare` | padauk-button | `3887e717a574ee113a1f5a59e3fc3cf508d2b1bb8afc3b06a9e7d6603c1e0a62` | program 427 words of 2016 words (21.2%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs122-bare` | padauk-timer-blink | `e3465ec6d40268c3d665c99a97ffe5037eebe2c465bc62241f90d96c52546268` | program 604 words of 2016 words (30.0%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs122-bare` | padauk-pwm-fade | `940074e5e96652f9b4f45b8929f6451200965759efefdc0c8708d16e86e4049b` | program 870 words of 2016 words (43.2%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs122-bare` | padauk-traffic-light | `2b109aa3b90e5b3be2a617fe02b743302a1992dec3e969f5794f6fc7ddd5587a` | program 1424 words of 2016 words (70.6%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved) |
| `pfs122-bare` | Empty | `630bf6da7bb120ca60683022097968fa15598f9a718b1df5c4c12c177780002d` | program 114 words of 2016 words (5.7%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms154c-bare` | padauk-blink | `3128147e7623588f5d6efc8cd5eed72e8b711cdaaeca27d99c8538e6ef2c1aad` | program 264 words of 2024 words (13.0%), RAM 9 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms154c-bare` | padauk-button | `6fdb3d0d5fff8cee074d8e18525362b702e9695d578e3adf70ed45bac0322d3c` | program 423 words of 2024 words (20.9%), RAM 12 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms154c-bare` | padauk-timer-blink | `4e1af90a39df48a986aaed43f23045da85191ebaca064f07f627bd58a0da0d2f` | program 600 words of 2024 words (29.6%), RAM 23 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms154c-bare` | padauk-pwm-fade | `d2d0699c9fcd52c1f07764b7aa42f9bcd4360ac9da1a21e3cb8bb1ef7db4bcf2` | program 866 words of 2024 words (42.8%), RAM 47 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms154c-bare` | padauk-traffic-light | `803edbbaad249384c4725166d48a3d9c7b6b5bc472084e9b60174019560d734e` | program 1420 words of 2024 words (70.2%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms154c-bare` | Empty | `2bfe2cf31d812e4a13d6acb7c2a16542ab577e26bbef7eb88d19bd2473f2d54f` | program 110 words of 2024 words (5.4%), RAM 3 bytes of 128 bytes (stack 48 bytes reserved) |
| `pms171b-bare` | padauk-blink | `476b843858330078709df27af56b0ec94085286a9dbea5a2f3b719bed3f7496d` | program 266 words of 1512 words (17.6%), RAM 9 bytes of 96 bytes (stack 48 bytes reserved) |
| `pms171b-bare` | padauk-button | `352bbab9de1527973e23d30a58b48a6ef2ea359aad33fc7be729a91479a64670` | program 425 words of 1512 words (28.1%), RAM 12 bytes of 96 bytes (stack 48 bytes reserved) |
| `pms171b-bare` | padauk-timer-blink | `66ca7a46d7173de832f86d493a682af6e227b6770a7ac849aa816cc12695359c` | program 602 words of 1512 words (39.8%), RAM 23 bytes of 96 bytes (stack 48 bytes reserved) |
| `pms171b-bare` | padauk-pwm-fade | `2f1bb4e340f30260b0f0842d218a455822e145fce10938c4c8b7b48abce4b1b7` | program 868 words of 1512 words (57.4%), RAM 47 bytes of 96 bytes (stack 48 bytes reserved) |
| `pms171b-bare` | padauk-traffic-light | NO IMAGE | error: PadaukTrafficLight does not fit in target 'pms171b-bare': its variables (72 bytes) and the |
| `pms171b-bare` | Empty | `3cc4ba800e7787d7e45e11ad20887d4b406b6a5c7dcd9672b9380a1208404879` | program 112 words of 1512 words (7.4%), RAM 3 bytes of 96 bytes (stack 48 bytes reserved) |
| `pms152-bare` | padauk-blink | `476b843858330078709df27af56b0ec94085286a9dbea5a2f3b719bed3f7496d` | program 266 words of 1254 words (21.2%), RAM 9 bytes of 80 bytes (stack 48 bytes reserved) |
| `pms152-bare` | padauk-button | `352bbab9de1527973e23d30a58b48a6ef2ea359aad33fc7be729a91479a64670` | program 425 words of 1254 words (33.9%), RAM 12 bytes of 80 bytes (stack 48 bytes reserved) |
| `pms152-bare` | padauk-timer-blink | `349a1271da860dbcc9e2671afbb86cc2b3be0939bbc7e4047b090add57e87c9d` | program 602 words of 1254 words (48.0%), RAM 23 bytes of 80 bytes (stack 48 bytes reserved) |
| `pms152-bare` | padauk-pwm-fade | NO IMAGE | error: PadaukPwmFade does not fit in target 'pms152-bare': its variables (45 bytes) and the stack (48 |
| `pms152-bare` | padauk-traffic-light | NO IMAGE | error: PadaukTrafficLight does not fit in target 'pms152-bare': its code, constants and the starting |
| `pms152-bare` | Empty | `3cc4ba800e7787d7e45e11ad20887d4b406b6a5c7dcd9672b9380a1208404879` | program 112 words of 1254 words (8.9%), RAM 3 bytes of 80 bytes (stack 48 bytes reserved) |
