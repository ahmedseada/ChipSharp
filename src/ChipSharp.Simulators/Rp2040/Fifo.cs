// Ported to C# from wokwi/rp2040js src/utils/fifo.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; push takes the value's uint32, the element the
// Uint32Array stores (its ToUint32), which the caller gives; items is an array. Nothing else.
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

/// <summary>rp2040js's FIFO: a ring of 32-bit words, for the UARTs', SPIs', I2Cs' and PIOs' FIFOs.</summary>
public sealed class FIFO
{
    private int _start;
    private int _used;

    public FIFO(int size)
    {
        Buffer = new uint[size];
    }

    public uint[] Buffer { get; }

    public int Size => Buffer.Length;

    public int ItemCount => _used;

    /// <summary>The value at the end, unless the FIFO is full (then nothing happens).</summary>
    public void Push(uint value)
    {
        var length = Buffer.Length;
        var start = _start;
        var used = _used;
        if (_used < length)
        {
            Buffer[(start + used) % length] = value;
            _used++;
        }
    }

    /// <summary>The value at the start, taken out; 0 when the FIFO is empty.</summary>
    public uint Pull()
    {
        var start = _start;
        var used = _used;
        var length = Buffer.Length;
        if (used != 0)
        {
            _start = (start + 1) % length;
            _used--;
            return Buffer[start];
        }

        return 0;
    }

    /// <summary>The value at the start, left there; 0 when the FIFO is empty.</summary>
    public uint Peek() => _used != 0 ? Buffer[_start] : 0;

    /// <summary>Empties the FIFO (its start stays where it is).</summary>
    public void Reset()
    {
        _used = 0;
    }

    public bool Empty => _used == 0;

    public bool Full => _used == Buffer.Length;

    /// <summary>The values from the start to the end.</summary>
    public uint[] Items
    {
        get
        {
            var start = _start;
            var used = _used;
            var buffer = Buffer;
            var length = buffer.Length;
            var result = new uint[used];
            for (var i = 0; i < used; i++)
            {
                result[i] = buffer[(start + i) % length];
            }

            return result;
        }
    }
}
