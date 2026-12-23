//
// Copyright (c) 2010-2026 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//
// Changed for ChipSharp's Thread tests (Nrf52840ThreadRenodeTests), 2026. The original is NRF52840_Radio.cs of
// github.com/renode/renode-infrastructure at commit
// 307cda72ddfeb8580518d87586cc0facb73740f5 (src/Emulator/Peripherals/Peripherals/Wireless/NRF52840_Radio.cs).
// The licence's text is in THIRD-PARTY-NOTICES.txt, entry 33. The changes:
// - 802.15.4 only, at 250 kbit/s, in place of Bluetooth's frames and times: ramp-up, start of frame, bit count, end
// - PHYEND, FRAMESTART, MHRMATCH, the channel check (CCA) and the energy scan (always quiet), with their shortcuts
// - a frame is lost when the receiver is not listening; the original keeps it for later
// - the frame's bytes are read while it is on the air, as the driver encrypts it after the start; the CRC is made here
// - counters (FramesSent, FramesReceived, FramesMissed, FramesLate) and a log of every frame (Trace)
// - Bluetooth LE no longer works with it
//
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Time;
using Antmicro.Renode.Utilities;

namespace Antmicro.Renode.Peripherals.Wireless
{
    public class ThreadRadio : BasicDoubleWordPeripheral, IRadio, IKnownSize, INRFEventProvider
    {
        public ThreadRadio(IMachine machine) : base(machine)
        {
            IRQ = new GPIO();
            interruptManager = new InterruptManager<Events>(this, IRQ, "RadioIrq");
            shorts = new Shorts();
            events = new IFlagRegisterField[(int)Events.PHYEnd + 1];
            rxBuffer = new ConcurrentQueue<KeyValuePair<byte[], IRadio>>();
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            radioState = State.Disabled;
            interruptManager.Reset();
            base.Reset();
            addressPrefixes = new byte[8];
            epoch++; receiving = false; bits = 0;
        }

        // 802.15.4 at 250 kbit/s: 32 us a byte, 4 us a bit; before the length byte 4 bytes of preamble and the start's
        private const int ByteTime = 32, HeaderTime = 5 * ByteTime, RampTime = 40, DisableTime = 6, CcaTime = 128;

        public void ReceiveFrame(byte[] frame, IRadio sender)
        {
            airBusyUntil = (sender is ThreadRadio s ? s.SentAt : Now) + TimeInterval.FromMicroseconds((uint)(HeaderTime + ByteTime * (frame.Length + 1)));
            if(radioState != State.Rx || receiving)
            {
                FramesMissed++;
                Say("lost", frame, radioState.ToString() + (receiving ? " receiving" : ""));
                return;
            }
            receiving = true;
            FramesReceived++;
            var to = (uint)packetPointer.Value;
            var late = sender is ThreadRadio from ? (int)(Now - from.SentAt).TotalMicroseconds : 0;
            After(Math.Max(1, HeaderTime - late), () =>
            {
                // the length, then the frame without its CRC; the link quality in the CRC's place
                sysbus.WriteByte(to, (byte)frame.Length);
                sysbus.WriteBytes(frame, to + 1, 0, frame.Length - 2);
                sysbus.WriteByte(to + (ulong)frame.Length - 1, 60);
                frameStart = Now;
                bits = 8 * (frame.Length + 1);
                SetEvent(Events.Address);
                SetEvent(Events.FrameStart);
                if(shorts.AddressRSSIStart.Value) SetEvent(Events.RSSIEnd);
                if(shorts.AddressBitCountStart.Value) ScheduleBitCount();
                // MHRMATCH: the length, the frame control field and the sequence number against the pattern, under its mask
                if(frame.Length >= 3) After(4 * ByteTime, () =>
                {
                    var header = (uint)(frame.Length | frame[0] << 8 | frame[1] << 16 | frame[2] << 24);
                    if(matchPattern.Value != 0 && ((header ^ (uint)matchPattern.Value) & (uint)matchMask.Value) == 0) SetEvent(Events.MACHeaderMatch);
                });
                After(ByteTime * (frame.Length + 1), () =>
                {
                    if(sender is ThreadRadio other)
                    {
                        frame = other.air;
                        sysbus.WriteBytes(frame, to + 1, 0, frame.Length - 2);
                    }
                    receiving = false;
                    bits = 0;
                    radioState = State.RxIdle;
                    Say("got", frame);
                    SetEvent(Events.Payload);
                    End();
                    // the interrupt's way into the driver, some microseconds on the chip; the emulated core has none, and the
                    // driver takes a timer that has not moved yet for one that never started
                    machine.ScheduleAction(TimeInterval.FromMicroseconds(3), _ => SetEvent(Events.CRCOk));
                });
            });
        }

