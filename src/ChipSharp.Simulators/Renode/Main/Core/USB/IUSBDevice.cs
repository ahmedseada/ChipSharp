//
// Copyright (c) 2010-2026 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//
// The MIT License (MIT)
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
//
// Ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/USB/IUSBDevice.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; the folder, Main/Core/USB after the
// namespace (Core.USB) for Renode's Main/Peripherals/USB; the emulation's master time source, which
// WrapReadCallbackInDelay takes from EmulationManager.Instance.CurrentEmulation.MasterTimeSource, is the pipe's
// (IUSBPipeRead.TimeSource, a new member: the master time source of the device's machine, USBTimeSources.Master), given
// to it as an argument, its time a TimeInterval for a TimeStamp; the *Blocking methods (SetupReadBlocking,
// SetupWriteBlocking, ReadDeviceDescriptorBlocking, ReadConfigurationDescriptorBlocking, ReadPacketBlocking), which
// wait on a thread for Misc.WaitForCallback, left out. Nothing else.
//

using System;
using System.Collections.Generic;

using ChipSharp.Simulators.Renode.Extensions.Utilities.USB;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Time;
using ChipSharp.Simulators.Renode.Utilities;
using ChipSharp.Simulators.Renode.Utilities.Packets;

namespace ChipSharp.Simulators.Renode.Core.USB;

#nullable enable

public interface IUSBPipeSetup : IUSBPipeRead, IUSBPipeWrite
{
    void SetupPacketWrite(SetupPacket packet);

    void SetupRead(SetupPacket packet, Action<byte[]?> onRead)
    {
        SetupPacketWrite(packet);
        onRead = WrapReadCallbackInDelay(TimeSource, onRead);
        ReadAtLeast(packet.Count, data =>
        {
            Write(new byte[] { });
            onRead(data);
        });
    }

    void SetupWrite(SetupPacket packet, byte[]? data, Action onDone)
    {
        SetupPacketWrite(packet);
        if(data != null)
        {
            Write(data);
        }
        ReadPacket(_ => onDone());
    }

    void SetAddress(byte address, Action onDone)
    {
        var setup = new SetupPacket
        {
            Recipient = PacketRecipient.Device,
            Type = PacketType.Standard,
            Direction = Direction.HostToDevice,
            Request = (byte)StandardRequest.SetAddress,
            Value = address,
            Index = 0,
            Count = 0
        };
        SetupWrite(setup, null, onDone);
    }

    void SetConfiguration(byte configuration, Action onDone)
    {
        var setup = new SetupPacket
        {
            Recipient = PacketRecipient.Device,
            Type = PacketType.Standard,
            Direction = Direction.HostToDevice,
            Request = (byte)StandardRequest.SetConfiguration,
            Value = configuration,
            Index = 0,
            Count = 0
        };
        SetupWrite(setup, null, onDone);
    }

    void ReadDeviceDescriptor(Action<DeviceDescriptor> onRead)
    {
        var setupPacket = new SetupPacket
        {
            Recipient = PacketRecipient.Device,
            Type = PacketType.Standard,
            Direction = Direction.DeviceToHost,
            Request = (byte)StandardRequest.GetDescriptor,
            Value = ((int)DescriptorType.Device << 8),
            Index = 0,
            Count = (ushort)Packet.CalculateLength<DeviceDescriptor>()
        };

        SetupRead(
            setupPacket,
            res => onRead(Packet.Decode<DeviceDescriptor>(res))
        );
    }

    void ReadConfigurationDescriptor(byte configuration, Action<(ConfigurationDescriptor, IEnumerable<IDescriptor>)> onRead)
    {
        var setupPacket = new SetupPacket
        {
            Recipient = PacketRecipient.Device,
            Type = PacketType.Standard,
            Direction = Direction.DeviceToHost,
            Request = (byte)StandardRequest.GetDescriptor,
            Value = (ushort)(((int)DescriptorType.Configuration << 8) | configuration),
            Index = 0,
            Count = (ushort)Packet.CalculateLength<ConfigurationDescriptor>()
        };

        SetupRead(
            setupPacket,
            res =>
            {
                var config = Packet.Decode<ConfigurationDescriptor>(res);
                setupPacket.Count = config.TotalLength;
                SetupRead(
                    setupPacket,
                    res => onRead((config, IDescriptor.EnumerateDescriptors(res)))
                );
            }
        );
    }

