//
// Copyright (c) 2010-2026 Antmicro
// Copyright (c) 2011-2015 Realtime Embedded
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
//
// In part ported to C# from renode-infrastructure src/Emulator/Main/Peripherals/Bus/SystemBus.cs at commit
// 137582ff0564c25f0bf3ea24870018c87a66f88c (the commit Renode 1.17.1 pins): ReadBytes and WriteBytes, nearly as Renode
// writes them; changed: the namespaces; the rest of this file (the map, the widths, the CPUs, the switched-off
// peripherals) is ChipSharp's own, doing what Renode's bus does.
//
using System.Reflection;

using ChipSharp.Simulators.Renode.Core.Extensions;
using ChipSharp.Simulators.Renode.Exceptions;
using ChipSharp.Simulators.Renode.Logging;
using ChipSharp.Simulators.Renode.Peripherals.CPU;

namespace ChipSharp.Simulators.Renode.Peripherals.Bus;

/// <summary>
/// In part a port (ReadBytes and WriteBytes; the header says so), the rest ChipSharp's own: what Renode's system bus tells a model, the little the ported models ask of it. It says
/// which CPUs there are, whether an access comes from one of them now (<see cref="CurrentCPU"/>: Renode tells a CPU's
/// access from the monitor's this way, and the NVIC answers some registers differently), and which peripherals are
/// switched off (Renode's EnablePeripheral and DisablePeripheral, which the STM32F4's RCC uses for its RTC).
/// <para>
/// It also keeps a map of the peripherals the chip puts on it (<see cref="Register"/>), for the accesses a model makes
/// itself (the DMA engine's): <see cref="WhatIsAt"/>, the reads and writes of each width and ReadBytes and WriteBytes do
/// what renode-infrastructure's SystemBus does at commit 137582ff0564c25f0bf3ea24870018c87a66f88c (Renode 1.17.1's) on
/// a little-endian bus with no tags, hooks, locked ranges or per-CPU maps (SystemBusGenerated.cs, SystemBus.cs's
/// ReadBytes, WriteBytes, FindTargets and its access methods): an address with no peripheral reads 0 and drops the write
/// (the default UnhandledAccessBehaviour, Report); a switched-off peripheral reads 0 and drops the write; an access of a
/// width the peripheral has goes to it, and one it has not is served from a width it has as its AllowedTranslations
/// attribute allows, in Renode's order (from a quad word, then a double word, then a word, then a byte), else it reads 0
/// and drops the write (Renode's Read...NotTranslated). Of the translations to and from a quad word only the one from two
/// double words is served (QuadWordToDoubleWord): no peripheral of the STM32 chips is a quad-word one. A chip may map
/// its own accesses elsewhere; this map is what the models see.
/// </para>
/// </summary>
public sealed class SystemBus : IBusController
{
    private readonly List<ICPU> _cpus = [];
    private readonly HashSet<IPeripheral> _disabled = [];
    private readonly List<BusRegistered<IBusPeripheral>> _map = [];
    private readonly Dictionary<IBusPeripheral, AccessMethods> _methods = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The CPU whose access runs now, or null when the access is not a CPU's (a test's, as Renode's monitor's): the chip
    /// sets it to its core while the core runs.
    /// </summary>
    public ICPU? CurrentCPU { get; set; }

    /// <summary>Adds a CPU, as Renode's platform registers one on its bus.</summary>
    public void RegisterCPU(ICPU cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpus.Add(cpu);
    }

    /// <summary>
    /// Puts <paramref name="peripheral"/> on the bus at <paramref name="address"/>, <paramref name="size"/> bytes long, its
    /// first byte at its own <paramref name="offset"/> (Renode's BusRangeRegistration); a range that overlaps another is
    /// refused, as Renode refuses it.
    /// </summary>
    public void Register(IBusPeripheral peripheral, ulong address, ulong size, ulong offset = 0)
    {
        ArgumentNullException.ThrowIfNull(peripheral);
        var registration = new BusRangeRegistration(address, size, offset);
        if (_map.FirstOrDefault(x => x.RegistrationPoint.StartAddress <= registration.EndAddress
                && registration.StartAddress <= x.RegistrationPoint.EndAddress) is { } other)
        {
            throw new RegistrationException(
                $"Given address {registration} for peripheral {peripheral.GetType().Name} conflicts with {other}.");
        }

        _map.Add(new BusRegistered<IBusPeripheral>(peripheral, registration));
        if (!_methods.ContainsKey(peripheral))
        {
            _methods[peripheral] = new AccessMethods(peripheral);
        }
    }

    public IEnumerable<ICPU> GetCPUs() => _cpus;

    public ICPU GetCurrentCPU() =>
        CurrentCPU ?? throw new RecoverableException("Couldn't find a CPU running this access (Renode: the access is the monitor's).");

    public bool TryGetCurrentCPU(out ICPU cpu)
    {
        cpu = CurrentCPU!;
        return CurrentCPU is not null;
    }

    public void EnablePeripheral(IPeripheral peripheral) => _disabled.Remove(peripheral);

    public void DisablePeripheral(IPeripheral peripheral) => _disabled.Add(peripheral);

    public bool IsPeripheralEnabled(IPeripheral peripheral) => !_disabled.Contains(peripheral);

    /// <summary>The peripheral at <paramref name="address"/> and its place, or null where there is none.</summary>
    public IBusRegistered<IBusPeripheral>? WhatIsAt(ulong address, IPeripheral? context = null) =>
        _map.FirstOrDefault(x => x.RegistrationPoint.StartAddress <= address && address <= x.RegistrationPoint.EndAddress);

    public byte ReadByte(ulong address, IPeripheral? context = null) =>
        Find(address, "ReadByte", out var methods, out var offset) ? methods.ReadByte(offset) : (byte)0;

    public void WriteByte(ulong address, byte value, IPeripheral? context = null)
    {
        if (Find(address, "WriteByte", out var methods, out var offset, value))
        {
            methods.WriteByte(offset, value);
        }
    }

    public ushort ReadWord(ulong address, IPeripheral? context = null) =>
        Find(address, "ReadWord", out var methods, out var offset) ? methods.ReadWord(offset) : (ushort)0;

    public void WriteWord(ulong address, ushort value, IPeripheral? context = null)
    {
        if (Find(address, "WriteWord", out var methods, out var offset, value))
        {
            methods.WriteWord(offset, value);
        }
    }

    public uint ReadDoubleWord(ulong address, IPeripheral? context = null) =>
        Find(address, "ReadDoubleWord", out var methods, out var offset) ? methods.ReadDoubleWord(offset) : 0u;

    public void WriteDoubleWord(ulong address, uint value, IPeripheral? context = null)
    {
        if (Find(address, "WriteDoubleWord", out var methods, out var offset, value))
        {
            methods.WriteDoubleWord(offset, value);
        }
    }

    public ulong ReadQuadWord(ulong address, IPeripheral? context = null) =>
        Find(address, "ReadQuadWord", out var methods, out var offset) ? methods.ReadQuadWord(offset) : 0ul;

    public void WriteQuadWord(ulong address, ulong value, IPeripheral? context = null)
    {
        if (Find(address, "WriteQuadWord", out var methods, out var offset, value))
        {
            methods.WriteQuadWord(offset, value);
        }
    }

    public byte[] ReadBytes(ulong address, int count, bool onlyMemory = false, IPeripheral? context = null)
    {
        var result = new byte[count];
        ReadBytes(address, count, result, 0, onlyMemory, context);
        return result;
    }

    public void ReadBytes(ulong address, int count, byte[] destination, int startIndex, bool onlyMemory = false, IPeripheral? context = null)
    {
        foreach (var target in FindTargets(address, checked((ulong)count), onlyMemory))
        {
            if (target.What.Peripheral is IMultibyteWritePeripheral multibytePeripheral)
            {
                var peripheralAddress = checked((long)(target.Offset - target.What.RegistrationPoint.StartAddress + target.What.RegistrationPoint.Offset));
                var buffer = multibytePeripheral.ReadBytes(peripheralAddress, (int)target.SourceLength);
                Array.Copy(buffer, 0, destination, startIndex + (int)target.SourceIndex, (int)target.SourceLength);
            }
            else
            {
                for (var i = 0UL; i < target.SourceLength; ++i)
                {
                    destination[checked((ulong)startIndex) + target.SourceIndex + i] = ReadByte(target.Offset + i, context);
                }
            }
        }
    }

    public void WriteBytes(byte[] bytes, ulong address, bool onlyMemory = false, IPeripheral? context = null) =>
        WriteBytes(bytes, address, bytes.Length, onlyMemory, context);

    public void WriteBytes(byte[] bytes, ulong address, long count, bool onlyMemory = false, IPeripheral? context = null) =>
        WriteBytes(bytes, address, 0, count, onlyMemory, context);

    public void WriteBytes(byte[] bytes, ulong address, int startingIndex, long count, bool onlyMemory = false, IPeripheral? context = null)
    {
        foreach (var target in FindTargets(address, checked((ulong)count), onlyMemory))
        {
            if (target.What.Peripheral is IMultibyteWritePeripheral multibytePeripheral)
            {
                var peripheralAddress = checked((long)(target.Offset - target.What.RegistrationPoint.StartAddress + target.What.RegistrationPoint.Offset));
                multibytePeripheral.WriteBytes(peripheralAddress, bytes, startingIndex + (int)target.SourceIndex, (int)target.SourceLength);
            }
            else
            {
                for (var i = 0UL; i < target.SourceLength; ++i)
                {
                    WriteByte(target.Offset + i, bytes[target.SourceIndex + (ulong)startingIndex + i], context);
                }
            }
        }
    }

    // Renode's FindTargets: the peripherals a range of bytes meets, each with the part of the range it covers; a hole
    // between them is skipped (and logged)
    private List<(IBusRegistered<IBusPeripheral> What, ulong SourceIndex, ulong SourceLength, ulong Offset)> FindTargets(ulong address, ulong count, bool onlyMemory)
    {
        var result = new List<(IBusRegistered<IBusPeripheral>, ulong, ulong, ulong)>();
        var written = 0UL;
        while (written < count)
        {
            var currentPosition = address + written;
            var what = WhatIsAt(currentPosition);
            if (what is null)
            {
                var holeStart = currentPosition;
                var next = _map.Where(x => x.RegistrationPoint.StartAddress > currentPosition)
                    .OrderBy(x => x.RegistrationPoint.StartAddress).FirstOrDefault();
                written = next is null ? count : written + Math.Min(next.RegistrationPoint.StartAddress - currentPosition, count - written);
                Logger.Log(LogLevel.Warning, "Tried to access bytes at non-existing peripheral in range <0x{0:X}, 0x{1:X}>.",
                    holeStart, address + written - 1);
                continue;
            }

            if (onlyMemory && what.Peripheral is not IMemory)
            {
                throw new RecoverableException($"Tried to access {what.Peripheral.GetType().Name} but only memory accesses were allowed.");
            }

            var toWrite = Math.Min(count - written, what.RegistrationPoint.EndAddress - currentPosition + 1);
            result.Add((what, written, toWrite, currentPosition));
            written += toWrite;
        }

        return result;
    }

    private bool Find(ulong address, string access, out AccessMethods methods, out long offset, ulong? value = null)
    {
        methods = null!;
        offset = 0;
        var what = WhatIsAt(address);
        if (what is null)
        {
            Logger.Log(LogLevel.Warning, value is { } written
                ? "{0} to non existing peripheral at 0x{1:X}, value 0x{2:X}."
                : "{0} from non existing peripheral at 0x{1:X}.", access, address, value ?? 0);
            return false;
        }

        if (!IsPeripheralEnabled(what.Peripheral))
        {
            Logger.Log(LogLevel.Warning, "Tried to access locked peripheral {0} at 0x{1:X} ({2}), ignored.",
                what.Peripheral.GetType().Name, address, access);
            return false;
        }

        methods = _methods[what.Peripheral];
        offset = checked((long)(address - what.RegistrationPoint.StartAddress + what.RegistrationPoint.Offset));
        return true;
    }

    // A peripheral's accesses of each width, as Renode builds them when it registers the peripheral
    // (SystemBus.RegisterInner's translations, little-endian, no method regions)
    private sealed class AccessMethods
    {
        public AccessMethods(IBusPeripheral peripheral)
        {
            var allowed = peripheral.GetType().GetCustomAttribute<AllowedTranslationsAttribute>(true)?.AllowedTranslations ?? default;
            var bytes = peripheral as IBytePeripheral;
            var words = peripheral as IWordPeripheral;
            var doubleWords = peripheral as IDoubleWordPeripheral;
            var quadWords = peripheral as IQuadWordPeripheral;
            bool Allows(AllowedTranslation translation) => (allowed & translation) != 0;

            if (bytes is not null)
            {
                (ReadByte, WriteByte) = (bytes.ReadByte, bytes.WriteByte);
            }
            else if (doubleWords is not null && Allows(AllowedTranslation.ByteToDoubleWord))
            {
                (ReadByte, WriteByte) = (doubleWords.ReadByteUsingDoubleWord, doubleWords.WriteByteUsingDoubleWord);
            }
            else if (words is not null && Allows(AllowedTranslation.ByteToWord))
            {
                (ReadByte, WriteByte) = (words.ReadByteUsingWord, words.WriteByteUsingWord);
            }
            else
            {
                (ReadByte, WriteByte) = (o => NotTranslated<byte>(peripheral, "Byte", o), (o, v) => NotTranslated<byte>(peripheral, "Byte", o, v));
            }

            if (words is not null)
            {
                (ReadWord, WriteWord) = (words.ReadWord, words.WriteWord);
            }
            else if (doubleWords is not null && Allows(AllowedTranslation.WordToDoubleWord))
            {
                (ReadWord, WriteWord) = (doubleWords.ReadWordUsingDoubleWord, doubleWords.WriteWordUsingDoubleWord);
            }
            else if (bytes is not null && Allows(AllowedTranslation.WordToByte))
            {
                (ReadWord, WriteWord) = (bytes.ReadWordUsingByte, bytes.WriteWordUsingByte);
            }
            else
            {
                (ReadWord, WriteWord) = (o => NotTranslated<ushort>(peripheral, "Word", o), (o, v) => NotTranslated<ushort>(peripheral, "Word", o, v));
            }

            if (doubleWords is not null)
            {
                (ReadDoubleWord, WriteDoubleWord) = (doubleWords.ReadDoubleWord, doubleWords.WriteDoubleWord);
            }
            else if (words is not null && Allows(AllowedTranslation.DoubleWordToWord))
            {
                (ReadDoubleWord, WriteDoubleWord) = (words.ReadDoubleWordUsingWord, words.WriteDoubleWordUsingWord);
            }
            else if (bytes is not null && Allows(AllowedTranslation.DoubleWordToByte))
            {
                (ReadDoubleWord, WriteDoubleWord) = (bytes.ReadDoubleWordUsingByte, bytes.WriteDoubleWordUsingByte);
            }
            else
            {
                (ReadDoubleWord, WriteDoubleWord) = (o => NotTranslated<uint>(peripheral, "DoubleWord", o), (o, v) => NotTranslated<uint>(peripheral, "DoubleWord", o, v));
            }

            if (quadWords is not null)
            {
                (ReadQuadWord, WriteQuadWord) = (quadWords.ReadQuadWord, quadWords.WriteQuadWord);
            }
            else if (doubleWords is not null && Allows(AllowedTranslation.QuadWordToDoubleWord))
            {
                // Renode's ReadQuadWordUsingDoubleWord and WriteQuadWordUsingDoubleWord: the low double word first
                ReadQuadWord = o => doubleWords.ReadDoubleWord(o) | (ulong)doubleWords.ReadDoubleWord(o + 4) << 32;
                WriteQuadWord = (o, v) =>
                {
                    doubleWords.WriteDoubleWord(o, (uint)v);
                    doubleWords.WriteDoubleWord(o + 4, (uint)(v >> 32));
                };
            }
            else
            {
                (ReadQuadWord, WriteQuadWord) = (o => NotTranslated<ulong>(peripheral, "QuadWord", o), (o, v) => NotTranslated<ulong>(peripheral, "QuadWord", o, v));
            }
        }

        public Func<long, byte> ReadByte { get; }

        public Action<long, byte> WriteByte { get; }

        public Func<long, ushort> ReadWord { get; }

        public Action<long, ushort> WriteWord { get; }

        public Func<long, uint> ReadDoubleWord { get; }

        public Action<long, uint> WriteDoubleWord { get; }

        public Func<long, ulong> ReadQuadWord { get; }

        public Action<long, ulong> WriteQuadWord { get; }

        // Renode's Read...NotTranslated and Write...NotTranslated (ReadWriteExtensions.tt): a warning, and 0
        private static T NotTranslated<T>(IBusPeripheral peripheral, string width, long offset, T? value = null) where T : struct
        {
            peripheral.Log(LogLevel.Warning, value is { } written
                ? "Attempted {0} write isn't supported by the peripheral. Offset 0x{1:X}, value 0x{2:X}."
                : "Attempted {0} read isn't supported by the peripheral. Offset 0x{1:X}.", width, offset, value);
            return default;
        }
    }
}