        public bool Trace { get; set; }
        private void Say(string what, byte[] frame, string more = "")
        {
            if(Trace) this.Log(LogLevel.Error, "AIR {0:F3} ms {1} {2} {3} {4}", Now.TotalMilliseconds, what, frame.Length, BitConverter.ToString(frame, 0, Math.Min(frame.Length, 30)).Replace("-", ""), more);
        }

        public TimeInterval SentAt { get; private set; }
        public int FramesSent { get; private set; }
        public int FramesReceived { get; private set; }
        public int FramesMissed { get; private set; }

        private TimeInterval Now => machine.ElapsedVirtualTime.TimeElapsed;

        // later, unless the radio was disabled or started anew in between
        private void After(int microseconds, Action action)
        {
            var mine = epoch;
            machine.ScheduleAction(TimeInterval.FromMicroseconds((uint)microseconds), _ => { if(mine == epoch) action(); });
        }

        private void ScheduleBitCount()
        {
            var at = (long)bitCountCompare.Value;
            var past = (long)((Now - frameStart).TotalMicroseconds / 4);
            if(bits == 0 || at > bits || at <= past) return;
            var count = ++bitCount;
            After((int)(4 * (at - past)), () => { if(count == bitCount && bits != 0) SetEvent(Events.BitCountMatch); });
        }

        private void End()
        {
            SetEvent(Events.End);
            SetEvent(Events.PHYEnd);
            if(shorts.EndDisable.Value || shorts.PHYEndDisable.Value) { Disable(); return; }
            if(shorts.EndStart.Value || shorts.PHYEndStart.Value) Start();
        }

        private void CcaStart()
        {
            After(CcaTime, () =>
            {
                if(Now < airBusyUntil)
                {
                    SetEvent(Events.CCABusy);
                    if(shorts.CCABusyDisable.Value) Disable();
                    return;
                }
                SetEvent(Events.CCAIdle);
                if(shorts.CCAIdleTxEnable.Value) TxEnable();
            });
        }

        private void EnergyDetectStart()
        {
            After((int)(CcaTime * (energyCount.Value + 1)), () =>
            {
                SetEvent(Events.EnergyDetectEnd);
                if(shorts.EnergyDetectEndDisable.Value) Disable();
            });
        }

        public int Channel
        {
            get => 11 + ((int)Frequency - 2405) / 5;
            set => throw new RecoverableException("Setting channel manually is not supported");
        }

        public long Size => 0x1000;

        public uint Frequency => (frequencyMap.Value ? 2360 : 2400U) + (uint)frequency.Value;

        public GPIO IRQ { get; }

        public event Action<IRadio, byte[]> FrameSent;

        public event Action<uint> EventTriggered;

        private void DefineTask(Registers register, Action callback, string name)
        {
            register.Define(this, name: name)
                .WithFlag(0, FieldMode.Write, writeCallback: (_, value) => { if(value) callback(); })
                .WithReservedBits(1, 31)
            ;
        }

        private void DefineEvent(Registers register, Action callbackOnSet, Events @event, string name)
        {
            register.Define(this, name: name)
                .WithFlag(0, out events[(int)@event], writeCallback: (_, value) =>
                {
                    if(value)
                    {
                        callbackOnSet();
                    }
                    else
                    {
                        interruptManager.SetInterrupt(@event, false);
                    }
                })
                .WithReservedBits(1, 31)
            ;
        }

