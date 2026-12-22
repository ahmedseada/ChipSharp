// Ported to C# from c1570/rp2350js src/peripherals/peripheral.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (offsets and read values uints, a written
// value a long, the JavaScript number as given: an int32 or a uint32, as Rp2040.BasePeripheral has it; the core's index
// an int); atomicUpdate's console.warn writes to the TextWriter it is given; hooks for the harness: a block's
// readUint32, writeUint32, writeUint32Atomic, readUint32ViaCore and writeUint32ViaCore can be replaced (run.mjs and
// two-chips.mjs replace the PPB's readUint32ViaCore and writeUint32ViaCore, psram.mjs the QMI's readUint32 and
// writeUint32), and the chip's calls through IPeripheral take the replacement, as JavaScript's calls through the object
// do. Nothing else.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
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

using System.Globalization;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>An RP2350 block on the bus: its registers by offset, read and written as a core or the chip does.</summary>
public interface IPeripheral
{
    uint ReadUint32(uint offset);

    uint ReadUint32ViaCore(uint offset, int core);

    void WriteUint32(uint offset, long value);

    void WriteUint32ViaCore(uint offset, long value, int core);

    void WriteUint32Atomic(uint offset, long value, uint atomicType);

    /// <summary>
    /// True for peripherals that are plain byte-addressable memory (e.g.
    /// BOOTRAM scratch RAM), as opposed to normal APB registers. Byte/halfword
    /// writes to such peripherals must be a read-modify-write of the aligned
    /// word rather than the usual replicate-across-the-word + atomic-write
    /// behavior real APB peripheral registers get (which would clobber
    /// neighboring bytes).
    /// </summary>
    bool ByteAddressable();
}

