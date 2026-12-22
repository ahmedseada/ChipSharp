namespace ChipSharp.Flasher.StLink;

/// <summary>
/// An Arm chip on a debug probe's SWD wires, as the STM32 code (<see cref="StmFlash"/>, <see cref="CortexM"/>,
/// <see cref="StmSession"/>) drives it, whatever the probe: its memory read and written 32 bits at a time (and 16 bits
/// at a time, as an STM32F1's flash takes), its reset pin, and what the probe calls a failed access. An ST-LINK is one
/// (<see cref="StLinkTarget"/>, over <see cref="StLinkClient"/>); a CMSIS-DAP probe driving the chip's debug port
/// itself is another (the flasher "cmsis-dap"). A failure of the probe's USB comes through as a
/// <see cref="Usb.UsbException"/>; an access the chip or the probe refused throws an exception of the probe's own,
/// which <see cref="Failure"/> says the kind of.
/// </summary>
internal interface IArmTarget
{
    /// <summary>What messages call the probe: "ST-LINK", "CMSIS-DAP probe".</summary>
    string ProbeName { get; }

    /// <summary>
    /// The most bytes the flash code writes in one go with <see cref="Write32"/> before it checks the flash controller
    /// (an STM32F4's block): 1 KB, the span over which a MEM-AP's address increment is guaranteed (ADIv5).
    /// </summary>
    int MaxTransfer { get; }

    /// <summary>The most bytes the flash code writes in one go with <see cref="Write16"/> (an STM32F1's block).</summary>
    int MaxWrite16 { get; }

    /// <summary>A 32-bit word of the chip's memory: a debug, system or peripheral register.</summary>
    uint ReadWord(uint address);

    /// <summary>Writes a 32-bit word of the chip's memory.</summary>
    void WriteWord(uint address, uint value);

    /// <summary>Reads <paramref name="data"/>'s length of the chip's memory from <paramref name="address"/> (both multiples of 4), with 32-bit accesses.</summary>
    void Read(uint address, Span<byte> data);

    /// <summary>Writes <paramref name="data"/> at <paramref name="address"/> (both multiples of 4) with 32-bit accesses; not retried, as a write into flash may not be made twice.</summary>
    void Write32(uint address, ReadOnlySpan<byte> data);

    /// <summary>Writes <paramref name="data"/> at <paramref name="address"/> (both multiples of 2) with 16-bit accesses; not retried.</summary>
    void Write16(uint address, ReadOnlySpan<byte> data);

    /// <summary>Drives the chip's reset pin (NRST): low, which holds the chip in reset, or let go.</summary>
    void Reset(bool hold);

    /// <summary>
    /// The kind of failure <paramref name="exception"/> is when it is the probe's own refusal of a command or an access
    /// (an <see cref="StLinkException"/> for an ST-LINK); null for any other exception.
    /// </summary>
    ArmFailure? Failure(Exception exception);
}

/// <summary>How an access to the chip, or a command, failed at the probe (<see cref="IArmTarget.Failure"/>).</summary>
internal enum ArmFailure
{
    /// <summary>The chip asked the probe to wait (its bus was busy, as when its flash is being written), and the probe gave up waiting.</summary>
    Wait,

    /// <summary>The chip's bus refused the access (nothing there, or held in reset), or the chip did not answer it.</summary>
    Fault,

    /// <summary>The probe refused the command for another reason (a status of its own).</summary>
    Other,

    /// <summary>The probe's firmware does not know the command.</summary>
    Unsupported,
}