        private void DefineRegisters()
        {
            DefineTask(Registers.TxEnable, TxEnable, "TASKS_TXEN");

            DefineTask(Registers.RxEnable, RxEnable, "TASKS_RXEN");

            DefineTask(Registers.Start, Start, "TASKS_START");

            DefineTask(Registers.Disable, Disable, "TASKS_DISABLE");
            DefineTask(Registers.Stop, () => { }, "TASKS_STOP");
            DefineTask(Registers.RSSIStart, () => SetEvent(Events.RSSIEnd), "TASKS_RSSISTART");
            DefineTask(Registers.RSSIStop, () => { }, "TASKS_RSSISTOP");
            DefineTask(Registers.BitCounterStart, ScheduleBitCount, "TASKS_BCSTART");
            DefineTask(Registers.BitCounterStop, () => bitCount++, "TASKS_BCSTOP");
            DefineTask(Registers.EnergyDetectStart, EnergyDetectStart, "TASKS_EDSTART");
            DefineTask(Registers.EnergyDetectStop, () => SetEvent(Events.EnergyDetectStopped), "TASKS_EDSTOP");
            DefineTask(Registers.CCAStart, CcaStart, "TASKS_CCASTART");
            DefineTask(Registers.CCAStop, () => SetEvent(Events.CCAStopped), "TASKS_CCASTOP");
            foreach(var e in new[] { Events.CRCError, Events.FrameStart, Events.EnergyDetectEnd, Events.EnergyDetectStopped, Events.CCAIdle, Events.CCABusy, Events.CCAStopped, Events.MACHeaderMatch, Events.Sync, Events.PHYEnd })
            {
                DefineEvent((Registers)(0x100 + 4 * (int)e), () => { }, e, "EVENTS_" + e);
            }
            Registers.SearchPatternConfiguration.Define(this).WithValueField(0, 32, out matchPattern);
            Registers.PatternMask.Define(this).WithValueField(0, 32, out matchMask);
            Registers.EnergyDetectLoopCount.Define(this).WithValueField(0, 32, out energyCount);
            Registers.EnergyDetectLevel.Define(this).WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => 5);

            DefineEvent(Registers.Ready, () => this.Log(LogLevel.Error, "Trying to trigger READY event, not supported"), Events.Ready, "EVENTS_READY");
            DefineEvent(Registers.AddressSentOrReceived, () => this.Log(LogLevel.Error, "Trying to trigger ADDRESS event, not supported"), Events.Address, "EVENTS_ADDRESS");
            DefineEvent(Registers.PayloadSentOrReceived, () => this.Log(LogLevel.Error, "Trying to trigger PAYLOAD event, not supported"), Events.Payload, "EVENTS_PAYLOAD");
            DefineEvent(Registers.PacketSentOrReceived, () => this.Log(LogLevel.Error, "Trying to trigger END event, not supported"), Events.End, "EVENTS_END");
            DefineEvent(Registers.BitCounterMatch, () => this.Log(LogLevel.Error, "Trying to trigger BCMATCH event, not supported"), Events.BitCountMatch, "EVENTS_BCMATCH");
            DefineEvent(Registers.RSSIEnd, () => this.Log(LogLevel.Error, "Trying to trigger RSSIEnd event, not supported"), Events.RSSIEnd, "EVENTS_RSSIEND");
            DefineEvent(Registers.CRCOk, () => this.Log(LogLevel.Error, "Trying to trigger CRCOk event, not supported"), Events.CRCOk, "EVENTS_CRCOK");

            DefineEvent(Registers.RadioDisabled, Disable, Events.Disabled, "EVENTS_DISABLED");

            DefineEvent(Registers.TxReady, TxEnable, Events.TxReady, "EVENTS_TXREADY");

            DefineEvent(Registers.RxReady, RxEnable, Events.RxReady, "EVENTS_RXREADY");

            // Notice: while the whole Shorts register is implemented, we don't necessarily
            // support all the mentioned events and tasks
            Registers.Shorts.Define(this)
                .WithFlag(0, out shorts.ReadyStart, name: "READY_START")
                .WithFlag(1, out shorts.EndDisable, name: "END_DISABLE")
                .WithFlag(2, out shorts.DisabledTxEnable, name: "DISABLED_TXEN")
                .WithFlag(3, out shorts.DisabledRxEnable, name: "DISABLED_RXEN")
                .WithFlag(4, out shorts.AddressRSSIStart, name: "ADDRESS_RSSISTART")
                .WithFlag(5, out shorts.EndStart, name: "END_START")
                .WithFlag(6, out shorts.AddressBitCountStart, name: "ADDRESS_BCSTART")
                .WithFlag(8, out shorts.DisabledRSSIStop, name: "DISABLED_RSSISTOP")
                .WithFlag(11, out shorts.RxReadyCCAStart, name: "RXREADY_CCASTART")
                .WithFlag(12, out shorts.CCAIdleTxEnable, name: "CCAIDLE_TXEN")
                .WithFlag(13, out shorts.CCABusyDisable, name: "CCABUSY_DISABLE")
                .WithFlag(14, out shorts.FrameStartBitCountStart, name: "FRAMESTART_BCSTART")
                .WithFlag(15, out shorts.ReadyEnergyDetectStart, name: "READY_EDSTART")
                .WithFlag(16, out shorts.EnergyDetectEndDisable, name: "EDEND_DISABLE")
                .WithFlag(17, out shorts.CCAIdleStop, name: "CCAIDLE_STOP")
                .WithFlag(18, out shorts.TxReadyStart, name: "TXREADY_START")
                .WithFlag(19, out shorts.RxReadyStart, name: "RXREADY_START")
                .WithFlag(20, out shorts.PHYEndDisable, name: "PHYEND_DISABLE")
                .WithFlag(21, out shorts.PHYEndStart, name: "PHYEND_START")
                .WithReservedBits(22, 10)
            ;

