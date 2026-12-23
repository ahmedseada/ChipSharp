// Ported to C# from c1570/rp2350js src/cortex-m33/fpu-helpers.ts at b0d4cd4494bf80ee5497934113276da66e73f954, changed:
// C# names and types (a Float32 is a double, as the JavaScript number it is; FPSCR a uint, the same 32 bits as the
// number the bitwise operators leave; the op name of postProcess an enum, Op); JavaScript's double arithmetic on NaNs
// done in software, so that a NaN has the bits V8's unoptimised tiers (its interpreter, Sparkplug, Maglev) give on x64,
// whatever the host's floating point does (an operation on a NaN gives that NaN with its quiet bit set: a + b and a * b
// the second operand's when both are NaN, a - b and a / b the first's; an invalid operation, as Infinity - Infinity,
// gives the negative quiet NaN 0xfff8000000000000; Math.fround of a NaN keeps its sign and the top 22 bits of its
// fraction; TurboFan can give f32fma's sum the other operand's NaN, which is not reproduced:
// docs/contributing/chipsim-rp2.md lists it as a known difference); NaN, the literal, is JavaScript's
// (0x7ff8000000000000); the loads and stores of a Float32Array element as JavaScript does them (Float32ArrayLoad,
// Float32ArrayStore: a float NaN becomes a quiet double NaN, and back). Moved from src/ChipSharp.Simulators/Rp2350/ to
// CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g, unchanged, to share the core with the ARMv7-M chips
// (docs/contributing/chipsim-arm.md). Nothing else: the same flags, in the same order.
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

namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// The out-parameter of the f32 operations below (fpu-helpers.ts's FpResult): the result, a float32 value in a
/// double, and the FPSCR with its flags. The core owns one (CortexM33Core's FpResultScratch) and refills it on each use.
/// </summary>
public sealed class FpResult
{
    public double Value { get; set; }

    public uint Fpscr { get; set; }
}

/// <summary>
/// rp2350js's single-precision flags for VFPv5-SP: JavaScript's doubles, rounded to float32 with Math.fround, and the
/// cases that set the FPSCR's exception flags worked out on the side.
/// </summary>
public static class FpuHelpers
{
    /// <summary>FPSCR exception flag bits.</summary>
    public const uint FPSCR_IOC = 1 << 0; // invalid operation

    public const uint FPSCR_DZC = 1 << 1; // divide by zero

    public const uint FPSCR_OFC = 1 << 2; // overflow

    public const uint FPSCR_UFC = 1 << 3; // underflow

    public const uint FPSCR_IXC = 1 << 4; // inexact

    public const uint FPSCR_IDC = 1 << 7; // input denormal

    private const double INF = double.PositiveInfinity;
    private const double NEG_INF = double.NegativeInfinity;

    /// <summary>JavaScript's NaN, the literal: the positive quiet NaN (not .NET's double.NaN, which is negative).</summary>
    public static readonly double QNAN = BitConverter.UInt64BitsToDouble(0x7FF8000000000000);

    // the NaN an invalid operation (Infinity - Infinity, 0 * Infinity, 0 / 0) gives on x64, where V8 runs it
    private static readonly double InvalidNaN = BitConverter.UInt64BitsToDouble(0xFFF8000000000000);

    // postProcess's op, a string in the TypeScript
    private enum Op
    {
        Add,
        Mul,
        Div,
        Sqrt,
    }

    /// <summary>Pack N/Z/C/V into FPSCR bits [31:28].</summary>
    public static uint SetFpscrNzcv(uint fpscr, bool n, bool z, bool c, bool v) =>
        (fpscr & ~0xf0000000u) | (n ? 0x80000000u : 0) | (z ? 0x40000000u : 0) | (c ? 0x20000000u : 0) |
        (v ? 0x10000000u : 0);

    /// <summary>Check if a float32 value is denormal (subnormal).</summary>
    private static bool IsDenormal(double f) => f != 0 && Math.Abs(f) < 1.1754943508222875e-38; // smallest normal

    /// <summary>Check FZ (flush-to-zero) and set IDC if input was denormal.</summary>
    public static void CheckInput(double f, uint fpscr, FpResult @out)
    {
        if (IsDenormal(f))
        {
            // IDC accumulates on ANY denormal input, regardless of FZ (ARM §B3.4.4).
            fpscr |= FPSCR_IDC;
            // kept from rp2350js: FZ is read from bit 8 (IOE on the silicon); the FPSCR's FZ is bit 24
            if ((fpscr & 0x100) != 0)
            {
                // FZ=1: flush to signed zero, preserving the sign bit.
                @out.Value = f < 0 ? -0.0 : 0.0;
                @out.Fpscr = fpscr;
                return;
            }
        }

        @out.Value = f;
        @out.Fpscr = fpscr;
    }

