using System.Globalization;
using System.Net;
using System.Text;
using ChipSharp.Hardware;
using ChipSharp.Targets;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// ChipSharp.Hardware's Ipv6Address, a board of a Thread network: its text held to .NET's IPAddress (the text RFC 5952
/// recommends) for the 256 places zeros can be in and for random addresses, what TryParse takes and what it does not, its bytes,
/// and the same in a program built for the PC, where ChipSharp's own twin of the type runs.
/// </summary>
public sealed class Ipv6AddressTests : IDisposable
{
    private readonly string _scratch = Directory.CreateTempSubdirectory("chipsharp-ipv6-").FullName;

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void Its_text_is_IPAddresss_and_reads_back_wherever_the_zeros_are()
    {
        var random = new Random(6);
        var addresses = new List<byte[]>();
        for (var zeros = 0; zeros < 256; zeros++)
        {
            foreach (var size in (int[])[0x10, 0x100, 0x1000, 0x10000])
            {
                var bytes = new byte[16];
                for (var group = 0; group < 8; group++)
                {
                    var value = (zeros >> group & 1) != 0 ? 0 : random.Next(1, size);
                    (bytes[group * 2], bytes[group * 2 + 1]) = ((byte)(value >> 8), (byte)value);
                }

                addresses.Add(bytes);
            }
        }

        foreach (var bytes in addresses)
        {
            var address = new Ipv6Address(bytes);
            var text = address.ToString();

            // .NET writes the last two groups of some addresses (::1.2.3.4, ::ffff:1.2.3.4) as an IPv4 one; Thread has none of those
            var dotnet = new IPAddress(bytes).ToString();
            if (!dotnet.Contains('.', StringComparison.Ordinal))
            {
                Assert.Equal(dotnet, text);
            }

            Assert.True(Ipv6Address.TryParse(text, out var back), text);
            Assert.Equal(address, back);
            Assert.True(Ipv6Address.TryParse(text.ToUpperInvariant(), out back), text);
            Assert.True(address == back && !(address != back) && address.GetHashCode() == back.GetHashCode());
            var written = new byte[16];
            Assert.True(back.TryWriteBytes(written));
            Assert.Equal(bytes, written);
        }
    }

