using ChipSharp.Ir;

namespace ChipSharp.Abstractions;

/// <summary>Every pluggable part has a name. Target files refer to parts by these names.</summary>
public interface INamedComponent
{
    string Name { get; }
}

/// <summary>
/// Turns a whole program (TIR) into code for a family of targets:
/// "llvm" writes LLVM IR, "c" writes C, a native generator writes machine code directly.
/// </summary>
public interface ICodeGenerator : INamedComponent
{
    GeneratedCode Generate(TirModule module, TargetDescription target);
}

/// <summary>Turns generated code into a linked program, e.g. "lld", "sdcc", "xc8", "gcc-sh".</summary>
public interface IToolchain : INamedComponent
{
    LinkedBinary Build(GeneratedCode code, TargetDescription target);
}

/// <summary>Packages a linked program in the form a chip loads, e.g. "uf2", "esp-image", "ihex".</summary>
public interface IImageFormat : INamedComponent
{
    /// <summary>The file extension of the image, without the dot; the format's name unless it says another (esp: "bin").</summary>
    string Extension => Name;

    void Package(LinkedBinary binary, TargetDescription target, Stream output);

    /// <summary>
    /// Further images of the same program, each written beside the main one as <c>&lt;program&gt;.&lt;suffix&gt;.&lt;extension&gt;</c>
    /// (none for most formats). The ESP image has one: the ROM-direct image <c>chipsharp flash</c> writes.
    /// </summary>
    IReadOnlyList<ImageVariant> Variants => [];

    /// <summary>What the main image is for, when the format has <see cref="Variants"/>.</summary>
    string MainMeaning => "";

    /// <summary>
    /// <see cref="Variants"/> for <paramref name="target"/>, whose meanings may name the target's own values (the ESP
    /// image's: the flash offset the chip's ROM boots from). The build writes these.
    /// </summary>
    IReadOnlyList<ImageVariant> VariantsFor(TargetDescription target) => Variants;

    /// <summary><see cref="MainMeaning"/> for <paramref name="target"/>.</summary>
    string MainMeaningFor(TargetDescription target) => MainMeaning;

    /// <summary>Packages the variant with <paramref name="suffix"/> (one of <see cref="Variants"/>).</summary>
    void PackageVariant(string suffix, LinkedBinary binary, TargetDescription target, Stream output) =>
        throw new NotSupportedException($"The {Name} image has no variant '{suffix}'.");
}

/// <summary>An extra image of an <see cref="IImageFormat"/>: its file name suffix, what it is for, and whether <c>chipsharp flash</c> writes it.</summary>
public sealed record ImageVariant(string Suffix, string Meaning, bool Flashed);