            RegistersCollection.AddRegister((long)Registers.InterruptEnable,
                interruptManager.GetInterruptEnableSetRegister<DoubleWordRegister>());

            RegistersCollection.AddRegister((long)Registers.InterruptDisable,
                interruptManager.GetInterruptEnableClearRegister<DoubleWordRegister>());

            Registers.CRCStatus.Define(this)
               .WithFlag(0, name: "CRCSTATUS", valueProviderCallback: _ => true) // we assume here that CRCs are always ok
               .WithReservedBits(1, 31)
            ;

            Registers.PacketPointer.Define(this)
                .WithValueField(0, 32, out packetPointer, name: "PACKETPTR")
            ;

            Registers.Frequency.Define(this, name: "FREQUENCY")
                .WithValueField(0, 7, out frequency, name: "FREQUENCY")
                .WithReservedBits(7, 1)
                .WithFlag(8, out frequencyMap, name: "MAP")
                .WithReservedBits(9, 23)
            ;

            Registers.TxPower.Define(this, name: "TXPOWER")
                .WithValueField(0, 8, name: "TXPOWER") // just RW
                .WithReservedBits(8, 24)
            ;

            Registers.Mode.Define(this, name: "MODE")
                .WithValueField(0, 4, name: "MODE") // just RW
                .WithReservedBits(4, 24)
            ;

            Registers.PacketConfiguration0.Define(this, name: "PCNF0")
                .WithValueField(0, 4, out lengthFieldLength, name: "LFLEN")
                .WithReservedBits(4, 4)
                .WithValueField(8, 1, out s0Length, name: "S0LEN")
                .WithReservedBits(9, 7)
                .WithValueField(16, 4, out s1Length, name: "S1LEN")
                .WithFlag(20, out s1Include, name: "S1INCL")
                .WithReservedBits(21, 1)
                .WithValueField(22, 2, out codeIndicatorLength, name: "CILEN")
                .WithTag("PLEN", 24, 2)
                .WithFlag(26, out crcIncludedInLength, name: "CRCINC")
                .WithReservedBits(27, 2)
                .WithValueField(29, 2, out termLength, name: "TERMLEN")
                .WithReservedBits(31, 1)
            ;

            Registers.PacketConfiguration1.Define(this, name: "PCNF1")
                .WithValueField(0, 8, out maxPacketLength, name: "MAXLEN")
                .WithValueField(8, 8, out staticLength, name: "STATLEN")
                .WithValueField(16, 3, out baseAddressLength, name: "BALEN")
                .WithReservedBits(19, 5)
                .WithTaggedFlag("ENDIAN", 24)
                .WithTaggedFlag("WHITEEN", 25)
                .WithReservedBits(26, 6)
            ;

            Registers.BaseAddress0.Define(this)
                .WithValueField(0, 32, out baseAddress0, name: "BASE0")
            ;

            Registers.BaseAddress1.Define(this)
                .WithValueField(0, 32, out baseAddress1, name: "BASE1")
            ;

            Registers.Prefix0.Define(this, name: "PREFIX0")
                .WithValueFields(0, 8, 4, writeCallback: (i, _, value) => addressPrefixes[i] = (byte)value, name: "AP")
            ;

            Registers.Prefix1.Define(this, name: "PREFIX1")
                .WithValueFields(0, 8, 4, writeCallback: (i, _, value) => addressPrefixes[4 + i] = (byte)value, name: "AP")
            ;

            Registers.TxAddress.Define(this, name: "TXADDRESS")
                .WithValueField(0, 3, out txAddress, name: "TXADDRESS")
                .WithReservedBits(3, 29)
            ;

