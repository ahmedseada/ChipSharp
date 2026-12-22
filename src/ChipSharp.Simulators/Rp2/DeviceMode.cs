// ChipSharp's own (W6e P5): tools/rp2040-sim/device-mode.mjs in C#. The I2C and SPI controllers of an RP2040 or RP2350
// as the device of a bus (I2C target, SPI peripheral), which rp2040js and rp2350js do not have (theirs are the bus's
// controller only), and the wires between two simulated chips: two-chips.mjs uses it. Nothing here touches a run of
// run.mjs.
//
// Both are written from the RP2040 datasheet (release 14): 4.3 (DW_apb_i2c: 4.3.10.1, "Slave Mode Operation", and the
// registers of 4.3.17) and 4.4 (PL022: 4.4.3.10 to 4.4.3.13 and 4.4.4). They are models by the reader who wrote the
// driver, not measured on a chip: a run says that the driver and this reading of the datasheet agree, no more.
//
// What they do: the FIFOs and their interrupts as levels; a byte takes its 9 (I2C) or 8 (SPI) clocks of the controller's
// speed; the target holds SCL while RD_REQ waits for a byte and, with RX_FIFO_FULL_HLD_CTRL, while its receive FIFO is
// full; leftovers in the transmit FIFO at a read raise TX_ABRT; a START with SDA held low by a target in the middle of
// a byte does not get through. The PL022 takes frames only while selected and enabled, and only from a select that fell
// after it was enabled; it sends 0x00 when its FIFO is empty (the chip: undefined), and says when a byte is lost.
// RESETS resets the blocks, which rp2040js's does not.
//
// As in device-mode.mjs, the blocks are taken over through their own fields and methods: the hooks the ported blocks
// have for it (Rp2040's and Rp2350's RPI2C, RPSPI and RPReset) and their register replacements (ReplacedReadUint32,
// ReplacedWriteUint32). Where device-mode.mjs reaches the chip through the block (i2c.rp2040 ?? i2c.rpchip, for
// setInterrupt), the chip is passed in. The bus's two sides meet through the interfaces below, which an ATmega328P's
// side (Avr/AvrDeviceMode.cs, tools/avr-sim/device-mode.mjs) takes through BusTarget and BusPeripheral, as two-chips.mjs
// hands either chip's objects to wireI2c and wireSpi.

using System.Globalization;
using ChipSharp.Simulators.Avr;
using ChipSharp.Simulators.Rp2040;
using Rp2040I2c = ChipSharp.Simulators.Rp2040.RPI2C;
using Rp2040Reset = ChipSharp.Simulators.Rp2040.RPReset;
using Rp2040Spi = ChipSharp.Simulators.Rp2040.RPSPI;
using Rp2350Chip = ChipSharp.Simulators.Rp2350.IRPChip;
using Rp2350I2c = ChipSharp.Simulators.Rp2350.RPI2C;
using Rp2350Reset = ChipSharp.Simulators.Rp2350.RPReset;
using Rp2350Spi = ChipSharp.Simulators.Rp2350.RPSPI;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// An I2C target as wireI2c drives it (device-mode.mjs's targetMode object, and tools/avr-sim's): what it does to the
/// bus (holds SCL, pulls SDA low) and each step of a transfer.
/// </summary>
public interface II2cBusTarget
{
    /// <summary>How many times the block has been reset (or turned off): a step begun before is void.</summary>
    int Epoch { get; }

    /// <summary>Whether it holds SCL low.</summary>
    bool Holds();

    /// <summary>Whether it pulls SDA low (a byte it sends, whose bit on the line is 0).</summary>
    bool SdaLow();

    /// <summary>A START, or a repeated one.</summary>
    void Start(bool restart);

    /// <summary>The address sent, to read or to write: whether the target answers it.</summary>
    bool Address(int address, bool reading);

    /// <summary>A byte the controller writes; <paramref name="done"/> says whether it was taken (ACK).</summary>
    void Write(int value, Action<bool> done);

    /// <summary>A byte the controller reads, given to <paramref name="done"/> once the target has one.</summary>
    void Read(Action<int> done);

    /// <summary>The ninth clock of a byte read: the controller wants another (<paramref name="more"/>), or not.</summary>
    void Acknowledged(bool more);

    /// <summary>A STOP.</summary>
    void Stop();
}

/// <summary>An SPI peripheral as wireSpi drives it (device-mode.mjs's peripheralMode object, and tools/avr-sim's).</summary>
public interface ISpiBusPeripheral
{
    /// <summary>Its select pin: low (selected) or high.</summary>
    void Select(bool low);

    /// <summary>A frame's start, in the controller's <paramref name="mode"/>: what goes out.</summary>
    int Begin(int mode);

    /// <summary>A frame's end: <paramref name="value"/> is what was taken in.</summary>
    void End(int value);
}