    public static TheoryData<string, string> Texts => new()
    {
        { "::", "::" },
        { "::1", "::1" },
        { "1::", "1::" },
        { "0:0:0:0:0:0:0:0", "::" },
        { "FE80::0001", "fe80::1" },
        { "1:2:3:4:5:6:7:8", "1:2:3:4:5:6:7:8" },
        { "1:2:3:4:5:6:7::", "1:2:3:4:5:6:7:0" },
        { "::2:3:4:5:6:7:8", "0:2:3:4:5:6:7:8" },
        { "2001:db8:0:0:1:0:0:1", "2001:db8::1:0:0:1" },
        { "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff" },
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void TryParse_reads_the_forms_an_address_has(string text, string expected)
    {
        Assert.True(Ipv6Address.TryParse(text, out var address));
        Assert.Equal(expected, address.ToString());
        Assert.Equal(new IPAddress(Bytes(address)), IPAddress.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData(":")]
    [InlineData(":::")]
    [InlineData(":1")]
    [InlineData("1:")]
    [InlineData("1:2:3:4:5:6:7")]
    [InlineData("1:2:3:4:5:6:7:")]
    [InlineData("1:2:3:4:5:6:7:8:9")]
    [InlineData("1:2:3:4:5:6:7:8::")]
    [InlineData("::1:2:3:4:5:6:7:8")]
    [InlineData("1::2::3")]
    [InlineData("12345::")]
    [InlineData("g::")]
    [InlineData(" ::1")]
    [InlineData("::1 ")]
    [InlineData("fe80::1%4")]
    [InlineData("[::1]")]
    [InlineData("::ffff:192.168.1.20")]
    [InlineData("192.168.1.20")]
    public void TryParse_is_false_and_gives_None_for_anything_else(string text)
    {
        Assert.False(Ipv6Address.TryParse(text, out var address));
        Assert.Equal(Ipv6Address.None, address);
    }

    [Fact]
    public void The_groups_are_the_whole_meshs_all_nodes_and_all_routers_and_a_short_span_takes_nothing()
    {
        Assert.Equal("ff03::1", Ipv6Address.AllNodes.ToString());
        Assert.Equal("ff03::2", Ipv6Address.AllRouters.ToString());
        Assert.Equal(default, Ipv6Address.None);

        Assert.Throws<ArgumentException>(() => new Ipv6Address(new byte[15]));
        Assert.Throws<ArgumentException>(() => new Ipv6Address(new byte[17]));
        Assert.False(Ipv6Address.AllNodes.TryWriteBytes(new byte[15]));
        Assert.False(Ipv6Address.AllNodes.TryFormat(new char[6], out var written));
        Assert.Equal(0, written);
        Assert.True(Ipv6Address.AllNodes.TryFormat(new char[7], out written));
        Assert.Equal(7, written);
    }

    [PcTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task A_program_prints_and_reads_addresses_as_NET_does(string target)
    {
        // each address: printed as it is, in a $"", with TryFormat into a span one too short and one long enough, and read back
        var random = new Random(7);
        var addresses = Enumerable.Range(0, 64).Select(zeros => Enumerable.Range(0, 8)
            .SelectMany(group => (zeros * 4 >> group & 1) != 0 ? new byte[2] : [(byte)random.Next(0, 256), (byte)random.Next(1, 256)])
            .ToArray()).ToList();
        var source = $$"""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    ReadOnlySpan<byte> all = [{{string.Join(", ", addresses.SelectMany(a => a).Select(b => b.ToString(CultureInfo.InvariantCulture)))}}];
                    Span<char> text = stackalloc char[Ipv6Address.MaxTextLength];
                    Span<byte> bytes = stackalloc byte[Ipv6Address.ByteLength];
                    for (var i = 0; i < all.Length; i += 16)
                    {
                        var address = new Ipv6Address(all.Slice(i, 16));
                        Console.WriteLine(address);
                        address.TryFormat(text, out var length);
                        var good = !address.TryFormat(text[..(length - 1)], out var none) && none == 0
                            && Ipv6Address.TryParse(text[..length], out var back) && back == address && !(back != address)
                            && back.Equals(address) && back.TryWriteBytes(bytes) && bytes.SequenceEqual(all.Slice(i, 16))
                            && !back.TryWriteBytes(bytes[..15]);
                        Console.WriteLine($"{address} {length} {good}");
                    }

                    Console.WriteLine($"{Ipv6Address.None} {Ipv6Address.AllNodes} {Ipv6Address.AllRouters} {default(Ipv6Address) == Ipv6Address.None}");
                    ReadOnlySpan<string> wrong = ["", ":", ":::", ":1", "1:", "1:2:3:4:5:6:7", "1:2:3:4:5:6:7:8:9", "1::2::3", "12345::", "g::", "::1 "];
                    foreach (var one in wrong)
                    {
                        Console.WriteLine(Ipv6Address.TryParse(one, out var address) || address != Ipv6Address.None);
                    }

                    new Ipv6Address(all.Slice(0, 15));
                }
            }
            """;
        var description = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(target);

        var run = await PcProgram.RunAsync(PcProgram.Build(source, "Ipv6", description, _scratch), _scratch);

        var expected = new StringBuilder();
        foreach (var bytes in addresses)
        {
            var text = new Ipv6Address(bytes).ToString();
            expected.Append(text).Append('\n').Append(CultureInfo.InvariantCulture, $"{text} {text.Length} True\n");
        }

        expected.Append(":: ff03::1 ff03::2 True\n");
        expected.Insert(expected.Length, "False\n", 11);
        Assert.Equal(expected.ToString(), run.Output);
        Assert.Contains("System.ArgumentException: An IPv6 address has 16 bytes. (Parameter 'bytes')", run.Error);
        Assert.NotEqual(0, run.ExitCode);
    }

    private static byte[] Bytes(Ipv6Address address)
    {
        var bytes = new byte[Ipv6Address.ByteLength];
        Assert.True(address.TryWriteBytes(bytes));
        return bytes;
    }
}
