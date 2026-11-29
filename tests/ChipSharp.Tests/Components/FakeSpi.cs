using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>A model of a chip on an SPI bus, on .NET: what a <see cref="FakeSpi"/> hands each call to.</summary>
internal interface ISpiModel
{
    void Transfer(Span<byte> bytes);

    void Enable(bool high);

    void Wait(int microseconds);
}

/// <summary>
/// The <see cref="ISpiDevice"/> a part's core runs over on .NET: a struct (as the cores' constraint wants) that hands
/// every transfer, pin change and wait to a model of the chip, a class, so that every copy reaches the same chip.
/// </summary>
internal readonly struct FakeSpi(ISpiModel model) : ISpiDevice
{
    public void Transfer(Span<byte> bytes) => model.Transfer(bytes);

    public void Enable(bool high) => model.Enable(high);

    public void Wait(int microseconds) => model.Wait(microseconds);
}