/// <summary>
/// An I2C controller as wireI2c drives it: rp2040js's RPI2C's callbacks (onStart, onConnect with its I2CMode as a
/// number, 0 to write and 1 to read, onWriteByte, onReadByte, onStop) and the Complete methods that answer them.
/// </summary>
public interface II2cBusController
{
    Action<bool> OnStart { set; }

    Action<int, int> OnConnect { set; }

    Action<int> OnWriteByte { set; }

    Action<bool> OnReadByte { set; }

    Action OnStop { set; }

    void CompleteStart();

    void CompleteConnect(bool answered);

    void CompleteWrite(bool taken);

    void CompleteRead(int value);

    void CompleteStop();
}

/// <summary>An SPI controller as wireSpi takes it (device-mode.mjs's spiController object): its mode, a bit's time, and the byte's two callbacks.</summary>
public interface ISpiBusController
{
    int Mode();

    double BitNanos();

    Action<int> OnTransmit { set; }

    void CompleteTransmit(int value);
}

/// <summary>
/// tools/rp2040-sim/device-mode.mjs in C#: targetMode, peripheralMode, spiController, wireI2c, wireSpi and resetBlocks,
/// for the RP2040's blocks (Rp2040/) and the RP2350's (Rp2350/).
/// </summary>
public static class DeviceMode
{
    // IC_ registers, interrupts and bits (RP2040 datasheet 4.3.17)
    private const uint DATA_CMD = 0x10, INTR_MASK = 0x30, RAW = 0x34, STAT = 0x2c, CLR_INTR = 0x40, CLR_RD_REQ = 0x50,
        CLR_TX_ABRT = 0x54, CLR_RX_DONE = 0x58, CLR_STOP_DET = 0x60, CLR_START_DET = 0x64, ENABLE = 0x6c, STATUS = 0x70,
        CLR_RESTART_DET = 0xa8;

    private const int RX_FULL = 1 << 2, RD_REQ = 1 << 5, TX_ABRT = 1 << 6, RX_DONE = 1 << 7, STOP_DET = 1 << 9,
        START_DET = 1 << 10, RESTART_DET = 1 << 12;

    private const uint FIRST_DATA_BYTE = 1 << 11;

    private const uint CON_MASTER = 1 << 0, CON_SLAVE_DISABLE = 1 << 6, CON_STOP_IF_ADDRESSED = 1 << 7,
        CON_RX_FULL_HOLDS = 1 << 9;

    // SSP registers and bits (RP2040 datasheet 4.4.4)
    private const uint CR1 = 0x04, DR = 0x08;
    private const uint CR0_CPOL = 1 << 6, CR0_CPHA = 1 << 7, CR1_ENABLE = 1 << 1, CR1_SLAVE = 1 << 2;

    /// <summary>The RP2040's I2C controller: its own (the bus's controller) until the program makes it a target.</summary>
    public static Rp2I2cTarget TargetMode(RP2040 chip, Rp2040I2c i2c, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return new Rp2I2cTarget(new Rp2040I2cBlock(i2c), chip.SetInterrupt, warn);
    }

    /// <summary>The RP2350's I2C controller: its own (the bus's controller) until the program makes it a target.</summary>
    public static Rp2I2cTarget TargetMode(Rp2350Chip chip, Rp2350I2c i2c, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return new Rp2I2cTarget(new Rp2350I2cBlock(i2c), chip.SetInterrupt, warn);
    }

    /// <summary>The RP2040's SPI controller: its own until the program makes it a peripheral, whose select pin Select reads.</summary>
    public static Rp2SpiPeripheral PeripheralMode(RP2040 chip, Rp2040Spi spi, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return new Rp2SpiPeripheral(new Rp2040SpiBlock(spi), chip.SetInterrupt, warn);
    }

    /// <summary>The RP2350's SPI controller: its own until the program makes it a peripheral, whose select pin Select reads.</summary>
    public static Rp2SpiPeripheral PeripheralMode(Rp2350Chip chip, Rp2350Spi spi, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return new Rp2SpiPeripheral(new Rp2350SpiBlock(spi), chip.SetInterrupt, warn);
    }

    /// <summary>An RP2 chip's SPI controller as wireSpi takes it: its mode, a bit's time at clk_peri, and the byte's two callbacks.</summary>
    public static ISpiBusController SpiController(IRp2Spi spi, Func<double> clkPeri)
    {
        ArgumentNullException.ThrowIfNull(spi);
        ArgumentNullException.ThrowIfNull(clkPeri);
        return new Rp2SpiController(spi, clkPeri);
    }

    /// <summary>An RP2 chip's I2C controller (rp2040js's or rp2350js's RPI2C) as wireI2c takes it.</summary>
    public static II2cBusController I2cController(IRp2I2c i2c)
    {
        ArgumentNullException.ThrowIfNull(i2c);
        return new Rp2I2cController(i2c);
    }