            Registers.RxAddresses.Define(this, name: "RXADDRESSES")
                .WithFlags(0, 8, out rxAddressEnabled, name: "ADDR")
            ;

            Registers.CRCConfiguration.Define(this, name: "CRCCNF")
                .WithValueField(0, 2, out crcLength, name: "LEN")
                .WithReservedBits(2, 6)
                .WithEnumField(8, 2, out crcSkipAddress, name: "SKIPADDR")
                .WithReservedBits(10, 21)
            ;

            Registers.CRCPolynomial.Define(this, name: "CRCPOLY")
                .WithValueField(0, 24, out crcPolynomial, name: "CRCPOLY")
                .WithReservedBits(24, 8)
            ;

            Registers.CRCInitialValue.Define(this, name: "CRCINIT")
                .WithValueField(0, 24, out crcInitialValue, name: "CRCINIT")
                .WithReservedBits(24, 8)
            ;

            Registers.RSSISample.Define(this, name: "RSSISAMPLE")
                .WithValueField(0, 32, valueProviderCallback: _ => DefaultRSSISample, name: "RSSISAMPLE");
            ;

            Registers.State.Define(this, name: "STATE")
                .WithEnumField<DoubleWordRegister, State>(0, 4, FieldMode.Read, valueProviderCallback: _ => radioState, name: "STATE")
                .WithReservedBits(4, 28)
            ;

            Registers.BitCounterCompare.Define(this, name: "BCC")
                .WithValueField(0, 32, out bitCountCompare, writeCallback: (_, __) => { if(shorts.AddressBitCountStart.Value) ScheduleBitCount(); })
            ;

            Registers.ModeConfiguration0.Define(this, 0x200)
                .WithTaggedFlag("RU", 0)
                .WithReservedBits(1, 7)
                .WithTag("DTX", 8, 2)
                .WithReservedBits(10, 22)
            ;

            Registers.CCAControl.Define(this, 0x052D0000, name: "CCACTRL")
                .WithEnumField(0, 3, out ccaMode, name: "CCAMODE")
                .WithReservedBits(3, 5)
                .WithTag("CCAEDTHRES", 8, 8)
                .WithTag("CCACORRTHRES", 16, 8)
                .WithTag("CCACORRCNT", 24, 8)
            ;

            Registers.PowerControl.Define(this, 1, name: "POWER")
                //TODO: radio should be disabled with powerOn == false
                .WithFlag(0, out powerOn, changeCallback: (_, value) => { if(!value) Reset(); }, name: "POWER")
                .WithReservedBits(1, 31)
            ;
        }

        private void LogUnhandledShort(IFlagRegisterField field, string shortName)
        {
            if(field.Value)
            {
                this.Log(LogLevel.Error, $"Unhandled short {shortName}!");
            }
        }

        private void SetEvent(Events @event)
        {
            interruptManager.SetInterrupt(@event);
            events[(int)@event].Value = true;
            EventTriggered?.Invoke((uint)@event * 4 + 0x100);
        }

        private void Disable()
        {
            var was = radioState;
            epoch++;
            receiving = false;
            bits = 0;
            if(was == State.Disabled) { SetEvent(Events.Disabled); return; }
            if(Trace) this.Log(LogLevel.Error, "AIR {0:F3} ms disable from {1}", Now.TotalMilliseconds, was);
            radioState = was >= State.TxRampup ? State.TxDisable : State.RxDisable;
            if(radioState == State.RxDisable) { radioState = State.Disabled; SetEvent(Events.Disabled); }
            else After(DisableTime, () => { radioState = State.Disabled; SetEvent(Events.Disabled); });
        }

        // These comments sum up some details gathered from the documentation.
        //
        // Packet:
        // preamble, address (base + prefix), CI, TERM1, S0, LENGTH, S1, PAYLOAD, STATIC PAYLOAD (from STATLEN), CRC, TERM2

        // Packet data stored in RAM:
        // S0, Length, S1, Payload

        // CRC:
        // start with address, start with CI or start with L1

        // S0 + Length + S1 + payload <= 258 bytes

        // transmit sequence
        // TXEn -> State.TxRampup -> Event.Ready -> State.TxIdle.  Start -> State.Tx. Sending data: P, A, --> Event.Address,  S0, L, S1, Payload, --> Event.Payload, CRC, --> Event.End (data finished) -> State.TxIdle.
        // Disable -> State.TxDisable -> Event.Disabled

