using System;

struct S0
{
    public int F0;
    public byte F1;
    public ulong F2;
    public byte F3;
    public sbyte F4;
    public byte F5;
    public byte F6;
    public ushort F7;
    public byte F8;
    public long F9;
}

struct S1
{
    public short F0;
    public int F1;
    public short F2;
    public uint F3;
    public int F4;
    public ushort F5;
    public int F6;
    public sbyte F7;
    public int F8;
    public ushort F9;
    public sbyte F10;
    public sbyte F11;
    public ulong F12;
    public ushort F13;
    public float F14;
}

class Program
{
    static volatile int input = 1;
    static readonly int[] Seeds = { 0, 1, 7, 100, 127, 128, 200, 255, -1, 2147483647, -2147483648, 65535, -32768, 40000, -129, 300 };
    static readonly byte[] M = new byte[32];
    static readonly short[] H = new short[8];
    static readonly int[] W = new int[8];
    static readonly long[] L = new long[4];

    static int Of(int v) => v;
    static int Of(uint v) => (int)v;
    static int Of(long v) => (int)(v ^ (v >> 32));
    static int Of(ulong v) => (int)(v ^ (v >> 32));
    static int Of(float v) => v != v ? 1 : BitConverter.SingleToInt32Bits(v);
    static int Of(double v) => v != v ? 1 : Of(BitConverter.DoubleToInt64Bits(v));
    static S1 F0(short p0, S1 p1)
    {
        unchecked
        {
            S0 s0 = MakeS0((int)(((int)((uint)(M[(p0 & 31)]) / ((uint)(p0) | 1u)))), 45);
            S1 s1 = p1;
            int v2 = (int)((-(int)(p0)));
            uint v3 = (uint)(M[((int)p0 + 1) & 31] * 4);
            int v4 = (int)(M[((int)p0 + 2) & 31] * 2);
            long v5 = (long)(M[((int)v2 + 3) & 31] * 7);
            byte v6 = (byte)(((int)((uint)(v3) / ((uint)(v5) | 1u))));
            short v7 = (short)(((short)(18) * (short)(v5)));
            byte v8 = (byte)(v2);
            float v9 = (float)(M[((int)v5 + 7) & 31] * 3);
                for (int j11 = 0; j11 < 5; j11++)
                {
                    v2 = (int)(((int)(v7) >> ((int)(((int)(j11) | (int)(v3))) & 7)));
                    if ((long)(((long)(v4) * (int)(0))) == (long)(((long)(p0) * (int)(145))))
                    {
                        v8 += (byte)(((int)((j11 + v8)) >>> ((int)(28) & 15)));
                    }
                    else
                    {
                        v8 = (byte)(((byte)(((int)(v3) * (int)(60))) * (byte)(j11)));
                    }
                }
                for (byte w12 = (byte)(((int)(34) | (int)(v3))); w12 > 0; w12 >>= 1)
                {
                    v6 += (byte)(w12 % 3);
                }
                for (int j13 = 0; j13 < 2; j13++)
                {
                    p0 = (short)(v8);
                }
                for (int j14 = 0; j14 < 4; j14++)
                {
                    v3 *= (uint)(((byte)((v4 - 121)) * (byte)(M[(p0 & 31)])));
                    v8 = (byte)(((int)(j14) & (int)(((int)(((byte)(v6) % 22)) >> ((int)(7) & 31)))));
                }
                for (byte w15 = (byte)(((int)(22) & (int)(W[7]))); w15 > 0; w15 >>= 1)
                {
                    v2 += (int)(w15 % 3);
                }
                v3 = (uint)(((int)((uint)(((float)((v9 / ((float)3 + Math.Abs((float)(v8))))) >= (float)((v9 + v9)) ? (int)(((short)(M[(v3 & 31)]) * (short)(279))) : (int)((v6 + 172)))) % ((uint)(((int)(((int)(v6) << 5)) & (int)(((short)(v2) * (short)(v2))))) | 1u))));
                v8 = (byte)((((int)(v8) << 9) - ((int)((uint)(v8) % ((uint)(v4) | 1u)))));
                v7 = (short)((-(int)(((int)((v2 + H[2])) << ((int)(((byte)(p0) * (byte)(v6))) & 7)))));
                v7 = (short)(v6);
            int h = 7;
            h = h * 31 + Of(v2);
            h = h * 31 + Of(v3);
            h = h * 31 + Of(v4);
            h = h * 31 + Of(v5);
            h = h * 31 + Of(v6);
            h = h * 31 + Of(v7);
            h = h * 31 + Of(v8);
            h = h * 31 + Of(v9);
            h ^= HashS1(p1);
            h ^= HashS0(s0);
            h ^= HashS1(s1);
            S1 made = s1;
            made.F0 = (short)h;
            return made;
        }
    }

