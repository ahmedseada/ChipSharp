// ChipSharp's own code: the USART as chipsim's serial devices take a UART (--serial 0=<device>[@<option>]), as
// tools/avr-sim/run.mjs hands avr8js's AVRUSART to tools/rp2040-sim/devices/serial-devices.mjs's startSerialDevices in
// the shape of rp2040js's UART: its speed, its frame and its bytes both ways.

using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATmega328P's USART0 (the ATmega32U4's USART1) as a serial device's port (run.mjs's uart for startSerialDevices):
/// <list type="bullet">
/// <item>the speed the program set (avr8js's baudRate, from UBRR and U2X);</item>
/// <item>the frame in the two bits of the PL011's LCR_H the wire reads: PEN (bit 1) when a parity bit is on, STP2 (bit 3)
/// for two stop bits. Nothing else, as run.mjs gives it: the Modbus unit, which reads the word length and the parity's
/// kind too, says it cannot read the port's format, as it does under Node;</item>
/// <item>what takes each byte the program writes (the USART's transmit callback, read and replaced as run.mjs's getter
/// and setter do, so that a device puts itself in front of the console's lines);</item>
/// <item>a byte for the receiver, as run.mjs's feedByte (writeByte(value, true)); in a --boot run (ChipSharp's own) into
/// the receiver's two-byte FIFO, as --send's bytes go there.</item>
/// </list>
/// </summary>
internal sealed class AvrSerialPort(AvrUsart usart, AvrUsartFifo? fifo) : ISerialPort
{
    private const uint Pen = 1 << 1; // LCR_H's parity enable
    private const uint Stp2 = 1 << 3; // LCR_H's two stop bits

    public double BaudRate => usart.BaudRate;

    public uint LineCtrlRegister => (usart.ParityEnabled ? Pen : 0) | (usart.StopBits == 2 ? Stp2 : 0);

    public Action<byte>? OnByte
    {
        get => usart.OnByteTransmit;
        set => usart.OnByteTransmit = value;
    }

    public void FeedByte(byte value)
    {
        if (fifo is not null)
        {
            fifo.Receive(value);
        }
        else
        {
            usart.WriteByte(value, true);
        }
    }
}
