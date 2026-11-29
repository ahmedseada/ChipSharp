namespace ChipSharp.Hardware;

/// <summary>
/// The chip's interrupts, all of them at once: off for a stretch of a few microseconds that nothing may cut into (a
/// 1-Wire bus's slot, the bits of a DHT sensor's answer, an HX711's 24 clock pulses), then back as they were:
/// <code>
/// int state = Interrupts.Off();
/// Pin.Low(4);                         // a 1-Wire read slot: no event's handler can stretch it
/// Pin.Release(4);
/// bool bit = Pin.Read(4);
/// Interrupts.Restore(state);
/// </code>
/// While they are off no <c>[Interrupt]</c> method runs, nor the runtime's own handlers (the clock's rounds, a serial
/// port's receiving): an event that comes meanwhile runs once they are back on, and several of the same event run as
/// one. So keep them off for microseconds, a millisecond at most: bytes a serial port receives past its hardware FIFO are
/// lost (at 115200 baud a byte comes every 87 microseconds), and the timer event comes late. The delays, the clock and
/// the console's output still work while they are off (not its input, nor anything else that waits for an interrupt); a
/// handler may call these too (Off then Restore leaves it as it was).
/// </summary>
/// <remarks>
/// These methods run on a chip, in a program built with ChipSharp; there each call becomes a call into the chip's
/// runtime, a few instructions. On .NET itself they throw <see cref="PlatformNotSupportedException"/>.
/// </remarks>
public static class Interrupts
{
    /// <summary>
    /// Turns the chip's interrupts off, and returns how they were: a number to give <see cref="Restore"/> as it is (the
    /// chip's own register, which says more than on or off).
    /// </summary>
    public static int Off() => throw ChipOnly.Method("Interrupts.Off");

    /// <summary>
    /// Puts the chip's interrupts back as <paramref name="state"/>, what <see cref="Off"/> returned, says: on again when
    /// they were on, still off when they were off already (an <c>Off</c> inside another, or in a handler).
    /// </summary>
    public static void Restore(int state) => throw ChipOnly.Method("Interrupts.Restore");
}
