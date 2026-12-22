// Ported to C# from wokwi/rp2040js src/peripherals/ssi.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types (see peripheral.ts's port for the values); each
// register is kept as its 32 bits (a uint: it is only read back), DR0's command compared with the number written (a
// long), as JavaScript's === compares it. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021 Uri Shaked
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// rp2040js's SSI (the flash's serial interface, datasheet 4.10.13): its registers kept as written, the status always
/// ready, and the flash's status read answered as done, which is all the second-stage bootloader needs.
/// </summary>
public sealed class RPSSI : BasePeripheral
{
    /* See RP2040 datasheet sect 4.10.13 */
    private const uint SSI_CTRLR0 = 0x00000000;
    private const uint SSI_CTRLR1 = 0x00000004;
    private const uint SSI_SSIENR = 0x00000008;
    private const uint SSI_MWCR = 0x0000000c;
    private const uint SSI_SER = 0x00000010;
    private const uint SSI_BAUDR = 0x00000014;
    private const uint SSI_TXFTLR = 0x00000018;
    private const uint SSI_RXFTLR = 0x0000001c;
    private const uint SSI_TXFLR = 0x00000020;
    private const uint SSI_RXFLR = 0x00000024;
    private const uint SSI_SR = 0x00000028;
    private const uint SSI_SR_TFNF_BITS = 0x00000002;
    private const uint SSI_SR_TFE_BITS = 0x00000004;
    private const uint SSI_SR_RFNE_BITS = 0x00000008;
    private const uint SSI_IMR = 0x0000002c;
    private const uint SSI_ISR = 0x00000030;
    private const uint SSI_RISR = 0x00000034;
    private const uint SSI_TXOICR = 0x00000038;
    private const uint SSI_RXOICR = 0x0000003c;
    private const uint SSI_RXUICR = 0x00000040;
    private const uint SSI_MSTICR = 0x00000044;
    private const uint SSI_ICR = 0x00000048;
    private const uint SSI_DMACR = 0x0000004c;
    private const uint SSI_DMATDLR = 0x00000050;
    private const uint SSI_DMARDLR = 0x00000054;
    /// <summary>Identification register</summary>
    private const uint SSI_IDR = 0x00000058;
    private const uint SSI_VERSION_ID = 0x0000005c;
    private const uint SSI_DR0 = 0x00000060;
    private const uint SSI_RX_SAMPLE_DLY = 0x000000f0;
    private const uint SSI_SPI_CTRL_R0 = 0x000000f4;
    private const uint SSI_TXD_DRIVE_EDGE = 0x000000f8;

    private const long CMD_READ_STATUS = 0x05;

    private uint _dr0;
    private uint _txflr;
    private uint _rxflr;
    private uint _baudr;
    private uint _crtlr0;
    private uint _crtlr1;
    private uint _ssienr;
    private uint _spictlr0;
    private uint _rxsampldly;
    private uint _txddriveedge;

    public RPSSI(RP2040 rp2040, string name)
        : base(rp2040, name)
    {
    }

    public override uint ReadUint32(uint offset)
    {
        switch (offset)
        {
            case SSI_TXFLR:
                return _txflr;
            case SSI_RXFLR:
                return _rxflr;
            case SSI_CTRLR0:
                return _crtlr0; /*  & 0x017FFFFF = b23,b25..31 reserved */
            case SSI_CTRLR1:
                return _crtlr1;
            case SSI_SSIENR:
                return _ssienr;
            case SSI_BAUDR:
                return _baudr;
            case SSI_SR:
                // kept from rp2040js: the status is always TX empty and not full, RX not empty (no transfer is modelled)
                return SSI_SR_TFE_BITS | SSI_SR_RFNE_BITS | SSI_SR_TFNF_BITS;
            case SSI_IDR:
                return 0x51535049;
            case SSI_VERSION_ID:
                return 0x3430312a;
            case SSI_RX_SAMPLE_DLY:
                return _rxsampldly;
            case SSI_TXD_DRIVE_EDGE:
                return _txddriveedge;
            case SSI_SPI_CTRL_R0:
                return _spictlr0; /* b6,7,10,19..23 reserved */
            case SSI_DR0:
                return _dr0;
        }

        return base.ReadUint32(offset);
    }

    public override void WriteUint32(uint offset, long value)
    {
        var bits = unchecked((uint)value);
        switch (offset)
        {
            case SSI_TXFLR:
                _txflr = bits;
                return;
            case SSI_RXFLR:
                _rxflr = bits;
                return;
            case SSI_CTRLR0:
                _crtlr0 = bits; /*  & 0x017FFFFF = b23,b25..31 reserved */
                return;
            case SSI_CTRLR1:
                _crtlr1 = bits;
                return;
            case SSI_SSIENR:
                _ssienr = bits;
                return;
            case SSI_BAUDR:
                _baudr = bits;
                return;
            case SSI_RX_SAMPLE_DLY:
                _rxsampldly = bits & 0xff;
                return;
            case SSI_TXD_DRIVE_EDGE:
                _txddriveedge = bits & 0xff;
                return;
            case SSI_SPI_CTRL_R0:
                _spictlr0 = bits;
                return;
            case SSI_DR0:
                if (value == CMD_READ_STATUS)
                {
                    _dr0 = 0; // tell stage2 that we completed a write
                }

                return;
            default:
                base.WriteUint32(offset, value);
                break;
        }
    }
}
