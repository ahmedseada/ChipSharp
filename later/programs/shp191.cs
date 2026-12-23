using System;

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
    static ulong F0(byte p0, long p1, int p2)
    {
        unchecked
        {
            long v0 = (long)(((byte)(p2) / 25));
            long v1 = (long)(((long)(v0) * (int)(p1)));
            byte v2 = (byte)(((int)(p1) << 12));
            long v3 = (long)(M[((int)v2 + 3) & 31] * 1);
            byte v4 = (byte)(((short)(v1) * (short)(v1)));
            int v5 = (int)((-(int)(22)));
            int v6 = (int)(M[((int)v1 + 6) & 31] * 5);
            long v7 = (long)(((long)((193 + 243)) < (long)(((int)((uint)(264) % ((uint)(H[3]) | 1u)))) ? (int)(v4) : (int)(48)));
            long v8 = (long)(((long)(v4) << ((int)(v7) & 63)));
            ulong v9 = (ulong)(((int)(p0) >> ((int)(242) & 15)));
            long v10 = (long)(((byte)(32) / 3));
            long v11 = (long)(v10);
            ulong v12 = (ulong)(((int)((uint)(v4) % ((uint)(v4) | 1u))));
            for (int i13 = 0; i13 < 2; i13++)
            {
                v12 = (ulong)((((byte)(((short)(v11) * (short)(v1))) % 20) + ((int)((uint)(i13) % ((uint)(((long)(p0) << ((int)(v10) & 63))) | 1u)))));
                if ((long)(((long)(139) << ((int)((long)v12) & 63))) != (long)(v8))
                {
                    if ((int)((long)v12) >= (int)(((byte)(v1) * (byte)(296))))
                    {
                        v11 = (long)((((byte)(p2) % 17) + ((long)(v2) * (int)(v4))));
                    }
                    else
                    {
                        v12 = (ulong)((v6 + ((int)((uint)(((int)(W[4]) >> ((int)(v0) & 7))) % ((uint)(((long)(((byte)(25) * (byte)(218))) < (long)(((byte)(v1) % 36)) ? (int)(v2) : (int)((long)v9))) | 1u)))));
                    }
                }
                else
                {
                    v3 = (long)(((int)(((int)((uint)(M[(v6 & 31)]) / ((uint)((long)v12) | 1u)))) << ((int)(v2) & 7)));
                }
                v2 = (byte)(v10);
                v6 = (int)(v10);
                W[(p0) & 7] = (int)(((sbyte)((long)v12) * 35));
                for (int j14 = 0; j14 < 4; j14++)
                {
                    v9 = (ulong)(((byte)(((long)(M[(v1 & 31)]) * (int)(i13))) * (byte)((~(int)(p1)))));
                    p2 = (int)(((short)(((byte)(W[3]) % 22)) * (short)((-(int)(v8)))));
                }
                v5 = (int)(((int)(((int)(((long)(((byte)(v11) * (byte)((long)v9))) >= (long)(((long)(2) * (int)(v11))) ? (int)(p2) : (int)(v5))) >> 4)) >> 12));
                v2 = (byte)((((ulong)(((byte)(v7) * (byte)(286))) <= (ulong)((long)v12) ? (int)(v1) : (int)(v4)) + ((int)((uint)(v6) / ((uint)(63) | 1u)))));
                for (int j15 = 0; j15 < 4; j15++)
                {
                    p0 = (byte)(((sbyte)(((long)((~(int)(v6))) > (long)((-(int)(i13))) ? (int)((~(int)(p1))) : (int)(((long)v12 + j15)))) * 59));
                }
                v0 += (long)(((byte)(i13) % 39));
            }
            int h = 7;
            h = h * 31 + Of(v0);
            h = h * 31 + Of(v1);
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
            return (ulong)h;
        }
    }

    static long F1(int p0, ulong p1)
    {
        unchecked
        {
            long v16 = (long)(((long)((long)p1) | (long)(204)));
            ulong v17 = (ulong)(((long)(W[7]) << ((int)(v16) & 63)));
            int v18 = (int)(((long)v17 + v16));
            long v19 = (long)((H[5] + 233));
            byte v20 = (byte)(((int)(144) << 7));
            long v21 = (long)(M[((int)v19 + 5) & 31] * 8);
            int v22 = (int)(M[((int)p0 + 6) & 31] * 1);
            long v23 = (long)(((long)(((long)(v19) ^ (long)(W[6]))) < (long)((long)p1) ? (int)(v22) : (int)(v16)));
            int v24 = (int)(M[((int)v18 + 8) & 31] * 8);
            long v25 = (long)(M[((int)p1 + 9) & 31] * 7);
            long v26 = (long)(M[((int)v16 + 10) & 31] * 4);
            int v27 = (int)((-(int)(v18)));
            for (int i28 = 0; i28 < 5; i28++)
            {
                M[(((int)(v19) ^ (int)(v24))) & 31] = (byte)((-(int)(((int)(M[(p0 & 31)]) << ((int)(65) & 15)))));
                v21 -= (long)((((byte)(v22) * (byte)(v18)) + ((int)((uint)(v19) / ((uint)(225) | 1u)))));
                if ((long)((80 + 150)) == (long)(M[(v22 & 31)]))
                {
                    v26 = (long)(((int)(((sbyte)(v20) * 4)) < (int)(((byte)(v26) % 30)) ? (int)((((long)(v16) >>> ((int)(v27) & 63)) - (W[3] - H[4]))) : (int)(((int)(((byte)(i28) * (byte)(v16))) >>> ((int)(((int)((uint)(6) / ((uint)(57) | 1u)))) & 31)))));
                }
                else
                {
                    for (int j29 = 0; j29 < 3; j29++)
                    {
                        {
                            var m30 = (byte)((byte)(((int)((uint)(v19) % ((uint)(v18) | 1u)))) * (byte)(((int)((uint)(294) % ((uint)(v26) | 1u)))));
                            M[(((byte)(45) * (byte)(W[0]))) & 31] = m30;
                            W[0] = (int)(((byte)(v27) * (byte)(((byte)(v16) % 4))));
                            v25 = (long)(m30 * 7 + p0);
                        }
                    }
                }
                v24 = (int)(((byte)((v16 - (213 - H[1]))) % 5));
                {
                    var m31 = (byte)((byte)(((int)((uint)(M[(v19 & 31)]) % ((uint)(v22) | 1u)))) * (byte)(((int)(v22) * (int)(v22))));
                    M[(((int)(((sbyte)(v16) * 26)) == (int)(((byte)(265) / 27)) ? (int)(169) : (int)(v23))) & 31] = m31;
                    W[6] = (int)(W[3]);
                    v16 = (long)(m31 * 8 + v23);
                }
                v22 += (int)Of(F0((byte)(((byte)(i28) * (byte)(H[1]))), (long)(v26), (int)((~(int)(297)))));
                v24 = (int)(((int)((((int)(v25) * (int)(v27)) - ((int)(p0) & (int)(p0)))) >>> ((int)((long)p1) & 31)));
                v24 = (int)(H[0]);
            }
            int h = 7;
            h = h * 31 + Of(v16);
            h = h * 31 + Of(v17);
            h = h * 31 + Of(v18);
            h = h * 31 + Of(v19);
            h = h * 31 + Of(v20);
            h = h * 31 + Of(v21);
            h = h * 31 + Of(v22);
            h = h * 31 + Of(v23);
            h = h * 31 + Of(v24);
            h = h * 31 + Of(v25);
            h = h * 31 + Of(v26);
            h = h * 31 + Of(v27);
            return (long)h;
        }
    }

    static long F2(byte p0)
    {
        unchecked
        {
            int v32 = (int)(((byte)(237) % 13));
            int v33 = (int)(((byte)(((int)((uint)(148) % ((uint)(p0) | 1u)))) == (byte)(p0) ? (int)(300) : (int)(152)));
            long v34 = (long)(M[((int)v32 + 2) & 31] * 8);
            long v35 = (long)(((byte)(115) * (byte)(v34)));
            long v36 = (long)(M[((int)p0 + 4) & 31] * 9);
            byte v37 = (byte)(H[4]);
            int v38 = (int)((W[1] + 11));
            byte v39 = (byte)(M[((int)v32 + 7) & 31] * 8);
            int v40 = (int)(M[((int)v34 + 8) & 31] * 5);
            byte v41 = (byte)((v40 + p0));
            ulong v42 = (ulong)(M[((int)v39 + 10) & 31] * 2);
                p0 ^= (byte)((((int)(v32) >> ((int)(v40) & 15)) + ((int)(127) << 12)));
                v36 += (long)Of(F1((int)((H[7] + v32)), (ulong)(((long)(v32) & (long)(v33)))));
                v41 = (byte)(((byte)(((byte)(((int)(140) ^ (int)(v34))) * (byte)((v36 + v41)))) * (byte)(((short)((~(int)(v39))) * (short)(((byte)((94 + v36)) != (byte)(v36) ? (int)(v34) : (int)(127)))))));
                if ((long)((p0 + 240)) <= (long)(((byte)(283) / 31)))
                {
                    v40 = (int)(154);
                }
                else
                {
                    v38 = (int)((((byte)(269) * (byte)((-(int)(v32)))) + v37));
                }
            int h = 7;
            h = h * 31 + Of(v32);
            h = h * 31 + Of(v33);
            h = h * 31 + Of(v34);
            h = h * 31 + Of(v35);
            h = h * 31 + Of(v36);
            h = h * 31 + Of(v37);
            h = h * 31 + Of(v38);
            h = h * 31 + Of(v39);
            h = h * 31 + Of(v40);
            h = h * 31 + Of(v41);
            h = h * 31 + Of(v42);
            return (long)h;
        }
    }

    static byte F3(int p0, int p1, long p2)
    {
        unchecked
        {
            long v44 = (long)(M[((int)p2 + 0) & 31] * 5);
            int v45 = (int)(M[((int)p0 + 1) & 31] * 8);
            long v46 = (long)(((byte)(p1) * (byte)(H[7])));
            long v47 = (long)((~(int)(p2)));
            long v48 = (long)(v47);
            long v49 = (long)(M[((int)v44 + 5) & 31] * 8);
            byte v50 = (byte)(v45);
            byte v51 = (byte)(M[((int)v45 + 7) & 31] * 7);
            int v52 = (int)(((byte)(v49) * (byte)(p2)));
            for (int i53 = 0; i53 < 5; i53++)
            {
                v46 = (long)(((long)((((byte)(v50) * (byte)(v46)) - (p0 - i53))) >> ((int)((((byte)(M[(p0 & 31)]) / 4) - H[7])) & 63)));
                p1 = (int)((-(int)((p2 + M[(p1 & 31)]))));
                p0 += (int)Of(F0((byte)(((int)((uint)(v46) % ((uint)(v47) | 1u)))), (long)((-(int)(H[3]))), (int)(((byte)(i53) * (byte)(v46)))));
                for (int j54 = 0; j54 < 2; j54++)
                {
                    v44 = (long)(((long)(((int)(H[7]) >>> ((int)(v47) & 31))) ^ (long)(p1)));
                }
                W[(((sbyte)(H[3]) * 44)) & 7] = (int)(((int)((p1 + v51)) >> ((int)(((int)(v44) & (int)(v45))) & 15)));
                if ((long)(((int)(v49) << ((int)(i53) & 31))) != (long)(((byte)(v48) / 24)))
                {
                    p0 = (int)(((short)(((byte)(M[(v44 & 31)]) * (byte)(v47))) * (short)(((short)(i53) * (short)(p2)))));
                }
                else
                {
                    v50 = (byte)(((short)(v48) * (short)((230 + W[7]))));
                }
                p1 = (int)(((int)((uint)((i53 + p1)) % ((uint)(((int)(168) >> 12)) | 1u))));
                v49 |= (long)(((int)((uint)(((long)(v44) ^ (long)(v52))) % ((uint)(((int)(p1) | (int)(p1))) | 1u))));
                for (byte w55 = (byte)(((byte)(W[5]) * (byte)(v48))); w55 > 0; w55 >>= 1)
                {
                    v49 += (long)(w55 % 3);
                }
            }
            int h = 7;
            h = h * 31 + Of(v44);
            h = h * 31 + Of(v45);
            h = h * 31 + Of(v46);
            h = h * 31 + Of(v47);
            h = h * 31 + Of(v48);
            h = h * 31 + Of(v49);
            h = h * 31 + Of(v50);
            h = h * 31 + Of(v51);
            h = h * 31 + Of(v52);
            return (byte)h;
        }
    }

    static byte F4(ulong p0)
    {
        unchecked
        {
            byte v56 = (byte)(M[((int)p0 + 0) & 31] * 1);
            long v57 = (long)(((long)((long)p0) & (long)((long)p0)));
            byte v58 = (byte)((246 - (long)p0));
            long v59 = (long)(((int)(v56) & (int)((long)p0)));
            int v60 = (int)(9);
            long v61 = (long)(214);
            int v62 = (int)(((int)((uint)(163) % ((uint)(M[(v58 & 31)]) | 1u))));
            long v63 = (long)(M[((int)v62 + 7) & 31] * 8);
            long v64 = (long)(((long)(v59) >> ((int)(v63) & 63)));
            ulong v65 = (ulong)(M[((int)v59 + 9) & 31] * 5);
            ulong v66 = (ulong)(M[((int)v63 + 10) & 31] * 6);
            int v67 = (int)(((byte)(v60) * (byte)((long)v65)));
            for (int i68 = 0; i68 < 3; i68++)
            {
                H[(((int)(v67) & (int)(v61))) & 7] = (short)((((int)((long)v66) << ((int)(v59) & 15)) + ((int)(v60) << ((int)(i68) & 15))));
                p0 = (ulong)(((byte)(((int)(((long)(204) | (long)(v56))) ^ (int)((H[6] - v62)))) % 18));
                v64 = (long)(((byte)(((long)(v61) * (int)(141))) % 19));
                v66 += (ulong)Of(F0((byte)(((byte)(M[(v64 & 31)]) * (byte)(v56))), (long)((H[1] + v58)), (int)((~(int)(M[(v56 & 31)])))));
                v63 = (long)(((long)(((int)(v62) ^ (int)(v56))) | (long)(((byte)(v56) % 15))));
                v56 = (byte)(((v59 + 111) - W[3]));
                v63 = (long)((((long)(H[2]) << ((int)(v67) & 63)) + ((long)((long)p0) << ((int)(246) & 63))));
                v60 = (int)(H[1]);
                v58 = (byte)(((ulong)(M[(v60 & 31)]) <= (ulong)(v57) ? (int)(((byte)(H[7]) * (byte)(v60))) : (int)((v61 + 200))));
            }
            int h = 7;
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
            h = h * 31 + Of(v67);
            return (byte)h;
        }
    }

    static void Main()
    {
        int hash = 0;
        for (int k = input; k < input + 4; k++)
        {
            hash = hash * 31 + Of(F0((byte)Seeds[(k * 3 + 0) & 15], (long)Seeds[(k * 5 + 13) & 15], (int)Seeds[(k * 1 + 3) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F1((int)Seeds[(k * 1 + 2) & 15], (ulong)Seeds[(k * 7 + 4) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F2((byte)Seeds[(k * 1 + 2) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F3((int)Seeds[(k * 1 + 10) & 15], (int)Seeds[(k * 6 + 15) & 15], (long)Seeds[(k * 5 + 14) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F4((ulong)Seeds[(k * 1 + 3) & 15]));
            Console.WriteLine(hash);
        }

        foreach (var b in M) hash = hash * 31 + b;
        foreach (var h in H) hash = hash * 31 + h;
        foreach (var w in W) hash = hash * 31 + w;
        foreach (var l in L) hash = hash * 31 + Of(l);
        Console.WriteLine(hash);
    }

}
