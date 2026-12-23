using System;

class Program
{
    static readonly int[] I = { -11295, -16715, -66582, 1445351468, -66294, -12147, 293, 65166 };
    static readonly uint[] U = { 4294953306u, 1083827070u, 65003u, 4294940802u, 1880310428u, 59380u, 4294904228u, 4294919296u };
    static readonly long[] L = { 8936292407435505977L, 274L, 5229708001596733323L, 220L, 186L, -7433715092672033830L, 65398L, 35547L };
    static readonly ulong[] W = { 18446744072381240132UL, 12038790854536712547UL, 9UL, 65341UL, 65600UL, 65290UL, 18446744073709533448UL, 8283831720392392565UL };
    static readonly ushort[] H = { 49212, 20270, 42639, 25704, 37224, 410, 63385, 38012 };
    static readonly byte[] B = { 236, 201, 50, 38, 48, 91, 12, 25 };
    static readonly short[] S = { 399, 17296, 18939, -23331, 154, 25304, 255, 20233 };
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
            int v0 = I[(i * 7 + 6) & 7];
            uint v1 = U[(i * 1 + 5) & 7];
            long v2 = L[(i * 7 + 7) & 7];
            ulong v3 = W[(i * 3 + 3) & 7];
            ushort v4 = H[(i * 5 + 4) & 7];
            byte v5 = B[(i * 5 + 2) & 7];
            short v6 = S[(i * 3 + 4) & 7];
            uint v7 = (uint)(I[(i * 3 + 0) & 7] * 7);
            long v8 = ((long)5) | ((long)(ushort)v3 << 32) | ((long)(ushort)v6 << 48);
            uint v9 = ((uint)65535);
            ulong v10 = ~(ulong)v8 | (ulong)v8;
            ulong v11 = ~(ulong)v7 & (ulong)65536;
            bytes[(i + 15) & 31] ^= (byte)(v11 >> 24);
            ulong v12 = ((ulong)(byte)v1 << 8) | ((ulong)(byte)v8 << 16) | ((ulong)128 << 24) | ((ulong)(ushort)v7 << 32) | ((ulong)(ushort)v4 << 48);
            bytes[(i + 12) & 31] ^= (byte)(v12 >> 32);
            ulong v13 = (ulong)v6 + (((ulong)1) | ((ulong)(ushort)v6 << 16) | ((ulong)(ushort)v7 << 32) | ((ulong)255 << 48));
            longs[(i + 23) & 3] ^= (long)v13;
            int v14 = ((int)(byte)v5 << 8) | ((int)(ushort)v13 << 16);
            ints[(i + 16) & 7] += (int)v14;
            int v15 = (int)65535 - v14;
            bytes[(i + 8) & 31] ^= (byte)(v15 >> 16);
            long v16 = ((long)(byte)v9) | ((long)(byte)v8 << 32) | ((long)128 << 40) | ((long)128 << 48) | ((long)1 << 56);
            bytes[(i + 15) & 31] = (byte)(v16 >> 8);
            ints[(i + 15) & 7] += (int)v12;
            bytes[(i + 16) & 31] ^= (byte)(v15 >> 24);
            bytes[(i + 1) & 31] ^= (byte)(v15 >> 8);
            longs[(i + 9) & 3] ^= (long)v15;
        }
    }

    static void F1(int i)
    {
        unchecked
        {
            int v17 = I[(i * 3 + 3) & 7];
            uint v18 = U[(i * 7 + 7) & 7];
            long v19 = L[(i * 1 + 1) & 7];
            ulong v20 = W[(i * 5 + 0) & 7];
            ushort v21 = H[(i * 1 + 7) & 7];
            byte v22 = B[(i * 3 + 0) & 7];
            short v23 = S[(i * 5 + 1) & 7];
            uint v24 = (uint)(I[(i * 3 + 7) & 7] * 7);
            ulong v25 = (ulong)v23 - (ulong)v21;
            uint v26 = ((uint)(ushort)v19) | ((uint)255 << 16);
            long v27 = (long)v25 == (long)v17 + (((long)(ushort)v18) | ((long)(ushort)v23 << 16) | ((long)(ushort)v22 << 32)) ? (long)v24 : (long)255 + (long)v23;
            bytes[(i + 7) & 31] ^= (byte)(v27 >> 0);
            bytes[(i + 18) & 31] ^= (byte)(v25 >> 16);
            bytes[(i + 6) & 31] ^= (byte)(v26 >> 24);
            longs[(i + 19) & 3] ^= (long)v27;
        }
    }

    static void F2(int i)
    {
        unchecked
        {
            int v28 = I[(i * 1 + 6) & 7];
            uint v29 = U[(i * 7 + 4) & 7];
            long v30 = L[(i * 1 + 1) & 7];
            ulong v31 = W[(i * 1 + 3) & 7];
            ushort v32 = H[(i * 7 + 4) & 7];
            byte v33 = B[(i * 5 + 4) & 7];
            short v34 = S[(i * 7 + 4) & 7];
            long v35 = (long)(I[(i * 3 + 5) & 7] * 7);
            uint v36 = (uint)5 != (uint)v33 + (((uint)5 << 16)) ? (uint)v32 : (uint)v35 + (uint)v28;
            int v37 = (int)v33 - (((int)255) | ((int)255 << 8));
            bytes[(i + 11) & 31] ^= (byte)(v37 >> 0);
            uint v38 = (uint)v34 < (uint)v34 + (((uint)1) | ((uint)(byte)v28 << 24)) ? (uint)v34 : (uint)v34 + (uint)v35;
            bytes[(i + 12) & 31] ^= (byte)(v38 >> 0);
            int v39 = (int)v38 + (((int)32768));
            bytes[(i + 3) & 31] ^= (byte)(v39 >> 24);
            bytes[(i + 7) & 31] ^= (byte)(v39 >> 16);
            longs[(i + 8) & 3] ^= (long)v36;
            longs[(i + 22) & 3] ^= (long)v37;
            bytes[(i + 28) & 31] ^= (byte)(v38 >> 24);
        }
    }

    static void F3(int i)
    {
        unchecked
        {
            int v40 = I[(i * 7 + 5) & 7];
            uint v41 = U[(i * 1 + 2) & 7];
            long v42 = L[(i * 1 + 4) & 7];
            ulong v43 = W[(i * 7 + 4) & 7];
            ushort v44 = H[(i * 5 + 5) & 7];
            byte v45 = B[(i * 5 + 3) & 7];
            short v46 = S[(i * 1 + 6) & 7];
            uint v47 = (uint)(I[(i * 3 + 4) & 7] * 7);
            ulong v48 = ((ulong)1488) | ((ulong)(ushort)v41 << 16) | ((ulong)65535 << 32) | ((ulong)(ushort)v47 << 48);
            ints[(i + 10) & 7] += (int)v48;
            long v49 = ((long)(ushort)v47) | ((long)(ushort)v40 << 16) | ((long)255 << 48);
            long v50 = ((long)(byte)v43 << 16) | ((long)1 << 24) | ((long)1488 << 48);
            ints[(i + 11) & 7] += (int)v50;
            uint v51 = ((uint)255);
            long v52 = ~v50 ^ v50;
            int v53 = ((int)1488) | ((int)(ushort)v51 << 16);
            int v54 = ((int)v51 * 3 + (((int)(ushort)v41))) * 31;
            ulong v55 = ((ulong)(ushort)v41 << 16) | ((ulong)(byte)v41 << 48) | ((ulong)(byte)v50 << 56);
            ints[(i + 9) & 7] += (int)v50;
            bytes[(i + 16) & 31] ^= (byte)(v49 >> 40);
            bytes[(i + 24) & 31] ^= (byte)(v48 >> 40);
        }
    }

    static void F4(int i)
    {
        unchecked
        {
            int v56 = I[(i * 5 + 2) & 7];
            uint v57 = U[(i * 5 + 0) & 7];
            long v58 = L[(i * 1 + 4) & 7];
            ulong v59 = W[(i * 1 + 3) & 7];
            ushort v60 = H[(i * 5 + 3) & 7];
            byte v61 = B[(i * 7 + 4) & 7];
            short v62 = S[(i * 7 + 0) & 7];
            long v63 = (long)(I[(i * 3 + 7) & 7] * 7);
            long v64 = (long)65535 + (long)v60;
            ulong v65 = (ulong)v57 + v59;
            longs[(i + 5) & 3] ^= (long)v65;
            ulong v66 = (ulong)65536 - (((ulong)(ushort)v60) | ((ulong)65535 << 16) | ((ulong)(ushort)v58 << 32));
            long v67 = ((long)65535) | ((long)(byte)v58 << 16) | ((long)(byte)v62 << 32) | ((long)255 << 40) | ((long)1 << 48);
            bytes[(i + 28) & 31] = (byte)(v64 >> 40);
            bytes[(i + 17) & 31] ^= (byte)(v65 >> 0);
        }
    }

    static void F5(int i)
    {
        unchecked
        {
            int v68 = I[(i * 7 + 7) & 7];
            uint v69 = U[(i * 3 + 0) & 7];
            long v70 = L[(i * 5 + 7) & 7];
            ulong v71 = W[(i * 5 + 0) & 7];
            ushort v72 = H[(i * 5 + 2) & 7];
            byte v73 = B[(i * 1 + 1) & 7];
            short v74 = S[(i * 3 + 4) & 7];
            uint v75 = (uint)(I[(i * 3 + 2) & 7] * 7);
            ulong v76 = (ulong)v68 == v71 + (ulong)v74 ? (ulong)v75 : (ulong)v74 + (ulong)65535;
            bytes[(i + 30) & 31] = (byte)(v76 >> 16);
            uint v77 = ~(uint)v73 | (uint)v70;
            long v78 = ((long)v76 * 257 + (((long)(ushort)v70) | ((long)255 << 16) | ((long)(byte)v68 << 24) | ((long)(ushort)v76 << 48))) * 3;
            ulong v79 = ((ulong)32768 << 16) | ((ulong)(byte)v73 << 32) | ((ulong)(byte)v72 << 40) | ((ulong)(ushort)v71 << 48);
            int v80 = ((int)5) | ((int)5 << 16);
            ints[(i + 19) & 7] += (int)v80;
            bytes[(i + 31) & 31] ^= (byte)(v76 >> 24);
            ints[(i + 28) & 7] += (int)v79;
            bytes[(i + 5) & 31] ^= (byte)(v77 >> 24);
            bytes[(i + 3) & 31] ^= (byte)(v78 >> 48);
        }
    }

    static void F6(int i)
    {
        unchecked
        {
            int v81 = I[(i * 3 + 3) & 7];
            uint v82 = U[(i * 1 + 6) & 7];
            long v83 = L[(i * 7 + 0) & 7];
            ulong v84 = W[(i * 3 + 1) & 7];
            ushort v85 = H[(i * 3 + 0) & 7];
            byte v86 = B[(i * 7 + 4) & 7];
            short v87 = S[(i * 7 + 6) & 7];
            int v88 = (int)(I[(i * 3 + 4) & 7] * 7);
            long v89 = ~(long)v84 | (long)v84;
            long v90 = (long)v87 + (((long)255) | ((long)(ushort)v86 << 16) | ((long)(byte)v87 << 48));
            bytes[(i + 18) & 31] ^= (byte)(v90 >> 0);
            long v91 = ~v89 | (long)v88;
            bytes[(i + 2) & 31] ^= (byte)(v91 >> 48);
            int v92 = ((int)(ushort)v91) | ((int)(ushort)v88 << 16);
            long v93 = ((long)32768) | ((long)(ushort)v85 << 32) | ((long)(ushort)v88 << 48);
            bytes[(i + 2) & 31] ^= (byte)(v89 >> 48);
            bytes[(i + 28) & 31] = (byte)(v93 >> 32);
            ints[(i + 28) & 7] += (int)v92;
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
    }
}
