using System;

class Program
{
    static readonly int[] I = { 906024450, 322930768, 90, -482636465, -57499, 892670098, 68644, -4022 };
    static readonly uint[] U = { 35877u, 764916563u, 3642155667u, 926778885u, 785019406u, 249u, 4184558751u, 4294924159u };
    static readonly long[] L = { -1581073064L, -8869L, 69552L, -6604768807845263134L, -6139416137519209493L, 238L, 4294966946L, 35171L };
    static readonly ulong[] W = { 65739UL, 4567341173778885527UL, 65134UL, 11822402297594185118UL, 16768334528473254711UL, 18446744071646622239UL, 10496775569649378074UL, 18446744073709547849UL };
    static readonly ushort[] H = { 125, 211, 60369, 65280, 33230, 114, 32107, 32 };
    static readonly byte[] B = { 67, 231, 94, 105, 114, 108, 150, 99 };
    static readonly short[] S = { 3, 293, -20560, 920, -26909, 11645, 22781, -423 };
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
            int v0 = I[(i * 3 + 6) & 7];
            uint v1 = U[(i * 7 + 7) & 7];
            long v2 = L[(i * 7 + 6) & 7];
            ulong v3 = W[(i * 7 + 1) & 7];
            ushort v4 = H[(i * 7 + 1) & 7];
            byte v5 = B[(i * 1 + 4) & 7];
            short v6 = S[(i * 5 + 6) & 7];
            uint v7 = (uint)(I[(i * 3 + 7) & 7] * 7);
            long v8 = v2 + v2;
            ints[(i + 5) & 7] += (int)v8;
            ulong v9 = ~v3 | (ulong)v0;
            ints[(i + 1) & 7] += (int)v9;
            ulong v10 = ((ulong)255) | ((ulong)(byte)v9 << 40) | ((ulong)(byte)v5 << 48);
            bytes[(i + 27) & 31] = (byte)(v10 >> 40);
            long v11 = (long)v9 + (((long)(ushort)v0) | ((long)32768 << 16) | ((long)32768 << 32) | ((long)1 << 48));
            ulong v12 = ((ulong)(ushort)v8 << 16) | ((ulong)(byte)v3 << 48) | ((ulong)5 << 56);
            bytes[(i + 8) & 31] ^= (byte)(v12 >> 0);
            int v13 = ((int)(ushort)v8 << 16);
            bytes[(i + 13) & 31] ^= (byte)(v13 >> 0);
            long v14 = v8 + (((long)(byte)v2) | ((long)1 << 16) | ((long)1 << 32) | ((long)(ushort)v7 << 48));
            bytes[(i + 8) & 31] ^= (byte)(v14 >> 8);
            int v15 = ~(int)v12 | (int)v3;
            int v16 = ((int)(byte)v14) | ((int)(byte)v13 << 8);
            bytes[(i + 21) & 31] = (byte)(v14 >> 32);
            bytes[(i + 15) & 31] ^= (byte)(v14 >> 24);
            bytes[(i + 23) & 31] ^= (byte)(v8 >> 16);
        }
    }

    static void F1(int i)
    {
        unchecked
        {
            int v17 = I[(i * 1 + 5) & 7];
            uint v18 = U[(i * 7 + 4) & 7];
            long v19 = L[(i * 1 + 2) & 7];
            ulong v20 = W[(i * 3 + 4) & 7];
            ushort v21 = H[(i * 3 + 4) & 7];
            byte v22 = B[(i * 7 + 7) & 7];
            short v23 = S[(i * 5 + 0) & 7];
            long v24 = (long)(I[(i * 3 + 1) & 7] * 7);
            long v25 = ((long)v23 * 3 + (((long)(ushort)v23) | ((long)5 << 16) | ((long)(ushort)v24 << 32) | ((long)1 << 48) | ((long)(byte)v20 << 56))) * 31;
            bytes[(i + 13) & 31] ^= (byte)(v25 >> 48);
            uint v26 = ((uint)1488);
            uint v27 = ~(uint)v24 & (uint)v21;
            ints[(i + 28) & 7] += (int)v27;
            long v28 = ((long)(ushort)v26) | ((long)(byte)v21 << 32) | ((long)1 << 40) | ((long)(byte)v19 << 56);
            uint v29 = (uint)65536 + (uint)v19;
            long v30 = (long)v26 <= (long)v17 + (long)v26 ? v28 : (long)v27 + v28;
            bytes[(i + 2) & 31] ^= (byte)(v30 >> 40);
            ulong v31 = ((ulong)(ushort)v21) | ((ulong)(ushort)v19 << 32) | ((ulong)128 << 48) | ((ulong)5 << 56);
            int v32 = (int)v29 + (int)v29;
            bytes[(i + 10) & 31] ^= (byte)(v32 >> 0);
            bytes[(i + 24) & 31] ^= (byte)(v27 >> 16);
            bytes[(i + 26) & 31] = (byte)(v27 >> 8);
            ints[(i + 0) & 7] += (int)v30;
            bytes[(i + 25) & 31] ^= (byte)(v25 >> 16);
        }
    }

    static void F2(int i)
    {
        unchecked
        {
            int v33 = I[(i * 3 + 3) & 7];
            uint v34 = U[(i * 7 + 2) & 7];
            long v35 = L[(i * 5 + 6) & 7];
            ulong v36 = W[(i * 3 + 0) & 7];
            ushort v37 = H[(i * 3 + 5) & 7];
            byte v38 = B[(i * 3 + 2) & 7];
            short v39 = S[(i * 5 + 6) & 7];
            uint v40 = (uint)(I[(i * 3 + 3) & 7] * 7);
            int v41 = (int)v39 - (((int)5) | ((int)128 << 8) | ((int)255 << 16) | ((int)128 << 24));
            ulong v42 = ~(ulong)v38 & v36;
            uint v43 = (uint)v38;
            bytes[(i + 23) & 31] ^= (byte)(v43 >> 0);
            ulong v44 = (ulong)v40 < (ulong)v40 + (ulong)255 ? v42 : (ulong)v37 + (ulong)65535;
            long v45 = ((long)(byte)v35 << 8) | ((long)1488 << 16);
            bytes[(i + 1) & 31] = (byte)(v45 >> 24);
            ulong v46 = ((ulong)65535 << 16) | ((ulong)(byte)v35 << 32) | ((ulong)128 << 40);
            int v47 = ((int)v45 * 3 + (((int)(byte)v34) | ((int)5 << 8) | ((int)255 << 16))) * 31;
            longs[(i + 31) & 3] ^= (long)v47;
            long v48 = (long)v44 <= (long)v44 + (long)5 ? (long)v36 : (long)v44 + v45;
            bytes[(i + 9) & 31] ^= (byte)(v48 >> 48);
            ulong v49 = ((ulong)(ushort)v39) | ((ulong)(ushort)v41 << 16) | ((ulong)(ushort)v46 << 32) | ((ulong)(ushort)v41 << 48);
            bytes[(i + 3) & 31] ^= (byte)(v49 >> 40);
            ints[(i + 29) & 7] += (int)v43;
            bytes[(i + 27) & 31] ^= (byte)(v49 >> 48);
            ints[(i + 0) & 7] += (int)v41;
            bytes[(i + 15) & 31] ^= (byte)(v41 >> 24);
            bytes[(i + 29) & 31] ^= (byte)(v48 >> 56);
        }
    }

    static void F3(int i)
    {
        unchecked
        {
            int v50 = I[(i * 5 + 6) & 7];
            uint v51 = U[(i * 7 + 5) & 7];
            long v52 = L[(i * 3 + 7) & 7];
            ulong v53 = W[(i * 3 + 0) & 7];
            ushort v54 = H[(i * 7 + 3) & 7];
            byte v55 = B[(i * 1 + 0) & 7];
            short v56 = S[(i * 3 + 4) & 7];
            long v57 = (long)(I[(i * 3 + 3) & 7] * 7);
            ulong v58 = ((ulong)255) | ((ulong)(ushort)v50 << 16) | ((ulong)(byte)v56 << 32) | ((ulong)(byte)v51 << 40) | ((ulong)1 << 48);
            bytes[(i + 29) & 31] ^= (byte)(v58 >> 0);
            uint v59 = ((uint)(ushort)v57 << 16);
            ulong v60 = (ulong)v59 + (((ulong)255 << 8) | ((ulong)(byte)v51 << 32) | ((ulong)(byte)v58 << 40));
            ulong v61 = v53 + (ulong)v55;
            uint v62 = ((uint)5) | ((uint)(ushort)v52 << 16);
            uint v63 = ((uint)5 * 31 + (uint)v61) * 31;
            int v64 = (int)70000 > (int)v60 + (((int)(ushort)v54) | ((int)(ushort)v56 << 16)) ? (int)v61 : (int)v60 + (int)v62;
            bytes[(i + 9) & 31] ^= (byte)(v64 >> 0);
            long v65 = ((long)255) | ((long)5 << 16) | ((long)(byte)v55 << 24) | ((long)(ushort)v52 << 32) | ((long)5 << 48);
            ints[(i + 15) & 7] += (int)v65;
            bytes[(i + 1) & 31] = (byte)(v64 >> 16);
            ints[(i + 3) & 7] += (int)v62;
        }
    }

    static void F4(int i)
    {
        unchecked
        {
            int v66 = I[(i * 7 + 5) & 7];
            uint v67 = U[(i * 5 + 0) & 7];
            long v68 = L[(i * 5 + 6) & 7];
            ulong v69 = W[(i * 1 + 2) & 7];
            ushort v70 = H[(i * 3 + 6) & 7];
            byte v71 = B[(i * 3 + 2) & 7];
            short v72 = S[(i * 5 + 7) & 7];
            uint v73 = (uint)(I[(i * 3 + 3) & 7] * 7);
            long v74 = ((long)255) | ((long)(byte)v68 << 8) | ((long)1488 << 16) | ((long)65535 << 32);
            int v75 = (int)v72 < (int)v67 + (((int)(ushort)v74) | ((int)5 << 16)) ? (int)v73 : (int)v68 + (int)v73;
            long v76 = (long)v72 + v74;
            bytes[(i + 31) & 31] = (byte)(v76 >> 32);
            uint v77 = v73 + (uint)65536;
            bytes[(i + 2) & 31] ^= (byte)(v77 >> 8);
            uint v78 = (uint)v75 + v77;
            bytes[(i + 12) & 31] ^= (byte)(v74 >> 16);
            bytes[(i + 15) & 31] ^= (byte)(v76 >> 40);
            bytes[(i + 8) & 31] ^= (byte)(v75 >> 24);
        }
    }

    static void F5(int i)
    {
        unchecked
        {
            int v79 = I[(i * 1 + 2) & 7];
            uint v80 = U[(i * 1 + 3) & 7];
            long v81 = L[(i * 7 + 0) & 7];
            ulong v82 = W[(i * 3 + 5) & 7];
            ushort v83 = H[(i * 7 + 3) & 7];
            byte v84 = B[(i * 1 + 1) & 7];
            short v85 = S[(i * 7 + 5) & 7];
            long v86 = (long)(I[(i * 3 + 6) & 7] * 7);
            int v87 = ((int)1488) | ((int)65535 << 16);
            int v88 = ~v87 ^ (int)255;
            long v89 = (long)v83 != (long)v88 + (long)5 ? v86 : v81 + (long)v82;
            long v90 = (v89 * 257 + (((long)(byte)v79) | ((long)(byte)v83 << 8))) * 31;
            ints[(i + 9) & 7] += (int)v90;
            uint v91 = (uint)v87 + (uint)v86;
            bytes[(i + 27) & 31] ^= (byte)(v91 >> 24);
            uint v92 = (uint)v85 + (((uint)(byte)v81) | ((uint)5 << 16) | ((uint)1 << 24));
            int v93 = (int)v82 + (((int)1488));
            uint v94 = ((uint)(byte)v87) | ((uint)(byte)v91 << 16);
            bytes[(i + 15) & 31] ^= (byte)(v94 >> 0);
            bytes[(i + 30) & 31] ^= (byte)(v94 >> 0);
            bytes[(i + 26) & 31] ^= (byte)(v94 >> 8);
            bytes[(i + 16) & 31] ^= (byte)(v88 >> 0);
        }
    }

    static void F6(int i)
    {
        unchecked
        {
            int v95 = I[(i * 1 + 7) & 7];
            uint v96 = U[(i * 1 + 0) & 7];
            long v97 = L[(i * 1 + 4) & 7];
            ulong v98 = W[(i * 7 + 3) & 7];
            ushort v99 = H[(i * 7 + 2) & 7];
            byte v100 = B[(i * 7 + 6) & 7];
            short v101 = S[(i * 3 + 4) & 7];
            uint v102 = (uint)(I[(i * 3 + 1) & 7] * 7);
            ulong v103 = (ulong)v100 > (ulong)v101 + (ulong)v101 ? (ulong)v101 : (ulong)v96 + (ulong)v102;
            bytes[(i + 29) & 31] ^= (byte)(v103 >> 56);
            ulong v104 = (ulong)v101 + (ulong)65535;
            uint v105 = (uint)70000 > (uint)v104 + (uint)v103 ? (uint)v95 : (uint)v97 + (uint)v103;
            int v106 = ((int)v102 * 257 + (((int)(ushort)v103) | ((int)(ushort)v96 << 16))) * 3;
            bytes[(i + 10) & 31] ^= (byte)(v106 >> 8);
            uint v107 = ((uint)1) | ((uint)(ushort)v99 << 16);
            ints[(i + 17) & 7] += (int)v107;
            bytes[(i + 27) & 31] ^= (byte)(v104 >> 24);
            bytes[(i + 10) & 31] ^= (byte)(v107 >> 8);
            ints[(i + 26) & 7] += (int)v105;
            ints[(i + 13) & 7] += (int)v104;
        }
    }

    static void F7(int i)
    {
        unchecked
        {
            int v108 = I[(i * 3 + 1) & 7];
            uint v109 = U[(i * 1 + 0) & 7];
            long v110 = L[(i * 1 + 6) & 7];
            ulong v111 = W[(i * 3 + 1) & 7];
            ushort v112 = H[(i * 1 + 6) & 7];
            byte v113 = B[(i * 5 + 3) & 7];
            short v114 = S[(i * 5 + 7) & 7];
            long v115 = (long)(I[(i * 3 + 4) & 7] * 7);
            long v116 = ((long)v109 * 257 + (long)70000) * 3;
            bytes[(i + 21) & 31] ^= (byte)(v116 >> 24);
            ulong v117 = ((ulong)(ushort)v114) | ((ulong)(ushort)v112 << 16) | ((ulong)1488 << 48);
            uint v118 = (uint)v117 > (uint)v114 + (((uint)32768) | ((uint)(ushort)v111 << 16)) ? (uint)v115 : (uint)v112 + (uint)v110;
            int v119 = ((int)5 << 16);
            longs[(i + 23) & 3] ^= (long)v119;
            ulong v120 = v111 + (((ulong)(ushort)v110) | ((ulong)(ushort)v110 << 16) | ((ulong)(ushort)v111 << 32) | ((ulong)(byte)v114 << 48));
            long v121 = ((long)(ushort)v119) | ((long)(ushort)v120 << 16) | ((long)65535 << 32) | ((long)(ushort)v115 << 48);
            bytes[(i + 31) & 31] ^= (byte)(v121 >> 32);
            bytes[(i + 26) & 31] ^= (byte)(v116 >> 0);
            bytes[(i + 3) & 31] ^= (byte)(v121 >> 48);
            bytes[(i + 2) & 31] = (byte)(v120 >> 40);
            longs[(i + 28) & 3] ^= (long)v119;
            bytes[(i + 10) & 31] ^= (byte)(v117 >> 8);
        }
    }

    static void F8(int i)
    {
        unchecked
        {
            int v122 = I[(i * 5 + 2) & 7];
            uint v123 = U[(i * 1 + 4) & 7];
            long v124 = L[(i * 5 + 0) & 7];
            ulong v125 = W[(i * 7 + 6) & 7];
            ushort v126 = H[(i * 5 + 7) & 7];
            byte v127 = B[(i * 3 + 4) & 7];
            short v128 = S[(i * 5 + 5) & 7];
            long v129 = (long)(I[(i * 3 + 5) & 7] * 7);
            int v130 = ((int)5 << 16);
            int v131 = ~(int)v124 | (int)v123;
            bytes[(i + 27) & 31] = (byte)(v131 >> 16);
            uint v132 = v123 == (uint)v130 + (uint)v131 ? (uint)v131 : (uint)v131 + (uint)v129;
            bytes[(i + 9) & 31] ^= (byte)(v132 >> 8);
            bytes[(i + 9) & 31] ^= (byte)(v131 >> 8);
            bytes[(i + 13) & 31] ^= (byte)(v132 >> 16);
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
    }
}
