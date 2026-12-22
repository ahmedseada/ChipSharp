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
    static byte F0(int p0, uint p1, uint p2)
    {
        unchecked
        {
            int v0 = (int)(M[((int)p0 + 0) & 31] * 7);
            int v1 = (int)(p2);
            int v2 = (int)(((byte)(v0) * (byte)(82)));
            int v3 = (int)(M[(v1 & 31)]);
            short v4 = (short)(((uint)((84 + H[7])) > (uint)(((int)(W[5]) >>> ((int)(v0) & 7))) ? (int)(86) : (int)(p1)));
            byte v5 = (byte)(p0);
            int v6 = (int)(M[((int)v1 + 6) & 31] * 3);
            short v7 = (short)((v0 + v3));
            short v8 = (short)(M[((int)v1 + 8) & 31] * 2);
            short v9 = (short)(((short)(v6) * (short)(W[6])));
            int v10 = (int)(M[((int)p1 + 10) & 31] * 8);
            int v11 = (int)(M[((int)v7 + 11) & 31] * 3);
            int v12 = (int)(((byte)(p1) * (byte)(10)));
            int v13 = (int)(M[((int)v2 + 13) & 31] * 3);
            int v14 = (int)(M[((int)v9 + 14) & 31] * 6);
            for (int i15 = 0; i15 < 4; i15++)
            {
                v9 = (short)(v10);
                v7 = (short)(((int)((uint)(((short)(((short)(221) * (short)(v8))) * (short)(100))) % ((uint)(249) | 1u))));
                W[((v10 + v0)) & 7] = (int)(((byte)(177) * (byte)(i15)));
                v11 |= (int)(i15);
                for (int j16 = 0; j16 < 3; j16++)
                {
                    v0 ^= (int)((((int)(v4) << 5) - ((int)(v14) >>> ((int)(v7) & 31))));
                }
                for (int j17 = 0; j17 < 2; j17++)
                {
                    v5 = (byte)(((byte)(((int)((v6 - 54)) >>> ((int)(((int)(111) << ((int)(H[7]) & 31))) & 7))) * (byte)((~(int)(((byte)(263) * (byte)(v7)))))));
                    v0 -= (int)(((H[3] + M[(v1 & 31)]) + (v12 - p2)));
                }
                for (byte w18 = (byte)(((sbyte)(v1) * 51)); w18 > 0; w18 >>= 1)
                {
                    v7 += (short)(w18 % 3);
                }
                if ((int)(((int)((uint)(102) / ((uint)(v5) | 1u)))) >= (int)(((int)(v0) ^ (int)(W[2]))))
                {
                    if ((short)(((int)(11) >> ((int)(v3) & 31))) != (short)(((int)(H[1]) >>> ((int)(v6) & 15))))
                    {
                        p1 = (uint)(v1);
                        {
                            var m19 = (byte)((byte)(((int)((uint)(v11) / ((uint)(v0) | 1u)))) * (byte)(W[0]));
                            M[(((int)(288) >> 8)) & 31] = m19;
                            W[6] = (int)((((int)(M[(v12 & 31)]) << ((int)(M[(p1 & 31)]) & 31)) + ((sbyte)(H[2]) * 7)));
                            v9 = (short)(m19 * 8 + ((int)(i15) | (int)(M[(v10 & 31)])));
                        }
                    }
                    if ((short)(v1) <= (short)(((int)(v0) * (int)(i15))))
                    {
                        p2 = (uint)(((int)((((sbyte)(v13) * 25) - ((int)(v12) >> 2))) << 1));
                    }
                    else
                    {
                        v4 = (short)(((int)((uint)(((int)(((int)(M[(v10 & 31)]) & (int)(42))) > (int)(((byte)(v11) * (byte)(54))) ? (int)((-(int)(i15))) : (int)(((short)(M[(v9 & 31)]) * (short)(v6))))) % ((uint)(v6) | 1u))));
                    }
                }
                v14 = (int)(i15);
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
            h = h * 31 + Of(v13);
            h = h * 31 + Of(v14);
            return (byte)h;
        }
    }

    static int F1(byte p0, uint p1, uint p2, byte p3, int p4)
    {
        unchecked
        {
            short v20 = (short)(M[((int)p1 + 0) & 31] * 6);
            int v21 = (int)(M[((int)p0 + 1) & 31] * 4);
            int v22 = (int)(((int)(32) >> ((int)(p3) & 31)));
            short v23 = (short)(((int)(v20) & (int)(p3)));
            short v24 = (short)(M[((int)p4 + 4) & 31] * 8);
            int v25 = (int)(v23);
            byte v26 = (byte)(((byte)(170) * (byte)(101)));
            short v27 = (short)(((int)((uint)(W[0]) % ((uint)(v20) | 1u))));
            int v28 = (int)(((byte)(H[7]) != (byte)(v23) ? (int)(W[2]) : (int)(v24)));
            short v29 = (short)((M[(p1 & 31)] + p4));
            int v30 = (int)(M[((int)v27 + 10) & 31] * 2);
            byte v31 = (byte)(13);
            int v32 = (int)(M[((int)p2 + 12) & 31] * 3);
            int v33 = (int)(M[((int)v22 + 13) & 31] * 5);
            short v34 = (short)(M[((int)v26 + 14) & 31] * 6);
            int v35 = (int)(((int)(p0) << 8));
            int v36 = (int)(v35);
            int v37 = (int)(((int)(v36) & (int)(275)));
            uint v38 = (uint)(M[((int)v27 + 18) & 31] * 7);
            int v39 = (int)(M[((int)v23 + 19) & 31] * 8);
            short v40 = (short)(v27);
            uint v41 = (uint)(((int)((uint)(H[2]) % ((uint)(209) | 1u))));
            int v42 = (int)(((int)(v38) >>> ((int)(v35) & 15)));
            for (int i43 = 0; i43 < 3; i43++)
            {
                for (int j44 = 0; j44 < 4; j44++)
                {
                    if ((int)(((short)(((byte)(p4) / 18)) <= (short)((v25 + p1)) ? (int)(190) : (int)(v30))) < (int)(((short)(((int)(46) >> ((int)(v21) & 31))) == (short)(v25) ? (int)(H[0]) : (int)(v32))))
                    {
                        {
                            var m45 = (byte)((byte)(((byte)(v29) * (byte)(v39))) * (byte)(((int)(v42) ^ (int)(v20))));
                            M[((v27 + M[(p2 & 31)])) & 31] = m45;
                            W[7] = (int)(((sbyte)(((byte)(H[3]) % 22)) * 9));
                            v28 = (int)(m45 * 7 + ((byte)(v41) * (byte)(213)));
                        }
                        v36 = (int)(((short)(((sbyte)(v27) * 31)) * (short)(((int)(M[(p3 & 31)]) * (int)(p2)))));
                    }
                }
                v35 ^= (int)(((byte)(((short)(p0) * (short)(168))) * (byte)((0 + W[0]))));
                v41 ^= (uint)(((~(int)(v24)) - ((byte)(v32) * (byte)(v36))));
                if ((uint)(((int)((uint)(v26) % ((uint)(v39) | 1u)))) == (uint)((193 - v38)))
                {
                    for (int j46 = 0; j46 < 4; j46++)
                    {
                        v41 = (uint)(22);
                        {
                            var m47 = (byte)((byte)(((int)(W[1]) | (int)(v36))) * (byte)(((int)(v23) >> 5)));
                            M[(((int)(v32) * (int)(v42))) & 31] = m47;
                            W[1] = (int)(((short)(208) * (short)(((byte)(v32) / 2))));
                            v26 = (byte)(m47 * 2 + ((int)(j46) >> ((int)(p1) & 31)));
                        }
                    }
                }
                else
                {
                    if ((int)(W[5]) >= (int)(((byte)(v26) * (byte)(v24))))
                    {
                        p3 = (byte)(v21);
                        {
                            var m48 = (byte)((byte)(((short)(p0) * (short)(W[4]))) * (byte)(((int)((uint)(W[7]) % ((uint)(W[7]) | 1u)))));
                            M[(((int)(17) >>> ((int)(50) & 15))) & 31] = m48;
                            W[0] = (int)(((int)(v26) < (int)(((sbyte)(v30) * 37)) ? (int)(((int)(p0) * (int)(180))) : (int)((v38 + 295))));
                            v35 = (int)(m48 * 3 + p3);
                        }
                    }
                }
                for (int j49 = 0; j49 < 2; j49++)
                {
                    if ((short)(((short)(v29) * (short)(v22))) == (short)(233))
                    {
                        v31 = (byte)(((int)(((short)(((short)(H[0]) * (short)(v38))) > (short)(((short)(v28) * (short)(v37))) ? (int)(((uint)(((int)(v21) * (int)(v24))) != (uint)(((short)(v41) * (short)(p3))) ? (int)(v37) : (int)(j49))) : (int)((v39 - v30)))) ^ (int)(((byte)((v36 + v27)) >= (byte)((M[(v21 & 31)] + v28)) ? (int)(v32) : (int)(((byte)(226) / 39))))));
                    }
                    else
                    {
                        {
                            var m50 = (byte)((byte)(((sbyte)(p0) * 25)) * (byte)((~(int)(p3))));
                            M[(295) & 31] = m50;
                            W[6] = (int)(((int)(((int)(((int)((W[3] + v31)) == (int)(((byte)(i43) * (byte)(j49))) ? (int)(H[3]) : (int)(v20))) != (int)(((byte)(p3) % 24)) ? (int)(111) : (int)(190))) >= (int)(((byte)(p0) * (byte)(p3))) ? (int)(((sbyte)(v33) * 24)) : (int)(v27)));
                            v40 = (short)(m50 * 9 + v38);
                        }
                    }
                }
                v32 = (int)(((byte)(((byte)(266) * (byte)(i43))) * (byte)((p1 + i43))));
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
            return (int)h;
        }
    }

    static int F2(uint p0, int p1)
    {
        unchecked
        {
            Span<byte> q51 = stackalloc byte[16];
            for (int i = 0; i < 16; i++) q51[i] = (byte)(p1 * i + 113);
            int v52 = (int)(((sbyte)(M[(p1 & 31)]) * 18));
            uint v53 = (uint)(p1);
            int v54 = (int)((-(int)(p1)));
            uint v55 = (uint)(((int)(223) & (int)(94)));
            int v56 = (int)(M[((int)v55 + 4) & 31] * 1);
            int v57 = (int)((v52 - 234));
            int v58 = (int)(M[((int)v57 + 6) & 31] * 5);
            uint v59 = (uint)(M[((int)p0 + 7) & 31] * 9);
            int v60 = (int)(M[((int)p1 + 8) & 31] * 1);
            int v61 = (int)(v55);
            int v62 = (int)(M[((int)v61 + 10) & 31] * 5);
            short v63 = (short)(M[((int)p0 + 11) & 31] * 6);
            int v64 = (int)((H[2] - v56));
            uint v65 = (uint)(((byte)(42) * (byte)(75)));
            byte v66 = (byte)(((int)(v62) >> ((int)(133) & 31)));
            int v67 = (int)(((int)(((int)(p1) > (int)(H[5]) ? (int)(v53) : (int)(q51[10]))) != (int)(((byte)(v64) * (byte)(H[4]))) ? (int)(M[(v59 & 31)]) : (int)(v64)));
            int v68 = (int)(M[((int)v59 + 16) & 31] * 8);
            byte v69 = (byte)(M[((int)v54 + 17) & 31] * 1);
            byte v70 = (byte)(M[((int)v55 + 18) & 31] * 3);
            for (int i71 = 0; i71 < 5; i71++)
            {
                H[(((uint)(41) != (uint)(((int)(M[(v69 & 31)]) >>> ((int)(v67) & 31))) ? (int)(v61) : (int)(p1))) & 7] = (short)(((int)(((short)(i71) * (short)(v61))) >>> ((int)(((short)(v53) * (short)(v54))) & 31)));
                v55 = (uint)(W[0]);
                if ((byte)((v67 + v60)) == (byte)(((int)(v56) << ((int)(p0) & 31))))
                {
                    if ((byte)(v58) > (byte)(v56))
                    {
                        v65 = (uint)((((int)(v58) & (int)(v56)) + ((byte)(215) * (byte)(i71))));
                    }
                    else
                    {
                        L[(((byte)(198) * (byte)(W[7]))) & 3] = (long)(190);
                    }
                }
                else
                {
                    p0 = (uint)(((int)(((int)(((int)(v62) << ((int)(v64) & 31))) | (int)(((int)((uint)(i71) / ((uint)(v62) | 1u)))))) * (int)(((byte)(v54) * (byte)(((int)(p1) >>> ((int)(v67) & 7)))))));
                }
                for (int j72 = 0; j72 < 4; j72++)
                {
                    for (byte w73 = (byte)(((byte)(p0) / 3)); w73 > 0; w73 >>= 1)
                    {
                        v57 += (int)(w73 % 3);
                    }
                    if ((int)(((byte)(v59) * (byte)(v70))) > (int)((W[4] + 257)))
                    {
                        v58 = (int)(((int)(v56) | (int)((~(int)(v53)))));
                    }
                    else
                    {
                        v70 = (byte)(((sbyte)(((byte)(v70) * (byte)(((int)(q51[8]) * (int)(W[2]))))) * 44));
                    }
                }
                v52 += (int)Of(F1((byte)(((byte)(189) * (byte)(v67))), (uint)(((byte)(p1) * (byte)(v67))), (uint)(((int)(v59) * (int)(v57))), (byte)((v56 + v65)), (int)(((short)(v66) * (short)(M[(v68 & 31)])))));
                if ((uint)((i71 + v53)) <= (uint)(((byte)(27) * (byte)(H[1]))))
                {
                    for (byte w74 = (byte)(v56); w74 > 0; w74 >>= 1)
                    {
                        v54 += (int)(w74 % 3);
                    }
                }
                else
                {
                    v59 += (uint)Of(F0((int)(((int)(v61) ^ (int)(v58))), (uint)(((short)(M[(v55 & 31)]) * (short)(v59))), (uint)(((int)((uint)(q51[5]) % ((uint)(p1) | 1u))))));
                }
            }
            int h = 7;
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
            h = h * 31 + Of(v63);
            h = h * 31 + Of(v64);
            h = h * 31 + Of(v65);
            h = h * 31 + Of(v66);
            h = h * 31 + Of(v67);
            h = h * 31 + Of(v68);
            h = h * 31 + Of(v69);
            h = h * 31 + Of(v70);
            foreach (var x in q51) h = h * 31 + x;
            return (int)h;
        }
    }

    static void Main()
    {
        int hash = 0;
        for (int k = input; k < input + 4; k++)
        {
            hash = hash * 31 + Of(F0((int)Seeds[(k * 5 + 5) & 15], (uint)Seeds[(k * 1 + 1) & 15], (uint)Seeds[(k * 4 + 11) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F1((byte)Seeds[(k * 6 + 2) & 15], (uint)Seeds[(k * 6 + 4) & 15], (uint)Seeds[(k * 2 + 10) & 15], (byte)Seeds[(k * 4 + 6) & 15], (int)Seeds[(k * 5 + 11) & 15]));
            Console.WriteLine(hash);
            hash = hash * 31 + Of(F2((uint)Seeds[(k * 6 + 10) & 15], (int)Seeds[(k * 4 + 13) & 15]));
            Console.WriteLine(hash);
        }

        foreach (var b in M) hash = hash * 31 + b;
        foreach (var h in H) hash = hash * 31 + h;
        foreach (var w in W) hash = hash * 31 + w;
        foreach (var l in L) hash = hash * 31 + Of(l);
        Console.WriteLine(hash);
    }

}