/// <summary>
/// ChipSharp's own (not a port): where a peripheral is on <see cref="SystemBus"/>, renode-infrastructure's
/// BusRangeRegistration (at commit 137582ff0564c25f0bf3ea24870018c87a66f88c) reduced to its range and its offset: no
/// CPU, cluster or condition limits who sees it.
/// </summary>
public sealed class BusRangeRegistration : Core.Structure.IRegistrationPoint
{
    /// <summary>A range of <paramref name="size"/> bytes from <paramref name="address"/>, the peripheral's own offset <paramref name="offset"/> at its start.</summary>
    public BusRangeRegistration(ulong address, ulong size, ulong offset = 0)
    {
        if (size == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "A range covers at least one byte.");
        }

        StartAddress = address;
        Size = size;
        Offset = offset;
    }

    /// <summary>The first address of the range.</summary>
    public ulong StartAddress { get; }

    /// <summary>How many bytes the range covers.</summary>
    public ulong Size { get; }

    /// <summary>The last address of the range.</summary>
    public ulong EndAddress => StartAddress + Size - 1;

    /// <summary>The peripheral's offset that the range's first address reaches.</summary>
    public ulong Offset { get; }

    public string PrettyString => ToString();

    public override string ToString() =>
        Offset == 0 ? $"<0x{StartAddress:X8}, 0x{EndAddress:X8}>" : $"<0x{StartAddress:X8}, 0x{EndAddress:X8}> with offset 0x{Offset:X}";
}
