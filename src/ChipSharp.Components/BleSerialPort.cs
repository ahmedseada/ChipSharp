using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The chip's Bluetooth LE serial link (<see cref="BleSerial"/>, the Nordic UART Service) as an
/// <see cref="ISerialPort"/>, as <see cref="UartPort"/> is a UART: <see cref="BleSerial.Open"/> it first, then any code
/// that takes a <c>TPort : struct, ISerialPort</c> (<see cref="EspAtCore{TPort}"/>, a protocol of your own) runs over
/// a phone's link as it runs over a wire.
/// <code>
/// BleSerial.Open("ChipSharp");
/// var port = new BleSerialPort();
/// port.WriteByte((byte)'A');
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// A readonly struct with no fields, over <see cref="BleSerial.ReadByte"/> (never waits: -1 when nothing has come) and
/// <see cref="BleSerial.WriteByte"/> (waits only while the radio's queue is full). Where <see cref="BleSerial"/> runs,
/// it runs: on the PC's stand-in (<c>-t host</c>) so far, and <c>chipsharp check</c> refuses it on each chip, as it
/// refuses <see cref="BleSerial"/> (docs/hardware/ble.md). On .NET itself its members reach ChipSharp.Hardware, which
/// throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// <para>
/// To come, as <see cref="ISerialPort"/>s too: the serial Bluetooth modules on a UART, HM-10 and JDY-08 (Bluetooth LE)
/// and HC-05 and HC-06 (classic Bluetooth). They carry bytes and a name, as this does; a module's own commands (its
/// name, its PIN) are set over the UART before the link is used.
/// </para>
/// </remarks>
public readonly struct BleSerialPort : ISerialPort
{
    /// <summary>The next byte the phone sent, or -1 when none has come (<see cref="BleSerial.ReadByte"/>).</summary>
    public int ReadByte() => BleSerial.ReadByte();

    /// <summary>Sends <paramref name="value"/> to the phone (<see cref="BleSerial.WriteByte"/>).</summary>
    public void WriteByte(byte value) => BleSerial.WriteByte(value);
}