        // transmit sequence with shortcuts
        // TXEn -> State.TxRampup -> Event.Ready shortcut to Start, Event.End shortcut to Disable

        // transmit multiple packets
        // no shortcut end->disable. After Event.End, send start

        // receive sequence
        // RXEn -> State.RxRampup -> Event.Ready -> State.RxIdle. Start->State.Rx. Receiving data: P, A --> Event.Address, s0, l, s1, payload  --> Event.Payload, crc -->Event.End (data finished) --> State.RxIdle
        // Disable --> State.RxDisable -> Event.Disabled

        private void TxEnable()
        {
            epoch++;
            receiving = false;
            radioState = State.TxRampup;
            if(Trace) this.Log(LogLevel.Error, "AIR {0:F3} ms txen", Now.TotalMilliseconds);
            After(RampTime, () =>
            {
                radioState = State.TxIdle;
                SetEvent(Events.Ready);
                SetEvent(Events.TxReady);
                if(shorts.ReadyStart.Value || shorts.TxReadyStart.Value) Start();
            });
        }

        private void RxEnable()
        {
            epoch++;
            receiving = false;
            radioState = State.RxRampup;
            After(RampTime, () =>
            {
                radioState = State.RxIdle;
                SetEvent(Events.Ready);
                SetEvent(Events.RxReady);
                if(shorts.ReadyStart.Value || shorts.RxReadyStart.Value) Start();
                if(shorts.RxReadyCCAStart.Value) CcaStart();
                if(shorts.ReadyEnergyDetectStart.Value) EnergyDetectStart();
            });
        }

        private void Start()
        {
            if(radioState == State.TxIdle) SendPacket();
            else if(radioState == State.RxIdle) radioState = State.Rx;
            else this.Log(LogLevel.Error, "Triggered the Start task in an unexpected state {0}", radioState.ToString());
        }

        private byte[] air;

