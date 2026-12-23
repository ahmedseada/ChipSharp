namespace ChipSharp.Tests.Avr;

/// <summary>
/// The programs that showed the additions LLVM 22.1.8 carries the wrong way round on an AVR (r/avr-carry: AvrCarries,
/// ad8affa6), and the comparisons and shifts it gets wrong (r/avr-last-two: AvrComparisons, AvrRotates, c287aa40, bba6053d):
/// as their pieces ran them against .NET. Each printed wrong numbers on the Uno before, with no message.
/// </summary>
internal static class AvrArithmeticPrograms
{
    /// <summary>
    /// One byte kept of the upper half of an int and a ushort added: it was 2 too low whenever the lower half carried.
    /// </summary>
    public const string Third5 = """
        // the third bytes of some sums of an int and an unsigned short, kept in a table
        using System;
        class Program
        {
            static volatile int total = 100_000;
            static volatile ushort more = 60_000;
            static readonly byte[] high = new byte[4];
            static void Main()
            {
                for (int k = 0; k < high.Length; k++)
                {
                    high[k] = (byte)((total + more) >> 16);
                    total += 70_000;
                }

                foreach (byte b in high) Console.WriteLine(b);
            }
        }
        """;

    /// <summary>
    /// An addition of a number whose lower 16 bits are a constant and whose upper ones are not: Mix(1000, 1) was 5004232 for
    /// 3103688.
    /// </summary>
    public const string Carry2 = """
        // a number plus one whose low 16 bits are a constant and whose high 16 bits are not, used twice
        using System;
        class Program
        {
            static volatile int input = 1;
            static int Mix(int x, byte high)
            {
                int y = (high << 16) | 1488;
                return (x * 31 + y) * 31 ^ y;
            }
            static void Main()
            {
                for (int k = input; k < 5; k++)
                {
                    Console.WriteLine(Mix(k * 1000, (byte)k));
                    Console.WriteLine(Mix(k * 40000 + 30000, (byte)(k * 7)));
                }
            }
        }
        """;

    /// <summary>Generated: halves and bytes put together by shifts, then added, subtracted, multiplied and compared.</summary>
    public const string Mix0 = """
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
        """;

    /// <summary>As <see cref="Mix0"/>, another seed.</summary>
    public const string Mix5 = """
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
        """;

    /// <summary>As <see cref="Mix0"/>, another seed.</summary>
    public const string Mix8 = """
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
        """;

    /// <summary>The generated program of r/avr-old-workarounds that showed the carry first.</summary>
    public const string Shp191 = """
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
        """;

    /// <summary>Generated: twice the lower half of a number, which lost bit 16.</summary>
    public const string Mix63 = """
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
        """;

    /// <summary>Generated: a long compared with a number near the largest one, which was always true.</summary>
    public const string Mix310 = """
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
        """;

    /// <summary>Whether a long fits in 32 bits, into a byte: it was 1 for 5.</summary>
    public const string Range = """
        // does a long fit in 32 bits?
        using System;
        class Program
        {
            static volatile int step = 1;
            static readonly long[] numbers = { 5, 4294967295, 4294967296, -1, 9223372036854775807, 70000, 3, 1L << 40 };
            static readonly byte[] kinds = new byte[8];
            static void Main()
            {
                for (int k = 0; k < kinds.Length; k++)
                {
                    long v = numbers[(k * step) & 7];
                    kinds[k] = (byte)(v > uint.MaxValue ? 1 : 2);
                }

                foreach (byte b in kinds) Console.WriteLine(b);
            }
        }
        """;

    /// <summary>
    /// Three-way comparisons with the largest int and uint, which LLVM learns only once it has unrolled the loop: 0 for -1.
    /// </summary>
    public const string Late = """
        // a three-way comparison whose constant LLVM knows only after it has unrolled the loop
        using System;
        class Program
        {
            static volatile int a = 5, b = 9;
            static volatile uint c = 5, d = 9;
            static readonly sbyte[] kinds = new sbyte[8];
            static sbyte Order(int x, int y) => (sbyte)(x < y ? -1 : x > y ? 1 : 0);
            static sbyte Order(uint x, uint y) => (sbyte)(x < y ? -1 : x > y ? 1 : 0);
            static void Main()
            {
                int x = a, y = int.MaxValue;
                for (int k = 0; k < 2; k++) { kinds[k] = Order(x, y); y = b; }
                uint u = c, w = uint.MaxValue;
                for (int k = 2; k < 4; k++) { kinds[k] = Order(u, w); w = d; }
                foreach (sbyte s in kinds) Console.WriteLine((int)s);
            }
        }
        """;

    /// <summary>Longs compared with numbers near the ends of long, ulong and uint, into bytes.</summary>
    public const string Checked = """
        // a long that is added to with overflow checked, and one compared with a number near its largest
        using System;
        class Program
        {
            static volatile int step = 1;
            static readonly long[] numbers = { 5, long.MaxValue - 2, -7, long.MaxValue - 9, 0, long.MinValue, 1L << 33, 4294967295 };
            static readonly byte[] kinds = new byte[8], signs = new byte[8];
            static void Main()
            {
                for (int k = 0; k < kinds.Length; k++)
                {
                    long v = numbers[(k * step) & 7];
                    kinds[k] = v > long.MaxValue - 5 ? (byte)1 : (byte)(v >> 48);
                    signs[k] = (ulong)v >= 0xFFFF_FFFF_0000_0005 ? (byte)3 : v < 4294967296 ? (byte)4 : (byte)5;
                }

                for (int k = 0; k < kinds.Length; k++) Console.WriteLine(kinds[k] * 10 + signs[k]);
            }
        }
        """;
}
