using System.Globalization;
using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>
/// The USB device classes a program adds to its USB port beside the console's serial port: ChipSharp.Hardware's
/// UsbKeyboard, UsbMouse and UsbGamepad (which share one HID function), UsbMidi and UsbDisk.
/// </summary>
[Flags]
public enum UsbClassSet
{
    /// <summary>None: the console alone.</summary>
    None = 0,

    /// <summary>UsbKeyboard: a HID keyboard.</summary>
    Keyboard = 1,

    /// <summary>UsbMouse: a HID mouse.</summary>
    Mouse = 2,

    /// <summary>UsbGamepad: a HID gamepad.</summary>
    Gamepad = 4,

    /// <summary>UsbMidi: a USB MIDI 1.0 cable in each direction.</summary>
    Midi = 8,

    /// <summary>UsbDisk: a mass storage drive.</summary>
    Disk = 16,

    /// <summary>The three that are reports of one HID interface.</summary>
    Hid = Keyboard | Mouse | Gamepad,
}

/// <summary>
/// The endpoints a program's classes take on a target (<see cref="UsbClassRuntime.Layout"/>): endpoint numbers, 0 for a
/// function the program does not have.
/// </summary>
/// <param name="HidIn">The HID function's interrupt IN endpoint.</param>
/// <param name="MidiIn">MIDI's bulk IN endpoint.</param>
/// <param name="MidiOut">MIDI's bulk OUT endpoint.</param>
/// <param name="DiskIn">The drive's bulk IN endpoint.</param>
/// <param name="DiskOut">The drive's bulk OUT endpoint.</param>
public sealed record UsbClassLayout(int HidIn, int MidiIn, int MidiOut, int DiskIn, int DiskOut);

/// <summary>
/// Which programs get USB classes beside the console (<see cref="IUsbClassRuntime"/>): those whose code calls a function
/// of UsbKeyboard's, UsbMouse's, UsbGamepad's, UsbMidi's or UsbDisk's, on a target whose file says
/// <c>"usbClasses": true</c> (its console is the chip's own USB port, <c>"consolePort": "usb"</c>). A build adds the
/// files of such a program only, among them the sign the shared USB code looks for (<c>__has_include</c> of
/// <see cref="HeaderFileName"/>), so every other program is compiled from exactly the files it was before.
/// <para>
/// The endpoints: the console's serial port has 1 IN, 2 OUT and 3 IN on every chip; the classes take what is left of the
/// chip's, which its file gives as <c>"usb": { "endpoints": 15 }</c>, the endpoints beside endpoint 0, each of them in
/// both directions. <c>chipsharp check</c> refuses a program whose classes need more (<see cref="Layout"/> gives null).
/// </para>
/// </summary>
public static class UsbClassRuntime
{
    /// <summary>The capability of a target that has the classes, and the guard of their functions in the contract.</summary>
    public const string Capability = "usbClasses";

    /// <summary>The setting with the number of the chip's endpoints beside endpoint 0.</summary>
    public const string EndpointsSetting = "usb.endpoints";

    /// <summary>The header that tells the shared USB code the program has classes; it declares nothing.</summary>
    public const string HeaderFileName = "chipsharp_usb_class.h";

    /// <summary>Each class with the type of ChipSharp.Hardware it is, whose runtime functions start with the same name.</summary>
    public static IReadOnlyList<(UsbClassSet Class, string Hardware, string FunctionPrefix)> Classes { get; } =
    [
        (UsbClassSet.Keyboard, "ChipSharp.Hardware.UsbKeyboard", "ChipSharp.Runtime.UsbKeyboard"),
        (UsbClassSet.Mouse, "ChipSharp.Hardware.UsbMouse", "ChipSharp.Runtime.UsbMouse"),
        (UsbClassSet.Gamepad, "ChipSharp.Hardware.UsbGamepad", "ChipSharp.Runtime.UsbGamepad"),
        (UsbClassSet.Midi, "ChipSharp.Hardware.UsbMidi", "ChipSharp.Runtime.UsbMidi"),
        (UsbClassSet.Disk, "ChipSharp.Hardware.UsbDisk", "ChipSharp.Runtime.UsbDisk"),
    ];

