extern alias clocked;

using System.Text;
using clocked::ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' HttpClient on .NET, over a scripted server (<see cref="NetworkScript"/>) whose time is the test's:
/// the exact bytes of a request, and what a program's strings may not put in one; every kind of answer RFC 9112 has, whole,
/// a byte at a time and cut in two at every place (a body by its length, in chunks and until the close, interim answers,
/// folded lines, bare line feeds) and every kind it may not have; a server that is silent, slow or closes early, at each
/// stage; and 6,000 changed answers, none of which hangs the client or makes it write outside the program's buffers.
/// </summary>
public sealed class HttpClientLogicTests
{
    private const string Ok = "HTTP/1.1 200 OK\r\n";
    private const string Chunked = Ok + "Transfer-Encoding: chunked\r\n\r\n";
    private const string Always = "\r\nConnection: close\r\nUser-Agent: ChipSharp\r\n";

    /// <summary>What a request gave: the status, the header lines (each followed by "|"), the body and how it ended.</summary>
    private sealed record Answer(bool Came, int Status, string Headers, string Body, long Length, HttpError Error,
        NetError Network = NetError.None);

    // --- what is sent

    [Fact]
    public void A_GET_has_the_path_the_host_and_no_body_and_a_port_that_is_not_80_is_in_Host()
    {
        Assert.Equal("GET /a?b=c%20d HTTP/1.1\r\nHost: example.com" + Always + "\r\n", Sent(http => http.Get("/a?b=c%20d")));
        Assert.Equal("GET / HTTP/1.1\r\nHost: 10.0.2.2:8080" + Always + "\r\n", Sent(http => http.Get(""), "10.0.2.2", 8080));
        Assert.Equal("DELETE /x HTTP/1.1\r\nHost: example.com" + Always + "\r\n",
            Sent(http => http.Send("DELETE", "/x", default, null)));
    }

    [Fact]
    public void A_body_goes_with_its_type_and_length_and_POST_and_PUT_say_a_length_of_0_too()
    {
        Assert.Equal("POST /x HTTP/1.1\r\nHost: example.com" + Always
            + "Content-Type: application/json\r\nContent-Length: 2\r\n\r\n{}", Sent(http => http.Post("/x", "{}"u8)));
        Assert.Equal("PUT /x HTTP/1.1\r\nHost: example.com" + Always + "Content-Length: 0\r\n\r\n",
            Sent(http => http.Send("PUT", "/x", default, null)));

        // longer than the client's own 32 bytes, in the path and in the body
        var (path, body) = ("/" + new string('p', 1000), new string('q', 3000));
        Assert.Equal($"POST {path} HTTP/1.1\r\nHost: example.com{Always}Content-Type: text/plain\r\nContent-Length: 3000\r\n\r\n{body}",
            Sent(http => http.Post(path, Encoding.ASCII.GetBytes(body), "text/plain")));
    }

