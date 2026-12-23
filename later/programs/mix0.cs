using System;

class Program
{
    static readonly int[] I = { 65313, 1571838333, 1549218456, 65145, 1777415889, 65193, -35406, 149 };
    static readonly uint[] U = { 66721u, 2162687152u, 1863433112u, 297u, 65108u, 74u, 4294942699u, 198u };
    static readonly long[] L = { -5011747631645521141L, 60L, 4294930660L, 1509579828L, 4294939235L, 4294910314L, 4294941966L, 218094279060308374L };
    static readonly ulong[] W = { 65772UL, 65696UL, 65895UL, 18446744073404204139UL, 54008UL, 6UL, 6UL, 229UL };
    static readonly ushort[] H = { 32468, 65467, 47, 93, 32353, 33218, 65507, 55271 };
    static readonly byte[] B = { 236, 41, 0, 90, 146, 211, 58, 251 };
    static readonly short[] S = { 71, 111, -17103, -19042, 137, 12196, -471, -15126 };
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
            int v0 = I[(i * 1 + 5) & 7];
            uint v1 = U[(i * 3 + 7) & 7];
            long v2 = L[(i * 7 + 7) & 7];
            ulong v3 = W[(i * 5 + 7) & 7];
            ushort v4 = H[(i * 5 + 0) & 7];
            byte v5 = B[(i * 5 + 4) & 7];
            short v6 = S[(i * 3 + 1) & 7];
            int v7 = (int)(I[(i * 3 + 0) & 7] * 7);
            uint v8 = (uint)v4 + (((uint)65535 << 16));
            int v9 = ~(int)v8 ^ (int)v3;
            ulong v10 = (v3 * 31 + (ulong)v7) * 3;
            uint v11 = ((uint)255) | ((uint)(byte)v1 << 8) | ((uint)(ushort)v4 << 16);
            bytes[(i + 2) & 31] ^= (byte)(v11 >> 0);
            ulong v12 = (v10 * 10 + (((ulong)(byte)v4 << 8) | ((ulong)(byte)v11 << 16) | ((ulong)32768 << 32) | ((ulong)(ushort)v6 << 48))) * 3;
            long v13 = ((long)(byte)v5) | ((long)5 << 8) | ((long)32768 << 16) | ((long)(ushort)v1 << 32);
            int v14 = v9 + (int)v1;
            ulong v15 = (ulong)v8 + (ulong)v11;
            long v16 = ((long)5) | ((long)(ushort)v9 << 16) | ((long)255 << 40);
            longs[(i + 8) & 3] ^= (long)v12;
            longs[(i + 9) & 3] ^= (long)v8;
        }
    }

    static void F1(int i)
    {
        unchecked
        {
            int v17 = I[(i * 1 + 4) & 7];
            uint v18 = U[(i * 3 + 4) & 7];
            long v19 = L[(i * 1 + 1) & 7];
            ulong v20 = W[(i * 1 + 0) & 7];
            ushort v21 = H[(i * 7 + 5) & 7];
            byte v22 = B[(i * 1 + 2) & 7];
            short v23 = S[(i * 5 + 7) & 7];
            long v24 = (long)(I[(i * 3 + 1) & 7] * 7);
            ulong v25 = (ulong)v23 + (ulong)v22;
            int v26 = (int)65535 + (((int)65535) | ((int)5 << 16) | ((int)255 << 24));
            ulong v27 = ((ulong)1488) | ((ulong)(ushort)v23 << 16) | ((ulong)1 << 32) | ((ulong)(byte)v17 << 40) | ((ulong)1488 << 48);
            long v28 = (long)v26 + (long)1488;
            ints[(i + 28) & 7] += (int)v28;
            long v29 = ((long)5) | ((long)128 << 16) | ((long)(byte)v22 << 24) | ((long)(byte)v27 << 48) | ((long)(byte)v28 << 56);
            ints[(i + 4) & 7] += (int)v29;
            ulong v30 = (ulong)v17 + (((ulong)(ushort)v23) | ((ulong)65535 << 48));
            int v31 = (int)v29 + (int)v28;
            bytes[(i + 12) & 31] ^= (byte)(v31 >> 8);
            bytes[(i + 27) & 31] ^= (byte)(v25 >> 24);
            ints[(i + 20) & 7] += (int)v27;
            bytes[(i + 17) & 31] = (byte)(v30 >> 40);
        }
    }

    static void F2(int i)
    {
        unchecked
        {
            int v32 = I[(i * 7 + 4) & 7];
            uint v33 = U[(i * 7 + 5) & 7];
            long v34 = L[(i * 3 + 6) & 7];
            ulong v35 = W[(i * 3 + 0) & 7];
            ushort v36 = H[(i * 5 + 7) & 7];
            byte v37 = B[(i * 5 + 4) & 7];
            short v38 = S[(i * 5 + 2) & 7];
            uint v39 = (uint)(I[(i * 3 + 1) & 7] * 7);
            int v40 = (int)v35 <= (int)v34 + (((int)(ushort)v34) | ((int)(byte)v37 << 16) | ((int)(byte)v35 << 24)) ? (int)v36 : (int)v37 + (int)v38;
            bytes[(i + 11) & 31] ^= (byte)(v40 >> 24);
            int v41 = (int)v38 - (((int)(ushort)v34) | ((int)(byte)v36 << 16));
            bytes[(i + 24) & 31] = (byte)(v41 >> 16);
            ulong v42 = ((ulong)(ushort)v39) | ((ulong)(ushort)v32 << 16) | ((ulong)1 << 32) | ((ulong)(ushort)v39 << 48);
            int v43 = ~(int)v34 & v32;
            int v44 = v41 + (((int)32768));
            long v45 = ((long)5) | ((long)(ushort)v40 << 16) | ((long)(ushort)v37 << 32);
            long v46 = (long)v35 + (((long)1488) | ((long)(ushort)v45 << 16) | ((long)255 << 32) | ((long)65535 << 48));
            longs[(i + 21) & 3] ^= (long)v46;
            ints[(i + 11) & 7] += (int)v46;
            bytes[(i + 30) & 31] = (byte)(v41 >> 16);
            ints[(i + 29) & 7] += (int)v40;
            bytes[(i + 22) & 31] ^= (byte)(v45 >> 24);
        }
    }

    static void F3(int i)
    {
        unchecked
        {
            int v47 = I[(i * 5 + 5) & 7];
            uint v48 = U[(i * 1 + 5) & 7];
            long v49 = L[(i * 3 + 0) & 7];
            ulong v50 = W[(i * 5 + 6) & 7];
            ushort v51 = H[(i * 3 + 0) & 7];
            byte v52 = B[(i * 3 + 6) & 7];
            short v53 = S[(i * 5 + 6) & 7];
            uint v54 = (uint)(I[(i * 3 + 7) & 7] * 7);
            ulong v55 = ((ulong)5 * 257 + (((ulong)128 << 16) | ((ulong)(byte)v48 << 24))) * 3;
            uint v56 = ((uint)v55 * 3 + (uint)v51) * 3;
            int v57 = ~(int)v53 & (int)v51;
            uint v58 = ~(uint)v49 & (uint)v49;
            bytes[(i + 31) & 31] ^= (byte)(v58 >> 16);
            int v59 = v57 + (int)5;
            ulong v60 = (ulong)v48 - (ulong)v59;
            uint v61 = ((uint)1488);
            ints[(i + 20) & 7] += (int)v61;
            int v62 = ((int)(ushort)v53) | ((int)(ushort)v60 << 16);
            uint v63 = ((uint)(byte)v60 << 8) | ((uint)(ushort)v53 << 16);
            longs[(i + 30) & 3] ^= (long)v58;
            bytes[(i + 14) & 31] ^= (byte)(v61 >> 16);
            longs[(i + 7) & 3] ^= (long)v62;
            bytes[(i + 29) & 31] ^= (byte)(v57 >> 0);
        }
    }

    static void F4(int i)
    {
        unchecked
        {
            int v64 = I[(i * 1 + 6) & 7];
            uint v65 = U[(i * 7 + 3) & 7];
            long v66 = L[(i * 3 + 0) & 7];
            ulong v67 = W[(i * 5 + 4) & 7];
            ushort v68 = H[(i * 1 + 3) & 7];
            byte v69 = B[(i * 3 + 3) & 7];
            short v70 = S[(i * 3 + 2) & 7];
            long v71 = (long)(I[(i * 3 + 5) & 7] * 7);
            uint v72 = ((uint)v64 * 3 + (uint)v68) * 3;
            long v73 = ((long)5) | ((long)5 << 32) | ((long)32768 << 48);
            bytes[(i + 23) & 31] ^= (byte)(v73 >> 8);
            long v74 = ((long)65535) | ((long)(byte)v67 << 16) | ((long)5 << 24) | ((long)(ushort)v72 << 48);
            int v75 = ~(int)5 & (int)v73;
            bytes[(i + 3) & 31] ^= (byte)(v75 >> 24);
            uint v76 = ((uint)v74 * 10 + (uint)v75) * 31;
            int v77 = ((int)(ushort)v64) | ((int)(ushort)v75 << 16);
            bytes[(i + 5) & 31] = (byte)(v77 >> 16);
            bytes[(i + 17) & 31] ^= (byte)(v72 >> 8);
            bytes[(i + 11) & 31] ^= (byte)(v72 >> 8);
            ints[(i + 2) & 7] += (int)v74;
            bytes[(i + 4) & 31] ^= (byte)(v75 >> 16);
        }
    }

    static void F5(int i)
    {
        unchecked
        {
            int v78 = I[(i * 5 + 3) & 7];
            uint v79 = U[(i * 7 + 5) & 7];
            long v80 = L[(i * 5 + 1) & 7];
            ulong v81 = W[(i * 3 + 1) & 7];
            ushort v82 = H[(i * 3 + 3) & 7];
            byte v83 = B[(i * 5 + 6) & 7];
            short v84 = S[(i * 5 + 4) & 7];
            long v85 = (long)(I[(i * 3 + 1) & 7] * 7);
            uint v86 = (uint)v83 != (uint)v85 + (((uint)(ushort)v81) | ((uint)(byte)v84 << 24)) ? (uint)v83 : (uint)v85 + (uint)v84;
            ints[(i + 19) & 7] += (int)v86;
            uint v87 = (uint)v84 + (((uint)255) | ((uint)1488 << 16));
            uint v88 = (uint)v85 + (((uint)(byte)v87) | ((uint)5 << 8) | ((uint)65535 << 16));
            ulong v89 = ~(ulong)v86 & (ulong)v86;
            ints[(i + 11) & 7] += (int)v89;
            bytes[(i + 2) & 31] ^= (byte)(v89 >> 8);
            ints[(i + 10) & 7] += (int)v89;
            longs[(i + 13) & 3] ^= (long)v86;
        }
    }

    static void F6(int i)
    {
        unchecked
        {
            int v90 = I[(i * 5 + 4) & 7];
            uint v91 = U[(i * 7 + 3) & 7];
            long v92 = L[(i * 1 + 5) & 7];
            ulong v93 = W[(i * 5 + 5) & 7];
            ushort v94 = H[(i * 3 + 7) & 7];
            byte v95 = B[(i * 5 + 2) & 7];
            short v96 = S[(i * 1 + 0) & 7];
            int v97 = (int)(I[(i * 3 + 7) & 7] * 7);
            int v98 = ((int)(byte)v94) | ((int)5 << 8) | ((int)(ushort)v97 << 16);
            bytes[(i + 29) & 31] ^= (byte)(v98 >> 0);
            long v99 = (long)v95 - (((long)1488) | ((long)(byte)v97 << 16) | ((long)(ushort)v97 << 48));
            long v100 = ((long)(ushort)v92 << 48);
            long v101 = ((long)(ushort)v100) | ((long)(ushort)v90 << 16) | ((long)32768 << 32) | ((long)(byte)v94 << 48);
            bytes[(i + 23) & 31] ^= (byte)(v101 >> 32);
            uint v102 = ((uint)255) | ((uint)(byte)v101 << 16) | ((uint)(byte)v96 << 24);
            bytes[(i + 20) & 31] ^= (byte)(v102 >> 24);
            uint v103 = v102 - v102;
            bytes[(i + 16) & 31] ^= (byte)(v103 >> 24);
            uint v104 = ((uint)(byte)v97) | ((uint)1 << 16);
            bytes[(i + 18) & 31] ^= (byte)(v101 >> 32);
            bytes[(i + 25) & 31] ^= (byte)(v98 >> 0);
            bytes[(i + 28) & 31] ^= (byte)(v102 >> 16);
        }
    }

    static void F7(int i)
    {
        unchecked
        {
            int v105 = I[(i * 5 + 5) & 7];
            uint v106 = U[(i * 3 + 2) & 7];
            long v107 = L[(i * 3 + 1) & 7];
            ulong v108 = W[(i * 1 + 3) & 7];
            ushort v109 = H[(i * 3 + 5) & 7];
            byte v110 = B[(i * 7 + 4) & 7];
            short v111 = S[(i * 3 + 0) & 7];
            uint v112 = (uint)(I[(i * 3 + 2) & 7] * 7);
            long v113 = ((long)(ushort)v110) | ((long)(ushort)v111 << 16) | ((long)(ushort)v108 << 32) | ((long)1 << 48);
            bytes[(i + 2) & 31] ^= (byte)(v113 >> 16);
            ulong v114 = ((ulong)(ushort)v112) | ((ulong)(ushort)v113 << 16);
            long v115 = ~(long)v112 & v113;
            longs[(i + 16) & 3] ^= (long)v115;
            uint v116 = ((uint)255 * 31 + (((uint)(ushort)v105) | ((uint)(ushort)v108 << 16))) * 31;
            int v117 = ~(int)v109 & (int)v114;
            bytes[(i + 2) & 31] ^= (byte)(v117 >> 24);
            long v118 = (v115 * 31 + (((long)128 << 40) | ((long)(ushort)v115 << 48))) * 31;
            ulong v119 = (ulong)v106 + (ulong)v117;
            ulong v120 = ((ulong)(ushort)v114) | ((ulong)(ushort)v105 << 32) | ((ulong)(byte)v115 << 48);
            longs[(i + 18) & 3] ^= (long)v120;
            bytes[(i + 14) & 31] ^= (byte)(v117 >> 0);
            bytes[(i + 29) & 31] ^= (byte)(v118 >> 8);
            ints[(i + 10) & 7] += (int)v114;
            bytes[(i + 24) & 31] ^= (byte)(v113 >> 56);
            ints[(i + 1) & 7] += (int)v115;
        }
    }

    static void F8(int i)
    {
        unchecked
        {
            int v121 = I[(i * 3 + 7) & 7];
            uint v122 = U[(i * 7 + 4) & 7];
            long v123 = L[(i * 3 + 6) & 7];
            ulong v124 = W[(i * 5 + 0) & 7];
            ushort v125 = H[(i * 3 + 6) & 7];
            byte v126 = B[(i * 3 + 6) & 7];
            short v127 = S[(i * 3 + 7) & 7];
            long v128 = (long)(I[(i * 3 + 5) & 7] * 7);
            uint v129 = (uint)v123 - (((uint)32768) | ((uint)(ushort)v124 << 16));
            ints[(i + 12) & 7] += (int)v129;
            long v130 = ((long)(ushort)v126) | ((long)(byte)v122 << 16) | ((long)(byte)v129 << 24) | ((long)(byte)v129 << 32) | ((long)5 << 40) | ((long)(ushort)v122 << 48);
            ulong v131 = ((ulong)(ushort)v126) | ((ulong)1488 << 16) | ((ulong)1 << 32) | ((ulong)(ushort)v125 << 48);
            int v132 = ((int)255) | ((int)255 << 16);
            bytes[(i + 14) & 31] ^= (byte)(v132 >> 0);
            long v133 = ~v123 ^ v130;
            longs[(i + 31) & 3] ^= (long)v133;
            bytes[(i + 28) & 31] ^= (byte)(v130 >> 40);
            ints[(i + 8) & 7] += (int)v133;
            bytes[(i + 13) & 31] ^= (byte)(v133 >> 56);
            bytes[(i + 13) & 31] ^= (byte)(v131 >> 56);
        }
    }

    static void F9(int i)
    {
        unchecked
        {
            int v134 = I[(i * 3 + 1) & 7];
            uint v135 = U[(i * 5 + 4) & 7];
            long v136 = L[(i * 3 + 6) & 7];
            ulong v137 = W[(i * 1 + 3) & 7];
            ushort v138 = H[(i * 3 + 7) & 7];
            byte v139 = B[(i * 3 + 4) & 7];
            short v140 = S[(i * 7 + 6) & 7];
            long v141 = (long)(I[(i * 3 + 0) & 7] * 7);
            long v142 = ((long)1) | ((long)(ushort)v135 << 16) | ((long)(ushort)v135 << 32) | ((long)(ushort)v138 << 48);
            ulong v143 = (ulong)v142 + (((ulong)255) | ((ulong)(byte)v142 << 16) | ((ulong)(ushort)v139 << 32) | ((ulong)1488 << 48));
            bytes[(i + 23) & 31] ^= (byte)(v143 >> 8);
            uint v144 = (uint)v137 <= (uint)v142 + (((uint)1 << 16)) ? (uint)1 : (uint)5 + (uint)v142;
            bytes[(i + 7) & 31] ^= (byte)(v144 >> 0);
            long v145 = ((long)65535) | ((long)(ushort)v134 << 16) | ((long)(byte)v142 << 32) | ((long)(byte)v142 << 40) | ((long)(byte)v143 << 48) | ((long)(byte)v141 << 56);
            uint v146 = ((uint)(byte)v140) | ((uint)65535 << 16);
            bytes[(i + 8) & 31] ^= (byte)(v143 >> 16);
            bytes[(i + 8) & 31] ^= (byte)(v146 >> 8);
            bytes[(i + 4) & 31] ^= (byte)(v145 >> 40);
            bytes[(i + 3) & 31] ^= (byte)(v146 >> 24);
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
        for (int i = 0; i < 12; i++) F8(i);
        Show();
        for (int i = 0; i < 12; i++) F9(i);
        Show();
    }
}