    /// <summary>
    /// VFP compare (VCMP/VCMP.E). Sets FPSCR NZCV.
    /// On M33: compares with NaN (unordered) → N=0 Z=0 C=1 V=1, plus IOC.
    /// </summary>
    public static uint F32cmp(uint fpscr, double a, double b)
    {
        if (double.IsNaN(a) || double.IsNaN(b))
        {
            // Unordered: N=0 Z=0 C=1 V=1 (C set so BGE/BHI see unordered as true).
            // kept from rp2350js: IOC for any NaN, quiet ones too, for VCMP as for VCMPE
            fpscr = SetFpscrNzcv(fpscr, false, false, true, true);
            return fpscr | FPSCR_IOC;
        }

        bool n, z, c, v;
        if (a < b)
        {
            n = true;
            z = false;
            c = false;
            v = false;
        }
        else if (a > b)
        {
            n = false;
            z = false;
            c = true;
            v = false;
        }
        else
        {
            n = false;
            z = true;
            c = true;
            v = false;
        }

        return SetFpscrNzcv(fpscr, n, z, c, v);
    }

    /// <summary>F32 add/sub/mul/div with IEEE flag detection.</summary>
    public static void F32add(uint fpscr, double a, double b, FpResult @out)
    {
        CheckInput(a, fpscr, @out);
        a = @out.Value;
        fpscr = @out.Fpscr;
        CheckInput(b, fpscr, @out);
        b = @out.Value;
        fpscr = @out.Fpscr;
        var result = JsFround(JsAdd(a, b));
        PostProcess(result, a, b, fpscr, Op.Add, @out);
    }

    public static void F32sub(uint fpscr, double a, double b, FpResult @out) => F32add(fpscr, a, -b, @out);

    public static void F32mul(uint fpscr, double a, double b, FpResult @out)
    {
        CheckInput(a, fpscr, @out);
        a = @out.Value;
        fpscr = @out.Fpscr;
        CheckInput(b, fpscr, @out);
        b = @out.Value;
        fpscr = @out.Fpscr;
        var result = JsFround(JsMul(a, b));
        PostProcess(result, a, b, fpscr, Op.Mul, @out);
    }

    public static void F32div(uint fpscr, double a, double b, FpResult @out)
    {
        CheckInput(a, fpscr, @out);
        a = @out.Value;
        fpscr = @out.Fpscr;
        CheckInput(b, fpscr, @out);
        b = @out.Value;
        fpscr = @out.Fpscr;
        if (b == 0 && a != 0 && !double.IsNaN(a))
        {
            fpscr |= FPSCR_DZC;
            // Native a/b yields a correctly-signed infinity (JS division preserves the
            // sign of the zero divisor, unlike a Math.sign() product).
            @out.Value = a / b;
            @out.Fpscr = fpscr;
            return;
        }

        var result = JsFround(JsDiv(a, b));
        PostProcess(result, a, b, fpscr, Op.Div, @out);
    }

    /// <summary>
    /// Fused multiply-add family (VFMA/VFMS/VFNMA/VFNMS): <c>signedAddend +/- (a*b)</c>. The product of two float32
    /// values is exact in a double; the sum is rounded to a double, then to float32 by Math.fround.
    /// </summary>
    public static void F32fma(uint fpscr, double addend, double a, double b, bool negateAddend, bool negateProduct,
        FpResult @out)
    {
        CheckInput(addend, fpscr, @out);
        addend = @out.Value;
        fpscr = @out.Fpscr;
        CheckInput(a, fpscr, @out);
        a = @out.Value;
        fpscr = @out.Fpscr;
        CheckInput(b, fpscr, @out);
        b = @out.Value;
        fpscr = @out.Fpscr;
        // 0 * Infinity is invalid regardless of the addend (matches f32mul/postProcess's check).
        if ((a == 0 || b == 0) && (Math.Abs(a) == INF || Math.Abs(b) == INF))
        {
            fpscr |= FPSCR_IOC;
        }

        var product = JsMul(a, b);
        if (negateProduct)
        {
            product = -product;
        }

        var signedAddend = negateAddend ? -addend : addend;
        // kept from rp2350js: the sum is rounded twice (to a double, then to float32), not once as a fused
        // multiply-add is
        var result = JsFround(JsAdd(signedAddend, product));
        PostProcess(result, signedAddend, product, fpscr, Op.Add, @out);
    }

    public static void F32sqrt(uint fpscr, double a, FpResult @out)
    {
        CheckInput(a, fpscr, @out);
        a = @out.Value;
        fpscr = @out.Fpscr;
        if (a < 0 && !double.IsNaN(a))
        {
            @out.Value = QNAN;
            @out.Fpscr = fpscr | FPSCR_IOC;
            return;
        }

        var result = JsFround(JsSqrt(a));
        PostProcess(result, a, 0, fpscr, Op.Sqrt, @out);
    }