    [Fact]
    public void The_programs_header_lines_go_as_they_are_and_its_User_Agent_replaces_ChipSharps()
    {
        Assert.Equal("GET / HTTP/1.1\r\nHost: example.com\r\nConnection: close\r\nUser-Agent: me/1\r\nAccept: a,\tb\r\n\r\n",
            Sent(http => http.Get("/", headers: "User-Agent: me/1\r\nAccept: a,\tb\r\n"u8)));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\0")]
    [InlineData("\r\n")]
    [InlineData("\r\nX: 1")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("\x7f")]
    [InlineData("\u010d")]                    // its low byte is a CR
    [InlineData("\r\n\r\nGET /two HTTP/1.1")]
    public void Nothing_that_could_split_a_request_is_sent_wherever_it_stands(string splitter)
    {
        Refused(http => http.Get("/a" + splitter + "b"));
        Refused(http => http.Get(splitter));
        Refused(http => http.Get("/"), "exa" + splitter + "mple");
        Refused(http => http.Send("GE" + splitter + "T", "/", default, null));
        if (splitter != " ")                  // a content type may have one: "text/plain; charset=utf-8"
        {
            Refused(http => http.Post("/", default, "text/" + splitter + "plain"));
        }
    }

    [Fact]
    public void Header_lines_that_are_none_or_are_the_clients_own_are_refused()
    {
        foreach (var lines in new[]
        {
            "\r\n", "A: b", "A: b\r", "A: b\n", "A: b\r\n\r\n", "A: b\r\n\r\nGET / HTTP/1.1\r\n", "A: b\r\n c\r\n", "A b\r\n",
            "A : b\r\n", ": b\r\n", "A: b\0\r\n", "A: b\rB: c\r\n", "A: b\nB: c\r\n", "Host: x\r\n", "hOST: x\r\n",
            "Content-Length: 1\r\n", "A: b\r\nTransfer-Encoding: chunked\r\n", "connection: keep-alive\r\n",
        })
        {
            Refused(http => http.Get("/", headers: Encoding.Latin1.GetBytes(lines)));
        }
    }

    [Fact]
    public void A_host_a_path_a_method_a_port_and_a_timeout_that_cannot_be_one_are_refused_before_anything_is_sent()
    {
        foreach (var host in new[] { "", "a b", "a/b", "http://a", "a:80", "a@b", "[::1]", new string('a', 254), null! })
        {
            Refused(http => http.Get("/"), host);
        }

        foreach (var path in new[] { "x", "http://a/", "/a#b", "/ä", null! })
        {
            Refused(http => http.Get(path));
        }

        foreach (var method in new[] { "CONNECT", "", null! })
        {
            Refused(http => http.Send(method, "/", default, null));
        }

        Refused(http => http.Post("/", default, ""));
        Refused(http => http.Get("/", timeoutMilliseconds: 0));
        Refused(http => http.Get("/", timeoutMilliseconds: -5));
        Refused(http => http.Get("/"), port: 0);
        Refused(http => http.Get("/"), port: 65536);

        HttpClient<ScriptedNetwork> none = default;
        Assert.False(none.Get("/"));
        Assert.Equal(HttpError.BadArgument, none.Error);
        Assert.Equal(-1, none.Read(new byte[1]));
    }

    // --- what is read

    [Fact]
    public void A_body_ends_after_its_Content_Length()
    {
        Reads(Ok + "Content-Type: text/plain\r\nContent-Length: 5\r\n\r\nhelloEXTRA",
            new(true, 200, "Content-Type: text/plain|Content-Length: 5|", "hello", 5, HttpError.None));
        Reads("HTTP/1.1 200 OK\nContent-Length: 5\nX: 1\n\nhello",                 // line feeds alone (RFC 9112, 2.2)
            new(true, 200, "Content-Length: 5|X: 1|", "hello", 5, HttpError.None));
        Reads("HTTP/1.0 404\r\nContent-Length: 0\r\n\r\n", new(true, 404, "Content-Length: 0|", "", 0, HttpError.None));
    }

    [Fact]
    public void A_body_without_a_length_ends_where_the_server_closes()
    {
        Reads(Ok + "\r\nto the end", new(true, 200, "", "to the end", -1, HttpError.None), closes: true);
    }

    [Fact]
    public void A_chunked_body_is_put_together_without_its_sizes_extensions_and_trailers()
    {
        Reads(Ok + "transfer-encoding: Chunked\r\n\r\n5;name=\"a;b\"\r\nhello\r\n00a \r\n, chunked!\r\n0;x\r\nTrailer: 1\r\n"
            + "Content-Length: 99\r\n\r\nGET", new(true, 200, "transfer-encoding: Chunked|", "hello, chunked!", -1, HttpError.None));
        Reads(Ok + "Transfer-Encoding: chunked\n\n5\nhello\n0\n\n",
            new(true, 200, "Transfer-Encoding: chunked|", "hello", -1, HttpError.None));
        Reads(Chunked + "1A\r\nabcdefghijklmnopqrstuvwxyz\r\n0\r\n\r\n",
            new(true, 200, "Transfer-Encoding: chunked|", "abcdefghijklmnopqrstuvwxyz", -1, HttpError.None));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("x")]
    public void Chunks_win_over_a_Content_Length_beside_them(string length)
    {
        Reads(Ok + $"Content-Length: {length}\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n0\r\n\r\n",
            new(true, 200, $"Content-Length: {length}|Transfer-Encoding: chunked|", "hello", -1, HttpError.None));
    }

    [Fact]
    public void The_same_length_twice_is_taken_and_two_lengths_are_not()
    {
        Reads(Ok + "Content-Length: 5\r\nContent-Length: 5, 5\r\n\r\nhello",
            new(true, 200, "Content-Length: 5|Content-Length: 5, 5|", "hello", 5, HttpError.None));
        Reads(Ok + "Content-Length: 5\r\nContent-Length: 6\r\n\r\nhello",
            new(true, 200, "Content-Length: 5|Content-Length: 6|", "", -1, HttpError.BadResponse));
    }

    [Theory]
    [InlineData("5, 6")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("5 5")]
    [InlineData("0x5")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(",")]
    [InlineData("5;")]
    [InlineData("5a")]
    [InlineData("1000000000000000000")]       // 19 digits: 18 is the most
    [InlineData("99999999999999999999")]
    public void A_Content_Length_that_is_no_number_is_a_bad_response(string length)
    {
        Reads(Ok + $"Content-Length:{length}\r\n\r\nhello",
            new(true, 200, $"Content-Length:{length}|", "", -1, HttpError.BadResponse));
    }

    [Theory]
    [InlineData("ffffffffffffffff")]
    [InlineData("100000000")]
    [InlineData("80000000")]                  // 2 GB
    [InlineData("x")]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("5 5")]
    [InlineData("5,")]
    [InlineData("0x5")]
    [InlineData("5;a\rb")]
    public void A_chunk_size_that_is_none_is_a_bad_response(string size)
    {
        Reads(Chunked + size + "\r\nhello\r\n0\r\n\r\n", new(true, 200, "Transfer-Encoding: chunked|", "", -1, HttpError.BadResponse));
    }

