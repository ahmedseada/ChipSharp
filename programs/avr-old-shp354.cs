using System;

struct S0
{
    public byte F0;
    public int F1;
    public int F2;
    public ulong F3;
    public int F4;
    public uint F5;
    public short F6;
    public ulong F7;
}

struct S1
{
    public uint F0;
    public ulong F1;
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
    static int F0(int p0, sbyte p1, S1 p2, S0 p3, int p4)
    {
        unchecked
        {
            S0 s0 = p3;
            S1 s1 = p2;
            byte v2 = (byte)(M[((int)p0 + 0) & 31] * 1);
            byte v3 = (byte)(M[((int)p1 + 1) & 31] * 7);
            uint v4 = (uint)(((short)(p0) * (short)(58)));
            byte v5 = (byte)((H[6] + M[(v3 & 31)]));
            int v6 = (int)(((int)((uint)(M[(v2 & 31)]) % ((uint)(p3.F2) | 1u))));
            short v7 = (short)(((byte)(263) * (byte)(p3.F6)));
            byte v8 = (byte)(M[((int)v3 + 6) & 31] * 7);
            uint v9 = (uint)(M[((int)v5 + 7) & 31] * 5);
            int v10 = (int)(v6);
            int v11 = (int)(M[((int)v4 + 9) & 31] * 3);
            ushort v12 = (ushort)(M[((int)v5 + 10) & 31] * 6);
            sbyte v13 = (sbyte)(((int)(v8) << 3));
            int v14 = (int)(((byte)(((sbyte)(v12) * 59)) == (byte)((~(int)(v9))) ? (int)(H[1]) : (int)(v4)));
            int v15 = (int)(14);
            for (int i16 = 0; i16 < 3; i16++)
            {
                v2 = (byte)(((byte)(((short)((i16 - v13)) >= (short)(((int)((uint)(155) / ((uint)(M[(v9 & 31)]) | 1u)))) ? (int)(v13) : (int)(p4))) * (byte)(((byte)(H[7]) % 14))));
                v5 = (byte)(((int)(((sbyte)(((int)(i16) >>> ((int)(v8) & 7))) > (sbyte)(((byte)(p4) * (byte)(i16))) ? (int)(v11) : (int)(72))) >> 5));
                p1 = (sbyte)((((int)((uint)(v15) % ((uint)(v3) | 1u))) - (i16 + v4)));
                s1 = p2;
                v8 = (byte)((-(int)(((byte)(232) * (byte)(232)))));
                v8 = (byte)(((sbyte)(((sbyte)(p3.F4) * 13)) * 17));
                v13 = (sbyte)(((int)(((int)(((uint)(((byte)(v10) * (byte)(v14))) >= (uint)((v3 + v5)) ? (int)(i16) : (int)(v5))) > (int)(v12) ? (int)(v10) : (int)(v7))) ^ (int)(((int)(v3) << 5))));
                for (byte w17 = (byte)((M[(v4 & 31)] + p4)); w17 > 0; w17 >>= 1)
                {
                    v3 += (byte)(w17 % 3);
                }
                for (int j18 = 0; j18 < 2; j18++)
                {
                    v15 -= (int)(((uint)(106) >= (uint)(((int)(v5) | (int)(v15))) ? (int)(((int)(v13) | (int)(v11))) : (int)(M[(v15 & 31)])));
                }
            }
            int h = 7;
            h = h * 31 + Of(v2);
            h = h * 31 + Of(v3);
            h = h * 31 + Of(v4);
            h = h * 31 + Of(v5);
            h = h * 31 + Of(v6);
            h = h * 31 + Of(v7);
            h = h * 31 + Of(v8);
            h = h * 31 + Of(v9);
            h = h * 31 + Of(v10);
            h = h * 31 + Of(v11);
            h = h * 31 + Of(v12);
            h = h * 31 + Of(v13);
            h = h * 31 + Of(v14);
            h = h * 31 + Of(v15);
            h ^= HashS1(p2);
            h ^= HashS0(p3);
            h ^= HashS0(s0);
            h ^= HashS1(s1);
            return (int)h;
        }
    }

