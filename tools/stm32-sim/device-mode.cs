// I2C1 and SPI1 of the STM32F103 and the STM32F411 as devices of a bus, for Renode, whose own models of them are
// controllers only: what ChipSharp's I2cTarget and SpiPeripheral need to run there. The registers and flags as ST's
// RM0008 (26, 25, 13, 7) and RM0383 (18, 20, 9, 6) describe them, the two DMA channels SPI1 uses, the RCC's resets, and a
// script that plays the controller of the bus, byte by byte, in virtual time. Written from the same reading of the
// manuals as the runtime: it shows that the runtime does what the manual says, not that the chip does.
// device-mode.mjs loads it, and says how to run it and what the scripts are.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public abstract class DeviceModeScript : IPeripheral
    {
        protected DeviceModeScript(IMachine machine)
        {
            Machine = machine;
        }

        public abstract void Reset();

        // Starts the script after so many microseconds of virtual time
        public void Play(string script, string results, ulong microseconds)
        {
            this.results = results;
            steps = Run(File.ReadAllLines(script).Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#')).GetEnumerator();
            Next(microseconds);
        }

        protected abstract IEnumerable<double> Operation(string[] words);

        protected void Result(string text)
        {
            var at = Machine.ElapsedVirtualTime.TimeElapsed.TotalMicroseconds;
            File.AppendAllText(results, string.Format(CultureInfo.InvariantCulture, "{0,9:0.0} {1}\n", at / 1000.0, text));
        }

        private IEnumerable<double> Run(IEnumerable<string> lines)
        {
            foreach(var line in lines)
            {
                var words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if(words[0] == "wait")
                {
                    yield return double.Parse(words[1], CultureInfo.InvariantCulture);
                    continue;
                }

                foreach(var delay in Operation(words))
                {
                    yield return delay;
                }
            }

            Result("end");
        }

        private void Next(double microseconds)
        {
            Machine.ScheduleAction(TimeInterval.FromMicroseconds((ulong)Math.Max(1, Math.Round(microseconds))), _ =>
            {
                if(steps.MoveNext())
                {
                    Next(steps.Current);
                }
            });
        }

        protected readonly IMachine Machine;
        private IEnumerator<double> steps;
        private string results;
    }

    public class DeviceModeI2c : DeviceModeScript, IDoubleWordPeripheral, IKnownSize
    {
        public DeviceModeI2c(IMachine machine) : base(machine)
        {
            EventInterrupt = new GPIO();
            ErrorInterrupt = new GPIO();
        }

        public long Size { get { return 0x400; } }

        public GPIO EventInterrupt { get; private set; }

        public GPIO ErrorInterrupt { get; private set; }

        // The time a byte takes on the wire, in microseconds: 9 clocks (400 kHz)
        public double ByteTime { get; set; } = 22.5;

        // The controller gives up on a clock held this long
        public double Patience { get; set; } = 1100;

        public override void Reset()
        {
            cr1 = cr2 = oar1 = sr1 = other = 0;
            data = shift = 0;
            transmitting = dataFull = shiftFull = addressed = false;
            Update();
        }

        public uint ReadDoubleWord(long offset)
        {
            switch(offset)
            {
                case 0x00: return cr1;
                case 0x04: return cr2;
                case 0x08: return oar1;
                case 0x10:
                    var value = data;
                    if((sr1 & BTF) != 0 && !transmitting && statusRead)
                    {
                        data = shift; // the byte that waited in the shift register: RxNE stays
                        sr1 &= ~BTF;
                    }
                    else
                    {
                        sr1 &= ~RXNE;
                    }

                    Update();
                    return value;
                case 0x14:
                    statusRead = true;
                    return sr1;
                case 0x18:
                    if(statusRead && (sr1 & ADDR) != 0)
                    {
                        sr1 &= ~ADDR;
                        statusRead = false;
                        if(transmitting)
                        {
                            sr1 |= TXE;
                        }
                    }

                    var status = (transmitting ? 4u : 0u) | 2u;
                    Update();
                    return status;
                default: return other;
            }
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            switch(offset)
            {
                case 0x00:
                    cr1 = (value & 1) == 0 || (cr1 & 1) == 0 ? value & ~ACK : value; // ACK stays 0 until PE is 1
                    if(statusRead)
                    {
                        sr1 &= ~STOPF;
                    }

                    break;
                case 0x04: cr2 = value; break;
                case 0x08: oar1 = value; break;
                case 0x10:
                    if(!transmitting)
                    {
                        Result("! DR written, not transmitting");
                        break;
                    }

                    data = (byte)value;
                    if(!shiftFull) // the first byte of a read, or after BTF: straight into the shift register, TxE stays
                    {
                        shift = data;
                        shiftFull = true;
                        sr1 &= ~BTF;
                    }
                    else
                    {
                        if(dataFull)
                        {
                            Result("! DR written twice");
                        }

                        dataFull = true;
                        sr1 &= ~TXE;
                    }

                    break;
                case 0x14: sr1 &= value | 0xffu; break;
                default: other = value; break;
            }

            Update();
        }

        protected override IEnumerable<double> Operation(string[] words)
        {
            var address = int.Parse(words[1]);
            var bytes = new List<byte>();
            var count = 0;
            if(words[0] == "r")
            {
                count = int.Parse(words[2]);
            }
            else
            {
                var end = Array.IndexOf(words, ":");
                bytes = words.Skip(2).Take((end < 0 ? words.Length : end) - 2).Select(byte.Parse).ToList();
                count = end < 0 ? 0 : int.Parse(words[end + 1]);
            }

            var held = 0.0;
            var text = string.Join(" ", words) + " ->";
            var gone = false;
            if(words[0] != "r")
            {
                yield return ByteTime;
                if(!Address(address, false))
                {
                    text += " no answer";
                    gone = true;
                }

                foreach(var one in bytes)
                {
                    if(gone)
                    {
                        break;
                    }

                    var waited = 0.0;
                    while(Holding && waited < Patience)
                    {
                        waited += 1;
                        yield return 1;
                    }

                    held += waited;
                    if(waited >= Patience)
                    {
                        gone = true;
                        text += " gave up";
                        break;
                    }

                    yield return ByteTime;
                    if((sr1 & RXNE) != 0)
                    {
                        shift = one;
                        sr1 |= BTF;
                    }
                    else
                    {
                        data = one;
                        sr1 |= RXNE;
                    }

                    Update();
                }
            }

            if(count > 0 && !gone)
            {
                if(words[0] == "wr")
                {
                    var waited = 0.0;
                    while(Holding && waited < Patience)
                    {
                        waited += 1;
                        yield return 1;
                    }

                    held += waited;
                    transmitting = false;
                    sr1 &= ~(TXE | BTF);
                }

                yield return ByteTime;
                if(!Address(address, true))
                {
                    text += " no answer";
                    gone = true;
                }

                for(var i = 0; i < count && !gone; i++)
                {
                    var waited = 0.0;
                    while(Holding && waited < Patience)
                    {
                        waited += 1;
                        yield return 1;
                    }

                    held += waited;
                    if(waited >= Patience)
                    {
                        gone = true;
                        text += " gave up";
                        break;
                    }

                    yield return ByteTime;
                    text += " " + shift;
                    if(i == count - 1)
                    {
                        sr1 |= AF;
                    }
                    else if(dataFull)
                    {
                        shift = data;
                        dataFull = false;
                        sr1 |= TXE;
                    }
                    else
                    {
                        shiftFull = false;
                        sr1 |= BTF;
                    }

                    Update();
                }
            }

            // the stop, once the target lets go of the clock
            var last = 0.0;
            while(Holding && !gone && last < Patience)
            {
                last += 1;
                yield return 1;
            }

            held += last;
            yield return 3;
            if(addressed)
            {
                if(!transmitting)
                {
                    sr1 |= STOPF; // not after a byte that was not acknowledged
                }

                addressed = false;
            }

            sr1 &= ~(transmitting ? TXE | BTF : TXE);
            transmitting = dataFull = shiftFull = false;
            Update();
            Result(text + (held > 0 ? string.Format(CultureInfo.InvariantCulture, " (held {0:0} us)", held) : ""));
            yield return 3;
        }

        private bool Address(int address, bool read)
        {
            transmitting = dataFull = shiftFull = false;
            sr1 &= ~TXE;
            if((cr1 & 1) == 0 || (cr1 & ACK) == 0 || ((oar1 >> 1) & 0x7f) != address)
            {
                return false;
            }

            if((sr1 & ADDR) != 0)
            {
                Result("! ADDR still set at the next address");
            }

            addressed = true;
            transmitting = read;
            statusRead = false;
            sr1 |= ADDR;
            Update();
            return true;
        }

        // SCL held low by the target
        private bool Holding
        {
            get
            {
                return (sr1 & ADDR) != 0 || (sr1 & BTF) != 0 || (transmitting && !shiftFull);
            }
        }

        private void Update()
        {
            var events = (sr1 & (ADDR | STOPF | BTF)) != 0 || ((cr2 & 0x400) != 0 && (sr1 & (TXE | RXNE)) != 0);
            EventInterrupt.Set((cr2 & 0x200) != 0 && events);
            ErrorInterrupt.Set((cr2 & 0x100) != 0 && (sr1 & 0x0f00) != 0);
        }

        private const uint ADDR = 1u << 1, BTF = 1u << 2, STOPF = 1u << 4, RXNE = 1u << 6, TXE = 1u << 7, AF = 1u << 10;
        private const uint ACK = 1u << 10;
        private uint cr1, cr2, oar1, sr1, other;
        private byte data, shift;
        private bool transmitting, dataFull, shiftFull, addressed, statusRead;
    }

    // SPI1 and the two DMA channels it asks: channels 2 and 3 of the F1's DMA1, or streams 0 and 3 of the F4's DMA2
    public class DeviceModeSpi : DeviceModeScript, IDoubleWordPeripheral, IKnownSize
    {
        public DeviceModeSpi(IMachine machine, IGPIOReceiver selectPort) : base(machine)
        {
            this.selectPort = selectPort;
        }

        public long Size { get { return 0x400; } }

        public DeviceModeDma Dma { get; set; }

        public override void Reset()
        {
            cr1 = cr2 = 0;
            status = TXE;
            fullToSend = false;
        }

        public uint ReadDoubleWord(long offset)
        {
            switch(offset)
            {
                case 0x00: return cr1;
                case 0x04: return cr2;
                case 0x08: return status;
                case 0x0c:
                    status &= ~RXNE;
                    return received;
                default: return 0;
            }
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            switch(offset)
            {
                case 0x00: cr1 = value; break;
                case 0x04:
                    cr2 = value;
                    Requests();
                    break;
                case 0x0c:
                    toSend = (byte)value;
                    fullToSend = true;
                    status &= ~TXE;
                    break;
            }
        }

        public void Requests()
        {
            if((cr2 & 2) != 0 && (status & TXE) != 0)
            {
                byte value;
                if(Dma.Take(out value))
                {
                    WriteDoubleWord(0x0c, value);
                }
            }

            if((cr2 & 1) != 0 && (status & RXNE) != 0 && Dma.Give((byte)received))
            {
                status &= ~RXNE;
            }
        }

        protected override IEnumerable<double> Operation(string[] words)
        {
            if(words[0] == "select")
            {
                selectPort.OnGPIO(4, false);
                yield return double.Parse(words[1], CultureInfo.InvariantCulture);
                selectPort.OnGPIO(4, true);
                Result("select");
                yield break;
            }

            var byteTime = 8e6 / double.Parse(words[1], CultureInfo.InvariantCulture);
            var got = new List<string>();
            selectPort.OnGPIO(4, false);
            yield return byteTime / 2;
            foreach(var one in words.Skip(2).Select(byte.Parse))
            {
                var enabled = (cr1 & 0x40) != 0;
                var sending = enabled ? (fullToSend ? toSend.ToString() : "stale") : "off";
                fullToSend = false;
                status |= TXE;
                Requests();
                yield return byteTime;
                got.Add(sending);
                if((cr1 & 0x40) == 0 || !enabled)
                {
                    continue;
                }

                if((status & RXNE) != 0)
                {
                    status |= 0x40; // OVR: the byte is lost
                }
                else
                {
                    received = one;
                    status |= RXNE;
                    Requests();
                }
            }

            yield return byteTime / 2;
            selectPort.OnGPIO(4, true);
            Result(string.Join(" ", words) + " -> " + string.Join(" ", got));
        }

        private const uint RXNE = 1, TXE = 2;
        private readonly IGPIOReceiver selectPort;
        private uint cr1, cr2, status = TXE, received;
        private byte toSend;
        private bool fullToSend;
    }

    public class DeviceModeDma : IDoubleWordPeripheral, IKnownSize
    {
        public DeviceModeDma(IMachine machine, DeviceModeSpi spi, bool streams)
        {
            bus = machine.GetSystemBus(this);
            this.streams = streams;
            this.spi = spi;
            spi.Dma = this;
            IRQ = new GPIO();
        }

        public long Size { get { return 0x400; } }

        public GPIO IRQ { get; private set; }

        public void Reset()
        {
            registers.Clear();
            flags = 0;
            IRQ.Set(false);
        }

        public uint ReadDoubleWord(long offset)
        {
            return offset == 0 ? flags : Get(offset);
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            if(offset == (streams ? 0x08 : 0x04))
            {
                flags &= ~(streams ? value : (value & 0x100) != 0 ? value | 0xf00 : value);
                Update();
                return;
            }

            registers[offset] = value;
            if(offset == Receive || offset == Send)
            {
                var channel = channels[offset == Send ? 1 : 0];
                if((value & 1) != 0)
                {
                    channel.Left = channel.Count = Get(offset + 4);
                    channel.At = Get(offset + 12);
                }

                Update();
                spi.Requests();
            }
        }

        // A byte for SPI1's data register
        public bool Take(out byte value)
        {
            var channel = channels[1];
            var control = Get(Send);
            value = 0;
            if((control & 1) == 0 || channel.Left == 0)
            {
                return false;
            }

            var increments = (control & (streams ? 0x400u : 0x80u)) != 0;
            value = bus.ReadByte(channel.At + (increments ? channel.Count - channel.Left : 0));
            channel.Left--;
            if(channel.Left == 0)
            {
                flags |= streams ? 1u << 27 : 1u << 9;
                if((control & (streams ? 0x100u : 0x20u)) != 0)
                {
                    channel.Left = channel.Count;
                }
                else if(streams)
                {
                    registers[Send] = control & ~1u;
                }

                Update();
            }

            return true;
        }

        // A byte from SPI1's data register
        public bool Give(byte value)
        {
            var channel = channels[0];
            if((Get(Receive) & 1) == 0 || channel.Left == 0)
            {
                return false;
            }

            bus.WriteByte(channel.At + channel.Count - channel.Left, value);
            channel.Left--;
            registers[Receive + 4] = channel.Left;
            return true;
        }

        private long Receive { get { return streams ? 0x10 : 0x1c; } }

        private long Send { get { return streams ? 0x58 : 0x30; } }

        private uint Get(long offset)
        {
            uint value;
            return registers.TryGetValue(offset, out value) ? value : 0;
        }

        private void Update()
        {
            IRQ.Set((Get(Send) & (streams ? 0x10u : 0x02u)) != 0 && (flags & (streams ? 1u << 27 : 1u << 9)) != 0);
        }

        private class Channel
        {
            public uint At, Count, Left;
        }

        private readonly Channel[] channels = { new Channel(), new Channel() };
        private readonly Dictionary<long, uint> registers = new Dictionary<long, uint>();
        private readonly IBusController bus;
        private readonly DeviceModeSpi spi;
        private readonly bool streams;
        private uint flags;
    }

    // The RCC as the start-up waits for it, and the resets of I2C1 and SPI1
    public class DeviceModeRcc : IDoubleWordPeripheral, IKnownSize
    {
        public DeviceModeRcc(DeviceModeI2c i2c, DeviceModeSpi spi, bool f4)
        {
            this.i2c = i2c;
            this.spi = spi;
            this.f4 = f4;
        }

        public long Size { get { return 0x400; } }

        public void Reset()
        {
            registers.Clear();
        }

        public uint ReadDoubleWord(long offset)
        {
            uint value;
            registers.TryGetValue(offset, out value);
            if(offset == 0)
            {
                value |= 0x83u | ((value & 0x01010000u) << 1); // each clock ready as soon as it is on
            }
            else if(offset == (f4 ? 0x08 : 0x04))
            {
                value = (value & ~0xcu) | ((value & 3u) << 2);
            }

            return value;
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            registers[offset] = value;
            if(offset == (f4 ? 0x20 : 0x10) && (value & (1u << 21)) != 0)
            {
                i2c.Reset();
            }

            if(offset == (f4 ? 0x24 : 0x0c) && (value & (1u << 12)) != 0)
            {
                spi.Reset();
            }
        }

        private readonly Dictionary<long, uint> registers = new Dictionary<long, uint>();
        private readonly DeviceModeI2c i2c;
        private readonly DeviceModeSpi spi;
        private readonly bool f4;
    }
}