    /// <summary>An ATmega328P's TWI as an I2C target (tools/avr-sim/device-mode.mjs's targetMode object), as wireI2c takes it.</summary>
    public static II2cBusTarget BusTarget(AvrDeviceMode.I2cTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new AvrI2cTarget(target);
    }

    /// <summary>An ATmega328P's SPI as an SPI peripheral (tools/avr-sim/device-mode.mjs's peripheralMode object), as wireSpi takes it.</summary>
    public static ISpiBusPeripheral BusPeripheral(AvrDeviceMode.SpiPeripheral peripheral)
    {
        ArgumentNullException.ThrowIfNull(peripheral);
        return new AvrSpiPeripheral(peripheral);
    }

    /// <summary>
    /// The first chip's I2C controller wired to the second's target: its callbacks (rp2040js's), each after its bits' time
    /// (<paramref name="alarm"/>: nanoseconds from now on the controller's clock, and what to run then; a bit's time from
    /// <paramref name="bitNanos"/>), and once the target lets go of the clock. <paramref name="own"/> is the controller's
    /// own target, whose epoch says it has been reset meanwhile; <paramref name="log"/> takes each transfer's line.
    /// </summary>
    public static void WireI2c(II2cBusController controller, II2cBusTarget own, II2cBusTarget target, Action<double, Action> alarm,
        Func<double> bitNanos, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(alarm);
        ArgumentNullException.ThrowIfNull(bitNanos);
        ArgumentNullException.ThrowIfNull(log);
        string? transfer = null;
        void Ended()
        {
            if (transfer is not null)
            {
                log(transfer);
                transfer = null;
            }
        }

        // a step of the bus after some bits, unless the controller has been reset meanwhile
        void Later(double bits, Action step)
        {
            var epoch = own.Epoch;
            alarm(bits * bitNanos(), () =>
            {
                if (epoch == own.Epoch)
                {
                    step();
                }
            });
        }

        // the bus free for the controller's edge: SCL let go, and SDA for a START
        void WhenFree(bool start, Action step)
        {
            if (target.Holds() || (start && target.SdaLow()))
            {
                Later(1, () => WhenFree(start, step));
            }
            else
            {
                step();
            }
        }

        // JavaScript's transfer += text, where transfer may be null ("null" then)
        void Append(string text) => transfer = (transfer ?? "null") + text;

        controller.OnStart = restart => Later(1, () => WhenFree(true, () =>
        {
            if (!restart)
            {
                Ended();
            }

            target.Start(restart);
            controller.CompleteStart();
        }));
        controller.OnConnect = (address, mode) => Later(9, () => WhenFree(false, () =>
        {
            var answered = target.Address(address, mode == 1);
            transfer = $"{(transfer is null ? "" : $"{transfer}, ")}0x{Hex(address)} {(mode == 1 ? "read" : "write")}" +
                (answered ? "" : " (no answer)");
            controller.CompleteConnect(answered);
        }));
        controller.OnWriteByte = value => WhenFree(false, () => Later(9, () =>
        {
            var epoch = own.Epoch;
            target.Write(value, taken =>
            {
                if (epoch == own.Epoch)
                {
                    Append($" {Hex(value).PadLeft(2, '0')}");
                    controller.CompleteWrite(taken);
                }
            });
        }));
        controller.OnReadByte = more =>
        {
            var epoch = own.Epoch;
            target.Read(value =>
            {
                if (epoch != own.Epoch)
                {
                    return; // the controller gave up: the target has its first bit on SDA, and nobody clocks it
                }

                Later(9, () =>
                {
                    Append($" {Hex(value).PadLeft(2, '0')}");
                    target.Acknowledged(more);
                    controller.CompleteRead(value);
                });
            });
        };
        controller.OnStop = () => Later(1, () => WhenFree(false, () =>
        {
            target.Stop();
            Ended();
            controller.CompleteStop();
        }));
    }

