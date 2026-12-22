// Ported to C# from wokwi/rp2040js src/interpolator.ts at v1.4.1
// (8693315df527adce8bf2bc315aeb4a1ca61c02a3), changed: C# names and types; the accumulators are doubles (JavaScript's
// numbers: ACCUMx_ADD adds to them without a wrap, so they grow past 32 bits until something converts them), the other
// registers uint (every value written to them is one); each bitwise operator converts as JavaScript's does (Rp2.Js), each
// sum and blend is worked out in doubles in the same order. Nothing else.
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

using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.Rp2040;

/// <summary>A lane's CTRL register, field by field (datasheet 2.3.1.6, INTERP0_CTRL_LANE0).</summary>
public sealed class InterpolatorConfig
{
    public InterpolatorConfig(uint value)
    {
        Shift = (int)(value & 0b11111);
        MaskLSB = (int)((value >> 5) & 0b11111);
        MaskMSB = (int)((value >> 10) & 0b11111);
        Signed = ((value >> 15) & 1) != 0;
        CrossInput = ((value >> 16) & 1) != 0;
        CrossResult = ((value >> 17) & 1) != 0;
        AddRaw = ((value >> 18) & 1) != 0;
        ForceMSB = (int)((value >> 19) & 0b11);
        Blend = ((value >> 21) & 1) != 0;
        Clamp = ((value >> 22) & 1) != 0;
        Overf0 = ((value >> 23) & 1) != 0;
        Overf1 = ((value >> 24) & 1) != 0;
        Overf = ((value >> 25) & 1) != 0;
    }

    public int Shift { get; set; }

    public int MaskLSB { get; set; }

    public int MaskMSB { get; set; }

    public bool Signed { get; set; }

    public bool CrossInput { get; set; }

    public bool CrossResult { get; set; }

    public bool AddRaw { get; set; }

    public int ForceMSB { get; set; }

    public bool Blend { get; set; }

    public bool Clamp { get; set; }

    public bool Overf0 { get; set; }

    public bool Overf1 { get; set; }

    public bool Overf { get; set; }

    public uint ToUint32() =>
        (uint)(((Shift & 0b11111) << 0) |
            ((MaskLSB & 0b11111) << 5) |
            ((MaskMSB & 0b11111) << 10) |
            ((Number(Signed) & 1) << 15) |
            ((Number(CrossInput) & 1) << 16) |
            ((Number(CrossResult) & 1) << 17) |
            ((Number(AddRaw) & 1) << 18) |
            ((ForceMSB & 0b11) << 19) |
            ((Number(Blend) & 1) << 21) |
            ((Number(Clamp) & 1) << 22) |
            ((Number(Overf0) & 1) << 23) |
            ((Number(Overf1) & 1) << 24) |
            ((Number(Overf) & 1) << 25));

    // JavaScript's Number(boolean)
    private static int Number(bool value) => value ? 1 : 0;
}

/// <summary>rp2040js's model of one of the SIO's two interpolators (datasheet 2.3.1.6).</summary>
public sealed class Interpolator
{
    private readonly int _index;

    public Interpolator(int index)
    {
        _index = index;
        Update();
    }

    public double Accum0 { get; set; }

    public double Accum1 { get; set; }

    public uint Base0 { get; set; }

    public uint Base1 { get; set; }

    public uint Base2 { get; set; }

    public uint Ctrl0 { get; set; }

    public uint Ctrl1 { get; set; }

    public uint Result0 { get; set; }

    public uint Result1 { get; set; }

    public uint Result2 { get; set; }

    public uint Smresult0 { get; set; }

    public uint Smresult1 { get; set; }