    static uint F1(float p0, int p1)
    {
        unchecked
        {
            S0 s16 = MakeS0((int)(((byte)(p1) * (byte)(p1))), 45);
            S1 s17 = MakeS1((int)(((int)(p1) << 1)), 21);
            Span<byte> q18 = stackalloc byte[16];
            for (int i = 0; i < 16; i++) q18[i] = (byte)(p0 * i + 106);
            sbyte v19 = (sbyte)(((byte)(p1) * (byte)(p1)));
            float v20 = (float)((p0 * (float)68.25f));
            byte v21 = (byte)(((sbyte)(q18[6]) * 41));
            int v22 = (int)(M[((int)v19 + 3) & 31] * 5);
            sbyte v23 = (sbyte)(M[((int)v22 + 4) & 31] * 6);
            short v24 = (short)(M[((int)v19 + 5) & 31] * 2);
            sbyte v25 = (sbyte)(((int)(p1) >> ((int)(209) & 31)));
            uint v26 = (uint)(M[((int)v19 + 7) & 31] * 6);
            uint v27 = (uint)(M[((int)v19 + 8) & 31] * 1);
            sbyte v28 = (sbyte)(((int)((uint)(v26) / ((uint)(p1) | 1u))));
            sbyte v29 = (sbyte)((-(int)(p1)));
            short v30 = (short)(((int)(v29) * (int)(94)));
            long v31 = (long)(M[((int)v22 + 12) & 31] * 3);
            int v32 = (int)(((int)(v22) ^ (int)(v27)));
            int v33 = (int)(((int)((uint)(v29) % ((uint)(101) | 1u))));
            for (int i34 = 0; i34 < 4; i34++)
            {
                for (int j35 = 0; j35 < 4; j35++)
                {
                    if ((int)(((int)(v25) * (int)(M[(v32 & 31)]))) <= (int)(((byte)(q18[1]) * (byte)(H[2]))))
                    {
                        {
                            var m36 = (byte)((byte)((~(int)(v19))) * (byte)((j35 + M[(v29 & 31)])));
                            M[(((int)(v26) * (int)(p1))) & 31] = m36;
                            W[2] = (int)(((int)(s16.F6) >>> ((int)(v31) & 7)));
                            v24 = (short)(m36 * 2 + ((sbyte)(((int)(v30) * (int)(s16.F7))) >= (sbyte)((-(int)(H[5]))) ? (int)(p1) : (int)(v26)));
                        }
                    }
                    else
                    {
                        v33 = (int)(v22);
                    }
                }
                for (int j37 = 0; j37 < 2; j37++)
                {
                    if ((short)((v28 + v29)) >= (short)(((int)((uint)(v24) / ((uint)(v31) | 1u)))))
                    {
                        v29 = (sbyte)(((byte)(((byte)(W[1]) * (byte)(((byte)(v32) * (byte)(201))))) * (byte)(((int)(((sbyte)(216) * 7)) >> 9))));
                        s17 = F0((short)(((byte)(j37) * (byte)(30))), s17);
                    }
                }
                p1 = (int)(((int)(((int)(H[3]) >>> ((int)(((uint)(((int)(v19) << ((int)(80) & 15))) != (uint)(((int)(v28) >> 8)) ? (int)(H[7]) : (int)(199))) & 15))) << 1));
                v21 = (byte)(((byte)(((int)(v19) * (int)(v30))) * (byte)(((byte)(p1) / 38))));
                if ((short)(((sbyte)(v23) * 23)) >= (short)(v22))
                {
                    {
                        var m38 = (byte)((byte)(((int)(v33) * (int)(v32))) * (byte)(((int)(W[1]) >> 7)));
                        M[(((byte)(M[(v19 & 31)]) * (byte)(v30))) & 31] = m38;
                        W[3] = (int)(((int)(((int)(v24) * (int)(223))) >> ((int)(((byte)(M[(v19 & 31)]) * (byte)(q18[15]))) & 31)));
                        v32 = (int)(m38 * 4 + ((int)(p1) * (int)(v29)));
                    }
                }
                else
                {
                    s17 = F0((short)(279), s17);
                }
                for (int j39 = 0; j39 < 4; j39++)
                {
                    if ((sbyte)(((int)(M[(v19 & 31)]) << ((int)(156) & 31))) >= (sbyte)(((int)(W[2]) & (int)(v19))))
                    {
                        v24 = (short)(((int)(((sbyte)(((int)((uint)(v30) / ((uint)(v32) | 1u)))) * 7)) * (int)(i34)));
                    }
                    else
                    {
                        v28 = (sbyte)(((byte)(((short)(((int)(j39) * (int)(153))) * (short)(((int)(v32) << 10)))) * (byte)(((short)(((byte)(v29) * (byte)(v28))) * (short)(((short)(s16.F0) * (short)(v26)))))));
                    }
                    p0 = (float)((p0 * ((p0 * (float)(q18[5])) + ((float)-1.54f * p0))));
                }
                s16.F0 = (int)(v26);
                for (int j40 = 0; j40 < 4; j40++)
                {
                    v30 = (short)((((float)((v20 - v20)) >= (float)((float)243.20f) ? (int)(j40) : (int)(M[(p1 & 31)])) - ((int)(((short)(M[(v28 & 31)]) * (short)(M[(v30 & 31)]))) <= (int)(((byte)(v27) * (byte)(W[3]))) ? (int)(v23) : (int)(v26))));
                    if ((long)(((long)(v26) * (int)(s17.F1))) != (long)(((short)(j40) * (short)(v33))))
                    {
                        v22 = (int)(M[(v23 & 31)]);
                        W[(((int)(v26) ^ (int)(v33))) & 7] = (int)(((byte)(((byte)(i34) % 3)) * (byte)(v29)));
                    }
                }
            }
            int h = 7;
            h = h * 31 + Of(v19);
            h = h * 31 + Of(v20);
            h = h * 31 + Of(v21);
            h = h * 31 + Of(v22);
            h = h * 31 + Of(v23);
            h = h * 31 + Of(v24);
            h = h * 31 + Of(v25);
            h = h * 31 + Of(v26);
            h = h * 31 + Of(v27);
            h = h * 31 + Of(v28);
            h = h * 31 + Of(v29);
            h = h * 31 + Of(v30);
            h = h * 31 + Of(v31);
            h = h * 31 + Of(v32);
            h = h * 31 + Of(v33);
            foreach (var x in q18) h = h * 31 + x;
            h ^= HashS0(s16);
            h ^= HashS1(s17);
            return (uint)h;
        }
    }