    static sbyte F1(int p0, uint p1, byte p2, S1 p3, sbyte p4)
    {
        unchecked
        {
            S1 s19 = MakeS1((int)((p2 - p4)), 12);
            uint v20 = (uint)(M[((int)p0 + 0) & 31] * 5);
            int v21 = (int)(v20);
            int v22 = (int)(M[((int)v20 + 2) & 31] * 1);
            int v23 = (int)(M[((int)v22 + 3) & 31] * 5);
            uint v24 = (uint)(((int)(p0) << 9));
            byte v25 = (byte)((271 - 60));
            short v26 = (short)(((short)(p1) * (short)(46)));
            ushort v27 = (ushort)((p0 - 23));
            int v28 = (int)(M[((int)v24 + 8) & 31] * 9);
            int v29 = (int)(M[((int)v23 + 9) & 31] * 8);
            uint v30 = (uint)(M[((int)p0 + 10) & 31] * 9);
            byte v31 = (byte)(M[((int)v21 + 11) & 31] * 9);
            int v32 = (int)(v27);
            for (int i33 = 0; i33 < 4; i33++)
            {
                if ((int)(((short)(W[6]) * (short)(M[(v23 & 31)]))) >= (int)(p1))
                {
                    p4 = (sbyte)(v32);
                }
                else
                {
                    for (byte w34 = (byte)((-(int)(v21))); w34 > 0; w34 >>= 1)
                    {
                        v23 += (int)(w34 % 3);
                    }
                }
                v25 = (byte)(((byte)((-(int)(p0))) * (byte)(((sbyte)(v32) * 26))));
                for (int j35 = 0; j35 < 4; j35++)
                {
                    for (int j36 = 0; j36 < 3; j36++)
                    {
                        v28 = (int)(((sbyte)((((int)(v24) * (int)(v29)) - 190)) * 29));
                    }
                }
                v20 -= (uint)((((int)(p4) << ((int)(v30) & 7)) - ((int)(v24) << 4)));
                v22 = (int)(((byte)((-(int)(((int)(((byte)(W[5]) * (byte)(H[2]))) > (int)(((sbyte)(v21) * 21)) ? (int)(216) : (int)(v24))))) / 21));
                p0 = (int)(((int)(((byte)(116) * (byte)(i33))) != (int)((v24 + v22)) ? (int)((-(int)((-(int)(i33))))) : (int)(((uint)((v26 + v22)) != (uint)((v21 - W[7])) ? (int)(262) : (int)(v24)))));
                {
                    var m37 = (byte)((byte)(H[5]) * (byte)(((int)(v32) << ((int)(v20) & 15))));
                    M[(((int)(i33) << 7)) & 31] = m37;
                    W[4] = (int)(((sbyte)(p3.F0) * 22));
                    p4 = (sbyte)(m37 * 6 + ((int)(v28) << 1));
                }
                v31 = (byte)(((int)(v20) & (int)(((ushort)(((int)(v29) | (int)(W[1]))) <= (ushort)(((byte)(p4) / 6)) ? (int)(H[2]) : (int)(W[7])))));
                p0 = (int)(v26);
            }
            int h = 7;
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
            h ^= HashS1(p3);
            h ^= HashS1(s19);
            return (sbyte)h;
        }
    }

