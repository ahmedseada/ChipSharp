namespace ChipSharp.Hardware;

/// <summary>
/// The 4-bit SD bus of a chip that has an SD host controller (the STM32F411's SDIO, the STM32H743's SDMMC1, the
/// SD/MMC host of the ESP32 and the ESP32-S3): a clock, a command line and four data lines, on which the chip sends a
/// command and its 32-bit argument, takes the answer, and reads or writes a block of 512 bytes, with the bus's CRCs made
/// and checked by the hardware. It is the bus alone: what a command means is the driver's to know. An SD card on it is
/// ChipSharp.Components' <c>SdCardSdio</c>, which a program uses rather than this:
/// <code>
/// SdBus.Open(clock: 44, command: 50, data0: 40, data1: 41, data2: 42, data3: 43);   // the WeAct STM32H743's slot
/// SdBus.Command(0, 0, SdResponse.None);                                             // command 0: it has no answer
/// if (SdBus.Command(8, argument, SdResponse.Short) == SdBusResult.Done)
/// {
///     var answer = SdBus.Response(0);                                               // its 32 bits
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Open"/> starts the bus as every device on it wakes up: one data line, and a clock of at most 400 kHz.
/// <see cref="Clock"/> and <see cref="Width"/> make it faster and wider once the device has been told to. The clock runs
/// all the time from then on, between commands too. The command and data lines get the chip's own pull-ups (some 40
/// kOhm), which the bus needs so that no line floats; a board's own, 10 to 100 kOhm on each, are better on wires of
/// any length.
/// </para>
/// <para>
/// Every method waits for the bus and says how it went (<see cref="SdBusResult"/>), and every wait has an end: a
/// command's answer some milliseconds, a block read 300 ms, a device that holds data line 0 low (busy) 600 ms. After an
/// error the controller is started again as it was, so the next command goes out on a bus that works; the device may need
/// more (that is the driver's part). <see cref="Read"/> and <see cref="Write"/> leave the command's own answer in
/// <see cref="Response"/>, which says whether the device took the command at all.
/// </para>
/// <para>
/// A target's file says <c>"sdBus": true</c> and which pins each line can be on; <c>chipsharp check</c> refuses SdBus on a
/// target without it, and a constant pin that is not one of them. An interrupt handler never calls these: they wait.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class SdBus
{
    /// <summary>The bytes of a block: 512, the only size <see cref="Read"/> and <see cref="Write"/> take.</summary>
    public const int BlockSize = 512;

    /// <summary>
    /// Starts the bus on its six pins, with one data line and a clock of at most 400 kHz. A pin the chip's controller
    /// cannot use for that line stops the program with an ArgumentException that says which it can. Opening it again
    /// starts it again.
    /// </summary>
    public static void Open(int clock, int command, int data0, int data1, int data2, int data3) =>
        throw ChipOnly.Method("SdBus.Open");

    /// <summary>Stops the bus: its clock, its controller, and its pins inputs again.</summary>
    public static void Close() => throw ChipOnly.Method("SdBus.Close");

    /// <summary>
    /// Runs the bus's clock at the fastest rate the chip makes that is not above <paramref name="hertz"/>, and gives that
    /// rate: 25_000_000 is 24 MHz on the STM32F411 and 20 MHz on the ESP32 and the ESP32-S3. A frequency
    /// below the slowest the chip makes stops the program with an ArgumentOutOfRangeException.
    /// </summary>
    public static int Clock(int hertz) => throw ChipOnly.Method("SdBus.Clock");

    /// <summary>Uses 1 or 4 data lines (<paramref name="lines"/>) from the next block on.</summary>
    public static void Width(int lines) => throw ChipOnly.Method("SdBus.Width");

    /// <summary>
    /// Sends command <paramref name="index"/> (0 to 63) with <paramref name="argument"/> and takes the answer it should
    /// have, which <see cref="Response"/> then gives.
    /// </summary>
    public static SdBusResult Command(int index, uint argument, SdResponse response) => throw ChipOnly.Method("SdBus.Command");

    /// <summary>
    /// A 32-bit word of the last answer: word 0 is a short answer's 32 bits, or a long one's lowest (bits 31 to 0), and
    /// word 3 a long one's highest (bits 127 to 96).
    /// </summary>
    public static uint Response(int word) => throw ChipOnly.Method("SdBus.Response");

    /// <summary>
    /// Sends command <paramref name="index"/> with <paramref name="argument"/>, takes its short answer, and reads the block
    /// the device sends into <paramref name="block"/>, 512 bytes, wherever in RAM it is. Done only when every byte came and
    /// every line's CRC was right; after anything else <paramref name="block"/> may hold part of it.
    /// </summary>
    public static SdBusResult Read(int index, uint argument, Span<byte> block) => throw ChipOnly.Method("SdBus.Read");

    /// <summary>
    /// Sends command <paramref name="index"/> with <paramref name="argument"/>, takes its short answer, sends
    /// <paramref name="block"/>, 512 bytes, and waits until the device has finished with it. Done only when the device said
    /// the block's CRC was right and then let go of data line 0.
    /// </summary>
    public static SdBusResult Write(int index, uint argument, ReadOnlySpan<byte> block) => throw ChipOnly.Method("SdBus.Write");
}

/// <summary>The answer a command on the SD bus has (<see cref="SdBus.Command"/>).</summary>
public enum SdResponse
{
    /// <summary>None: the bus only sends the command.</summary>
    None = 0,

    /// <summary>A short one, 48 bits, with the command's number and a CRC (the cards' R1, R6 and R7).</summary>
    Short = 1,

    /// <summary>
    /// A short one after which the device may hold data line 0 low while it is busy (R1b): the bus waits until it lets go.
    /// </summary>
    ShortBusy = 2,

    /// <summary>A short one that has neither the command's number nor a CRC to check (R3).</summary>
    ShortNoCrc = 3,

    /// <summary>A long one, 136 bits, with a CRC (R2).</summary>
    Long = 4,
}

/// <summary>How a command or a block on the SD bus went (<see cref="SdBus"/>).</summary>
public enum SdBusResult
{
    /// <summary>As asked.</summary>
    Done = 0,

    /// <summary>No answer came to the command: no device, or one that does not take the command as it is now.</summary>
    NoResponse = 1,

    /// <summary>An answer came damaged (its CRC was wrong) or for another command.</summary>
    ResponseCrc = 2,

    /// <summary>The device did not send the block, or did not say what it made of the one it was sent, in time.</summary>
    DataTimeout = 3,

    /// <summary>
    /// The block came damaged (a line's CRC or start bit was wrong), or the device said so of the one it was sent.
    /// </summary>
    DataCrc = 4,

    /// <summary>The device still held data line 0 low, busy, when the time for it was over.</summary>
    Busy = 5,

    /// <summary>
    /// The chip's own side failed: its buffer ran over or empty in the middle of a block, its DMA stopped, or the
    /// controller did not answer.
    /// </summary>
    Controller = 6,
}
