namespace ChipSharp.Hardware;

/// <summary>
/// The chip's own memory that keeps its bytes without power, for the program's data: every byte of flash the program
/// leaves free, or the data EEPROM on the chips that have one and cannot write their flash (the AVRs, the STM8S103).
/// Offsets count from the start of that area, 0 to <see cref="Size"/>:
/// <code>
/// Bytes32 count = default;                             // 32: a multiple of every chip's WriteSize
/// var last = Storage.Size - Storage.EraseSize;          // the area's last erase unit
/// Storage.Read(last, count);                            // Storage.Erased in every byte: never written
/// var boots = count[0] == Storage.Erased ? 1 : count[0] + 1;
/// Storage.Erase(last, Storage.EraseSize);               // flash: erase before writing again
/// count[0] = (byte)boots;
/// Storage.Write(last, count);
/// </code>
/// ChipSharp.Components' <c>Settings</c> keeps numbered values there, and its <c>StorageBlocks</c> puts a FAT file
/// system there.
/// </summary>
/// <remarks>
/// <para>
/// The area. On a chip that writes its own flash it is the flash after the program, from the first erase unit the
/// program leaves free to the end of the chip's flash (the RP2040's and the RP2350's, the ESP32's, S3's, C3's, C5's and
/// C6's, the STM32s', the nRF52840's, the CH32V003's): its <see cref="Size"/> changes with the program, and a bigger program
/// makes it smaller. Data that must still be there after a bigger program is flashed belongs at the end of the area,
/// at an offset counted back from <see cref="Size"/>, as <c>Settings</c> keeps its data in the last two erase units:
/// a bigger program takes the bytes at the start of the area. On the Uno, the Nano, the Pro Micro, the ATtiny85 and the
/// STM8S103 it is the whole data EEPROM (1 KB, 1 KB, 1 KB, 512 bytes, 640 bytes). The target's file says
/// <c>"storage": true</c>, with the area's place and its erase and write sizes; <c>chipsharp check</c> refuses Storage
/// on a target without it (the PFS154, the ESP8266 for now, the PC), and <c>chipsharp build</c> says how big the area is.
/// </para>
/// <para>
/// Flash is erased before it is written: <see cref="Erase"/> sets whole erase units to <see cref="Erased"/>, and <see cref="Write"/>
/// writes only to bytes that read 255. An EEPROM needs no erase: <see cref="EraseSize"/> and <see cref="WriteSize"/>
/// are 1, any byte can be written at any time, and <see cref="Erase"/> sets bytes to 255.
/// </para>
/// <para>
/// A negative offset or length, a range that runs past the end of the area, or a Write or Erase whose offset or length
/// is not a multiple of its size stops the program with an ArgumentOutOfRangeException, as a value outside its range
/// does in <see cref="Dac.Write"/> and <see cref="Pwm.Duty"/>. The methods return false only when the memory itself
/// did not do what was asked.
/// </para>
/// <para>
/// The methods wait until the memory has done its work: an erase of flash takes milliseconds (tens to hundreds; a
/// 128 KB sector of an STM32F411 one or two seconds). On most chips the code cannot run, or interrupts are held off,
/// while the flash is busy: timer events and serial bytes come late or are lost meanwhile. An interrupt handler
/// never calls them (<c>chipsharp check</c> refuses that). Flash wears out after about 10,000 erases of a unit (the
/// STM32s', the nRF52840's, the CH32V003's) to 100,000 (the SPI flash of the RP2040, the RP2350 and the ESP32s), an
/// EEPROM after about 100,000 writes of a byte: write data in new places rather than over the same ones, as
/// <c>Settings</c> does.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Storage
{
    /// <summary>
    /// What a byte of erased flash reads, every bit 1: 255. A byte still <c>Erased</c> was never written since the last
    /// <see cref="Erase"/>, and only such a byte can be written on flash. An EEPROM's new bytes read it too.
    /// </summary>
    public const byte Erased = 255;

    /// <summary>
    /// The bytes in the area, a multiple of <see cref="EraseSize"/>: on a 2 MB Pico about 2 MB less the program, on a 4 MB
    /// ESP32 board about 4 MB less the program, 1024 on an Uno. 0 when the program fills the flash.
    /// </summary>
    public static int Size => throw ChipOnly.Method("Storage.Size");

    /// <summary>
    /// The bytes <see cref="Erase"/> works in: 4096 on the RP2040, the RP2350, the ESP32s and the nRF52840; 1024 on the
    /// STM32F103; 64 on the CH32V003; 131072 on the STM32F411 and the STM32H743; 1 on an EEPROM.
    /// </summary>
    public static int EraseSize => throw ChipOnly.Method("Storage.EraseSize");

    /// <summary>
    /// The bytes <see cref="Write"/> works in: 1 on the RP2040, the RP2350, the ESP32s, the STM32F411 and an EEPROM; 2 on
    /// the STM32F103 and the CH32V003; 4 on the nRF52840; 32 on the STM32H743.
    /// </summary>
    public static int WriteSize => throw ChipOnly.Method("Storage.WriteSize");

    /// <summary>
    /// Copies <paramref name="buffer"/>'s length of bytes from the area at <paramref name="offset"/> into it. True; false
    /// only when the memory did not answer.
    /// </summary>
    public static bool Read(int offset, Span<byte> buffer) => throw ChipOnly.Method("Storage.Read");

    /// <summary>
    /// Writes <paramref name="data"/> into the area at <paramref name="offset"/>, then reads it back. On flash every byte
    /// there must read <see cref="Erased"/> first: when one does not, nothing is written and the result is false. The offset
    /// and the length are multiples of <see cref="WriteSize"/>. False when a byte did not read back as written (a worn
    /// or protected memory); true otherwise.
    /// </summary>
    public static bool Write(int offset, params ReadOnlySpan<byte> data) => throw ChipOnly.Method("Storage.Write");

    /// <summary>
    /// Erases <paramref name="length"/> bytes of the area from <paramref name="offset"/> on: every byte becomes <see cref="Erased"/>. Both
    /// are multiples of <see cref="EraseSize"/>: nothing outside the range is erased. False when a byte did not read
    /// <see cref="Erased"/> after; true otherwise.
    /// </summary>
    public static bool Erase(int offset, int length) => throw ChipOnly.Method("Storage.Erase");
}
