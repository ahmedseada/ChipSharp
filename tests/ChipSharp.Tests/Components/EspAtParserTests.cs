using System.Runtime.CompilerServices;
using System.Text;
using ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' EspAtParser on .NET, where it runs as on a chip, fed byte by byte: every line it knows (the
/// ESP-AT user guide's OK, ERROR, FAIL, busy p... and busy s..., ready, WIFI CONNECTED, WIFI GOT IP, WIFI DISCONNECT,
/// +CWJAP:&lt;n&gt;, +CIFSR:STAIP), each only when the line ends; lines that only look like them (case, a char more or
/// less, an echo of a command, other +CIFSR lines, a bad address or number); CR, LF and CR LF; a line too long for any
/// word; a default parser at the start of a line.
/// </summary>
public sealed class EspAtParserTests
{
    [Theory]
    [InlineData("OK", EspAtReply.Ok)]
    [InlineData("ERROR", EspAtReply.Error)]
    [InlineData("FAIL", EspAtReply.Fail)]
    [InlineData("busy p...", EspAtReply.Busy)]
    [InlineData("busy s...", EspAtReply.Busy)]
    [InlineData("ready", EspAtReply.Ready)]
    [InlineData("WIFI CONNECTED", EspAtReply.Connected)]
    [InlineData("WIFI GOT IP", EspAtReply.GotIp)]
    [InlineData("WIFI DISCONNECT", EspAtReply.Disconnected)]
    [InlineData("+CWJAP:1", EspAtReply.JoinFailed)]
    [InlineData("+CIFSR:STAIP,\"192.168.1.42\"", EspAtReply.Address)]
    public void Each_line_it_knows_gives_its_reply_at_the_lines_end_only(string line, EspAtReply reply)
    {
        var parser = new EspAtParser();
        Assert.Equal([.. Enumerable.Repeat(EspAtReply.None, line.Length), reply, EspAtReply.None],
            Feed(ref parser, line + "\r\n"));
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("OKAY")]
    [InlineData("OK ")]
    [InlineData("O")]
    [InlineData("ERRO")]
    [InlineData("busy")]
    [InlineData("WIFI CONNECTED!")]
    [InlineData("AT+CWJAP=\"OK\",\"FAIL\"")]                    // an echo of a command, before ATE0
    [InlineData("AT")]
    [InlineData("+CIFSR:STAMAC,\"18:fe:34:a1:b2:c3\"")]
    [InlineData("+CIFSR:APIP,\"192.168.4.1\"")]
    [InlineData("+CIFSR:STAIP,\"256.1.1.1\"")]
    [InlineData("+CIFSR:STAIP,\"1.2.3\"")]
    [InlineData("+CIFSR:STAIP,\"1.2.3.4.5\"")]
    [InlineData("+CIFSR:STAIP,\"1..3.4\"")]
    [InlineData("+CIFSR:STAIP,\"1.2.3.4x\"")]
    [InlineData("+CIFSR:STAIP,")]
    [InlineData("+CWJAP:")]
    [InlineData("+CWJAP:\"lab\",\"18:fe:34:a1:b2:c3\",6,-52")]  // AT+CWJAP?'s answer: not a failure
    [InlineData("SEND OK")]                                     // a data connection's, which it does not know yet
    [InlineData("")]
    public void A_line_that_only_looks_like_one_is_nothing(string line)
    {
        var parser = new EspAtParser();
        Assert.All(Feed(ref parser, line + "\r\n"), reply => Assert.Equal(EspAtReply.None, reply));
        Assert.Equal(IpAddress.None, parser.Address);
        Assert.Equal(0, parser.Reason);
    }