    static int F2(int p0)
    {
        unchecked
        {
            sbyte v41 = (sbyte)(M[((int)p0 + 0) & 31] * 1);
            uint v42 = (uint)(M[((int)v41 + 1) & 31] * 7);
            sbyte v43 = (sbyte)(M[((int)v41 + 2) & 31] * 9);
            int v44 = (int)(((short)(H[4]) * (short)(v42)));
            long v45 = (long)((50 + v43));
            float v46 = (float)(M[((int)v41 + 5) & 31] * 7);
            uint v47 = (uint)(M[((int)p0 + 6) & 31] * 7);
            sbyte v48 = (sbyte)(((int)(v45) ^ (int)(v47)));
            uint v49 = (uint)((169 + H[7]));
            long v50 = (long)(M[((int)v43 + 9) & 31] * 7);
            float v51 = (float)(((float)-47.82f + (float)-20.3f));
            sbyte v52 = (sbyte)(((sbyte)(79) * 52));
            sbyte v53 = (sbyte)(M[((int)v49 + 12) & 31] * 9);
            short v54 = (short)(M[((int)v43 + 13) & 31] * 4);
            float v55 = (float)(M[((int)v41 + 14) & 31] * 6);
            sbyte v56 = (sbyte)(M[((int)v54 + 15) & 31] * 9);
            float v57 = (float)(M[((int)v43 + 16) & 31] * 1);
            uint v58 = (uint)(M[((int)v48 + 17) & 31] * 5);
            short v59 = (short)((v58 + W[6]));
            sbyte v60 = (sbyte)((v50 + 106));
            long v61 = (long)(M[((int)v42 + 20) & 31] * 9);
            sbyte v62 = (sbyte)(((int)(210) * (int)(v52)));
            for (int i63 = 0; i63 < 6; i63++)
            {
                for (int j64 = 0; j64 < 3; j64++)
                {
                    {
                        var m65 = (byte)((byte)((v48 + 125)) * (byte)(((byte)(v50) % 8)));
                        M[(((int)(v62) * (int)(M[(v53 & 31)]))) & 31] = m65;
                        W[7] = (int)(v61);
                        v54 = (short)(m65 * 2 + ((sbyte)(v48) * 22));
                    }
                    if ((uint)(v49) == (uint)(27))
                    {
                        v45 = (long)(((byte)(((byte)(H[7]) * (byte)(H[6]))) % 39));
                    }
                    else
                    {
                        v47 = (uint)(((int)((uint)((((byte)(j64) * (byte)(v41)) - (-(int)(v59)))) % ((uint)(((int)(((short)(v49) * (short)(p0))) ^ (int)(((sbyte)(v53) * 20)))) | 1u))));
                    }
                }
                {
                    var m66 = (byte)((byte)(((int)(v60) & (int)(v60))) * (byte)(241));
                    M[(((byte)(v52) * (byte)(v52))) & 31] = m66;
                    W[5] = (int)(((byte)((i63 - v53)) * (byte)((~(int)(v56)))));
                    v50 = (long)(m66 * 6 + ((long)(v42) | (long)(288)));
                }
                {
                    var m67 = (byte)((byte)(((short)(v42) * (short)(v42))) * (byte)(((short)(((int)((uint)(i63) % ((uint)(v49) | 1u)))) <= (short)(((int)((uint)(v44) / ((uint)(H[5]) | 1u)))) ? (int)(v43) : (int)(166))));
                    M[((M[(v47 & 31)] - i63)) & 31] = m67;
                    W[4] = (int)((85 + ((int)(H[3]) >> ((int)(246) & 7))));
                    p0 = (int)(m67 * 6 + (i63 + 152));
                }
                v60 = (sbyte)(((int)(((short)(((int)(v48) ^ (int)(141))) * (short)(((sbyte)(M[(v60 & 31)]) * 12)))) >> ((int)(((byte)(((int)(v47) >> 10)) / 7)) & 7)));
            }
            int h = 7;
            h = h * 31 + Of(v41);
            h = h * 31 + Of(v42);
            h = h * 31 + Of(v43);
            h = h * 31 + Of(v44);
            h = h * 31 + Of(v45);
            h = h * 31 + Of(v46);
            h = h * 31 + Of(v47);
            h = h * 31 + Of(v48);
            h = h * 31 + Of(v49);
            h = h * 31 + Of(v50);
            h = h * 31 + Of(v51);
            h = h * 31 + Of(v52);
            h = h * 31 + Of(v53);
            h = h * 31 + Of(v54);
            h = h * 31 + Of(v55);
            h = h * 31 + Of(v56);
            h = h * 31 + Of(v57);
            h = h * 31 + Of(v58);
            h = h * 31 + Of(v59);
            h = h * 31 + Of(v60);
            h = h * 31 + Of(v61);
            h = h * 31 + Of(v62);
            return (int)h;
        }
    }