    [Fact]
    public void A_chunk_with_more_bytes_than_it_said_is_a_bad_response()
    {
        Reads(Chunked + "4\r\nhello\r\n0\r\n\r\n", new(true, 200, "Transfer-Encoding: chunked|", "hell", -1, HttpError.BadResponse));
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("gzip, chunked")]
    [InlineData("chunked, gzip")]
    [InlineData("chunked, chunked")]
    [InlineData("chunked;q=1")]
    [InlineData("chunke")]
    [InlineData("chunkedd")]
    [InlineData("identity")]
    public void Any_transfer_coding_but_chunked_is_unsupported(string coding)
    {
        Reads(Ok + $"Transfer-Encoding: {coding}\r\n\r\n5\r\nhello\r\n0\r\n\r\n",
            new(true, 200, $"Transfer-Encoding: {coding}|", "", -1, HttpError.Unsupported));
    }

    [Fact]
    public void Interim_answers_are_passed_over_and_101_is_unsupported()
    {
        Reads("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 103 Early Hints\r\nLink: x\r\nContent-Length: 9\r\n\r\n" + Ok
            + "Content-Length: 2\r\n\r\nhi", new(true, 200, "Content-Length: 2|", "hi", 2, HttpError.None));
        Reads("HTTP/1.1 101 Switching\r\nUpgrade: x\r\n\r\n", new(false, 0, "", "", -1, HttpError.Unsupported));
    }

    [Fact]
    public void A_HEAD_a_204_and_a_304_have_no_body_whatever_their_lines_say()
    {
        Reads(Ok + "Content-Length: 500\r\n\r\n", new(true, 200, "Content-Length: 500|", "", 500, HttpError.None), method: "HEAD");
        Reads(Chunked, new(true, 200, "Transfer-Encoding: chunked|", "", -1, HttpError.None), method: "HEAD");
        Reads("HTTP/1.1 204 No Content\r\nA: b\r\n\r\nx", new(true, 204, "A: b|", "", -1, HttpError.None));
        Reads("HTTP/1.1 304 Not Modified\r\nContent-Length: 77\r\n\r\n", new(true, 304, "Content-Length: 77|", "", 77, HttpError.None));
    }

    [Fact]
    public void A_folded_line_is_one_with_a_space_at_the_fold()
    {
        Reads(Ok + "X: a\r\n  \t b\r\nContent-Length:\r\n 2\r\n\r\nhi",
            new(true, 200, "X: a b|Content-Length: 2|", "hi", 2, HttpError.None));
    }

    [Theory]
    [InlineData(" X: 1\r\n")]
    [InlineData("NoColon\r\n")]
    [InlineData("Na me: 1\r\n")]
    [InlineData("Name : 1\r\n")]
    [InlineData(": 1\r\n")]
    [InlineData("A: b\rc\r\n")]
    [InlineData("A: b\0c\r\n")]
    [InlineData("\rX: 1\r\n")]
    public void A_header_line_that_is_none_is_a_bad_response(string line)
    {
        Reads(Ok + line + "\r\nbody", new(true, 200, "", "", -1, HttpError.BadResponse));
    }