    void EnableInterface(byte interfaceNumber, byte alternateSetting, Action onDone)
    {
        var setup = new SetupPacket
        {
            Recipient = PacketRecipient.Interface,
            Type = PacketType.Standard,
            Direction = Direction.HostToDevice,
            Request = (byte)StandardRequest.SetInterface,
            Value = alternateSetting,
            Index = interfaceNumber,
            Count = 0
        };
        SetupWrite(setup, null, onDone);
    }

    void CDCControlLineState(byte interfaceNumber, bool rts, bool dtr, Action onDone)
    {
        var setup = new SetupPacket
        {
            Recipient = PacketRecipient.Interface,
            Type = PacketType.Class,
            Direction = Direction.HostToDevice,
            Request = 0x22, // SET_CONTROL_LINE_STATE
            Value = (ushort)((rts ? 2 : 0) | (dtr ? 1 : 0)),
            Index = interfaceNumber,
            Count = 0
        };
        SetupWrite(setup, null, onDone);
    }
}

public interface IUSBPipeWrite
{
    void Write(byte[] data);
}

public interface IUSBPipeRead
{
    event Action NewPacket;

    // NOTE: If multiple reads are requested at once, earlier calls to `Read*` will take precedence over later onces

    void ReadPacket(Action<byte[]?> cb)
    {
        var calledBack = false;
        var packetLock = new object();

        cb = WrapReadCallbackInDelay(TimeSource, cb);

        Action? collectChunk = null;
        collectChunk = () =>
        {
            byte[] data;
            lock(packetLock)
            {
                if(calledBack)
                {
                    return;
                }
                if(!TryRead(out data))
                {
                    return;
                }
                calledBack = true;
                NewPacket -= collectChunk;
            }
            cb(data);
        };

        lock(this)
        {
            NewPacket += collectChunk;
            // Call collectChunk to collect any data that is already ready
            collectChunk();
        }
    }

    void ReadAtLeast(int minLength, Action<byte[]?> cb)
    {
        var calledBack = false;
        var data = new List<byte>();
        var packetLock = new object();

        cb = WrapReadCallbackInDelay(TimeSource, cb);

        Action? collectChunk = null;
        collectChunk = () =>
        {
            lock(packetLock)
            {
                if(calledBack)
                {
                    return;
                }
                while(data.Count < minLength && TryRead(out var chunk))
                {
                    data.AddRange(chunk);
                }
                if(data.Count < minLength)
                {
                    return;
                }
                calledBack = true;
                NewPacket -= collectChunk;
            }
            cb(data.ToArray());
        };

        lock(this)
        {
            NewPacket += collectChunk;
            collectChunk();
        }
    }

    // Renode's takes the master time source from EmulationManager.Instance.CurrentEmulation; here the pipe's, given
    static Action<byte[]?> WrapReadCallbackInDelay(SyncedStateTimeSource timeSource, Action<byte[]?> cb)
    {
        return (byte[]? data) =>
        {
            var now = timeSource.ElapsedVirtualTime;
            var calculatedDelay = now + TimeInterval.FromSeconds((DataPacketOverheadBytes + (data != null ? data.Length : 0)) * SecondsPerByte);
            timeSource.ExecuteInSyncedState(_ =>
            {
                cb(data);
            }, calculatedDelay);
        };
    }

    public static double SecondsPerByte => 1.0 / 1_500_000; // 1.5MB/s for USB FS

    public static uint DataPacketOverheadBytes = 4; // One for Token, one for Data, two for CRC16

    bool TryRead(out byte[] data);

    // ChipSharp's: the emulation's master time source, which Renode's WrapReadCallbackInDelay takes from
    // EmulationManager.Instance.CurrentEmulation (the master time source of the pipe's machine, USBTimeSources.Master)
    SyncedStateTimeSource TimeSource { get; }
}

public interface IUSBConnection : IDisposable
{
    IUSBPipeSetup? ConnectEndpointSetup(byte endpoint);

    IUSBPipeRead? ConnectEndpointRead(byte endpoint);

    IUSBPipeWrite? ConnectEndpointWrite(byte endpoint);
}

public interface IUSBDevice : IPeripheral
{
    IUSBConnection ConnectUSB();

    // USB addresses are dynamically allocated, so this can't be specified using registration poins
    byte Address { get; }
}