/// <summary>rp2350js's BasePeripheral: a block that warns of every register it does not have.</summary>
public class BasePeripheral<TChip> : IPeripheral
    where TChip : IRPChip
{
    private const uint ATOMIC_NORMAL = 0;
    private const uint ATOMIC_XOR = 1;
    private const uint ATOMIC_SET = 2;
    private const uint ATOMIC_CLEAR = 3;

    public BasePeripheral(TChip rpchip, string name)
    {
        ArgumentNullException.ThrowIfNull(rpchip);
        Rpchip = rpchip;
        Name = name;
    }

    /// <summary>The value of the last write as it was given, before an atomic alias's operator: rawWriteValue.</summary>
    protected long RawWriteValue { get; set; }

    protected TChip Rpchip { get; }

    public string Name { get; }

    /// <summary>
    /// The harness's replacement of this block's readUint32 (it assigns the JavaScript object's method): when set, the
    /// chip's reads (through <see cref="IPeripheral"/>) and the atomic write's read call it instead of
    /// <see cref="ReadUint32"/>, which a replacement calls for the block's own answer. Not rp2350js's: a hook.
    /// </summary>
    public Func<uint, uint>? ReplacedReadUint32 { get; set; }

    /// <summary>The harness's replacement of this block's writeUint32, as <see cref="ReplacedReadUint32"/>.</summary>
    public Action<uint, long>? ReplacedWriteUint32 { get; set; }

    /// <summary>The harness's replacement of this block's writeUint32Atomic.</summary>
    public Action<uint, long, uint>? ReplacedWriteUint32Atomic { get; set; }

    /// <summary>
    /// The harness's replacement of this block's readUint32ViaCore (run.mjs's and two-chips.mjs's fixSystemRegisters
    /// replace the PPB's), as <see cref="ReplacedReadUint32"/>: offset and core in, the value out.
    /// </summary>
    public Func<uint, int, uint>? ReplacedReadUint32ViaCore { get; set; }

    /// <summary>The harness's replacement of this block's writeUint32ViaCore: offset, value and core.</summary>
    public Action<uint, long, int>? ReplacedWriteUint32ViaCore { get; set; }

    /// <summary>
    /// atomicUpdate: the register's value after an atomic alias's write (the operators take both as int32s, as
    /// JavaScript's do). The warning goes to <paramref name="console"/>, where rp2350js calls console.warn.
    /// </summary>
    public static long AtomicUpdate(long currentValue, uint atomicType, long newValue, TextWriter console)
    {
        ArgumentNullException.ThrowIfNull(console);
        switch (atomicType)
        {
            case ATOMIC_XOR:
                return unchecked((int)currentValue ^ (int)newValue);
            case ATOMIC_SET:
                return unchecked((int)currentValue | (int)newValue);
            case ATOMIC_CLEAR:
                return unchecked((int)currentValue & ~(int)newValue);
            default:
                console.WriteLine($"Atomic update called with invalid writeType {atomicType.ToString(CultureInfo.InvariantCulture)}");
                return newValue;
        }
    }

    public virtual bool ByteAddressable() => false;

    public virtual uint ReadUint32(uint offset)
    {
        Warn($"Unimplemented peripheral read from {Hex(offset)}");
        if (offset > 0x1000)
        {
            Warn("Unimplemented read from peripheral in the atomic operation region");
        }

        return 0xffffffff;
    }

    public virtual uint ReadUint32ViaCore(uint offset, int core)
    {
        Warn($"Unimplemented peripheral readvia {core.ToString(CultureInfo.InvariantCulture)} from 0x{Hex(offset)}");
        return 0xffffffff;
    }

    public virtual void WriteUint32(uint offset, long value)
    {
        Warn($"Unimplemented peripheral write to 0x{Hex(offset)}: {value.ToString(CultureInfo.InvariantCulture)}");
    }

    public virtual void WriteUint32ViaCore(uint offset, long value, int core)
    {
        Warn(
            $"Unimplemented peripheral write via {core.ToString(CultureInfo.InvariantCulture)} to 0x{Hex(offset)}: " +
            value.ToString(CultureInfo.InvariantCulture));
    }

    public virtual void WriteUint32Atomic(uint offset, long value, uint atomicType)
    {
        RawWriteValue = value;
        var self = (IPeripheral)this; // this.readUint32 and this.writeUint32: the harness's replacements, if any
        var newValue =
            atomicType != ATOMIC_NORMAL
                ? AtomicUpdate(self.ReadUint32(offset), atomicType, value, Rpchip.ConsoleWarn)
                : value;
        self.WriteUint32(offset, newValue);
    }

    uint IPeripheral.ReadUint32(uint offset) =>
        ReplacedReadUint32 is { } replaced ? replaced(offset) : ReadUint32(offset);

    uint IPeripheral.ReadUint32ViaCore(uint offset, int core) =>
        ReplacedReadUint32ViaCore is { } replaced ? replaced(offset, core) : ReadUint32ViaCore(offset, core);

    void IPeripheral.WriteUint32(uint offset, long value)
    {
        if (ReplacedWriteUint32 is { } replaced)
        {
            replaced(offset, value);
        }
        else
        {
            WriteUint32(offset, value);
        }
    }

    void IPeripheral.WriteUint32ViaCore(uint offset, long value, int core)
    {
        if (ReplacedWriteUint32ViaCore is { } replaced)
        {
            replaced(offset, value, core);
        }
        else
        {
            WriteUint32ViaCore(offset, value, core);
        }
    }

    void IPeripheral.WriteUint32Atomic(uint offset, long value, uint atomicType)
    {
        if (ReplacedWriteUint32Atomic is { } replaced)
        {
            replaced(offset, value, atomicType);
        }
        else
        {
            WriteUint32Atomic(offset, value, atomicType);
        }
    }

    bool IPeripheral.ByteAddressable() => ByteAddressable();

    public void Debug(string msg)
    {
        Rpchip.Logger.Debug(Name, msg);
    }

    public void Info(string msg)
    {
        Rpchip.Logger.Info(Name, msg);
    }

    public void Warn(string msg)
    {
        Rpchip.Logger.Warn(Name, msg);
    }

    public void Error(string msg)
    {
        Rpchip.Logger.Error(Name, msg);
    }

    /// <summary>JavaScript's value.toString(16) of an integer: lowercase digits, a minus sign before a negative one's.</summary>
    protected static string Hex(long value) =>
        value < 0
            ? "-" + (-value).ToString("x", CultureInfo.InvariantCulture)
            : value.ToString("x", CultureInfo.InvariantCulture);
}

public class UnimplementedPeripheral(IRPChip rpchip, string name) : BasePeripheral<IRPChip>(rpchip, name);