    [Theory]
    [InlineData("HTTP/2.0 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 20 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 2000 OK\r\n\r\n")]
    [InlineData("HTTP/1.1  200 OK\r\n\r\n")]
    [InlineData("http/1.1 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 099 No\r\n\r\n")]
    [InlineData("\r\nHTTP/1.1 200 OK\r\n\r\n")]
    [InlineData("SSH-2.0-OpenSSH_9.6\r\n")]
    public void What_does_not_begin_with_a_status_line_is_a_bad_response(string answer)
    {
        Reads(answer, new(false, 0, "", "", -1, HttpError.BadResponse));
    }

    [Fact]
    public void A_server_that_closes_early_is_a_network_error_at_every_stage()
    {
        Reads("", new(false, 0, "", "", -1, HttpError.Network, NetError.Closed), closes: true);
        Reads(Ok + "Content-Length: 10\r\nX", new(true, 200, "Content-Length: 10|", "", 10, HttpError.Network, NetError.Closed), closes: true);
        Reads(Ok + "Content-Length: 10\r\n\r\nhello",
            new(true, 200, "Content-Length: 10|", "hello", 10, HttpError.Network, NetError.Closed), closes: true);
        Reads(Chunked + "a\r\nhello",
            new(true, 200, "Transfer-Encoding: chunked|", "hello", -1, HttpError.Network, NetError.Closed), closes: true);
        Reads(Chunked + "5\r\nhello\r\n",
            new(true, 200, "Transfer-Encoding: chunked|", "hello", -1, HttpError.Network, NetError.Closed), closes: true);
    }

    // --- time

    [Theory]
    [InlineData("", false)]
    [InlineData("HTTP/1.1 100 Continue\r\n\r\n", false)]
    [InlineData(Ok + "A: b\r\n", true)]
    [InlineData(Chunked + "5\r", true)]
    [InlineData(Ok + "Content-Length: 5\r\n\r\nab", true)]
    [InlineData(Ok + "\r\nab", true)]
    public void A_server_that_falls_silent_ends_the_call_after_exactly_its_timeout(string first, bool came)
    {
        var script = new NetworkScript(first);
        var before = TestClock.Milliseconds;

        var answer = Ask(script, timeout: came ? 10_000 : 3_000);

        Assert.Equal((came, HttpError.Timeout), (answer.Came, answer.Error));
        Assert.Equal(came ? 10_000 : 3_000, TestClock.Milliseconds - before);   // Read's own is 10 s
        Assert.True(script.IsBalanced);
    }