    public void Update()
    {
        var N = _index;
        var ctrl0 = new InterpolatorConfig(Ctrl0);
        var ctrl1 = new InterpolatorConfig(Ctrl1);

        var do_clamp = ctrl0.Clamp && N == 1;
        var do_blend = ctrl0.Blend && N == 0;

        ctrl0.Clamp = do_clamp;
        ctrl0.Blend = do_blend;
        ctrl1.Clamp = false;
        ctrl1.Blend = false;
        ctrl1.Overf0 = false;
        ctrl1.Overf1 = false;
        ctrl1.Overf = false;

        var input0 = Bits.S32(ctrl0.CrossInput ? Accum1 : Accum0);
        var input1 = Bits.S32(ctrl1.CrossInput ? Accum0 : Accum1);

        // (1 << (maskMSB + 1)) - 1 is a double: -2147483649 for a maskMSB of 30
        var msbmask0 = ctrl0.MaskMSB == 31 ? 0xffffffff : (double)(1 << (ctrl0.MaskMSB + 1)) - 1;
        var msbmask1 = ctrl1.MaskMSB == 31 ? 0xffffffff : (double)(1 << (ctrl1.MaskMSB + 1)) - 1;
        var mask0 = Js.ToInt32(msbmask0) & ~unchecked((1 << ctrl0.MaskLSB) - 1);
        var mask1 = Js.ToInt32(msbmask1) & ~unchecked((1 << ctrl1.MaskLSB) - 1);

        var uresult0 = (int)((uint)input0 >> ctrl0.Shift) & mask0;
        var uresult1 = (int)((uint)input1 >> ctrl1.Shift) & mask1;

        var overf0 = ((int)((uint)input0 >> ctrl0.Shift) & ~Js.ToInt32(msbmask0)) != 0;
        var overf1 = ((int)((uint)input1 >> ctrl1.Shift) & ~Js.ToInt32(msbmask1)) != 0;
        var overf = overf0 || overf1;

        var sextmask0 = (uresult0 & (1 << ctrl0.MaskMSB)) != 0 ? -1 << ctrl0.MaskMSB : 0;
        var sextmask1 = (uresult1 & (1 << ctrl1.MaskMSB)) != 0 ? -1 << ctrl1.MaskMSB : 0;

        var sresult0 = uresult0 | sextmask0;
        var sresult1 = uresult1 | sextmask1;

        var result0 = ctrl0.Signed ? sresult0 : uresult0;
        var result1 = ctrl1.Signed ? sresult1 : uresult1;

        var addresult0 = Base0 + (double)(ctrl0.AddRaw ? input0 : result0);
        var addresult1 = Base1 + (double)(ctrl1.AddRaw ? input1 : result1);
        var addresult2 = (double)Base2 + result0 + (do_blend ? 0 : result1);

        var uclamp0 =
            Bits.U32(result0) < Bits.U32(Base0)
                ? Base0
                : Bits.U32(result0) > Bits.U32(Base1)
                    ? Base1
                    : (double)result0;
        var sclamp0 =
            Bits.S32(result0) < Bits.S32(Base0)
                ? Base0
                : Bits.S32(result0) > Bits.S32(Base1)
                    ? Base1
                    : (double)result0;
        var clamp0 = ctrl0.Signed ? sclamp0 : uclamp0;

        var alpha1 = result1 & 0xff;
        var ublend1 =
            Bits.U32(Base0) + (double)Js.ToInt32(Math.Floor(alpha1 * ((double)Bits.U32(Base1) - Bits.U32(Base0)) / 256));
        var sblend1 =
            Bits.S32(Base0) + (double)Js.ToInt32(Math.Floor(alpha1 * ((double)Bits.S32(Base1) - Bits.S32(Base0)) / 256));
        var blend1 = ctrl1.Signed ? sblend1 : ublend1;

        Smresult0 = Bits.U32(result0);
        Smresult1 = Bits.U32(result1);
        Result0 = do_blend ? Bits.U32(alpha1) : Bits.U32(Js.ToInt32(do_clamp ? clamp0 : addresult0) | (ctrl0.ForceMSB << 28));
        // kept from rp2040js: lane 1's result takes lane 0's FORCE_MSB (the datasheet: each lane's own CTRL's)
        Result1 = Bits.U32(Js.ToInt32(do_blend ? blend1 : addresult1) | (ctrl0.ForceMSB << 28));
        Result2 = Bits.U32(addresult2);

        ctrl0.Overf0 = overf0;
        ctrl0.Overf1 = overf1;
        ctrl0.Overf = overf;
        Ctrl0 = ctrl0.ToUint32();
        Ctrl1 = ctrl1.ToUint32();
    }

    public void Writeback()
    {
        var ctrl0 = new InterpolatorConfig(Ctrl0);
        var ctrl1 = new InterpolatorConfig(Ctrl1);

        Accum0 = Bits.U32(ctrl0.CrossResult ? Result1 : Result0);
        Accum1 = Bits.U32(ctrl1.CrossResult ? Result0 : Result1);

        Update();
    }

    public void SetBase01(uint value)
    {
        var N = _index;
        var ctrl0 = new InterpolatorConfig(Ctrl0);
        var ctrl1 = new InterpolatorConfig(Ctrl1);

        var do_blend = ctrl0.Blend && N == 0;

        var input0 = (int)(value & 0xffff);
        var input1 = (int)((value >> 16) & 0xffff);

        var sextmask0 = (input0 & (1 << 15)) != 0 ? -1 << 15 : 0;
        var sextmask1 = (input1 & (1 << 15)) != 0 ? -1 << 15 : 0;

        var base0 = (do_blend ? ctrl1.Signed : ctrl0.Signed) ? input0 | sextmask0 : input0;
        var base1 = ctrl1.Signed ? input1 | sextmask1 : input1;

        Base0 = Bits.U32(base0);
        Base1 = Bits.U32(base1);

        Update();
    }
}