        private byte[] ReadFrame(uint from, int length)
        {
            var frame = sysbus.ReadBytes((ulong)from + 1, length);
            var crc = 0;                                    // ITU-T CRC-16, least bit first, over the frame without it
            for(var i = 0; i < length - 2; i++)
            {
                crc ^= frame[i];
                for(var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0x8408 : crc >> 1;
            }
            frame[length - 2] = (byte)crc;
            frame[length - 1] = (byte)(crc >> 8);
            return frame;
        }

        // frames whose bytes the program still changed after the radio had read them: encrypted too late
        public int FramesLate { get; private set; }

        private void SendPacket()
        {
            var from = (uint)packetPointer.Value;
            var length = sysbus.ReadByte(from);
            var frame = ReadFrame(from, length);
            air = frame;
            radioState = State.Tx;
            FramesSent++;
            Say("send", frame);
            SentAt = Now;
            FrameSent?.Invoke(this, frame);
            After(HeaderTime, () =>
            {
                SetEvent(Events.Address);
                SetEvent(Events.FrameStart);
                After(ByteTime * Math.Min(length / 2, 20), () => air = ReadFrame(from, length));
                After(ByteTime * (length + 1), () =>
                {
                    if(!((ReadOnlySpan<byte>)ReadFrame(from, length)).SequenceEqual(air)) FramesLate++;
                    radioState = State.TxIdle;
                    SetEvent(Events.Payload);
                    End();
                });
            });
        }

        private void FillCurrentAddress(byte[] data, int startIndex, uint logicalAddress)
        {
            // based on 6.20.2 Address configuration
            var baseAddress = (uint)(logicalAddress == 0 ? baseAddress0.Value : baseAddress1.Value);
            var baseBytes = BitConverter.GetBytes(baseAddress);
            var i = 0;
            if(baseAddressLength.Value > 4)
            {
                this.Log(LogLevel.Error, "Trying to fill the current address, but the base address length is too large ({0}). Limiting to 4.", baseAddressLength.Value);
                baseAddressLength.Value = 4;
            }
            for(var j = 4 - baseAddressLength.Value; j < 4; i++, j++) // we're not supporting BALEN > 4. I don't know how  should it work.
            {
                data[startIndex + i] = baseBytes[j];
            }
            data[startIndex + i] = addressPrefixes[logicalAddress];
        }

        private State radioState;
        private int epoch, bits, bitCount;
        private bool receiving;
        private TimeInterval frameStart, airBusyUntil;
        private IValueRegisterField energyCount, matchPattern, matchMask;
        private byte[] addressPrefixes;
        private Shorts shorts;
        private IFlagRegisterField crcIncludedInLength;
        private IValueRegisterField staticLength;
        private IValueRegisterField baseAddressLength;
        private IValueRegisterField baseAddress0;
        private IValueRegisterField baseAddress1;
        private IValueRegisterField txAddress;
        private IFlagRegisterField[] rxAddressEnabled;

        private IValueRegisterField crcLength;
        private IValueRegisterField maxPacketLength;
        private IEnumRegisterField<CRCAddressHandling> crcSkipAddress;
        private IValueRegisterField crcPolynomial;
        private IValueRegisterField crcInitialValue;
        private IEnumRegisterField<CCAMode> ccaMode;

        private IValueRegisterField bitCountCompare;
        private IValueRegisterField termLength;
        private IValueRegisterField codeIndicatorLength;
        private IFlagRegisterField powerOn;
        private IFlagRegisterField s1Include;
        private IValueRegisterField s1Length;
        private IValueRegisterField s0Length;
        private IValueRegisterField lengthFieldLength;
        private IFlagRegisterField frequencyMap;
        private IValueRegisterField frequency;
        private IValueRegisterField packetPointer;

        private readonly IFlagRegisterField[] events;
        private readonly InterruptManager<Events> interruptManager;

        private readonly ConcurrentQueue<KeyValuePair<byte[], IRadio>> rxBuffer;

        private readonly Dictionary<uint, int> bluetoothLEChannelMap = new Dictionary<uint, int>()
        {
           { 2402, 37 },
           { 2404, 0 },
           { 2406, 1 },
           { 2408, 2 },
           { 2410, 3 },
           { 2412, 4 },
           { 2414, 5 },
           { 2416, 6 },
           { 2418, 7 },
           { 2420, 8 },
           { 2422, 9 },
           { 2424, 10 },
           { 2426, 38 },
           { 2428, 11 },
           { 2430, 12 },
           { 2432, 13 },
           { 2434, 14 },
           { 2436, 15 },
           { 2438, 16 },
           { 2440, 17 },
           { 2442, 18 },
           { 2444, 19 },
           { 2446, 20 },
           { 2448, 21 },
           { 2450, 22 },
           { 2452, 23 },
           { 2454, 24 },
           { 2456, 25 },
           { 2458, 26 },
           { 2460, 27 },
           { 2462, 28 },
           { 2464, 29 },
           { 2466, 30 },
           { 2468, 31 },
           { 2470, 32 },
           { 2472, 33 },
           { 2474, 34 },
           { 2476, 35 },
           { 2478, 36 },
           { 2480, 39 },
        };

        private const int DefaultRSSISample = 10;

        private struct Shorts
        {
            public IFlagRegisterField ReadyStart;
            public IFlagRegisterField EndDisable;
            public IFlagRegisterField DisabledTxEnable;
            public IFlagRegisterField DisabledRxEnable;
            public IFlagRegisterField AddressRSSIStart;
            public IFlagRegisterField EndStart;
            public IFlagRegisterField AddressBitCountStart;
            public IFlagRegisterField DisabledRSSIStop;
            public IFlagRegisterField RxReadyCCAStart;
            public IFlagRegisterField CCAIdleTxEnable;
            public IFlagRegisterField CCABusyDisable;
            public IFlagRegisterField FrameStartBitCountStart;
            public IFlagRegisterField ReadyEnergyDetectStart;
            public IFlagRegisterField EnergyDetectEndDisable;
            public IFlagRegisterField CCAIdleStop;
            public IFlagRegisterField TxReadyStart;
            public IFlagRegisterField RxReadyStart;
            public IFlagRegisterField PHYEndDisable;
            public IFlagRegisterField PHYEndStart;
        }

        private enum CRCAddressHandling
        {
            Include = 0,
            Skip = 1,
            IEEE802154 = 2
        }

        private enum State
        {
            Disabled = 0,
            RxRampup = 1,
            RxIdle = 2,
            Rx = 3,
            RxDisable = 4,
            TxRampup = 9,
            TxIdle = 10,
            Tx = 11,
            TxDisable = 12,
        }

        private enum Events
        {
            Ready = 0,
            Address = 1,
            Payload = 2,
            End = 3,
            Disabled = 4,
            DeviceAddressMatch = 5,
            DeviceAddressMiss = 6,
            RSSIEnd = 7,
            BitCountMatch = 10,
            CRCOk = 12,
            CRCError = 13,
            FrameStart = 14,
            EnergyDetectEnd = 15,
            EnergyDetectStopped = 16,
            CCAIdle = 17,
            CCABusy = 18,
            CCAStopped = 19,
            RateBoost = 20,
            TxReady = 21,
            RxReady = 22,
            MACHeaderMatch = 23,
            Sync = 26,
            PHYEnd = 27
        }

        private enum CCAMode
        {
            EdMode,
            CarrierMode,
            CarrierAndEdMode,
            CarrierOrEdMode,
            EdMoteTest1
        }

        private enum Registers
        {
            TxEnable = 0x000,
            RxEnable = 0x004,
            Start = 0x008,
            Stop = 0x00C,
            Disable = 0x010,
            RSSIStart = 0x014,
            RSSIStop = 0x018,
            BitCounterStart = 0x01C,
            BitCounterStop = 0x020,
            EnergyDetectStart = 0x024,
            EnergyDetectStop = 0x028,
            CCAStart = 0x02C,
            CCAStop = 0x030,
            Ready = 0x100,
            AddressSentOrReceived = 0x104,
            PayloadSentOrReceived = 0x108,
            PacketSentOrReceived = 0x10C,
            RadioDisabled = 0x110,
            DeviceMatch = 0x114,
            DeviceMiss = 0x118,
            RSSIEnd = 0x11C,
            BitCounterMatch = 0x128,
            CRCOk = 0x130,
            CRCError = 0x134,
            FrameStartReceived = 0x138,
            EnergyDetectEnd = 0x13C,
            EnergyDetectStopped = 0x140,
            CCAIdle = 0x144,
            CCABusy = 0x148,
            CCAStopped = 0x14C,
            RateBoost = 0x150,
            TxReady = 0x154,
            RxReady = 0x158,
            MACHeaderMatch = 0x15C,
            Sync = 0x168,
            PHYEnd = 0x16C,
            Shorts = 0x200,
            InterruptEnable = 0x304,
            InterruptDisable = 0x308,
            CRCStatus = 0x400,
            RxMatch = 0x408,
            RxCRC = 0x40C,
            DeviceAddressMatchIndex = 0x410,
            PayloadStatus = 0x414,
            PacketPointer = 0x504,
            Frequency = 0x508,
            TxPower = 0x50C,
            Mode = 0x510,
            PacketConfiguration0 = 0x514,
            PacketConfiguration1 = 0x518,
            BaseAddress0 = 0x51C,
            BaseAddress1 = 0x520,
            Prefix0 = 0x524,
            Prefix1 = 0x528,
            TxAddress = 0x52C,
            RxAddresses = 0x530,
            CRCConfiguration = 0x534,
            CRCPolynomial = 0x538,
            CRCInitialValue = 0x53C,
            InterframeSpacing = 0x544,
            RSSISample = 0x548,
            State = 0x550,
            DataWhiteningInitialValue = 0x554,
            BitCounterCompare = 0x560,
            DeviceAddressBaseSegment0 = 0x600,
            DeviceAddressBaseSegment1 = 0x604,
            DeviceAddressBaseSegment2 = 0x608,
            DeviceAddressBaseSegment3 = 0x60C,
            DeviceAddressBaseSegment4 = 0x610,
            DeviceAddressBaseSegment5 = 0x614,
            DeviceAddressBaseSegment6 = 0x618,
            DeviceAddressBaseSegment7 = 0x61C,
            DeviceAddressPrefix0 = 0x620,
            DeviceAddressPrefix1 = 0x624,
            DeviceAddressPrefix2 = 0x628,
            DeviceAddressPrefix3 = 0x62C,
            DeviceAddressPrefix4 = 0x630,
            DeviceAddressPrefix5 = 0x634,
            DeviceAddressPrefix6 = 0x638,
            DeviceAddressPrefix7 = 0x63C,
            DeviceAddressMatchConfiguration = 0x640,
            SearchPatternConfiguration = 0x644,
            PatternMask = 0x648,
            ModeConfiguration0 = 0x650,
            StartOfFrameDelimiter = 0x660,
            EnergyDetectLoopCount = 0x664,
            EnergyDetectLevel = 0x668,
            CCAControl = 0x66C,
            PowerControl = 0xFFC
        }
    }
}