using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ChipSharp.Components;

/// <summary>
/// Numbers that whoever saw the ones before cannot work out: the identifiers and ports of a DNS question, a DHCP
/// exchange and a connection (RFC 5452, 9.2; RFC 6056). They are a count and a time put through a cipher whose key is
/// secret, so they say nothing of the key or of each other.
/// </summary>
/// <remarks>
/// <para>
/// The cipher is Speck32/64 (R. Beaulieu and others, "The SIMON and SPECK Families of Lightweight Block Ciphers", 2013): 22
/// rounds of an add, two turns and two exclusive ors of 16 bits, a few bytes of code on every chip. It is used here to
/// spread a secret, not to hide data.
/// </para>
/// <para>
/// The secret is only as good as what went in (<see cref="Stir(uint)"/>). A microcontroller has no source of chance that
/// every chip shares, so this one gathers the microseconds at which things happen on the network, which come from another
/// crystal than the program's clock, and what the program itself gives. Just after power-up that is little.
/// </para>
/// </remarks>
internal struct NetSecret
{
    private const byte Rounds = 22;

    private Words _key;
    private ushort _count;

    [InlineArray(4)]
    private struct Words
    {
        private ushort _first;
    }

    /// <summary>Mixes <paramref name="value"/> into the secret: into another two of its four words each time, on top of what is there.</summary>
    public void Stir(uint value)
    {
        Stir((ushort)value);
        Stir((ushort)(value >> 16));
    }

    private void Stir(ushort value)
    {
        var place = _count++ & 3;
        var word = _key[place];
        _key[place] = (ushort)((word << 8 | word >> 8) ^ value);
    }

    /// <summary>Mixes in the time in microseconds: called when something has come from outside.</summary>
    public void Stir() => Stir((ushort)Stopwatch.GetTimestamp());

    /// <summary>The next number: 32 bits.</summary>
    public uint Next()
    {
        var left = ++_count;
        var right = (ushort)Stopwatch.GetTimestamp();
        var key = _key[0];
        var next = _key[1];
        var after = _key[2];
        var last = _key[3];
        for (byte round = 0; round < Rounds; round++)
        {
            Round(ref left, ref right, key);

            // the next round's key: the same round, on the key's words with the round's number as the key
            var word = next;
            next = after;
            after = last;
            Round(ref word, ref key, round);
            last = word;
        }

        return (uint)left << 16 | right;
    }

    private static void Round(ref ushort left, ref ushort right, ushort key)
    {
        left = (ushort)((Turn(left) + right) ^ key);
        right = (ushort)((right << 2 | right >> 14) ^ left);
    }

    /// <summary>Seven bits to the right.</summary>
    private static ushort Turn(ushort word) => (ushort)(word >> 7 | word << 9);
}