/// <summary>
/// Puts an image onto a real board, e.g. "uf2-copy", "avrdude", "esptool", "wch-link". The target is the board's,
/// with the flasher's settings for it (avrdude's programmer and speed, the UF2 drive's name); the image is the kind
/// its "image" names (a .hex, a .uf2).
/// </summary>
public interface IFlasher : INamedComponent
{
    Task FlashAsync(string imagePath, TargetDescription target, FlashOptions options, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>
/// The small per-architecture part of the runtime: startup code, interrupt entry and atomics.
/// <see cref="INamedComponent.Name"/> is the architecture, e.g. "armv6m", matching a target's "runtime".
/// </summary>
public interface IArchRuntime : INamedComponent
{
    RuntimeSources Startup(TargetDescription target);
    RuntimeSources InterruptEntry(TargetDescription target);
    RuntimeSources Atomics(TargetDescription target);
}

/// <summary>
/// A chip runtime that has the live loader (<c>chipsharp run --live</c>): the files an interpreter firmware adds to the
/// runtime's (<see cref="IArchRuntime.Startup"/>) so that a program in bytecode can be uploaded over the console's
/// serial link and run without flashing the firmware again. They are src/ChipSharp.Runtime.Shared's chipsharp_live.h
/// and chipsharp_live.c (the protocol, the checks, the two slots) and the chip's hooks (where the program is kept, how
/// that memory is written, the console's input); the VM calls chipsharp_live_start, _program, _poll and _wait, which
/// chipsharp_live.h describes. A program built ahead of time has none of it.
/// </summary>
public interface ILiveLoaderRuntime
{
    /// <summary>The loader's files, for <paramref name="target"/>.</summary>
    RuntimeSources LiveLoader(TargetDescription target);

    /// <summary>
    /// Where the chip keeps an uploaded program and why there, for messages and the docs: "flash, two 64 KB slots after
    /// the firmware".
    /// </summary>
    string LiveStore { get; }
}

/// <summary>
/// A chip runtime that has ChipSharp.Hardware.Storage (its target's <c>"storage"</c>): the files a program that calls
/// Storage adds to the runtime's (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's
/// ChipSharp_Runtime_Storage... functions. Only such a program has them (<see cref="StorageRuntime.UsedBy"/>), so a
/// program without Storage is built from the same files as before.
/// </summary>
public interface IStorageRuntime
{
    /// <summary>The storage files, for <paramref name="target"/>.</summary>
    RuntimeSources Storage(TargetDescription target);
}

/// <summary>
/// A chip runtime with device mode, the chip as another's I2C target or SPI peripheral (ChipSharp.Hardware's I2cTarget and
/// SpiPeripheral; its target's <c>"i2cTarget"</c> and <c>"spiPeripheral"</c>): the files a program that uses one adds to
/// the runtime's (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's ChipSharp_Runtime_I2cTarget...
/// or ChipSharp_Runtime_SpiPeripheral... functions and the interrupt handlers they need. Only such a program has them
/// (<see cref="DeviceModeRuntime"/>).
/// </summary>
public interface IDeviceModeRuntime
{
    /// <summary>The files of I2cTarget, for <paramref name="target"/>.</summary>
    RuntimeSources I2cTarget(TargetDescription target);

    /// <summary>The files of SpiPeripheral, for <paramref name="target"/>.</summary>
    RuntimeSources SpiPeripheral(TargetDescription target);
}

/// <summary>
/// A chip runtime whose heap can have a region the board may not have: a PSRAM that some of the board's modules carry
/// (the ESP32-S3-DevKitC-1's, the ESP32-DevKitC's), listed in "link.heap" after the first. The runtime brings it up when
/// the heap starts and the heap takes it only when found; <c>chipsharp build</c> reports it as such.
/// </summary>
public interface IOptionalHeapRuntime
{
    /// <summary>The place in <paramref name="target"/>'s "link.heap" (1 or more) of the region it may not have; null for none.</summary>
    int? OptionalHeapRegion(TargetDescription target);
}

/// <summary>
/// A chip runtime that has ChipSharp.Hardware.ExternalFlash (its target's <c>"externalFlash"</c>): the files a program
/// that calls ExternalFlash adds to the runtime's (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's
/// ChipSharp_Runtime_ExternalFlash... functions. Only such a program has them (<see cref="ExternalFlashRuntime.UsedBy"/>),
/// so a program without ExternalFlash is built from the same files as before.
/// </summary>
public interface IExternalFlashRuntime
{
    /// <summary>The external flash's files, for <paramref name="target"/>.</summary>
    RuntimeSources ExternalFlash(TargetDescription target);
}

/// <summary>
/// A chip runtime whose USB console can have other device classes beside it (its target's <c>"usbClasses"</c>): the files
/// a program that calls UsbKeyboard, UsbMouse, UsbGamepad, UsbMidi or UsbDisk adds to the runtime's
/// (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's ChipSharp_Runtime_Usb... functions and the
/// device's descriptors. Only such a program has them (<see cref="UsbClassRuntime.UsedBy"/>), so a program with the
/// console alone is built from the same files as before.
/// </summary>
public interface IUsbClassRuntime
{
    /// <summary>The files for the classes <paramref name="classes"/> on <paramref name="target"/>.</summary>
    RuntimeSources UsbClasses(TargetDescription target, UsbClassSet classes);
}

/// <summary>
/// A chip runtime that has ChipSharp.Hardware.SdBus (its target's <c>"sdBus"</c>): the files a program that calls SdBus
/// adds to the runtime's (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's
/// ChipSharp_Runtime_SdBus... functions. Only such a program has them (<see cref="SdBusRuntime.UsedBy"/>), so a program
/// without SdBus is built from the same files as before.
/// </summary>
public interface ISdBusRuntime
{
    /// <summary>The SD bus's files, for <paramref name="target"/>.</summary>
    RuntimeSources SdBus(TargetDescription target);
}

/// <summary>
/// A chip runtime that has ChipSharp.Hardware.Can (its target's <c>"can"</c>: how many buses): the files a program that
/// calls Can adds to the runtime's (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's
/// ChipSharp_Runtime_Can... functions, beside the header every chip's CAN file shares (<see cref="CanRuntime"/>). Only such
/// a program has them (<see cref="CanRuntime.UsedBy"/>), so a program without Can is built from the same files as before.
/// </summary>
public interface ICanRuntime
{
    /// <summary>The CAN files, for <paramref name="target"/>.</summary>
    RuntimeSources Can(TargetDescription target);
}

/// <summary>
/// A chip runtime whose own Ethernet MAC runs under lwIP (its target's <c>"ethernet": true</c>: the STM32H743's, native
/// Ethernet B): the chip's files a program that calls Ethernet or Net adds to the runtime's (<see cref="IArchRuntime.Startup"/>),
/// the driver src/ChipSharp.Runtime.Shared/chipsharp_eth.h asks for, beside the Net core, ChipSharp's lwIP port and lwIP's
/// own files (<see cref="EthernetRuntime"/>). Only such a program has them, so every other is built from the same files.
/// </summary>
public interface IEthernetRuntime
{
    /// <summary>The chip's Ethernet files, for <paramref name="target"/>.</summary>
    RuntimeSources Ethernet(TargetDescription target);
}

/// <summary>
/// A chip runtime whose IEEE 802.15.4 radio runs under OpenThread without the chip maker's SDK (the nRF52840's:
/// <see cref="ThreadBuild"/>): what a program that calls ThreadNetwork adds to the runtime's files
/// (<see cref="IArchRuntime.Startup"/>): OpenThread's and mbedTLS's sources, the radio's driver, and the chip's file under
/// ChipSharp's port of OpenThread (src/ChipSharp.Runtime.Shared/chipsharp_thread_openthread.c, whose top says what it asks
/// for). Only such a program has them (<see cref="ThreadRuntime"/>).
/// </summary>
public interface IThreadRuntime
{
    /// <summary>
    /// The sources and how they are compiled, for <paramref name="target"/> (<see cref="ThreadBuild.On"/>'s copy), from the
    /// folders <paramref name="environment"/> or the tools' folder has.
    /// </summary>
    /// <exception cref="ChipSharpException">A source tree is not installed, or not the version the port is for.</exception>
    SourceLibrary Thread(TargetDescription target, Func<string, string?> environment);
}

/// <summary>
/// A chip runtime that has ChipSharp.Hardware.CameraBus (its target's <c>"camera"</c>): the files a program that calls
/// CameraBus adds to the runtime's (<see cref="IArchRuntime.Startup"/>), which define chipsharp_hardware.h's
/// ChipSharp_Runtime_CameraBus... functions. Only such a program has them (<see cref="CameraBusRuntime.UsedBy"/>), so a
/// program without a camera is built from the same files as before.
/// </summary>
public interface ICameraBusRuntime
{
    /// <summary>The camera's bus's files, for <paramref name="target"/>.</summary>
    RuntimeSources CameraBus(TargetDescription target);
}
