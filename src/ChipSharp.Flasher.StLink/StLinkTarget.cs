namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The chip behind an ST-LINK, as the STM32 code drives it (<see cref="IArmTarget"/>): every call is the
/// <see cref="StLinkClient"/> command that does it (READDEBUGREG, WRITEDEBUGREG, READMEM_32BIT, WRITEMEM_32BIT,
/// WRITEMEM_16BIT, DRIVE_NRST), with the client's own transfer limits, and an ST-LINK's status is the failure: a wait
/// (<see cref="StLinkException.IsWait"/>), a fault (<see cref="StLinkException.Fault"/>), a command its firmware does
/// not know (<see cref="StLinkException.Unknown"/>), or another.
/// </summary>
internal sealed class StLinkTarget(StLinkClient stLink) : IArmTarget
{
    /// <summary>The client every call goes through.</summary>
    public StLinkClient StLink { get; } = stLink;

    public string ProbeName => "ST-LINK";

    public int MaxTransfer => StLinkClient.MaxTransfer;

    public int MaxWrite16 => StLinkClient.MaxWrite16;

    public uint ReadWord(uint address) => StLink.ReadWord(address);

    public void WriteWord(uint address, uint value) => StLink.WriteWord(address, value);

    public void Read(uint address, Span<byte> data) => StLink.Read(address, data);

    public void Write32(uint address, ReadOnlySpan<byte> data) => StLink.Write32(address, data);

    public void Write16(uint address, ReadOnlySpan<byte> data) => StLink.Write16(address, data);

    public void Reset(bool hold) => StLink.Reset(hold);

    public ArmFailure? Failure(Exception exception) => exception switch
    {
        StLinkException { IsWait: true } => ArmFailure.Wait,
        StLinkException { Fault: true } => ArmFailure.Fault,
        StLinkException { Unknown: true } => ArmFailure.Unsupported,
        StLinkException => ArmFailure.Other,
        _ => null,
    };
}