    static byte F3(int p0, int p1, S1 p2, S0 p3, S0 p4)
    {
        unchecked
        {
            S1 s68 = MakeS1((int)(213), 15);
            Span<int> q69 = stackalloc int[8];
            for (int i = 0; i < 8; i++) q69[i] = (int)Of(p1) * i + 1761;
            Span<byte> q70 = stackalloc byte[16];
            for (int i = 0; i < 16; i++) q70[i] = (byte)(p0 * i + 28);
            short v71 = (short)(((int)(H[3]) | (int)(p0)));
            int v72 = (int)(s68.F5);
            int v73 = (int)(((byte)(p0) * (byte)(p1)));
            sbyte v74 = (sbyte)(((int)((uint)(56) % ((uint)(p0) | 1u))));
            sbyte v75 = (sbyte)(M[((int)v72 + 4) & 31] * 1);
            uint v76 = (uint)(((short)(v74) * (short)(M[(v75 & 31)])));
            uint v77 = (uint)(M[((int)v74 + 6) & 31] * 4);
            int v78 = (int)(M[((int)p1 + 7) & 31] * 3);
            long v79 = (long)(M[((int)p0 + 8) & 31] * 8);
            sbyte v80 = (sbyte)(((int)(v74) * (int)(46)));
            float v81 = (float)(((float)17.72f * (float)193.63f));
            short v82 = (short)(((int)(49) ^ (int)(W[7])));
            uint v83 = (uint)((v78 - v79));
            short v84 = (short)(M[((int)v77 + 13) & 31] * 7);
            for (int i85 = 0; i85 < 6; i85++)
            {
                v80 = (sbyte)(((M[(v82 & 31)] + ((short)(i85) * (short)(125))) + ((byte)(((sbyte)(p0) * 11)) * (byte)(((byte)(v83) * (byte)(v77))))));
                L[((-(int)(i85))) & 3] = (long)(((byte)(((byte)(v71) * (byte)(p0))) * (byte)(((sbyte)(v76) * 45))));
                v74 += (sbyte)Of(F2((int)((-(int)(v75)))));
                if ((int)((p0 + v83)) <= (int)(v84))
                {
                    p0 = (int)((H[7] + ((byte)(v73) % 12)));
                }
                else
                {
                    v82 ^= (short)(216);
                }
                for (int j86 = 0; j86 < 3; j86++)
                {
                    for (byte w87 = (byte)(((int)(v83) >> 9)); w87 > 0; w87 >>= 1)
                    {
                        v82 += (short)(w87 % 3);
                    }
                }
                v78 = (int)(((byte)(v83) * (byte)((((byte)(v79) * (byte)(q70[12])) + q70[0]))));
                if ((int)(((byte)(q70[1]) % 12)) <= (int)((v79 + v74)))
                {
                    if ((int)((i85 + 268)) != (int)(((int)(211) >> 2)))
                    {
                        v78 = (int)(((byte)(((sbyte)(((int)((uint)(p3.F0) / ((uint)(v77) | 1u)))) * 53)) * (byte)(((byte)(((int)(v83) >>> ((int)(v84) & 31))) * (byte)(((int)((uint)(q70[14]) / ((uint)(i85) | 1u))))))));
                    }
                    else
                    {
                        v71 = (short)(((int)((uint)(((short)((~(int)(v79))) * (short)(((short)(v83) * (short)(q70[11]))))) % ((uint)(((byte)(((int)(59) >> 3)) * (byte)(M[(v78 & 31)]))) | 1u))));
                    }
                }
                else
                {
                    v74 = (sbyte)(((int)((uint)((W[5] + i85)) % ((uint)((v71 + v84)) | 1u))));
                }
            }
            int h = 7;
            h = h * 31 + Of(v71);
            h = h * 31 + Of(v72);
            h = h * 31 + Of(v73);
            h = h * 31 + Of(v74);
            h = h * 31 + Of(v75);
            h = h * 31 + Of(v76);
            h = h * 31 + Of(v77);
            h = h * 31 + Of(v78);
            h = h * 31 + Of(v79);
            h = h * 31 + Of(v80);
            h = h * 31 + Of(v81);
            h = h * 31 + Of(v82);
            h = h * 31 + Of(v83);
            h = h * 31 + Of(v84);
            foreach (var x in q70) h = h * 31 + x;
            foreach (var x in q69) h = h * 31 + x;
            h ^= HashS1(p2);
            h ^= HashS0(p3);
            h ^= HashS0(p4);
            h ^= HashS1(s68);
            return (byte)h;
        }
    }