    [Theory]
    [InlineData("+CIFSR:STAIP,\"192.168.1.42\"", 192, 168, 1, 42)]
    [InlineData("+CIFSR:STAIP,\"0.0.0.0\"", 0, 0, 0, 0)]
    [InlineData("+CIFSR:STAIP,\"255.255.255.255\"", 255, 255, 255, 255)]
    [InlineData("+CIFSR:STAIP,10.0.0.7", 10, 0, 0, 7)]          // without the quotes, as some firmware has it
    public void The_address_line_gives_the_four_numbers(string line, int a, int b, int c, int d)
    {
        var parser = new EspAtParser();
        Assert.Contains(EspAtReply.Address, Feed(ref parser, line + "\r\n"));
        Assert.Equal(new IpAddress((byte)a, (byte)b, (byte)c, (byte)d), parser.Address);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_failed_join_says_why(int reason)
    {
        var parser = new EspAtParser();
        Assert.Equal([EspAtReply.JoinFailed, EspAtReply.Fail], Replies(ref parser, $"+CWJAP:{reason}\r\n\r\nFAIL\r\n"));
        Assert.Equal(reason, parser.Reason);
    }

    [Fact]
    public void A_CR_an_LF_or_both_end_a_line_and_the_empty_lines_between_are_nothing()
    {
        var parser = new EspAtParser();
        Assert.Equal([EspAtReply.Ok, EspAtReply.Error, EspAtReply.Fail], Replies(ref parser, "OK\rERROR\nFAIL\r\n\r\n\n\r"));
    }

    [Fact]
    public void What_a_join_and_the_address_answer_with_the_echo_before_ATE0_parses_to_these_replies()
    {
        var parser = new EspAtParser();
        var text = "AT+CWJAP=\"lab\",\"secret\"\r\r\nWIFI DISCONNECT\r\nWIFI CONNECTED\r\nWIFI GOT IP\r\n\r\nOK\r\n" +
            "AT+CIFSR\r\r\n+CIFSR:STAIP,\"192.168.1.42\"\r\n+CIFSR:STAMAC,\"18:fe:34:a1:b2:c3\"\r\n\r\nOK\r\n";

        Assert.Equal(
            [
                EspAtReply.Disconnected, EspAtReply.Connected, EspAtReply.GotIp, EspAtReply.Ok, EspAtReply.Address,
                EspAtReply.Ok,
            ],
            Replies(ref parser, text));
        Assert.Equal(new IpAddress(192, 168, 1, 42), parser.Address);
    }

    [Fact]
    public void A_line_longer_than_any_word_is_nothing_and_the_next_line_parses()
    {
        var parser = new EspAtParser();
        Assert.Equal([EspAtReply.Ok], Replies(ref parser, new string('x', 300) + "\r\nOK\r\n"));
        Assert.Equal([EspAtReply.Ok], Replies(ref parser, "OK" + new string('K', 300) + "\r\nOK\r\n"));
        Assert.Equal([EspAtReply.Busy], Replies(ref parser, "busy p" + new string('.', 300) + "\r\n"));
    }

    [Fact]
    public void A_later_address_or_reason_replaces_the_one_before_and_a_bad_one_leaves_it()
    {
        var parser = new EspAtParser();
        Replies(ref parser, "+CIFSR:STAIP,\"10.0.0.1\"\r\n+CWJAP:3\r\n");
        Replies(ref parser, "+CIFSR:STAIP,\"10.0.0.2\"\r\n+CIFSR:STAIP,\"10.0.0.300\"\r\n+CWJAP:x\r\n");
        Assert.Equal(new IpAddress(10, 0, 0, 2), parser.Address);
        Assert.Equal(3, parser.Reason);
    }

    [Fact]
    public void The_parser_is_a_small_struct_and_default_is_at_the_start_of_a_line()
    {
        Assert.InRange(Unsafe.SizeOf<EspAtParser>(), 16, 32);
        var parser = default(EspAtParser);
        Assert.Equal([EspAtReply.Ok], Replies(ref parser, "OK\r\n"));
    }

    private static List<EspAtReply> Feed(ref EspAtParser parser, string text)
    {
        var replies = new List<EspAtReply>();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            replies.Add(parser.Feed(b));
        }

        return replies;
    }

    private static List<EspAtReply> Replies(ref EspAtParser parser, string text) =>
        Feed(ref parser, text).Where(reply => reply != EspAtReply.None).ToList();
}