    /// <summary>
    /// A board of <paramref name="target"/>'s chip that has the classes, as the chip's file names it
    /// (<c>"usb": { "board": "pico-usb" }</c>), for a board that leaves the chip's USB port off; null when the chip has none.
    /// </summary>
    public static string? BoardWithThem(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Setting("usb.board");
    }

    /// <summary>The classes <paramref name="module"/> calls a function of.</summary>
    public static UsbClassSet UsedBy(TirModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var used = UsbClassSet.None;
        foreach (var function in module.Functions.Where(function => function.Kind == TirFunctionKind.External))
        {
            foreach (var (kind, _, prefix) in Classes)
            {
                used |= function.Name.StartsWith(prefix, StringComparison.Ordinal) ? kind : UsbClassSet.None;
            }
        }

        return used;
    }

    /// <summary>
    /// The files <paramref name="runtime"/> has for the classes <paramref name="module"/> uses on
    /// <paramref name="target"/>; none for a program that uses none, or a target without them.
    /// </summary>
    /// <exception cref="ChipSharpException">The chip has too few endpoints for them (<c>chipsharp check</c> says it first).</exception>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TirModule module, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        return runtime is IUsbClassRuntime usb && HardwareContract.Has(target, Capability) && UsedBy(module) is var used
            && used != UsbClassSet.None
                ? usb.UsbClasses(target, used).Files
                : [];
    }

    /// <summary>The chip's endpoints beside endpoint 0, each in both directions (<see cref="EndpointsSetting"/>).</summary>
    /// <exception cref="ChipSharpException">The setting is missing, or not a number from 3 to 15.</exception>
    public static int Endpoints(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return int.TryParse(target.Setting(EndpointsSetting), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && count is >= 3 and <= 15
                ? count
                : throw new ChipSharpException($"Target '{target.Name}': \"{EndpointsSetting}\" must be the number of the " +
                    "chip's USB endpoints beside endpoint 0, 3 to 15, on a target with \"usbClasses\": true.");
    }

    /// <summary>
    /// The endpoints of <paramref name="classes"/> on <paramref name="target"/>, or null when it has too few: endpoints
    /// from 4 on in the order HID, MIDI, drive, one number for both directions of a function; and where the chip ends
    /// before (the STM32F411's 3), what the console leaves of 1 to 3: 2 IN, 1 OUT and 3 OUT.
    /// </summary>
    public static UsbClassLayout? Layout(TargetDescription target, UsbClassSet classes)
    {
        var count = Endpoints(target);
        var free = Enumerable.Range(4, count - 3).ToList();
        var inputs = new List<int>([.. free, 2]);
        var outputs = new List<int>([.. free, 1, 3]);
        int hidIn = 0, midiIn = 0, midiOut = 0, diskIn = 0, diskOut = 0;
        if ((classes & UsbClassSet.Hid) != 0 && !Take(inputs, 0, out hidIn))
        {
            return null;
        }

        if ((classes & UsbClassSet.Midi) != 0 && !(Take(inputs, 0, out midiIn) && Take(outputs, midiIn, out midiOut)))
        {
            return null;
        }

        if ((classes & UsbClassSet.Disk) != 0 && !(Take(inputs, 0, out diskIn) && Take(outputs, diskIn, out diskOut)))
        {
            return null;
        }

        return new UsbClassLayout(hidIn, midiIn, midiOut, diskIn, diskOut);
    }

    /// <summary>The first endpoint left, or <paramref name="like"/> when it is among them; false when none is.</summary>
    private static bool Take(List<int> left, int like, out int endpoint)
    {
        endpoint = left.Contains(like) ? like : left.FirstOrDefault();
        return left.Remove(endpoint);
    }
}