    static S1 F2(S1 p0, S1 p1)
    {
        unchecked
        {
            int z = input;
            S0 s38 = MakeS0((int)(((int)(z) * (int)(133))), 9);
            S1 s39 = p0;
            uint v40 = (uint)(z);
            sbyte v41 = (sbyte)(M[((int)z + 1) & 31] * 6);
            int v42 = (int)(((short)(v40) * (short)(v40)));
            short v43 = (short)(M[((int)v42 + 3) & 31] * 5);
            short v44 = (short)(M[((int)v43 + 4) & 31] * 6);
            int v45 = (int)(M[((int)v43 + 5) & 31] * 4);
            sbyte v46 = (sbyte)(M[((int)v43 + 6) & 31] * 8);
            byte v47 = (byte)(M[((int)v42 + 7) & 31] * 5);
            for (int i48 = 0; i48 < 2; i48++)
            {
                for (byte w49 = (byte)(((short)(v40) * (short)(i48))); w49 > 0; w49 >>= 1)
                {
                    v41 += (sbyte)(w49 % 3);
                }
                v46 = (sbyte)(((byte)(v42) * (byte)(v43)));
                s39.F1 = (ulong)(((int)(((long)(p0.F0) << ((int)(v40) & 63))) >>> ((int)((~(int)(v40))) & 15)));
                for (byte w50 = (byte)(((byte)(((int)(v42) << 11)) >= (byte)(((sbyte)(i48) * 20)) ? (int)(i48) : (int)(v43))); w50 > 0; w50 >>= 1)
                {
                    v46 += (sbyte)(w50 % 3);
                }
                z |= (int)(((205 + H[0]) - ((sbyte)(v47) * 23)));
                for (int j51 = 0; j51 < 5; j51++)
                {
                    v40 *= (uint)(((byte)(v42) / 24));
                    v42 = (int)(((byte)((((int)(H[0]) >>> ((int)(v47) & 7)) + ((byte)(v42) >= (byte)(((short)(v47) < (short)(((int)(W[3]) ^ (int)(v42))) ? (int)(v43) : (int)(v45))) ? (int)(v41) : (int)(W[3])))) * (byte)(v44)));
                }
                z = (int)(((byte)((~(int)(s39.F0))) * (byte)(((byte)(v40) * (byte)(v41)))));
                v41 = (sbyte)((v41 - ((int)(z) * (int)(v43))));
                v41 = (sbyte)(((byte)(v46) % 37));
                v41 *= (sbyte)(((~(int)(v46)) + ((int)(v42) * (int)(v47))));
            }
            int h = 7;
            h = h * 31 + Of(v40);
            h = h * 31 + Of(v41);
            h = h * 31 + Of(v42);
            h = h * 31 + Of(v43);
            h = h * 31 + Of(v44);
            h = h * 31 + Of(v45);
            h = h * 31 + Of(v46);
            h = h * 31 + Of(v47);
            h ^= HashS1(p0);
            h ^= HashS1(p1);
            h ^= HashS0(s38);
            h ^= HashS1(s39);
            S1 made = s39;
            made.F0 = (uint)h;
            return made;
        }
    }