    /// <summary>Detect overflow/underflow/inexact and update flags.</summary>
    private static void PostProcess(double result, double a, double b, uint fpscr, Op op, FpResult @out)
    {
        if (double.IsNaN(result))
        {
            if (op == Op.Mul && (a == 0 || b == 0) && (a == INF || b == INF || a == NEG_INF || b == NEG_INF))
            {
                fpscr |= FPSCR_IOC;
            }

            // kept from rp2350js: an invalid add, subtract or divide (Infinity - Infinity, 0 / 0) sets no IOC
            @out.Value = result;
            @out.Fpscr = fpscr;
            return;
        }

        if (Math.Abs(result) == INF)
        {
            // kept from rp2350js: an infinite result sets OFC and IXC, from infinite operands too
            fpscr |= FPSCR_OFC | FPSCR_IXC;
            @out.Value = result;
            @out.Fpscr = fpscr;
            return;
        }

        if (IsDenormal(result))
        {
            if ((fpscr & 0x100) != 0)
            {
                // Flush-to-zero: return signed zero.
                fpscr |= FPSCR_UFC | FPSCR_IDC;
                @out.Value = result < 0 ? -0.0 : 0.0;
                @out.Fpscr = fpscr;
                return;
            }

            fpscr |= FPSCR_UFC | FPSCR_IXC;
            @out.Value = result;
            @out.Fpscr = fpscr;
            return;
        }

        // kept from rp2350js: an inexact normal result sets no IXC
        @out.Value = result;
        @out.Fpscr = fpscr;
    }

    // JavaScript's double operations, with a NaN's bits as V8's unoptimised tiers give them on x64 (see the header)

    private static double Quiet(double nan) =>
        BitConverter.UInt64BitsToDouble(BitConverter.DoubleToUInt64Bits(nan) | 0x0008000000000000);

    /// <summary>JavaScript's <c>a + b</c>.</summary>
    internal static double JsAdd(double a, double b)
    {
        if (double.IsNaN(b))
        {
            return Quiet(b);
        }

        if (double.IsNaN(a))
        {
            return Quiet(a);
        }

        var r = a + b;
        return double.IsNaN(r) ? InvalidNaN : r;
    }

    /// <summary>JavaScript's <c>a - b</c>.</summary>
    internal static double JsSub(double a, double b)
    {
        if (double.IsNaN(a))
        {
            return Quiet(a);
        }

        if (double.IsNaN(b))
        {
            return Quiet(b);
        }

        var r = a - b;
        return double.IsNaN(r) ? InvalidNaN : r;
    }

    /// <summary>JavaScript's <c>a * b</c>.</summary>
    internal static double JsMul(double a, double b)
    {
        if (double.IsNaN(b))
        {
            return Quiet(b);
        }

        if (double.IsNaN(a))
        {
            return Quiet(a);
        }

        var r = a * b;
        return double.IsNaN(r) ? InvalidNaN : r;
    }

    /// <summary>JavaScript's <c>a / b</c>.</summary>
    internal static double JsDiv(double a, double b)
    {
        if (double.IsNaN(a))
        {
            return Quiet(a);
        }

        if (double.IsNaN(b))
        {
            return Quiet(b);
        }

        var r = a / b;
        return double.IsNaN(r) ? InvalidNaN : r;
    }

    /// <summary>JavaScript's <c>Math.sqrt(a)</c>.</summary>
    internal static double JsSqrt(double a)
    {
        if (double.IsNaN(a))
        {
            return Quiet(a);
        }

        var r = Math.Sqrt(a);
        return double.IsNaN(r) ? InvalidNaN : r;
    }

    /// <summary>JavaScript's <c>Math.fround(x)</c>: a NaN keeps its sign and the top 22 bits of its fraction, quiet.</summary>
    internal static double JsFround(double x) =>
        double.IsNaN(x)
            ? BitConverter.UInt64BitsToDouble((BitConverter.DoubleToUInt64Bits(x) | 0x0008000000000000) &
                                              0xFFFFFFFFE0000000)
            : (float)x;

    /// <summary>The bits a Float32Array element takes when JavaScript stores the number x in it.</summary>
    internal static uint Float32ArrayStore(double x)
    {
        if (double.IsNaN(x))
        {
            var bits = BitConverter.DoubleToUInt64Bits(x);
            return (uint)(bits >> 32) & 0x80000000 | 0x7fc00000 | (uint)(bits >> 29) & 0x3fffff;
        }

        return BitConverter.SingleToUInt32Bits((float)x);
    }

    /// <summary>The number JavaScript reads from a Float32Array element of these bits.</summary>
    internal static double Float32ArrayLoad(uint bits)
    {
        if ((bits & 0x7f800000) == 0x7f800000 && (bits & 0x7fffff) != 0)
        {
            return BitConverter.UInt64BitsToDouble((ulong)(bits & 0x80000000) << 32 | 0x7ff8000000000000 |
                                                   (ulong)(bits & 0x3fffff) << 29);
        }

        return BitConverter.UInt32BitsToSingle(bits);
    }
}
