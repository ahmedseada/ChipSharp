using System;

class Program
{
    static readonly int[] I = { 56, 1787433113, 144, 24214, 65080, 135, 1191941796, -2956 };
    static readonly uint[] U = { 49412330u, 65783u, 4294908921u, 1535033772u, 3u, 2208939434u, 65082u, 1710356913u };
    static readonly long[] L = { 4294935385L, 940269986671499276L, -29592L, 65378L, 4294961668L, 268L, 300L, 739396105963203649L };
    static readonly ulong[] W = { 223UL, 18446744073709497348UL, 186UL, 18446744072517181652UL, 4294958216UL, 4294905298UL, 65101UL, 12689586253265136327UL };
    static readonly ushort[] H = { 36035, 42700, 406, 35616, 65507, 4042, 65383, 32323 };
    static readonly byte[] B = { 22, 223, 33, 19, 93, 1, 249, 30 };
    static readonly short[] S = { -8153, -131, -12571, 117, 251, 2627, -8075, 37 };
    static readonly byte[] bytes = new byte[32];
    static readonly int[] ints = new int[8];
    static readonly long[] longs = new long[4];
    static byte hash;
    static byte more;

    static void Fold(byte b)
    {
        hash = (byte)(hash * 5 + b);
        more = (byte)((more << 1 | more >> 7) ^ b);
    }

    static void Show()
    {
        for (int i = 0; i < bytes.Length; i++) { Fold(bytes[i]); bytes[i] = 0; }
        for (int i = 0; i < ints.Length; i++) { int v = ints[i]; for (int k = 0; k < 4; k++) { Fold((byte)v); v >>= 8; } ints[i] = 0; }
        for (int i = 0; i < longs.Length; i++) { long v = longs[i]; for (int k = 0; k < 8; k++) { Fold((byte)v); v >>= 8; } longs[i] = 0; }
        Console.WriteLine(hash * 256 + more);
    }

    static void F0(int i)
    {
        unchecked
        {
            int v0 = I[(i * 3 + 1) & 7];
            uint v1 = U[(i * 5 + 5) & 7];
            long v2 = L[(i * 7 + 2) & 7];
            ulong v3 = W[(i * 3 + 7) & 7];
            ushort v4 = H[(i * 7 + 7) & 7];
            byte v5 = B[(i * 1 + 0) & 7];
            short v6 = S[(i * 7 + 2) & 7];
            long v7 = (long)(I[(i * 3 + 1) & 7] * 7);
            int v8 = ((int)(ushort)v5);
            bytes[(i + 30) & 31] = (byte)(v8 >> 16);
            uint v9 = ~(uint)v6 | (uint)v6;
            bytes[(i + 6) & 31] ^= (byte)(v9 >> 0);
            int v10 = ~(int)v7 | (int)v6;
            bytes[(i + 3) & 31] ^= (byte)(v10 >> 0);
            bytes[(i + 3) & 31] ^= (byte)(v10 >> 8);
            ints[(i + 5) & 7] += (int)v10;
            bytes[(i + 30) & 31] = (byte)(v8 >> 24);
            bytes[(i + 8) & 31] ^= (byte)(v9 >> 8);
            ints[(i + 28) & 7] += (int)v9;
        }
    }

    static void F1(int i)
    {
        unchecked
        {
            int v11 = I[(i * 7 + 1) & 7];
            uint v12 = U[(i * 5 + 7) & 7];
            long v13 = L[(i * 3 + 4) & 7];
            ulong v14 = W[(i * 1 + 1) & 7];
            ushort v15 = H[(i * 5 + 3) & 7];
            byte v16 = B[(i * 7 + 0) & 7];
            short v17 = S[(i * 3 + 5) & 7];
            uint v18 = (uint)(I[(i * 3 + 7) & 7] * 7);
            ulong v19 = ((ulong)1488) | ((ulong)32768 << 48);
            uint v20 = ((uint)(ushort)v12) | ((uint)(ushort)v12 << 16);
            bytes[(i + 29) & 31] ^= (byte)(v20 >> 0);
            int v21 = (int)65536 <= (int)v20 + (int)v13 ? (int)v14 : (int)v16 + (int)v18;
            bytes[(i + 23) & 31] ^= (byte)(v21 >> 8);
            bytes[(i + 1) & 31] = (byte)(v20 >> 24);
        }
    }

    static void F2(int i)
    {
        unchecked
        {
            int v22 = I[(i * 1 + 0) & 7];
            uint v23 = U[(i * 1 + 0) & 7];
            long v24 = L[(i * 7 + 0) & 7];
            ulong v25 = W[(i * 3 + 5) & 7];
            ushort v26 = H[(i * 1 + 4) & 7];
            byte v27 = B[(i * 1 + 7) & 7];
            short v28 = S[(i * 7 + 0) & 7];
            uint v29 = (uint)(I[(i * 3 + 4) & 7] * 7);
            int v30 = ((int)128) | ((int)(ushort)v27 << 16);
            bytes[(i + 27) & 31] ^= (byte)(v30 >> 0);
            ulong v31 = v25 > (ulong)v24 + (ulong)v26 ? (ulong)v30 : (ulong)v28 + (ulong)v30;
            long v32 = ((long)(ushort)v28) | ((long)(byte)v26 << 16) | ((long)(byte)v30 << 24) | ((long)(ushort)v29 << 32) | ((long)32768 << 48);
            ulong v33 = (ulong)v30 + (((ulong)(ushort)v25) | ((ulong)1 << 16) | ((ulong)128 << 32) | ((ulong)(byte)v23 << 40) | ((ulong)(ushort)v31 << 48));
            longs[(i + 9) & 3] ^= (long)v33;
            uint v34 = (uint)v24 > (uint)v33 + (uint)v24 ? (uint)v33 : (uint)v25 + (uint)v30;
            bytes[(i + 29) & 31] ^= (byte)(v34 >> 16);
            long v35 = ((long)(ushort)v33) | ((long)(byte)v22 << 16) | ((long)(byte)v34 << 40) | ((long)5 << 48);
            uint v36 = ((uint)255);
            ints[(i + 22) & 7] += (int)v36;
            long v37 = ((long)(ushort)v35 << 48);
            ints[(i + 23) & 7] += (int)v37;
            bytes[(i + 3) & 31] ^= (byte)(v33 >> 48);
            bytes[(i + 8) & 31] ^= (byte)(v31 >> 48);
        }
    }