    /// <summary>
    /// The first chip's SPI controller wired to the second's peripheral. The last bit is sampled half a clock before the
    /// byte's end, where the next may begin at once: all the time a peripheral with no FIFO has for its next byte.
    /// </summary>
    public static void WireSpi(ISpiBusController controller, ISpiBusPeripheral peripheral, Action<double, Action> alarm)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(peripheral);
        ArgumentNullException.ThrowIfNull(alarm);
        controller.OnTransmit = value =>
        {
            var bit = controller.BitNanos();
            var @out = peripheral.Begin(controller.Mode());
            alarm(7.5 * bit, () =>
            {
                peripheral.End(value);
                alarm(0.5 * bit, () => controller.CompleteTransmit(@out));
            });
        };
    }

    /// <summary>RESETS (the RP2040's block's writeUint32): each block it takes into reset is reset; blocks: bit and reset.</summary>
    public static void ResetBlocks(Rp2040Reset resets, IReadOnlyList<(int Bit, Action Reset)> blocks)
    {
        ArgumentNullException.ThrowIfNull(resets);
        ArgumentNullException.ThrowIfNull(blocks);
        var write = resets.ReplacedWriteUint32 ?? resets.WriteUint32;
        resets.ReplacedWriteUint32 = (offset, value) => Reset(offset, value, resets.Reset, write, blocks);
    }

    /// <summary>RESETS (the RP2350's block's writeUint32): each block it takes into reset is reset; blocks: bit and reset.</summary>
    public static void ResetBlocks(Rp2350Reset resets, IReadOnlyList<(int Bit, Action Reset)> blocks)
    {
        ArgumentNullException.ThrowIfNull(resets);
        ArgumentNullException.ThrowIfNull(blocks);
        var write = resets.ReplacedWriteUint32 ?? resets.WriteUint32;
        resets.ReplacedWriteUint32 = (offset, value) => Reset(offset, value, resets.Reset, write, blocks);
    }

    private static void Reset(uint offset, long value, uint before, Action<uint, long> write, IReadOnlyList<(int Bit, Action Reset)> blocks)
    {
        write(offset, value);
        foreach (var (bit, reset) in blocks)
        {
            if (offset == 0 && (unchecked((int)value) & (1 << bit)) != 0 && (before & (1u << bit)) == 0)
            {
                reset();
            }
        }
    }

    private static int ModeOf(uint control0) => ((control0 & CR0_CPOL) != 0 ? 2 : 0) + ((control0 & CR0_CPHA) != 0 ? 1 : 0);

    // JavaScript's number.toString(16) of an integer
    private static string Hex(int value) =>
        value < 0
            ? "-" + (-(long)value).ToString("x", CultureInfo.InvariantCulture)
            : value.ToString("x", CultureInfo.InvariantCulture);

    /// <summary>
    /// A chip's I2C controller as a target (device-mode.mjs's targetMode): it takes over the block's registers once the
    /// program makes it a target (IC_CON's MASTER_MODE and IC_SLAVE_DISABLE both 0), and the bus's side calls its methods.
    /// </summary>
    public sealed class Rp2I2cTarget : II2cBusTarget
    {
        private readonly II2cBlock _i2c;
        private readonly Action<int, bool> _setInterrupt;
        private readonly Action<string> _warn;
        private readonly TargetState _t = new();

        internal Rp2I2cTarget(II2cBlock i2c, Action<int, bool> setInterrupt, Action<string> warn)
        {
            ArgumentNullException.ThrowIfNull(warn);
            _i2c = i2c;
            _setInterrupt = setInterrupt;
            _warn = warn;
            var ownRead = i2c.ReplacedReadUint32 ?? i2c.ReadUint32;
            var ownWrite = i2c.ReplacedWriteUint32 ?? i2c.WriteUint32;
            var t = _t;

            i2c.ReplacedReadUint32 = offset =>
            {
                if (!IsTarget())
                {
                    return ownRead(offset);
                }

                uint Clear(int bits)
                {
                    var was = (t.Flags & bits) != 0 ? 1u : 0u;
                    t.Flags &= ~bits;
                    Update();
                    return was;
                }

                switch (offset)
                {
                    case DATA_CMD:
                    {
                        var value = i2c.RxFIFO.Pull();
                        Update();
                        var room = t.Room;
                        t.Room = null;
                        room?.Invoke();
                        return value;
                    }

                    case STAT: return unchecked((uint)(Raw() & (int)t.Mask));
                    case INTR_MASK: return t.Mask;
                    case RAW: return unchecked((uint)Raw());
                    case CLR_INTR: return Clear(~0);
                    case CLR_RD_REQ: return Clear(RD_REQ);
                    case CLR_TX_ABRT: return Clear(TX_ABRT);
                    case CLR_RX_DONE: return Clear(RX_DONE);
                    case CLR_STOP_DET: return Clear(STOP_DET);
                    case CLR_START_DET: return Clear(START_DET);
                    case CLR_RESTART_DET: return Clear(RESTART_DET);
                    case STATUS:
                        return (t.Addressed ? 0x41u : 0) | (i2c.RxFIFO.Empty ? 0 : 0x08u) | (i2c.TxFIFO.Empty ? 0x04u : 0) | 0x02u;
                    default: return ownRead(offset);
                }
            };

            i2c.ReplacedWriteUint32 = (offset, value) =>
            {
                if (offset == INTR_MASK)
                {
                    t.Mask = unchecked((uint)value);
                    if (IsTarget())
                    {
                        Update();
                        return;
                    }
                }

                if (!IsTarget())
                {
                    ownWrite(offset, value);
                    return;
                }

                if (offset == DATA_CMD)
                {
                    if ((t.Flags & TX_ABRT) != 0)
                    {
                        return; // the FIFO is held empty until the abort is cleared
                    }

                    i2c.TxFIFO.Push(unchecked((uint)value) & 0xff);
                    var wants = t.Wants;
                    t.Wants = null;
                    wants?.Invoke();
                }
                else if (offset == ENABLE)
                {
                    i2c.Enable = unchecked((uint)value);
                    if ((value & 1) == 0)
                    {
                        i2c.TxFIFO.Reset();
                        i2c.RxFIFO.Reset();
                        t.Addressed = false;
                    }

                    Update();
                }
                else
                {
                    ownWrite(offset, value);
                }
            };
        }

        public int Epoch => _t.Epoch;

        private bool IsTarget() => (_i2c.Control & (CON_MASTER | CON_SLAVE_DISABLE)) == 0;

        private bool Enabled() => IsTarget() && (_i2c.Enable & 1) != 0;

        private int Raw() => _t.Flags | (_i2c.RxFIFO.ItemCount > _i2c.RxThreshold ? RX_FULL : 0);

        // the interrupt line, a level: raised again as long as it is high when the core has left the handler (Poll)
        private void Update()
        {
            var high = Enabled() && (Raw() & (int)_t.Mask) != 0;
            if (high != _t.Line)
            {
                _t.Line = high;
                _setInterrupt(_i2c.Irq, high);
            }
        }

        /// <summary>The interrupt raised again while its line is high (two-chips.mjs calls it before each step).</summary>
        public void Poll()
        {
            if (_t.Line)
            {
                _setInterrupt(_i2c.Irq, true);
            }
        }

        /// <summary>RESETS: the block as at power-up.</summary>
        public void Reset()
        {
            var t = _t;
            t.Epoch++;
            t.Addressed = false;
            t.Reading = false;
            t.Wants = null;
            t.Flags = 0;
            t.Mask = 0;
            var room = t.Room;
            t.Room = null;
            room?.Invoke();
            Update();
            _i2c.RxFIFO.Reset();
            _i2c.TxFIFO.Reset();
            _i2c.Control = CON_SLAVE_DISABLE | (1 << 5) | (2 << 1) | CON_MASTER;
            _i2c.Enable = 0;
            _i2c.IntRaw = 0;
            _i2c.IntEnable = 0;
            _i2c.ResetTransferState(); // state 0, busy, stop and pendingRestart false
            _i2c.SlaveAddress = 0x55;
        }

        // what the target does to the bus
        public bool Holds() => Enabled() && (_t.Wants is not null || _t.Room is not null);

        public bool SdaLow() => Enabled() && _t.Sending is { } sending && (sending & 0x80) == 0;

        public void Start(bool restart)
        {
            var t = _t;
            t.Sending = null;
            if (!Enabled())
            {
                return;
            }

            if (restart && t.Addressed)
            {
                t.Flags |= RESTART_DET;
            }

            t.Flags |= START_DET;
            t.Addressed = false;
            Update();
        }

        public bool Address(int address, bool reading)
        {
            var t = _t;
            if (!Enabled() || (_i2c.SlaveAddress & 0x7f) != address)
            {
                return false;
            }

            t.Addressed = true;
            t.Reading = reading;
            t.First = true;
            if (reading && !_i2c.TxFIFO.Empty)
            {
                _warn(string.Create(CultureInfo.InvariantCulture,
                    $"I2C target: {_i2c.TxFIFO.ItemCount} bytes left in the transmit FIFO at a read: TX_ABRT"));
                _i2c.TxFIFO.Reset();
                t.Flags |= TX_ABRT;
            }

            if (reading)
            {
                Request();
            }

            return true;
        }

        public void Request()
        {
            if (_i2c.TxFIFO.Empty)
            {
                _t.Flags |= RD_REQ;
                Update();
            }
        }

        // the controller's byte has been clocked: acknowledged once it is in the FIFO, which may hold the clock
        public void Write(int value, Action<bool> done)
        {
            ArgumentNullException.ThrowIfNull(done);
            var t = _t;
            if (!Enabled())
            {
                done(false);
                return;
            }

            void Store()
            {
                _i2c.RxFIFO.Push(unchecked((uint)value) | (t.First ? FIRST_DATA_BYTE : 0));
                t.First = false;
                Update();
                done(true);
            }

            if (!_i2c.RxFIFO.Full)
            {
                Store();
            }
            else if ((_i2c.Control & CON_RX_FULL_HOLDS) != 0)
            {
                t.Room = () =>
                {
                    if (!_i2c.RxFIFO.Full)
                    {
                        Store();
                    }
                };
            }
            else
            {
                _warn("I2C target: a byte lost, the receive FIFO was full");
                done(true);
            }
        }

        // the controller wants a byte: given once there is one
        public void Read(Action<int> done)
        {
            ArgumentNullException.ThrowIfNull(done);
            var t = _t;
            void Give()
            {
                t.Sending = Enabled() ? (int)(_i2c.TxFIFO.Pull() & 0xff) : 0xff;
                done(t.Sending.Value);
            }

            if (Enabled() && _i2c.TxFIFO.Empty)
            {
                t.Wants = Give;
            }
            else
            {
                Give();
            }
        }

        // the byte's ninth clock: the controller wants another, or not
        public void Acknowledged(bool more)
        {
            var t = _t;
            t.Sending = null;
            if (!Enabled())
            {
                return;
            }

            if (more)
            {
                Request();
            }
            else
            {
                t.Flags |= RX_DONE;
                Update();
            }
        }

        public void Stop()
        {
            var t = _t;
            t.Sending = null;
            if (Enabled() && (t.Addressed || (_i2c.Control & CON_STOP_IF_ADDRESSED) == 0))
            {
                t.Flags |= STOP_DET;
            }

            t.Addressed = false;
            Update();
        }

        // device-mode.mjs's t
        private sealed class TargetState
        {
            public bool Addressed;
            public bool Reading;
            public Action? Wants;
            public Action? Room;
            public int Flags;
            public uint Mask;
            public bool Line;
            public int Epoch;
            public int? Sending; // undefined in device-mode.mjs: null
            public bool First; // undefined (false) until the first address
        }
    }

    /// <summary>
    /// A chip's SPI controller as a peripheral (device-mode.mjs's peripheralMode): it takes over SSPDR's writes once the
    /// program makes it a peripheral (SSPCR1's MS), and the bus's side calls its methods.
    /// </summary>
    public sealed class Rp2SpiPeripheral : ISpiBusPeripheral
    {
        private readonly ISpiBlock _spi;
        private readonly Action<int, bool> _setInterrupt;
        private readonly Action<string> _warn;
        private bool _selected;
        private bool _ready;

        internal Rp2SpiPeripheral(ISpiBlock spi, Action<int, bool> setInterrupt, Action<string> warn)
        {
            ArgumentNullException.ThrowIfNull(warn);
            _spi = spi;
            _setInterrupt = setInterrupt;
            _warn = warn;
            var ownWrite = spi.ReplacedWriteUint32 ?? spi.WriteUint32;
            spi.ReplacedWriteUint32 = (offset, value) =>
            {
                if (offset == DR && IsPeripheral())
                {
                    if (!spi.TxFIFO.Full)
                    {
                        spi.TxFIFO.Push(unchecked((uint)value) & 0xff);
                        spi.FifosUpdated();
                    }

                    return;
                }

                ownWrite(offset, value);
                if (offset == CR1 && !Enabled())
                {
                    _ready = false;
                }
            };
        }

        private bool IsPeripheral() => (_spi.Control1 & CR1_SLAVE) != 0;

        private bool Enabled() => IsPeripheral() && (_spi.Control1 & CR1_ENABLE) != 0;

        /// <summary>The interrupt raised again while the block's is (two-chips.mjs calls it before each step).</summary>
        public void Poll()
        {
            if (_spi.IntStatus != 0)
            {
                _setInterrupt(_spi.Irq, true);
            }
        }

        /// <summary>RESETS: the block as at power-up.</summary>
        public void Reset()
        {
            _spi.RxFIFO.Reset();
            _spi.TxFIFO.Reset();
            _spi.Busy = false;
            _spi.Control0 = 0;
            _spi.Control1 = 0;
            _spi.DmaControl = 0;
            _spi.ClockDivisor = 0;
            _spi.IntRaw = 0;
            _spi.IntEnable = 0;
            _ready = false;
            _setInterrupt(_spi.Irq, false);
        }

        public void Select(bool low)
        {
            if (low && !_selected)
            {
                _ready = Enabled();
                if (!_ready)
                {
                    _warn("SPI peripheral: selected before it was ready");
                }
            }

            _selected = low;
        }

        // a frame of the controller's: what goes out from its start, and what is taken at its end
        public int Begin(int mode)
        {
            if (!Enabled() || !_selected || !_ready)
            {
                return _selected ? 0x5a : 0xff; // bits of a frame it joined in the middle; or its TX not looked at
            }

            var own = ModeOf(_spi.Control0);
            if (mode != own)
            {
                _warn(string.Create(CultureInfo.InvariantCulture, $"SPI peripheral: in mode {own}, the controller in mode {mode}"));
            }

            if (_spi.TxFIFO.Empty)
            {
                _warn("SPI peripheral: its transmit FIFO was empty");
                return 0x00;
            }

            var value = _spi.TxFIFO.Pull();
            _spi.FifosUpdated();
            return (int)value;
        }

        public void End(int value)
        {
            if (!Enabled() || !_selected)
            {
                return;
            }

            if (_spi.RxFIFO.Full)
            {
                _warn("SPI peripheral: a byte lost, the receive FIFO was full");
                _spi.IntRaw |= 1;
                _spi.CheckInterrupts();
            }
            else
            {
                _spi.RxFIFO.Push(_ready ? unchecked((uint)value) : 0x5a);
                _spi.FifosUpdated();
            }
        }
    }

    // spiController's object
    private sealed class Rp2SpiController(IRp2Spi spi, Func<double> clkPeri) : ISpiBusController
    {
        public int Mode() => ModeOf(spi.Control0);

        public double BitNanos() => (double)(spi.ClockDivisor * (1 + ((spi.Control0 >> 8) & 0xff))) * 1e9 / clkPeri();

        public Action<int> OnTransmit
        {
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                spi.OnTransmit = frame => value(unchecked((int)frame));
            }
        }

        public void CompleteTransmit(int value) => spi.CompleteTransmit(unchecked((uint)value));
    }

    // an RP2 chip's RPI2C as wireI2c takes the controller
    private sealed class Rp2I2cController(IRp2I2c i2c) : II2cBusController
    {
        public Action<bool> OnStart { set => i2c.OnStart = value; }

        public Action<int, int> OnConnect
        {
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                i2c.OnConnect = (address, mode) => value(address, (int)mode);
            }
        }

        public Action<int> OnWriteByte
        {
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                i2c.OnWriteByte = cmd => value(unchecked((int)cmd));
            }
        }

        public Action<bool> OnReadByte { set => i2c.OnReadByte = value; }

        public Action OnStop { set => i2c.OnStop = value; }

        public void CompleteStart() => i2c.CompleteStart();

        public void CompleteConnect(bool answered) => i2c.CompleteConnect(answered);

        public void CompleteWrite(bool taken) => i2c.CompleteWrite(taken);

        public void CompleteRead(int value) => i2c.CompleteRead(unchecked((uint)value));

        public void CompleteStop() => i2c.CompleteStop();
    }

    // tools/avr-sim's targetMode object on wireI2c's side
    private sealed class AvrI2cTarget(AvrDeviceMode.I2cTarget target) : II2cBusTarget
    {
        public int Epoch => target.Epoch;

        public bool Holds() => target.Holds();

        public bool SdaLow() => target.SdaLow();

        public void Start(bool restart) => target.Start(restart);

        public bool Address(int address, bool reading) => target.Address(address, reading);

        public void Write(int value, Action<bool> done) => target.Write(value, done);

        public void Read(Action<int> done) => target.Read(done);

        public void Acknowledged(bool more) => target.Acknowledged(more);

        public void Stop() => target.Stop();
    }

    // tools/avr-sim's peripheralMode object on wireSpi's side
    private sealed class AvrSpiPeripheral(AvrDeviceMode.SpiPeripheral peripheral) : ISpiBusPeripheral
    {
        public void Select(bool low) => peripheral.Select(low);

        public int Begin(int mode) => peripheral.Begin(mode);

        public void End(int value) => peripheral.End(value);
    }

    // what targetMode uses of an RPI2C: its fields, its own readUint32 and writeUint32 and their replacements
    internal interface II2cBlock
    {
        uint Control { get; set; }

        uint Enable { get; set; }

        uint IntRaw { set; }

        uint IntEnable { set; }

        uint SlaveAddress { get; set; }

        uint RxThreshold { get; }

        FIFO RxFIFO { get; }

        FIFO TxFIFO { get; }

        int Irq { get; }

        Func<uint, uint>? ReplacedReadUint32 { get; set; }

        Action<uint, long>? ReplacedWriteUint32 { get; set; }

        uint ReadUint32(uint offset);

        void WriteUint32(uint offset, long value);

        void ResetTransferState();
    }

    // what peripheralMode uses of an RPSPI
    internal interface ISpiBlock
    {
        bool Busy { set; }

        uint Control0 { get; set; }

        uint Control1 { get; set; }

        uint DmaControl { set; }

        uint ClockDivisor { set; }

        uint IntRaw { get; set; }

        uint IntEnable { set; }

        uint IntStatus { get; }

        int Irq { get; }

        FIFO RxFIFO { get; }

        FIFO TxFIFO { get; }

        Action<uint, long>? ReplacedWriteUint32 { get; set; }

        void WriteUint32(uint offset, long value);

        void FifosUpdated();

        void CheckInterrupts();
    }

    private sealed class Rp2040I2cBlock(Rp2040I2c i2c) : II2cBlock
    {
        private readonly Rp2040I2c _i2c = i2c ?? throw new ArgumentNullException(nameof(i2c));

        public uint Control { get => _i2c.Control; set => _i2c.Control = value; }

        public uint Enable { get => _i2c.Enable; set => _i2c.Enable = value; }

        public uint IntRaw { set => _i2c.IntRaw = value; }

        public uint IntEnable { set => _i2c.IntEnable = value; }

        public uint SlaveAddress { get => _i2c.SlaveAddress; set => _i2c.SlaveAddress = value; }

        public uint RxThreshold => _i2c.RxThreshold;

        public FIFO RxFIFO => _i2c.RxFIFO;

        public FIFO TxFIFO => _i2c.TxFIFO;

        public int Irq => _i2c.Irq;

        public Func<uint, uint>? ReplacedReadUint32 { get => _i2c.ReplacedReadUint32; set => _i2c.ReplacedReadUint32 = value; }

        public Action<uint, long>? ReplacedWriteUint32 { get => _i2c.ReplacedWriteUint32; set => _i2c.ReplacedWriteUint32 = value; }

        public uint ReadUint32(uint offset) => _i2c.ReadUint32(offset);

        public void WriteUint32(uint offset, long value) => _i2c.WriteUint32(offset, value);

        public void ResetTransferState() => _i2c.ResetTransferState();
    }

    private sealed class Rp2350I2cBlock(Rp2350I2c i2c) : II2cBlock
    {
        private readonly Rp2350I2c _i2c = i2c ?? throw new ArgumentNullException(nameof(i2c));

        public uint Control { get => _i2c.Control; set => _i2c.Control = value; }

        public uint Enable { get => _i2c.Enable; set => _i2c.Enable = value; }

        public uint IntRaw { set => _i2c.IntRaw = value; }

        public uint IntEnable { set => _i2c.IntEnable = value; }

        public uint SlaveAddress { get => _i2c.SlaveAddress; set => _i2c.SlaveAddress = value; }

        public uint RxThreshold => _i2c.RxThreshold;

        public FIFO RxFIFO => _i2c.RxFIFO;

        public FIFO TxFIFO => _i2c.TxFIFO;

        public int Irq => _i2c.Irq;

        public Func<uint, uint>? ReplacedReadUint32 { get => _i2c.ReplacedReadUint32; set => _i2c.ReplacedReadUint32 = value; }

        public Action<uint, long>? ReplacedWriteUint32 { get => _i2c.ReplacedWriteUint32; set => _i2c.ReplacedWriteUint32 = value; }

        public uint ReadUint32(uint offset) => _i2c.ReadUint32(offset);

        public void WriteUint32(uint offset, long value) => _i2c.WriteUint32(offset, value);

        public void ResetTransferState() => _i2c.ResetTransferState();
    }

    private sealed class Rp2040SpiBlock(Rp2040Spi spi) : ISpiBlock
    {
        private readonly Rp2040Spi _spi = spi ?? throw new ArgumentNullException(nameof(spi));

        public bool Busy { set => _spi.Busy = value; }

        public uint Control0 { get => _spi.Control0; set => _spi.Control0 = value; }

        public uint Control1 { get => _spi.Control1; set => _spi.Control1 = value; }

        public uint DmaControl { set => _spi.DmaControl = value; }

        public uint ClockDivisor { set => _spi.ClockDivisor = value; }

        public uint IntRaw { get => _spi.IntRaw; set => _spi.IntRaw = value; }

        public uint IntEnable { set => _spi.IntEnable = value; }

        public uint IntStatus => _spi.IntStatus;

        public int Irq => _spi.Irq;

        public FIFO RxFIFO => _spi.RxFIFO;

        public FIFO TxFIFO => _spi.TxFIFO;

        public Action<uint, long>? ReplacedWriteUint32 { get => _spi.ReplacedWriteUint32; set => _spi.ReplacedWriteUint32 = value; }

        public void WriteUint32(uint offset, long value) => _spi.WriteUint32(offset, value);

        public void FifosUpdated() => _spi.FifosUpdated();

        public void CheckInterrupts() => _spi.CheckInterrupts();
    }

    private sealed class Rp2350SpiBlock(Rp2350Spi spi) : ISpiBlock
    {
        private readonly Rp2350Spi _spi = spi ?? throw new ArgumentNullException(nameof(spi));

        public bool Busy { set => _spi.Busy = value; }

        public uint Control0 { get => _spi.Control0; set => _spi.Control0 = value; }

        public uint Control1 { get => _spi.Control1; set => _spi.Control1 = value; }

        public uint DmaControl { set => _spi.DmaControl = value; }

        public uint ClockDivisor { set => _spi.ClockDivisor = value; }

        public uint IntRaw { get => _spi.IntRaw; set => _spi.IntRaw = value; }

        public uint IntEnable { set => _spi.IntEnable = value; }

        public uint IntStatus => _spi.IntStatus;

        public int Irq => _spi.Irq;

        public FIFO RxFIFO => _spi.RxFIFO;

        public FIFO TxFIFO => _spi.TxFIFO;

        public Action<uint, long>? ReplacedWriteUint32 { get => _spi.ReplacedWriteUint32; set => _spi.ReplacedWriteUint32 = value; }

        public void WriteUint32(uint offset, long value) => _spi.WriteUint32(offset, value);

        public void FifosUpdated() => _spi.FifosUpdated();

        public void CheckInterrupts() => _spi.CheckInterrupts();
    }
}
