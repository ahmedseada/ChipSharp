// Ported to C# from wokwi/rp2040js src/peripherals/peripheral.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; the interface Peripheral is IPeripheral (as
// logging.ts's Logger is ILogger); atomicUpdate is the static BasePeripheral.AtomicUpdate, and its console.warn writes
// to the writer it is given (the chip's ConsoleWarn); offsets and read values are uint (a read's JavaScript number
// converted as every caller converts it, ToUint32), a written value is a long, which holds JavaScript's number exactly
// as the library passes it (a uint32 from a 32-bit store, an int32 from an 8- or 16-bit store's copies or an atomic
// alias's operator), so that the blocks that do arithmetic with it or print it get JavaScript's result; the field rp2040
// is the property Rp2040 (the namespace's name: inside the classes the property is meant). Hooks for rp2040-sim's
// harness, which replaces a block's readUint32, writeUint32 or writeUint32Atomic at run time (device-mode.mjs,
// uart-line.mjs, uart-wire.mjs, usb-host.mjs): ReplacedReadUint32, ReplacedWriteUint32 and ReplacedWriteUint32Atomic,
// taken by every call that goes through IPeripheral (the memory map's, the atomic write's own), as JavaScript's calls
// through the object take the replaced method, while a base call (JavaScript's super.readUint32) does not.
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

using System.Globalization;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>
/// A block on the RP2040's bus, as the memory map calls it: offsets are from the block's base, a written value is
/// JavaScript's number (see <see cref="BasePeripheral"/>), an atomic type is the address's bits 13:12 (0 normal, 1 XOR,
/// 2 set, 3 clear: datasheet 2.1.2).
/// </summary>
public interface IPeripheral
{
    uint ReadUint32(uint offset);

    void WriteUint32(uint offset, long value);

    void WriteUint32Atomic(uint offset, long value, uint atomicType);
}

/// <summary>
/// rp2040js's BasePeripheral: a block that warns on every register it does not model (reads give 0xffffffff) and does
/// the atomic aliases' read-modify-write for the blocks built on it. A written value is a long because JavaScript passes
/// a number that may be a uint32 (a 32-bit store of a register's value) or a negative int32 (an 8- or 16-bit store's
/// value copied across the word, the result of an atomic alias's ^, | or &amp; ~): both are exact in a long, and the low
/// 32 bits of either are what a bitwise operator sees ((int)value is JavaScript's ToInt32 of it, (uint)value its
/// ToUint32). A block overrides the virtual ReadUint32 and WriteUint32; a call from outside goes through
/// <see cref="IPeripheral"/>, which takes the harness's replacements when they are set.
/// </summary>
public class BasePeripheral : IPeripheral
{
    private const uint ATOMIC_NORMAL = 0;
    private const uint ATOMIC_XOR = 1;
    private const uint ATOMIC_SET = 2;
    private const uint ATOMIC_CLEAR = 3;

    public BasePeripheral(RP2040 rp2040, string name)
    {
        Rp2040 = rp2040;
        Name = name;
    }

    /// <summary>The value of the last write as it was given, before an atomic alias's operator: rawWriteValue.</summary>
    protected long RawWriteValue { get; set; }

    protected RP2040 Rp2040 { get; set; }

    public string Name { get; }

    /// <summary>
    /// The harness's replacement of this block's readUint32 (rp2040-sim's device-mode.mjs and uart-wire.mjs assign the
    /// JavaScript object's method): when set, the memory map's reads and the atomic write's read call it instead of
    /// <see cref="ReadUint32"/>, which a replacement calls for the block's own answer. Not rp2040js's: a hook.
    /// </summary>
    public Func<uint, uint>? ReplacedReadUint32 { get; set; }

    /// <summary>The harness's replacement of this block's writeUint32, as <see cref="ReplacedReadUint32"/>.</summary>
    public Action<uint, long>? ReplacedWriteUint32 { get; set; }

    /// <summary>The harness's replacement of this block's writeUint32Atomic (rp2040-sim's usb-host.mjs).</summary>
    public Action<uint, long, uint>? ReplacedWriteUint32Atomic { get; set; }

    /// <summary>
    /// atomicUpdate: the register's value after an atomic alias's write (the operators take both as int32s, as
    /// JavaScript's do). The warning goes to <paramref name="console"/>, where rp2040js calls console.warn.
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

    public virtual uint ReadUint32(uint offset)
    {
        Warn($"Unimplemented peripheral read from 0x{Hex(offset)}");
        if (offset > 0x1000)
        {
            Warn("Unimplemented read from peripheral in the atomic operation region");
        }

        return 0xffffffff;
    }

    public virtual void WriteUint32(uint offset, long value)
    {
        Warn($"Unimplemented peripheral write to 0x{Hex(offset)}: 0x{Hex(value)}");
    }

    public virtual void WriteUint32Atomic(uint offset, long value, uint atomicType)
    {
        RawWriteValue = value;
        var self = (IPeripheral)this; // this.readUint32 and this.writeUint32: the harness's replacements, if any
        var newValue =
            atomicType != ATOMIC_NORMAL
                ? AtomicUpdate(self.ReadUint32(offset), atomicType, value, Rp2040.ConsoleWarn)
                : value;
        self.WriteUint32(offset, newValue);
    }

    uint IPeripheral.ReadUint32(uint offset) =>
        ReplacedReadUint32 is { } replaced ? replaced(offset) : ReadUint32(offset);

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

    public void Debug(string msg)
    {
        Rp2040.Logger.Debug(Name, msg);
    }

    public void Info(string msg)
    {
        Rp2040.Logger.Info(Name, msg);
    }

    public void Warn(string msg)
    {
        Rp2040.Logger.Warn(Name, msg);
    }

    public void Error(string msg)
    {
        Rp2040.Logger.Error(Name, msg);
    }

    /// <summary>JavaScript's value.toString(16) of an integer: lowercase digits, a minus sign before a negative one's.</summary>
    protected static string Hex(long value) =>
        value < 0
            ? "-" + (-value).ToString("x", CultureInfo.InvariantCulture)
            : value.ToString("x", CultureInfo.InvariantCulture);
}

/// <summary>rp2040js's UnimplementedPeripheral: a block at its address that models no register.</summary>
public class UnimplementedPeripheral(RP2040 rp2040, string name) : BasePeripheral(rp2040, name);
