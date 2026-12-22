// The FPU helpers' differential, the C# side of js/fpu-helpers.mjs: FpuHelpers, ExecuteFpu's FloatToBits and
// BitsToFloat (a Float32Array's store and load) and Math.fround on the same operands, drawn from the same seed by the same
// xorshift32, each result's bits compared with the Node side's file (16 bytes a case: the value's 8, then the FPSCR or
// the bits, then an extra word).
using System.Reflection;
using ChipSharp.Simulators.CortexM;

namespace M33Diff;

internal static class FpuHelpersDiff
{
    // Math.fround as the port has it, FpuHelpers.JsFround, which is internal to chipsim: taken by reflection
    private static readonly Func<double, double> JsFround = typeof(FpuHelpers)
        .GetMethod("JsFround", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Func<double, double>>();

    private static readonly uint[] Specials = [0x00000000, 0x80000000, 0x00000001, 0x80000001, 0x007fffff, 0x807fffff,
        0x00800000, 0x80800000, 0x3f800000, 0xbf800000, 0x7f7fffff, 0xff7fffff, 0x7f800000, 0xff800000, 0x7fc00000,
        0xffc00000, 0x7f800001, 0xff800001, 0x7fbfffff, 0xffbfffff, 0x7fffffff, 0xffffffff, 0x7fc12345, 0xff812345,
        0x34000000, 0x33800000, 0x4b000000, 0x4b800000, 0x00400000, 0x00000002, 0x3f7fffff, 0x3f800001, 0x00ffffff,
        0x0b800000];

    public static int Run(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("usage: m33diff fpu-helpers <cases> <seed> <results>");
            return 2;
        }

        var n = int.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
        var seed = uint.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
        var data = File.ReadAllBytes(args[2]);
        if (data.Length != n * 16)
        {
            Console.WriteLine($"fpu-helpers: the results file has {data.Length} bytes, not {n * 16}");
            return 1;
        }

        var x = seed == 0 ? 1 : seed;
        uint Rnd()
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            return x;
        }

        uint Operand(uint? prev)
        {
            var k = Rnd() % 16;
            if (k < 4) return Specials[Rnd() % (uint)Specials.Length];
            if (k < 6) return Rnd() & 0x807fffff; // subnormals and zeros
            if (k < 8) return (Rnd() & 0x80000000) | 0x7f800000 | (Rnd() & 0x7fffff); // infinities and NaNs
            if (k < 10 && prev is uint p) // near the other operand: rounding boundaries, cancellation
            {
                var d = (int)(Rnd() % 64) - 32;
                var e = (int)(Rnd() % 52);
                var b = p & 0x7fffffff;
                var exp = Math.Max(0, Math.Min(254, (int)(b >> 23) - e));
                var sign = (Rnd() & 1) != 0 ? 0x80000000u : 0;
                return sign | ((uint)exp << 23) | (uint)(((int)b + d) & 0x7fffff);
            }

            if (k < 12) return (Rnd() & 0x80000000) | (((Rnd() % 40) + 107) << 23) | (Rnd() & 0x7fffff); // near 1
            return Rnd();
        }

        uint FpscrOf()
        {
            var k = Rnd() % 4;
            if (k == 0) return 0;
            if (k == 1) return 0x100;
            if (k == 2) return Rnd();
            return Rnd() & 0xf000019f;
        }

        var res = new FpResult();
        var bad = 0;
        var perOp = new int[16];
        var badOp = new int[16];
        for (var i = 0; i < n; i++)
        {
            var op = (int)(Rnd() % 16);
            var fp = FpscrOf();
            var ab = Operand(null);
            var bb = Operand(ab);
            var cb = Operand(bb);
            double a = ExecuteFpu.BitsToFloat(ab), b = ExecuteFpu.BitsToFloat(bb), c = ExecuteFpu.BitsToFloat(cb);
            uint extra = 0;
            res.Value = 0;
            res.Fpscr = 0;
            switch (op)
            {
                case 0: FpuHelpers.F32add(fp, a, b, res); break;
                case 1: FpuHelpers.F32sub(fp, a, b, res); break;
                case 2: FpuHelpers.F32mul(fp, a, b, res); break;
                case 3: FpuHelpers.F32div(fp, a, b, res); break;
                case 4: case 5: case 6: case 7: FpuHelpers.F32fma(fp, c, a, b, (op & 1) != 0, (op & 2) != 0, res); break;
                case 8: FpuHelpers.F32sqrt(fp, a, res); break;
                case 9: res.Value = 0; res.Fpscr = FpuHelpers.F32cmp(fp, a, b); break;
                case 10: FpuHelpers.CheckInput(a, fp, res); break;
                case 11: res.Value = 0; res.Fpscr = FpuHelpers.SetFpscrNzcv(fp, (ab & 1) != 0, (ab & 2) != 0, (ab & 4) != 0, (ab & 8) != 0); break;
                case 12: // a raw double through floatToBits (a Float32Array store), and Math.fround
                {
                    var lo = Rnd();
                    var hi = Rnd() % 3 == 0 ? (Rnd() & 0x800fffff) | 0x7ff00000 : Rnd();
                    var d = BitConverter.UInt64BitsToDouble((ulong)hi << 32 | lo);
                    res.Value = JsFround(d);
                    res.Fpscr = ExecuteFpu.FloatToBits(d);
                    extra = lo ^ hi;
                    break;
                }

                case 13: res.Value = ExecuteFpu.BitsToFloat(ab); res.Fpscr = ExecuteFpu.FloatToBits(a); break;
                case 14: FpuHelpers.F32add(fp, a, -a, res); break;
                default: FpuHelpers.F32mul(fp, a, a, res); break;
            }

            perOp[op]++;
            var off = i * 16;
            var jsVal = BitConverter.ToUInt64(data, off);
            var jsFpscr = BitConverter.ToUInt32(data, off + 8);
            var jsExtra = BitConverter.ToUInt32(data, off + 12);
            var csVal = BitConverter.DoubleToUInt64Bits(res.Value);
            if (jsVal != csVal || jsFpscr != res.Fpscr || jsExtra != extra)
            {
                badOp[op]++;
                if (bad++ < 30)
                {
                    Console.WriteLine($"case {i} op {op} fpscr {fp:x8} a {ab:x8} b {bb:x8} c {cb:x8}: js {jsVal:x16} {jsFpscr:x8} {jsExtra:x8}, cs {csVal:x16} {res.Fpscr:x8} {extra:x8}");
                }
            }
        }

        Console.WriteLine($"fpu-helpers: {n} cases, {bad} differences; per op: {string.Join(' ', perOp)}; differences per op: {string.Join(' ', badOp)}");
        return bad == 0 ? 0 : 1;
    }
}
