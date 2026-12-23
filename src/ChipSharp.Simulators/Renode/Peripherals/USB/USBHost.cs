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
// Ported to C# from renode-infrastructure src/Emulator/Peripherals/Peripherals/USB/USBHost.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins), changed: the namespace
// (ChipSharp.Simulators.Renode for Antmicro.Renode) and the usings with it; the class does not derive from
// SimpleContainerBase (Main/Core/Structure/SimpleContainer.cs, Renode's peripheral tree, which the port has gained since
// for the I2C models; this class keeps the little it needs of it): it is an
// IDisposable and an IEmulationElement itself, ChildCollection is a dictionary of its own, Dispose is
// SimpleContainerBase's, and Register takes the registration point's number (the platform's "usb_uart Register usb 0");
// the constructor takes the machine, on whose master time source (USBTimeSources.Master) the delays are, where Renode's
// takes EmulationManager.Instance.CurrentEmulation's, its time a TimeInterval for a TimeStamp; TwoWayDictionary
// (Main/Utilities/Collections/TwoWayDictionary.cs) is a private class with the members USBHost calls; and the comments
// starting "Kept from Renode" (ChipSharp's), which mark where the host differs from a PC's. Nothing else.
//

using System;
using System.Collections.Generic;
using System.Linq;

using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.USB;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Peripherals.CPU;
using ChipSharp.Simulators.Renode.Time;

#nullable enable

namespace ChipSharp.Simulators.Renode.Peripherals.USB
{
    // Kept from Renode, where the host differs from a PC's (USB 2.0 chapter 9): it starts on a device 1 s after its
    // registration (the bus reset), and sends its first SETUP another 1 s later, trying the device's endpoint 0 three
    // times, a second apart; it never asks for the device descriptor and never resets the bus again: SET_ADDRESS (the
    // address 3), then SET_CONFIGURATION 1, then the subclass's own; each stage of a control transfer is answered at
    // the time source's next sync point at least the packet's time at 1.5 MB/s later (IUSBPipeRead).
    // Renode's derives from SimpleContainerBase<IUSBDevice> (its peripheral tree, an IEmulationElement through
    // IPeripheralContainer); here ChildCollection and Dispose are its own
    public class USBHost : IDisposable, IEmulationElement
    {
        // Renode's constructor takes no machine: its time source is EmulationManager.Instance.CurrentEmulation's master
        public USBHost(IMachine machine, uint defaultDelay = 1000, uint maxSetupRetries = 3)
        {
            this.defaultDelay = defaultDelay;
            this.maxSetupRetries = maxSetupRetries;
            timeSource = USBTimeSources.Of(machine).Master; // We use time as a hack for now
            devices = new TwoWayDictionary<byte, IUSBDevice>();
            addressCounter = 2; // Zero is reserved, 1 is host, so we start from 2
        }

        public void Reset()
        {
            devices.Clear();
            addressCounter = 2;
        }

        // Renode's takes a NumberRegistrationPoint<int> (the platform's "usb_uart Register usb 0"), which it does not use
        public virtual void Register(IUSBDevice peripheral, int registrationPoint)
        {
            TryInitializeConnectedDevice(peripheral);
        }

        public virtual void Unregister(IUSBDevice peripheral)
        {
            bool found = devices.TryGetValue(peripheral, out var address);
            if(found)
            {
                devices.Remove(peripheral);
                ChildCollection.Remove(address);
            }
        }

        // SimpleContainerBase's (Main/Core/Structure/SimpleContainer.cs)
        public virtual void Dispose()
        {
            foreach(var child in ChildCollection.Values.OfType<IDisposable>().Where(c => !(c is ICPU)))
            {
                child.Dispose();
            }

            ChildCollection.Clear();
        }

        protected virtual void DeviceEnumerated(IUSBConnection device)
        {
            // Intentionally left empty
        }

        protected bool TryGetDevice(byte address, out IUSBDevice device)
        {
            devices.TryGetValue(address, out device);
            return device != null;
        }

        protected void EnumerateDevice(IUSBDevice device)
        {
            var conn = device.ConnectUSB();
            addressCounter += 1;
            // Delay the first try so that the device has a chance to enable
            ExecuteWithDelay(() =>
            {
                WaitForSetupEndpoint(conn, 0, (ep0) =>
                {
                    ep0.SetAddress(addressCounter, () =>
                    {
                        // USB configurations are 1-based (0 means unconfigured),
                        // so choose the first configuration, which all devices should have
                        ep0.SetConfiguration(1, () => DeviceEnumerated(conn));
                    });
                }, maxSetupRetries);
            });
        }