    [Theory]
    [InlineData(Ok, "abcdefghijklmnopqrstuvwxyz")]
    [InlineData(Chunked, "00000000000000000000000000")]
    [InlineData(Chunked + "5;", "aaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(Chunked + "0\r\n", "a:b\r\na:b\r\na:b\r\na:b\r\na:b\r\na:b\r\n")]
    public void A_byte_now_and_then_does_not_start_the_time_again(string first, string slow)
    {
        var script = new NetworkScript(first);
        var at = TestClock.Milliseconds;
        script.Input.AddRange(slow.Select(c => (at += 1_100, new[] { (byte)c })).ToList());
        var before = TestClock.Milliseconds;

        var answer = Ask(script, headers: false);

        Assert.Equal((true, HttpError.Timeout), (answer.Came, answer.Error));
        Assert.Equal(10_000, TestClock.Milliseconds - before);
        Assert.True(script.IsBalanced);
    }

    [Fact]
    public void Header_lines_without_end_stop_at_65535_bytes()
    {
        foreach (var (first, more) in new[] { (Ok, "Abc: d\r\n"), (Ok + "A:", "xxxxxxxx") })
        {
            var script = new NetworkScript(first);
            script.Input.AddRange(Enumerable.Repeat((0L, Encoding.ASCII.GetBytes(more)), 40_000));

            var answer = Ask(script, headers: more[0] == 'A');

            Assert.Equal((true, HttpError.BadResponse), (answer.Came, answer.Error));
            Assert.InRange(script.Reads, 60_000 / 32, 66_000);
            Assert.True(script.IsBalanced);
        }
    }

    // --- the network, and the client used again

    [Theory]
    [InlineData(NetError.NotFound, HttpError.Network, NetError.NotFound)]
    [InlineData(NetError.Refused, HttpError.Network, NetError.Refused)]
    [InlineData(NetError.Timeout, HttpError.Timeout, NetError.None)]
    public void A_connection_that_does_not_come_about_says_why(NetError why, HttpError error, NetError network)
    {
        Assert.Equal(new Answer(false, 0, "", "", -1, error, network), Ask(new NetworkScript { ConnectError = why }));
    }

    [Fact]
    public void A_send_buffer_that_stays_full_ends_in_the_timeout()
    {
        var script = new NetworkScript { WriteLimit = 20 };
        var before = TestClock.Milliseconds;

        Assert.Equal(HttpError.Timeout, Ask(script, timeout: 4_000).Error);

        Assert.Equal(4_000, TestClock.Milliseconds - before);
        Assert.True(script.IsBalanced);
    }

    [Fact]
    public void A_header_line_is_cut_to_the_span_and_a_read_with_an_empty_one_only_passes_the_lines()
    {
        Assert.Equal("Long-H|Conten|",
            Ask(new NetworkScript(Ok + "Long-Header-Name: value\r\nContent-Length: 2\r\n\r\nhi"), line: 6).Headers);

        var script = new NetworkScript(Ok + "Content-Length: 4\r\n\r\nabcd");
        var http = new HttpClient<ScriptedNetwork>(new ScriptedNetwork(script), "h");
        Assert.True(http.Get("/"));
        Assert.Equal(-1, http.ContentLength);                                   // its line has not been read
        Assert.Equal(0, http.Read(default));
        Assert.Equal(4, http.ContentLength);
        var two = new byte[2];
        Assert.Equal(2, http.Read(two));
        Assert.Equal("ab"u8, two);
    }

    [Fact]
    public void After_Close_a_Read_says_closed_and_the_client_can_ask_again()
    {
        var script = new NetworkScript(Ok + "Content-Length: 4\r\n\r\nabcd");
        var http = new HttpClient<ScriptedNetwork>(new ScriptedNetwork(script), "h");
        Assert.True(http.Get("/"));
        http.Close();
        Assert.Equal((-1, HttpError.Network, NetError.Closed, 200), (http.Read(new byte[2]), http.Error, http.NetworkError, http.Status));

        script.Restart("HTTP/1.1 201 Created\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
        Assert.True(http.Get("/2"));
        Assert.Equal((201, HttpError.None, 0), (http.Status, http.Error, http.Read(new byte[2])));
        Assert.Equal((2, 2), (script.Opened, script.Closed));
    }

    [Fact]
    public void No_changed_answer_hangs_the_client_or_makes_it_write_outside_a_buffer_or_keep_a_connection()
    {
        var random = new Random(1234);
        string[] good =
        [
            Ok + "Content-Type: text/plain\r\nContent-Length: 5\r\n\r\nhello",
            Ok + "Transfer-Encoding: chunked\r\nX-Y: z\r\n\r\n5;a=b\r\nhello\r\n1a\r\nabcdefghijklmnopqrstuvwxyz\r\n0\r\nT: 1\r\n\r\n",
            "HTTP/1.1 100 Continue\r\n\r\n" + Ok + "Content-Length: 3, 3\r\nContent-Length: 3\r\nA: b\r\n c\r\n\r\nabc",
            Ok + "\r\nuntil the end",
        ];
        var (whole, refused) = (0, 0);
        for (var i = 0; i < 6_000; i++)
        {
            var script = new NetworkScript
            {
                Input = { (0, ChangedBytes.Of(Encoding.Latin1.GetBytes(good[i % good.Length]), random)) },
                Piece = random.Next(4) == 0 ? 1 : random.Next(1, 40),
                Closes = random.Next(2) == 0,
            };
            var before = TestClock.Milliseconds;

            var answer = Ask(script, random.Next(5) == 0 ? "HEAD" : "GET", random.Next(1, 40), random.Next(0, 40), random.Next(2) == 0,
                2_000);

            Assert.True(script.IsBalanced, $"answer {i} left a connection open");
            Assert.True(TestClock.Milliseconds - before <= 60_000, $"answer {i} took {TestClock.Milliseconds - before} ms");
            _ = answer.Error == HttpError.None ? whole++ : refused++;
        }

        Assert.True(whole > 500 && refused > 500, $"{whole} whole, {refused} refused: the changes test one side only");
    }

    // --- helpers

    /// <summary>
    /// Asks <paramref name="script"/> and reads all of the answer, with bytes around both buffers that must stay: the header
    /// lines cut to <paramref name="line"/> bytes, the body <paramref name="buffer"/> bytes at a time.
    /// </summary>
    private static Answer Ask(NetworkScript script, string method = "GET", int buffer = 7, int line = 200, bool headers = true,
        int timeout = 10_000)
    {
        var http = new HttpClient<ScriptedNetwork>(new ScriptedNetwork(script), "example.com");
        var came = http.Send(method, "/", default, null, timeout);
        var (lines, body) = (new StringBuilder(), new List<byte>());
        var guarded = Guarded(line);
        while (came && headers && http.Header(guarded.AsSpan(8, line), out var length))
        {
            Assert.InRange(length, 0, line);
            lines.Append(Encoding.Latin1.GetString(guarded, 8, length)).Append('|');
        }

        AssertGuarded(guarded);
        guarded = Guarded(buffer);
        var count = 0;
        while (came && (count = http.Read(guarded.AsSpan(8, buffer))) > 0)
        {
            Assert.InRange(count, 1, buffer);
            body.AddRange(guarded.AsSpan(8, count));
        }

        AssertGuarded(guarded);
        var answer = new Answer(came, http.Status, lines.ToString(), Encoding.Latin1.GetString([.. body]), http.ContentLength,
            http.Error, http.NetworkError);
        if (came)
        {
            Assert.Equal(answer.Error == HttpError.None ? 0 : -1, count);
        }

        if (answer.Error == HttpError.None)
        {
            Assert.Equal(0, http.Read(new byte[4]));                            // the end stays the end
        }

        http.Close();
        return answer;
    }

    /// <summary>
    /// The answer read whole, a byte at a time, cut in two at every place, and with its header lines left to Read: each
    /// time <paramref name="expected"/>, and no connection left open.
    /// </summary>
    private static void Reads(string answer, Answer expected, string method = "GET", bool closes = false)
    {
        var bytes = Encoding.Latin1.GetBytes(answer);
        var bitByBit = new NetworkScript(bytes, closes) { Piece = 1 };
        Assert.Equal(expected, Ask(bitByBit, method));
        Assert.True(bitByBit.IsBalanced);
        for (var cut = 0; cut < bytes.Length; cut++)
        {
            var script = new NetworkScript { Input = { (0, bytes[..cut]), (TestClock.Milliseconds + 5, bytes[cut..]) }, Closes = closes };
            Assert.Equal((cut, expected), (cut, Ask(script, method)));
            Assert.True(script.IsBalanced);
        }

        Assert.Equal(expected with { Headers = "" }, Ask(new NetworkScript(bytes, closes), method, headers: false));
    }

    /// <summary>What <paramref name="request"/> sent, to a server that says 200.</summary>
    private static string Sent(Func<HttpClient<ScriptedNetwork>, bool> request, string host = "example.com", int port = 80)
    {
        var script = new NetworkScript(Ok + "Content-Length: 0\r\n\r\n");
        Assert.True(request(new HttpClient<ScriptedNetwork>(new ScriptedNetwork(script), host, port)));
        return Encoding.UTF8.GetString([.. script.Sent]);
    }

    /// <summary>The request is false, and nothing was opened or sent.</summary>
    private static void Refused(Func<HttpClient<ScriptedNetwork>, bool> request, string host = "example.com", int port = 80)
    {
        var script = new NetworkScript(Ok + "Content-Length: 0\r\n\r\n");
        Assert.False(request(new HttpClient<ScriptedNetwork>(new ScriptedNetwork(script), host, port)));
        Assert.Empty(script.Sent);
        Assert.Equal(0, script.Opened);
    }

    private static byte[] Guarded(int length)
    {
        var bytes = new byte[length + 16];
        bytes.AsSpan().Fill(0xEE);
        return bytes;
    }

    private static void AssertGuarded(byte[] bytes)
    {
        Assert.True(bytes.AsSpan(0, 8).IndexOfAnyExcept((byte)0xEE) < 0 && bytes.AsSpan(bytes.Length - 8).IndexOfAnyExcept((byte)0xEE) < 0,
            "bytes were written outside the program's buffer");
    }
}