    static void F3(int i)
    {
        unchecked
        {
            int v38 = I[(i * 7 + 4) & 7];
            uint v39 = U[(i * 5 + 1) & 7];
            long v40 = L[(i * 7 + 7) & 7];
            ulong v41 = W[(i * 3 + 6) & 7];
            ushort v42 = H[(i * 1 + 0) & 7];
            byte v43 = B[(i * 5 + 7) & 7];
            short v44 = S[(i * 3 + 0) & 7];
            int v45 = (int)(I[(i * 3 + 2) & 7] * 7);
            uint v46 = ((uint)5 << 8) | ((uint)1 << 16);
            ints[(i + 1) & 7] += (int)v46;
            long v47 = (long)v45 + v40;
            ulong v48 = (ulong)70000 + (((ulong)(ushort)v38) | ((ulong)255 << 16) | ((ulong)(ushort)v43 << 32));
            bytes[(i + 28) & 31] = (byte)(v48 >> 48);
            long v49 = ((long)1488) | ((long)5 << 32) | ((long)1488 << 48);
            bytes[(i + 18) & 31] ^= (byte)(v49 >> 56);
            bytes[(i + 9) & 31] ^= (byte)(v46 >> 24);
            bytes[(i + 21) & 31] ^= (byte)(v49 >> 16);
        }
    }

    static void F4(int i)
    {
        unchecked
        {
            int v50 = I[(i * 7 + 3) & 7];
            uint v51 = U[(i * 7 + 0) & 7];
            long v52 = L[(i * 3 + 1) & 7];
            ulong v53 = W[(i * 7 + 7) & 7];
            ushort v54 = H[(i * 7 + 0) & 7];
            byte v55 = B[(i * 7 + 1) & 7];
            short v56 = S[(i * 5 + 0) & 7];
            long v57 = (long)(I[(i * 3 + 7) & 7] * 7);
            ulong v58 = (ulong)v56 - (((ulong)(byte)v56) | ((ulong)(byte)v56 << 8) | ((ulong)(byte)v50 << 16) | ((ulong)(byte)v55 << 24) | ((ulong)(ushort)v55 << 32));
            uint v59 = ((uint)(ushort)v58 << 16);
            uint v60 = ((uint)(ushort)v59) | ((uint)(ushort)v54 << 16);
            uint v61 = ((uint)255) | ((uint)(byte)v52 << 8) | ((uint)(ushort)v59 << 16);
            uint v62 = (uint)v58 != (uint)5 + (uint)v58 ? (uint)1488 : (uint)70000 + v61;
            ints[(i + 16) & 7] += (int)v62;
            longs[(i + 13) & 3] ^= (long)v59;
            longs[(i + 18) & 3] ^= (long)v58;
            bytes[(i + 0) & 31] ^= (byte)(v58 >> 8);
        }
    }

    static void F5(int i)
    {
        unchecked
        {
            int v63 = I[(i * 1 + 3) & 7];
            uint v64 = U[(i * 5 + 4) & 7];
            long v65 = L[(i * 3 + 0) & 7];
            ulong v66 = W[(i * 1 + 7) & 7];
            ushort v67 = H[(i * 7 + 4) & 7];
            byte v68 = B[(i * 5 + 0) & 7];
            short v69 = S[(i * 7 + 2) & 7];
            long v70 = (long)(I[(i * 3 + 6) & 7] * 7);
            ulong v71 = ((ulong)70000 * 31 + (ulong)v67) * 3;
            uint v72 = ((uint)(ushort)v68) | ((uint)(byte)v68 << 24);
            bytes[(i + 19) & 31] ^= (byte)(v72 >> 0);
            ulong v73 = (ulong)v69 + (((ulong)1 << 8) | ((ulong)(ushort)v66 << 16) | ((ulong)(ushort)v72 << 32) | ((ulong)(ushort)v67 << 48));
            ints[(i + 22) & 7] += (int)v73;
            int v74 = ((int)(byte)v63) | ((int)(ushort)v66 << 16);
            longs[(i + 0) & 3] ^= (long)v74;
            long v75 = (v65 * 257 + (long)v72) * 3;
            bytes[(i + 14) & 31] ^= (byte)(v75 >> 56);
            bytes[(i + 18) & 31] ^= (byte)(v72 >> 24);
            ints[(i + 24) & 7] += (int)v71;
            bytes[(i + 26) & 31] ^= (byte)(v72 >> 0);
            bytes[(i + 19) & 31] ^= (byte)(v75 >> 40);
        }
    }

    static void Main()
    {
        for (int i = 0; i < 12; i++) F0(i);
        Show();
        for (int i = 0; i < 12; i++) F1(i);
        Show();
        for (int i = 0; i < 12; i++) F2(i);
        Show();
        for (int i = 0; i < 12; i++) F3(i);
        Show();
        for (int i = 0; i < 12; i++) F4(i);
        Show();
        for (int i = 0; i < 12; i++) F5(i);
        Show();
    }
}
