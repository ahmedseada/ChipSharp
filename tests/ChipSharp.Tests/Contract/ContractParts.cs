using ChipSharp.Abstractions;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The files a build adds to a chip runtime's only for a program that uses a part of the contract (the serial line
/// control, the USB classes, device mode, the SD bus, CAN, the camera's bus), as the tests that link every function of a
/// target's contract with its runtime need them all: each part's files when the target has it (its guard) and the
/// runtime has them (its interface), each file once.
/// </summary>
internal static class ContractParts
{
    /// <summary>The USB classes' function prefixes in the contract, by class.</summary>
    public static IReadOnlyList<(UsbClassSet Classes, string Prefix)> UsbFunctions { get; } =
    [
        (UsbClassSet.Keyboard, "ChipSharp_Runtime_UsbKeyboard"),
        (UsbClassSet.Mouse, "ChipSharp_Runtime_UsbMouse"),
        (UsbClassSet.Gamepad, "ChipSharp_Runtime_UsbGamepad"),
        (UsbClassSet.Midi, "ChipSharp_Runtime_UsbMidi"),
        (UsbClassSet.Disk, "ChipSharp_Runtime_UsbDisk"),
    ];

    /// <summary>
    /// The files of every optional part <paramref name="target"/> and <paramref name="runtime"/> have; the USB classes
    /// <paramref name="classes"/> (all five when null: a chip with too few endpoints for them, the STM32F411, is linked
    /// a class group at a time, <see cref="UsbClassGroups"/>).
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TargetDescription target, UsbClassSet? classes = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(target);
        var files = new List<GeneratedFile>();
        if (HardwareContract.Has(target, "uartLine"))
        {
            files.AddRange(UartLineRuntime.Files);
        }

        if (runtime is IUsbClassRuntime usb && HardwareContract.Has(target, UsbClassRuntime.Capability))
        {
            files.AddRange(usb.UsbClasses(target, classes ?? (UsbClassSet.Hid | UsbClassSet.Midi | UsbClassSet.Disk)).Files);
        }

        if (runtime is IDeviceModeRuntime device)
        {
            if (HardwareContract.Has(target, DeviceModeRuntime.I2cTargetCapability))
            {
                files.AddRange(device.I2cTarget(target).Files);
            }

            if (HardwareContract.Has(target, DeviceModeRuntime.SpiPeripheralCapability))
            {
                files.AddRange(device.SpiPeripheral(target).Files);
            }
        }

        if (runtime is ISdBusRuntime sd && HardwareContract.Has(target, "sdBus"))
        {
            files.AddRange(sd.SdBus(target).Files);
        }

        if (runtime is ICanRuntime can && HardwareContract.Has(target, "can") && !Refused(runtime, target).Contains("can"))
        {
            files.Add(CanHeader.Value);
            files.AddRange(can.Can(target).Files);
        }

        if (runtime is ICameraBusRuntime camera && HardwareContract.Has(target, "camera"))
        {
            files.AddRange(camera.CameraBus(target).Files);
        }

        return [.. files.DistinctBy(file => file.FileName)];
    }

    /// <summary>
    /// The USB class sets a link of <paramref name="target"/>'s whole contract takes: all five at once where the chip's
    /// endpoints hold them (<see cref="UsbClassRuntime.Layout"/>), else the HID function, MIDI and the drive one at a time
    /// (the STM32F411's three endpoints beside endpoint 0 hold one function beside the console); none without classes.
    /// </summary>
    public static IReadOnlyList<UsbClassSet> UsbClassGroups(TargetDescription target)
    {
        if (!HardwareContract.Has(target, UsbClassRuntime.Capability))
        {
            return [UsbClassSet.None];
        }

        var all = UsbClassSet.Hid | UsbClassSet.Midi | UsbClassSet.Disk;
        return UsbClassRuntime.Layout(target, all) is not null ? [all] : [UsbClassSet.Hid, UsbClassSet.Midi, UsbClassSet.Disk];
    }

    /// <summary>
    /// The guards of the parts <paramref name="target"/> has whose files <paramref name="runtime"/> refuses for it, as
    /// chipsharp check refuses them first: CAN on bluepill-usb, whose bxCAN shares its SRAM with the USB console's.
    /// </summary>
    public static IReadOnlyList<string> Refused(IArchRuntime runtime, TargetDescription target)
    {
        if (runtime is ICanRuntime can && HardwareContract.Has(target, "can"))
        {
            try
            {
                _ = can.Can(target);
            }
            catch (ChipSharpException)
            {
                return ["can"];
            }
        }

        return [];
    }

    /// <summary>True when the contract function <paramref name="name"/> belongs to a USB class outside <paramref name="classes"/>.</summary>
    public static bool OtherUsbClass(string name, UsbClassSet classes) =>
        UsbFunctions.Any(f => name.StartsWith(f.Prefix, StringComparison.Ordinal) && (classes & f.Classes) == 0);

    /// <summary>src/ChipSharp.Runtime.Shared's chipsharp_can.h, which a program that uses Can has beside the chip's CAN files.</summary>
    private static readonly Lazy<GeneratedFile> CanHeader = new(() =>
    {
        using var stream = typeof(CanRuntime).Assembly.GetManifestResourceStream(CanRuntime.HeaderFileName)
            ?? throw new InvalidOperationException($"{CanRuntime.HeaderFileName} is not in ChipSharp.Abstractions.");
        using var reader = new StreamReader(stream);
        return new GeneratedFile(CanRuntime.HeaderFileName, reader.ReadToEnd());
    });
}