        protected void WaitForSetupEndpoint(IUSBConnection connection, byte endpointAddress, Action<IUSBPipeSetup> onConnected, uint retriesLeft)
        {
            if(retriesLeft == 0)
            {
                this.WarningLog("Failed to connect to endpoint {0} as setup. Maxmimum number of retries exceeded", endpointAddress);
                return;
            }
            var endpoint = connection.ConnectEndpointSetup(endpointAddress);
            if(endpoint is not null)
            {
                onConnected.Invoke(endpoint);
            }
            else
            {
                // Delay and then try again
                this.DebugLog("Failed to connect to endpoint {0} as setup. Retrying ({1} attempts left)", endpointAddress, retriesLeft);
                ExecuteWithDelay(() =>
                {
                    WaitForSetupEndpoint(connection, endpointAddress, onConnected, retriesLeft - 1);
                });
            }
        }

        private bool TryInitializeConnectedDevice(IUSBDevice peripheral)
        {
            lock(devices)
            {
                // 0 is special address for newly detected device
                // as soon as device get's detected it should get enumerated and get different address
                if(devices.Exists(0))
                {
                    return false;
                }
                // Add to child collection. It's not yet fully connected (not in devices)
                // When the enumeration fails, or device is needed before enumeration (e.g CDC ACM UART)
                // then we can still access the device and it doesn't get lost.
                ChildCollection.Add(addressCounter, peripheral);
                // Initialize device with it's first configuration
                // Note: Delay here is necessary, as if we start to do anything before
                // the USB device gets to pullup, then we'll stall endpoints
                ExecuteWithDelay(() => { EnumerateDevice(peripheral); });
                return true;
            }
        }

        private void ExecuteWithDelay(Action action)
        {
            var now = timeSource.ElapsedVirtualTime;
            var calculatedDelay = now + TimeInterval.FromMilliseconds(defaultDelay);
            timeSource.ExecuteInSyncedState(_ =>
            {
                action();
            }, calculatedDelay);
        }

        // SimpleContainerBase's (Main/Core/Structure/SimpleContainer.cs)
        protected Dictionary<int, IUSBDevice> ChildCollection = new Dictionary<int, IUSBDevice>();

        private byte addressCounter;
        private readonly SyncedStateTimeSource timeSource;
        private readonly TwoWayDictionary<byte, IUSBDevice> devices;
        private readonly uint defaultDelay;
        private readonly uint maxSetupRetries;

        // Renode's Utilities/Collections/TwoWayDictionary.cs, the members USBHost calls (no events: nothing listens);
        // without nullable annotations, as Renode's
#nullable disable
        private class TwoWayDictionary<TLeft, TRight>
        {
            public void Clear()
            {
                lock(lockObject)
                {
                    var array = Lefts.ToArray();
                    foreach(var item in array)
                    {
                        Remove(item);
                    }
                }
            }

            public bool Remove(TLeft left)
            {
                TRight tmp;
                return Remove(left, out tmp);
            }

            public bool Remove(TLeft left, out TRight right)
            {
                right = default(TRight);
                lock(lockObject)
                {
                    if(!Exists(left))
                    {
                        return false;
                    }
                    right = lefts[left];
                    RemoveExistingMapping(left, right);
                }
                return true;
            }

            public bool Remove(TRight right)
            {
                lock(lockObject)
                {
                    if(!Exists(right))
                    {
                        return false;
                    }
                    RemoveExistingMapping(rights[right], right);
                }
                return true;
            }

            public bool TryGetValue(TLeft left, out TRight right)
            {
                return lefts.TryGetValue(left, out right);
            }

            public bool TryGetValue(TRight right, out TLeft left)
            {
                return rights.TryGetValue(right, out left);
            }

            public bool Exists(TLeft left)
            {
                return lefts.ContainsKey(left);
            }

            public bool Exists(TRight right)
            {
                return rights.ContainsKey(right);
            }

            public IEnumerable<TLeft> Lefts { get { return lefts.Keys; } }

            private void RemoveExistingMapping(TLeft left, TRight right)
            {
                lefts.Remove(left);
                rights.Remove(right);
            }

            private readonly Dictionary<TLeft, TRight> lefts = new Dictionary<TLeft, TRight>();
            private readonly Dictionary<TRight, TLeft> rights = new Dictionary<TRight, TLeft>();
            private readonly object lockObject = new object();
        }
#nullable restore
    }
}
