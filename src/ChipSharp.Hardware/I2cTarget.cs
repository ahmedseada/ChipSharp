namespace ChipSharp.Hardware;

/// <summary>
/// The chip as an I2C target: a device at an address of its own, which another chip (the bus's controller, a second
/// board's <see cref="I2c"/>) writes to and reads from. <see cref="Open"/> gives it the program's two buffers; from then
/// on the runtime's interrupt moves the bytes, and the program answers whole messages, in its
/// <c>[Interrupt(Event.I2cTarget)]</c> method or by asking in Main's loop:
/// <code>
/// I2cTarget.Open(0, sda: 4, scl: 5, address: 66, Received, Prepared);
///
/// partial class Program
/// {
///     static readonly byte[] Received = new byte[16];          // the program's own memory, for as long as it runs
///     static readonly byte[] Prepared = new byte[16];
///
///     [Interrupt(Event.I2cTarget)]
///     static void OnBus()
///     {
///         Bytes16 message = default;
///         if (I2cTarget.Read(0, message) &gt; 0)                  // a register's number, as WriteRead sends it
///         {
///             I2cTarget.Reply(0, (byte)(message[0] * 2));       // what the read after it gets
///         }
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>A write</b> goes into the received buffer until the controller's stop or repeated start; bytes past the buffer's end
/// are dropped, never stored. Then the write waits for <see cref="Read"/>. <b>A read</b> gets the bytes of
/// <see cref="Reply"/>, then <see cref="Filler"/> for each byte the controller reads past them. A reply stands, for any
/// number of reads, until the program reads the controller's next write: from then on it is gone, never an old answer.
/// </para>
/// <para>
/// <b>A late program</b> holds the controller up, and loses nothing: the chip keeps the clock low (clock stretching) when
/// a read comes after a write until the program has read the write and given its reply, and when a write comes with the
/// one before it not read yet. A program that has no answer calls <see cref="Read"/> again, as a loop or the handler's
/// next run does by itself: the read then gets <see cref="Filler"/>. The whole bus stands still while the clock is held,
/// and a controller has its own patience (ChipSharp's <see cref="I2c"/> gives up after 1 ms and 50 clocks), so answer in
/// the handler or soon after, and read every write, also one the program does not need.
/// </para>
/// <para>
/// <b>In a handler</b> <see cref="Read"/>, <see cref="IsRequested"/> and <see cref="Reply"/> are safe: none waits or
/// allocates. The bus stands still while the handler runs, so keep it to microseconds.
/// </para>
/// <para>
/// A chip has it when its target file says <c>"i2cTarget": true</c>; <c>chipsharp check</c> refuses the class on every
/// other target. docs/hardware/i2c-target.md says what each chip does, and how to wire two boards. On .NET itself the
/// methods throw <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class I2cTarget
{
    /// <summary>What a controller reads past the reply's end: 255, every bit let go, as from a bus nothing answers on.</summary>
    public const byte Filler = 255;

    /// <summary>
    /// Makes the chip a target on <paramref name="bus"/> at <paramref name="address"/> (8 to 119: the others are
    /// reserved), on the pins <paramref name="sda"/> and <paramref name="scl"/>, those of <see cref="I2c.Open"/>, with
    /// the chip's pull-ups on where it has them (the bus wants resistors of its own). The controller sets the clock.
    /// <paramref name="received"/> takes the controller's writes and <paramref name="reply"/> keeps the bytes of
    /// <see cref="Reply"/>: at least one byte each, as long as the longest message each way. The runtime writes into them
    /// from its interrupt until <see cref="Close"/>, so they must be <c>static readonly</c> arrays (or a static
    /// <see cref="Bytes32"/> and the like), which <c>chipsharp check</c> checks; the program uses <see cref="Read"/> and
    /// <see cref="Reply"/>, not the arrays themselves.
    /// </summary>
    public static void Open(int bus, int sda, int scl, int address, Span<byte> received, Span<byte> reply) =>
        throw ChipOnly.Method("I2cTarget.Open");

    /// <summary>
    /// Takes the write that waits into <paramref name="data"/>, from its first byte, and returns how many bytes that is;
    /// 0 when none waits. The write is gone after it: what <paramref name="data"/> has no room for is dropped, so make it
    /// as long as Open's received buffer. It does not wait.
    /// </summary>
    public static int Read(int bus, Span<byte> data) => throw ChipOnly.Method("I2cTarget.Read");

    /// <summary>
    /// True while the controller reads and waits for its first byte: in the handler at the start of each read, where a
    /// <see cref="Reply"/> still replaces the one that stands (a sensor's newest value), and in Main while the clock is
    /// held for the answer to a write.
    /// </summary>
    public static bool IsRequested(int bus) => throw ChipOnly.Method("I2cTarget.IsRequested");

    /// <summary>
    /// What the controller's reads get from now on, copied into the reply buffer: from the first byte at each read, until
    /// the program reads its next write. No bytes are an answer too (every byte read is <see cref="Filler"/>). A read that
    /// waits goes on with it at once. False, and nothing changed, when it cannot be the answer now: a write waits to be
    /// read first (<see cref="Read"/>), or the controller is in the middle of reading the reply before, which goes out
    /// whole. More bytes than the reply buffer holds stop the program with a message.
    /// </summary>
    public static bool Reply(int bus, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("I2cTarget.Reply");

    /// <summary>
    /// Leaves the bus: the chip no longer answers its address, a clock it holds is let go, its pins are inputs with no
    /// pull, and the buffers are the program's again. Nothing for a bus that is not open.
    /// </summary>
    public static void Close(int bus) => throw ChipOnly.Method("I2cTarget.Close");
}