    static uint F3(byte p0, sbyte p1, sbyte p2)
    {
        unchecked
        {
            S0 s52 = MakeS0((int)(p1), 10);
            S1 s53 = MakeS1((int)(((byte)(s52.F5) * (byte)(p0))), 49);
            ushort v54 = (ushort)(((byte)(p0) * (byte)(p2)));
            sbyte v55 = (sbyte)(((int)((uint)(129) / ((uint)(p1) | 1u))));
            byte v56 = (byte)(((short)(40) * (short)(v55)));
            short v57 = (short)(M[((int)v56 + 3) & 31] * 2);
            sbyte v58 = (sbyte)((~(int)(150)));
            sbyte v59 = (sbyte)(M[((int)p0 + 5) & 31] * 6);
            sbyte v60 = (sbyte)((v59 + 53));
            short v61 = (short)(((int)(p0) << 11));
            int v62 = (int)(223);
            short v63 = (short)(M[((int)v62 + 9) & 31] * 4);
            int v64 = (int)((~(int)(128)));
            int v65 = (int)(((int)(v61) | (int)(v63)));
            ushort v66 = (ushort)(((short)(v55) * (short)(96)));
            for (int i67 = 0; i67 < 2; i67++)
            {
                p0 += (byte)Of(F0((int)(((int)(v56) << ((int)(v63) & 31))), (sbyte)(((int)(v61) * (int)(W[0]))), s53, s52, (int)(v55)));
                s53.F1 = (ulong)(((ushort)(((int)((uint)(H[0]) % ((uint)(v59) | 1u)))) == (ushort)(((byte)(i67) * (byte)(i67))) ? (int)(((long)(p0) >>> ((int)(v62) & 63))) : (int)(((long)(130) << ((int)(130) & 63)))));
                v59 = (sbyte)(((byte)((~(int)(v61))) >= (byte)(((int)(((int)((uint)(v65) / ((uint)(9) | 1u)))) != (int)(((byte)(v55) <= (byte)(((ushort)(((int)((uint)(H[2]) / ((uint)(58) | 1u)))) > (ushort)(i67) ? (int)(v65) : (int)(31))) ? (int)(v58) : (int)(v61))) ? (int)(p2) : (int)(p2))) ? (int)((~(int)(p1))) : (int)(((int)((uint)(p2) / ((uint)(229) | 1u))))));
                for (int j68 = 0; j68 < 4; j68++)
                {
                    v60 = (sbyte)(((int)(((int)((uint)(((byte)(M[(v54 & 31)]) * (byte)(W[2]))) % ((uint)((-(int)(v64))) | 1u)))) << 3));
                }
                p0 += (byte)Of(F0((int)((277 + v64)), (sbyte)(((byte)(v60) * (byte)(v55))), s53, s52, (int)(v64)));
            }
            int h = 7;
            h = h * 31 + Of(v54);
            h = h * 31 + Of(v55);
            h = h * 31 + Of(v56);
            h = h * 31 + Of(v57);
            h = h * 31 + Of(v58);
            h = h * 31 + Of(v59);
            h = h * 31 + Of(v60);
            h = h * 31 + Of(v61);
            h = h * 31 + Of(v62);
            h = h * 31 + Of(v63);
            h = h * 31 + Of(v64);
            h = h * 31 + Of(v65);
            h = h * 31 + Of(v66);
            h ^= HashS0(s52);
            h ^= HashS1(s53);
            return (uint)h;
        }
    }

    static void Main()
    {
        int hash = 0;
        for (int k = input; k < input + 4; k++)
        {
            hash = hash * 31 + Of(F0((int)Seeds[(k * 7 + 13) & 15], (sbyte)Seeds[(k * 1 + 5) & 15], MakeS1(Seeds[(k + 12) & 15], k), MakeS0(Seeds[(k + 3) & 15], k), (int)Seeds[(k * 7 + 11) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F1((int)Seeds[(k * 7 + 8) & 15], (uint)Seeds[(k * 5 + 11) & 15], (byte)Seeds[(k * 6 + 8) & 15], MakeS1(Seeds[(k + 14) & 15], k), (sbyte)Seeds[(k * 4 + 3) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + HashS1(F2(MakeS1(Seeds[(k + 3) & 15], k), MakeS1(Seeds[(k + 12) & 15], k)));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F3((byte)Seeds[(k * 5 + 6) & 15], (sbyte)Seeds[(k * 5 + 0) & 15], (sbyte)Seeds[(k * 1 + 0) & 15]));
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
        s.F0 = (byte)(a * 1 + b * 1);
        s.F1 = (int)(a * 4 + b * 2);
        s.F2 = (int)(a * 7 + b * 3);
        s.F3 = (ulong)(a * 10 + b * 4);
        s.F4 = (int)(a * 13 + b * 5);
        s.F5 = (uint)(a * 16 + b * 6);
        s.F6 = (short)(a * 19 + b * 7);
        s.F7 = (ulong)(a * 22 + b * 8);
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
        return h;
    }

    static S1 MakeS1(int a, int b)
    {
        S1 s = default;
        s.F0 = (uint)(a * 1 + b * 1);
        s.F1 = (ulong)(a * 4 + b * 2);
        return s;
    }

    static int HashS1(in S1 s)
    {
        int h = 17;
        h = h * 31 + Of(s.F0);
        h = h * 31 + Of(s.F1);
        return h;
    }

}