    static void Main()
    {
        int hash = 0;
        for (int k = input; k < input + 4; k++)
        {
            hash = hash * 31 + HashS1(F0((short)Seeds[(k * 3 + 11) & 15], MakeS1(Seeds[(k + 11) & 15], k)));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F1((float)Seeds[(k * 3 + 4) & 15], (int)Seeds[(k * 1 + 0) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F2((int)Seeds[(k * 4 + 12) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F3((int)Seeds[(k * 3 + 7) & 15], (int)Seeds[(k * 2 + 14) & 15], MakeS1(Seeds[(k + 5) & 15], k), MakeS0(Seeds[(k + 3) & 15], k), MakeS0(Seeds[(k + 15) & 15], k)));
            Console.WriteLine(hash);
        }

        foreach (var b in M) hash = hash * 31 + b;
        foreach (var h in H) hash = hash * 31 + h;
        foreach (var w in W) hash = hash * 31 + w;
        foreach (var l in L) hash = hash * 31 + Of(l);
        Console.WriteLine(hash);
    }

    static S0 MakeS0(int a, int b)
    {
        S0 s = default;
        s.F0 = (int)(a * 1 + b * 1);
        s.F1 = (byte)(a * 4 + b * 2);
        s.F2 = (ulong)(a * 7 + b * 3);
        s.F3 = (byte)(a * 10 + b * 4);
        s.F4 = (sbyte)(a * 13 + b * 5);
        s.F5 = (byte)(a * 16 + b * 6);
        s.F6 = (byte)(a * 19 + b * 7);
        s.F7 = (ushort)(a * 22 + b * 8);
        s.F8 = (byte)(a * 25 + b * 9);
        s.F9 = (long)(a * 28 + b * 10);
        return s;
    }

    static int HashS0(in S0 s)
    {
        int h = 17;
        h = h * 31 + Of(s.F0);
        h = h * 31 + Of(s.F1);
        h = h * 31 + Of(s.F2);
        h = h * 31 + Of(s.F3);
        h = h * 31 + Of(s.F4);
        h = h * 31 + Of(s.F5);
        h = h * 31 + Of(s.F6);
        h = h * 31 + Of(s.F7);
        h = h * 31 + Of(s.F8);
        h = h * 31 + Of(s.F9);
        return h;
    }

    static S1 MakeS1(int a, int b)
    {
        S1 s = default;
        s.F0 = (short)(a * 1 + b * 1);
        s.F1 = (int)(a * 4 + b * 2);
        s.F2 = (short)(a * 7 + b * 3);
        s.F3 = (uint)(a * 10 + b * 4);
        s.F4 = (int)(a * 13 + b * 5);
        s.F5 = (ushort)(a * 16 + b * 6);
        s.F6 = (int)(a * 19 + b * 7);
        s.F7 = (sbyte)(a * 22 + b * 8);
        s.F8 = (int)(a * 25 + b * 9);
        s.F9 = (ushort)(a * 28 + b * 10);
        s.F10 = (sbyte)(a * 31 + b * 11);
        s.F11 = (sbyte)(a * 34 + b * 12);
        s.F12 = (ulong)(a * 37 + b * 13);
        s.F13 = (ushort)(a * 40 + b * 14);
        s.F14 = (float)(a * 43 + b * 15);
        return s;
    }

    static int HashS1(in S1 s)
    {
        int h = 17;
        h = h * 31 + Of(s.F0);
        h = h * 31 + Of(s.F1);
        h = h * 31 + Of(s.F2);
        h = h * 31 + Of(s.F3);
        h = h * 31 + Of(s.F4);
        h = h * 31 + Of(s.F5);
        h = h * 31 + Of(s.F6);
        h = h * 31 + Of(s.F7);
        h = h * 31 + Of(s.F8);
        h = h * 31 + Of(s.F9);
        h = h * 31 + Of(s.F10);
        h = h * 31 + Of(s.F11);
        h = h * 31 + Of(s.F12);
        h = h * 31 + Of(s.F13);
        h = h * 31 + Of(s.F14);
        return h;
    }

}
