using System;

class Program
{
    static readonly int[] I = { 148731498, -68112, -1070030310, -30870, 56856, 1733905923, 32598, -813477980 };
    static readonly uint[] U = { 759599583u, 3356078173u, 4294947689u, 1692955599u, 4294948711u, 47349345u, 281u, 4294957190u };
    static readonly long[] L = { 894279345L, 4294901637L, -6813783830424288405L, 201L, 4294962611L, 16L, 65716L, 65536L };
    static readonly ulong[] W = { 231UL, 173UL, 18446744072463648185UL, 90UL, 65001UL, 4294934231UL, 5054003094222050938UL, 12455890409928137633UL };
    static readonly ushort[] H = { 42579, 183, 34099, 44582, 37641, 39421, 300, 56854 };
    static readonly byte[] B = { 163, 145, 92, 83, 233, 88, 57, 210 };
    static readonly short[] S = { 4509, -1438, 281, 314, 272, 18019, -431, -7241 };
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
            int v0 = I[(i * 7 + 5) & 7];
            uint v1 = U[(i * 7 + 5) & 7];
            long v2 = L[(i * 5 + 1) & 7];
            ulong v3 = W[(i * 3 + 6) & 7];
            ushort v4 = H[(i * 3 + 0) & 7];
            byte v5 = B[(i * 7 + 1) & 7];
            short v6 = S[(i * 3 + 0) & 7];
            uint v7 = (uint)(I[(i * 3 + 5) & 7] * 7);
            long v8 = (long)v4 + (((long)1 << 32) | ((long)(byte)v0 << 48) | ((long)(byte)v6 << 56));
            uint v9 = ~(uint)v8 | (uint)v5;
            uint v10 = ((uint)65536 * 31 + (((uint)(ushort)v7))) * 3;
            long v11 = (long)v7 - (((long)(byte)v0 << 16) | ((long)128 << 24) | ((long)1 << 32) | ((long)1 << 48));
            longs[(i + 8) & 3] ^= (long)v11;
            ulong v12 = ~(ulong)1488 | (ulong)v2;
            ulong v13 = ((ulong)(ushort)v4) | ((ulong)1488 << 32);
            long v14 = (long)v12 + (((long)(ushort)v9) | ((long)255 << 16) | ((long)255 << 48));
            long v15 = v14 - (((long)(byte)v0) | ((long)(ushort)v5 << 32) | ((long)(ushort)v6 << 48));
            bytes[(i + 10) & 31] ^= (byte)(v14 >> 16);
            bytes[(i + 20) & 31] ^= (byte)(v10 >> 16);
            ints[(i + 29) & 7] += (int)v15;
            bytes[(i + 31) & 31] ^= (byte)(v11 >> 32);
            longs[(i + 5) & 3] ^= (long)v10;
        }
    }

    static void F1(int i)
    {
        unchecked
        {
            int v16 = I[(i * 5 + 4) & 7];
            uint v17 = U[(i * 7 + 2) & 7];
            long v18 = L[(i * 3 + 4) & 7];
            ulong v19 = W[(i * 3 + 5) & 7];
            ushort v20 = H[(i * 5 + 2) & 7];
            byte v21 = B[(i * 5 + 2) & 7];
            short v22 = S[(i * 1 + 6) & 7];
            long v23 = (long)(I[(i * 3 + 4) & 7] * 7);
            int v24 = (int)v23 <= v16 + (int)v20 ? (int)v17 : (int)v23 + (int)v23;
            ulong v25 = (ulong)v23 <= (ulong)v22 + (((ulong)65535) | ((ulong)(ushort)v18 << 16) | ((ulong)(ushort)v20 << 32) | ((ulong)5 << 48)) ? (ulong)v24 : (ulong)v24 + (ulong)65536;
            bytes[(i + 0) & 31] ^= (byte)(v25 >> 56);
            uint v26 = (uint)v22 != (uint)v25 + (((uint)(ushort)v22) | ((uint)(ushort)v22 << 16)) ? (uint)v24 : (uint)v24 + (uint)v22;
            ints[(i + 0) & 7] += (int)v26;
            long v27 = ~(long)v20 & (long)v17;
            uint v28 = (uint)v16 + (((uint)1) | ((uint)255 << 16) | ((uint)(byte)v24 << 24));
            bytes[(i + 16) & 31] ^= (byte)(v28 >> 16);
            int v29 = ~(int)v26 & (int)v17;
            int v30 = (int)v28 + (int)1;
            int v31 = (int)v27 - (((int)(ushort)v25) | ((int)(ushort)v17 << 16));
            int v32 = v31 - (((int)(ushort)v25));
            bytes[(i + 29) & 31] ^= (byte)(v32 >> 16);
            ints[(i + 13) & 7] += (int)v25;
            bytes[(i + 14) & 31] ^= (byte)(v28 >> 0);
        }
    }

    static void F2(int i)
    {
        unchecked
        {
            int v33 = I[(i * 5 + 1) & 7];
            uint v34 = U[(i * 5 + 1) & 7];
            long v35 = L[(i * 3 + 3) & 7];
            ulong v36 = W[(i * 1 + 3) & 7];
            ushort v37 = H[(i * 5 + 3) & 7];
            byte v38 = B[(i * 7 + 6) & 7];
            short v39 = S[(i * 1 + 7) & 7];
            int v40 = (int)(I[(i * 3 + 2) & 7] * 7);
            ulong v41 = ((ulong)(byte)v40) | ((ulong)5 << 32) | ((ulong)(ushort)v36 << 48);
            int v42 = (int)v38 + (int)v36;
            bytes[(i + 16) & 31] ^= (byte)(v42 >> 16);
            ulong v43 = ~(ulong)v33 & (ulong)v42;
            ints[(i + 30) & 7] += (int)v43;
            ulong v44 = ((ulong)v38 * 31 + (((ulong)65535 << 16) | ((ulong)(ushort)v33 << 32))) * 3;
            int v45 = v42 == v42 + (((int)(ushort)v35) | ((int)32768 << 16)) ? (int)v41 : (int)v35 + (int)v43;
            bytes[(i + 25) & 31] ^= (byte)(v45 >> 24);
            long v46 = (long)v43 == (long)65535 + (((long)1488) | ((long)5 << 16) | ((long)(byte)v34 << 24) | ((long)5 << 48)) ? (long)v42 : (long)v45 + (long)v38;
            int v47 = ((int)255) | ((int)255 << 16);
            bytes[(i + 26) & 31] ^= (byte)(v47 >> 24);
            bytes[(i + 23) & 31] ^= (byte)(v43 >> 24);
        }
    }

    static void F3(int i)
    {
        unchecked
        {
            int v48 = I[(i * 7 + 6) & 7];
            uint v49 = U[(i * 3 + 0) & 7];
            long v50 = L[(i * 5 + 4) & 7];
            ulong v51 = W[(i * 5 + 6) & 7];
            ushort v52 = H[(i * 3 + 5) & 7];
            byte v53 = B[(i * 1 + 6) & 7];
            short v54 = S[(i * 1 + 6) & 7];
            int v55 = (int)(I[(i * 3 + 6) & 7] * 7);
            uint v56 = ((uint)65535) | ((uint)(byte)v51 << 16) | ((uint)1 << 24);
            int v57 = ~(int)v51 ^ (int)v56;
            uint v58 = (uint)255 - (((uint)1) | ((uint)(ushort)v50 << 16));
            ints[(i + 28) & 7] += (int)v57;
            bytes[(i + 0) & 31] ^= (byte)(v58 >> 0);
            bytes[(i + 18) & 31] ^= (byte)(v57 >> 16);
            bytes[(i + 13) & 31] ^= (byte)(v58 >> 16);
            bytes[(i + 14) & 31] ^= (byte)(v58 >> 16);
        }
    }

    static void F4(int i)
    {
        unchecked
        {
            int v59 = I[(i * 1 + 3) & 7];
            uint v60 = U[(i * 5 + 5) & 7];
            long v61 = L[(i * 5 + 4) & 7];
            ulong v62 = W[(i * 1 + 7) & 7];
            ushort v63 = H[(i * 3 + 2) & 7];
            byte v64 = B[(i * 3 + 5) & 7];
            short v65 = S[(i * 1 + 0) & 7];
            long v66 = (long)(I[(i * 3 + 6) & 7] * 7);
            uint v67 = ~(uint)v64 | (uint)255;
            ints[(i + 29) & 7] += (int)v67;
            ulong v68 = (ulong)v65 == (ulong)v67 + (((ulong)(ushort)v62) | ((ulong)(ushort)v60 << 16) | ((ulong)5 << 32) | ((ulong)(byte)v64 << 48) | ((ulong)(byte)v61 << 56)) ? (ulong)v67 : v62 + (ulong)v65;
            uint v69 = ((uint)(byte)v66) | ((uint)(byte)v65 << 8) | ((uint)1 << 16);
            bytes[(i + 23) & 31] ^= (byte)(v69 >> 0);
            uint v70 = (uint)v61 + (((uint)1));
            long v71 = ((long)32768) | ((long)1 << 16) | ((long)1 << 32) | ((long)(byte)v59 << 48);
            ulong v72 = ((ulong)v63 * 257 + (((ulong)(ushort)v66) | ((ulong)(ushort)v64 << 16) | ((ulong)255 << 32) | ((ulong)(ushort)v60 << 48))) * 3;
            ints[(i + 14) & 7] += (int)v68;
            ints[(i + 5) & 7] += (int)v70;
            longs[(i + 9) & 3] ^= (long)v70;
            ints[(i + 11) & 7] += (int)v69;
        }
    }

    static void F5(int i)
    {
        unchecked
        {
            int v73 = I[(i * 7 + 2) & 7];
            uint v74 = U[(i * 5 + 2) & 7];
            long v75 = L[(i * 3 + 2) & 7];
            ulong v76 = W[(i * 3 + 3) & 7];
            ushort v77 = H[(i * 7 + 2) & 7];
            byte v78 = B[(i * 1 + 4) & 7];
            short v79 = S[(i * 7 + 4) & 7];
            long v80 = (long)(I[(i * 3 + 0) & 7] * 7);
            int v81 = ~(int)v74 & (int)v79;
            long v82 = ((long)v78 * 10 + (long)65535) * 31;
            long v83 = (long)v76 <= (long)65536 + (long)v77 ? (long)v81 : (long)v81 + (long)v76;
            long v84 = v75 + (((long)(byte)v79 << 8) | ((long)(ushort)v73 << 16) | ((long)(byte)v74 << 48) | ((long)255 << 56));
            uint v85 = ((uint)(ushort)v75 << 16);
            int v86 = ((int)(ushort)v77);
            bytes[(i + 6) & 31] ^= (byte)(v84 >> 16);
            bytes[(i + 25) & 31] ^= (byte)(v81 >> 16);
        }
    }

    static void F6(int i)
    {
        unchecked
        {
            int v87 = I[(i * 3 + 4) & 7];
            uint v88 = U[(i * 3 + 2) & 7];
            long v89 = L[(i * 7 + 6) & 7];
            ulong v90 = W[(i * 5 + 7) & 7];
            ushort v91 = H[(i * 3 + 1) & 7];
            byte v92 = B[(i * 3 + 3) & 7];
            short v93 = S[(i * 1 + 1) & 7];
            long v94 = (long)(I[(i * 3 + 5) & 7] * 7);
            int v95 = ((int)(ushort)v92) | ((int)(ushort)v94 << 16);
            long v96 = ((long)(ushort)v88) | ((long)5 << 48);
            bytes[(i + 21) & 31] ^= (byte)(v96 >> 16);
            ulong v97 = (ulong)v94 + (((ulong)(ushort)v92) | ((ulong)(ushort)v93 << 16) | ((ulong)32768 << 32) | ((ulong)65535 << 48));
            bytes[(i + 23) & 31] ^= (byte)(v97 >> 32);
            long v98 = ((long)(ushort)v87) | ((long)(byte)v96 << 16) | ((long)128 << 24) | ((long)(ushort)v91 << 32) | ((long)(ushort)v97 << 48);
            bytes[(i + 6) & 31] ^= (byte)(v98 >> 0);
            bytes[(i + 27) & 31] ^= (byte)(v97 >> 40);
            bytes[(i + 25) & 31] ^= (byte)(v95 >> 24);
        }
    }

    static void F7(int i)
    {
        unchecked
        {
            int v99 = I[(i * 5 + 4) & 7];
            uint v100 = U[(i * 5 + 0) & 7];
            long v101 = L[(i * 7 + 5) & 7];
            ulong v102 = W[(i * 5 + 6) & 7];
            ushort v103 = H[(i * 3 + 2) & 7];
            byte v104 = B[(i * 7 + 5) & 7];
            short v105 = S[(i * 5 + 6) & 7];
            int v106 = (int)(I[(i * 3 + 2) & 7] * 7);
            int v107 = ((int)1488) | ((int)255 << 16) | ((int)255 << 24);
            bytes[(i + 24) & 31] ^= (byte)(v107 >> 0);
            int v108 = ((int)(byte)v99) | ((int)65535 << 16);
            bytes[(i + 13) & 31] ^= (byte)(v108 >> 24);
            ulong v109 = ((ulong)(ushort)v99) | ((ulong)(ushort)v106 << 48);
            long v110 = (long)1488 + (((long)(ushort)v108) | ((long)255 << 16) | ((long)(ushort)v106 << 32));
            bytes[(i + 19) & 31] ^= (byte)(v110 >> 48);
            long v111 = ((long)(byte)v108) | ((long)(ushort)v100 << 16) | ((long)(ushort)v102 << 32);
            bytes[(i + 2) & 31] = (byte)(v111 >> 24);
            uint v112 = (uint)v109 + (((uint)(ushort)v111) | ((uint)(byte)v104 << 16));
            bytes[(i + 30) & 31] ^= (byte)(v112 >> 8);
            int v113 = ~(int)v111 & v106;
            uint v114 = (v112 * 3 + (((uint)(ushort)v109) | ((uint)(ushort)v103 << 16))) * 31;
            uint v115 = v114;
            bytes[(i + 5) & 31] = (byte)(v115 >> 24);
            bytes[(i + 14) & 31] = (byte)(v110 >> 48);
            bytes[(i + 17) & 31] = (byte)(v115 >> 24);
            bytes[(i + 2) & 31] ^= (byte)(v114 >> 24);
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
        for (int i = 0; i < 12; i++) F6(i);
        Show();
        for (int i = 0; i < 12; i++) F7(i);
        Show();
    }
}
