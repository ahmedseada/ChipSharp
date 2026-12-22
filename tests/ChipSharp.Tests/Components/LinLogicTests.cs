using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' LIN on .NET, a commander and a responder on one line of the test's own (<see cref="BreakLine"/>): the
/// 64 protected identifiers and the checksums of the LIN Specification Package 2.2A; frames of 1 to 8 bytes both ways at the
/// speeds LIN has, by polling and from a handler, with the break, the delimiter and the response's time as 2.3 has them; each
/// thing that can go wrong, and what both ends say of it; and a responder whose program is away too long, which never answers
/// into the next frame.
/// </summary>
public sealed class LinLogicTests
{
    // --- identifiers and checksums

    [Fact]
    public void Each_identifier_has_its_parity_bits_and_one_wrong_bit_never_gives_it_back()
    {
        // LIN Specification Package 2.2A, 2.8.2, table 2.4: the protected identifiers, 0 to 63
        byte[] table =
        [
            0x80, 0xC1, 0x42, 0x03, 0xC4, 0x85, 0x06, 0x47, 0x08, 0x49, 0xCA, 0x8B, 0x4C, 0x0D, 0x8E, 0xCF,
            0x50, 0x11, 0x92, 0xD3, 0x14, 0x55, 0xD6, 0x97, 0xD8, 0x99, 0x1A, 0x5B, 0x9C, 0xDD, 0x5E, 0x1F,
            0x20, 0x61, 0xE2, 0xA3, 0x64, 0x25, 0xA6, 0xE7, 0xA8, 0xE9, 0x6A, 0x2B, 0xEC, 0xAD, 0x2E, 0x6F,
            0xF0, 0xB1, 0x32, 0x73, 0xB4, 0xF5, 0x76, 0x37, 0x78, 0x39, 0xBA, 0xFB, 0x3C, 0x7D, 0xFE, 0xBF,
        ];
        for (var id = 0; id < 64; id++)
        {
            Assert.Equal(table[id], Lin.ProtectedIdentifier(id));
            Assert.Equal(id, Lin.Identifier(table[id]));
            for (var bit = 0; bit < 8; bit++)
            {
                Assert.NotEqual(id, Lin.Identifier((byte)(table[id] ^ (1 << bit))));
            }
        }
    }

    [Fact]
    public void The_checksum_is_the_inverted_sum_with_carry_of_the_data_and_from_LIN_2_on_the_identifier()
    {
        Assert.Equal(0xE6, Lin.Checksum(1, LinChecksum.Classic, 0x4A, 0x55, 0x93, 0xE5));      // the specification's example, table 2.5
        Assert.Equal(Lin.Checksum(60, LinChecksum.Classic, 1, 2), Lin.Checksum(60, LinChecksum.Enhanced, 1, 2));
        Assert.Equal(Lin.Checksum(61, LinChecksum.Classic, 1, 2), Lin.Checksum(61, LinChecksum.Enhanced, 1, 2));
        var random = new Random(1);
        for (var i = 0; i < 5_000; i++)
        {
            var (id, data) = (random.Next(60), new byte[random.Next(1, 9)]);
            random.NextBytes(data);
            // sum with carry: a number's remainder by 255, but 255 itself for a sum that is not 0
            var sum = data.Sum(b => b) + Lin.ProtectedIdentifier(id);
            Assert.Equal((byte)~(sum % 255 == 0 ? 255 : sum % 255), Lin.Checksum(id, LinChecksum.Enhanced, data));
        }
    }

    // --- a commander and a responder

    /// <summary>The speeds, whether the responder runs in a handler, and the bits of quiet after which its port hands bytes on.</summary>
    public static TheoryData<int, bool, int> Buses => new()
    {
        { 1_000, false, 0 }, { 2_400, true, 0 }, { 9_600, false, 10 }, { 19_200, false, 0 }, { 19_200, true, 0 }, { 19_200, true, 10 },
        { 19_200, true, 32 }, { 20_000, false, 32 },
    };

    [Theory]
    [MemberData(nameof(Buses))]
    public void Frames_of_every_length_go_both_ways_in_the_time_LIN_gives_them(int baud, bool inHandler, int quiet)
    {
        var bus = new Bus(baud, inHandler, quiet);
        var random = new Random(3);
        for (var n = 0; n < 60; n++)
        {
            var (id, data) = (random.Next(62), new byte[n % 8 + 1]);
            random.NextBytes(data);
            if (n % 5 == 0)
            {
                data.AsSpan().Fill((byte)(n % 2 * 255));                         // the longest runs of one level
            }

            bus.Checksum = (LinChecksum)(n / 8 % 2);
            bus.Line.Log.Clear();
            if (n / 16 % 2 == 0)
            {
                bus.Subscribe(id, data.Length);
                Assert.Equal(LinStatus.Ok, bus.Tell(id, data));
                Assert.Equal(["received"], bus.Events);
                Assert.Equal(data, bus.Took);
            }
            else
            {
                bus.Publish(id, data);
                Assert.Equal((LinStatus.Ok, Convert.ToHexString(data)), bus.Ask(id, data.Length));
                Assert.Equal(["sent"], bus.Events);

                // the response is over within 1.4 times its nominal length (2.3.2), the pause before it counted in
                var identifier = bus.Line.Log.Last(sent => sent.By == bus.Commander && sent.What >= 0);
                var response = bus.Line.Log.Where(sent => sent.By == bus.Responder).ToList();
                var header = identifier.At + identifier.Length;
                Assert.True(response[0].At >= header, "the response began inside the header's last stop bit");
                if (quiet == 0 || 4 * (data.Length + 1) > quiet + 1)            // the shorter ones are late by the event: documented
                {
                    Assert.True(response[^1].At + response[^1].Length - header <= 14 * (data.Length + 1) * bus.Line.Bit,
                        $"{data.Length} bytes took {(response[^1].At + response[^1].Length - header) / bus.Line.Bit:0.0} bits");
                }
            }

            // the header: a break of 13 bits at least, a delimiter of one, the sync byte (2.3.1.1, 2.3.1.2)
            var begin = bus.Line.Log[0];
            Assert.Equal((BreakLine.Break, 0x55), (begin.What, bus.Line.Log[1].What));
            Assert.InRange(begin.Length / bus.Line.Bit, 13, 13.2);
            Assert.InRange((bus.Line.Log[1].At - begin.At - begin.Length) / bus.Line.Bit, 1, 3);
        }
    }

    [Theory]
    [MemberData(nameof(Buses))]
    public void Each_thing_that_goes_wrong_has_its_word_at_both_ends_and_the_next_frame_is_good(int baud, bool inHandler, int quiet)
    {
        var bus = new Bus(baud, inHandler, quiet);
        bus.Subscribe(16, 2);
        bus.Publish(17, [10, 20]);
        const string Nothing = "6363";                                           // the program's span as it was: data only with Ok

        Assert.Equal((LinStatus.Ok, "0A14"), bus.Ask(17, 2));
        Assert.Equal((LinStatus.NoResponse, Nothing), bus.Ask(18, 2));
        Assert.Empty(bus.Events);
        Assert.Equal(LinStatus.Refused, bus.Ask(62, 2).Status);
        Assert.Equal(LinStatus.Refused, bus.Ask(17, 0).Status);
        Assert.Equal(LinStatus.Refused, bus.Tell(16, new byte[9]));
        Assert.Equal(LinStatus.Refused, bus.Tell(-1, 1));

        bus.ResponderChecksum = LinChecksum.Classic;                             // the two ends do not agree
        Assert.Equal((LinStatus.BadChecksum, Nothing), bus.Ask(17, 2));
        Assert.Equal(LinStatus.Ok, bus.Tell(16, 1, 2));
        Assert.Equal(["error BadChecksum"], bus.Events);
        bus.Checksum = LinChecksum.Enhanced;

        bus.Publish(17, [10, 20, 30, 40]);
        Assert.Equal((LinStatus.TooLong, Nothing), bus.Ask(17, 2));
        bus.Publish(17, [10]);
        Assert.Equal((LinStatus.Incomplete, Nothing), bus.Ask(17, 2));
        bus.Publish(17, [10, 20]);
        Assert.Equal(LinStatus.Ok, bus.Tell(16, 1));                             // one byte short: known at the next break
        Assert.Empty(bus.Events);
        bus.Tell(20, 1);
        Assert.Equal(["error Incomplete"], bus.Events);

        bus.Line.Damage = (value, _) => value == Lin.ProtectedIdentifier(17) ? value ^ 64 : value;
        Assert.Equal((LinStatus.Disturbed, Nothing), bus.Ask(17, 2));
        Assert.Equal(["error BadParity"], bus.Events);
        bus.Line.Damage = (value, _) => value == 0x55 ? 0x54 : value;
        Assert.Equal((LinStatus.Disturbed, Nothing), bus.Ask(17, 2));
        Assert.Equal(["error BadSync"], bus.Events);
        bus.Line.Damage = (value, by) => by == bus.Responder && value == 10 ? 11 : value;
        Assert.Contains(bus.Ask(17, 2), new[] { (LinStatus.Incomplete, Nothing), (LinStatus.BadChecksum, Nothing) });
        Assert.Equal(["error Disturbed"], bus.Events);
        bus.Line.Damage = (value, by) => by == bus.Commander && value == 200 ? 201 : value;
        Assert.Equal(LinStatus.Disturbed, bus.Tell(16, 200, 2));
        bus.Line.Damage = (_, _) => null;                                        // nothing comes back: no supply on the bus
        Assert.Equal((LinStatus.Silent, Nothing), bus.Ask(17, 2));
        bus.Line.Damage = (value, by) => by == bus.Responder ? null : value;     // the responder's transmitter is dead
        Assert.Equal((LinStatus.NoResponse, Nothing), bus.Ask(17, 2));
        bus.Tell(20, 1);
        Assert.Contains("error Silent", bus.Events);

        Assert.Equal((LinStatus.Ok, "0A14"), bus.Ask(17, 2));
        Assert.Equal(["sent"], bus.Events);
        Assert.Equal(LinStatus.Ok, bus.Tell(16, 5, 6));
        Assert.Equal(["received"], bus.Events);
    }

    [Fact]
    public void After_any_byte_of_a_frame_was_changed_or_lost_the_next_frame_is_good()
    {
        var bus = new Bus(19_200, inHandler: false, quiet: 0);
        bus.Publish(17, [10, 20]);
        var random = new Random(5);
        var wrong = 0;
        for (var n = 0; n < 400; n++)
        {
            var (hit, at) = (random.Next(8), 0);
            bus.Line.Damage = (value, _) => at++ == hit ? random.Next(3) == 0 ? null : random.Next(256) : value;
            var (status, data) = bus.Ask(17, 2);
            wrong += status == LinStatus.Ok && data != "0A14" ? 1 : 0;           // possible when a changed checksum fits: one in 256
            Assert.Equal((LinStatus.Ok, "0A14"), bus.Ask(17, 2));
        }

        Assert.InRange(wrong, 0, 2);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(1_000)]
    [InlineData(3_000)]
    [InlineData(6_000)]
    public void A_program_that_was_away_too_long_does_not_answer_into_the_next_frame(int loop)
    {
        var line = new BreakLine(1e6 / 19_200);
        var (commanders, responders) = (line.Add(cost: 3), line.Add(cost: 3, capacity: 64));
        var commander = new LinCommanderCore<BreakLineUart>(new BreakLineUart(commanders));
        var responder = new LinResponderCore<BreakLineUart>(new BreakLineUart(responders));
        var (next, sent, late) = (0.0, 0, 0);
        line.Meanwhile = () =>
        {
            if (line.Time < next)
            {
                return;
            }

            for (var e = responder.Update(); e != LinEvent.None; e = responder.Update())
            {
                if (e == LinEvent.Header)
                {
                    _ = responder.Respond(1, 2) ? sent++ : late++;
                    Assert.True(responder.Status is LinStatus.Ok or LinStatus.Late);
                }
            }

            next = line.Time + loop;
        };
        var latest = 0.0;
        for (var n = 0; n < 300; n++)
        {
            line.Log.Clear();
            commander.Request(17, new byte[2]);
            line.Run(10_000 + n * 13 % 700);
            var header = line.Log.Last(s => s.By == commanders);
            if (line.Log.FirstOrDefault(s => s.By == responders) is { Length: > 0 } answer)
            {
                latest = Math.Max(latest, (answer.At - header.At - header.Length) / line.Bit);
            }
        }

        // a response of two bytes ends before the next break could be over: it may begin 12 bits late, and a little for the last look
        Assert.InRange(latest, 0, 26);
        Assert.True(sent + late is > 250 and <= 300);
        Assert.Equal(loop >= 3_000, late > 0);
    }

    // --- helpers

    /// <summary>
    /// A commander and a responder on one bus. The responder publishes one identifier's data and takes another's, as the test
    /// says, and <see cref="Events"/> has what it was told since the last frame began.
    /// </summary>
    private sealed class Bus
    {
        private LinCommanderCore<BreakLineUart> _commander;
        private LinResponderCore<BreakLineUart> _responder;
        private (int Id, byte[] Data) _published = (-1, []);
        private (int Id, int Length) _subscribed = (-1, 0);

        public Bus(int baud, bool inHandler, int quiet)
        {
            Line = new BreakLine(1e6 / baud);
            Commander = Line.Add(cost: 3, quiet: quiet);
            Responder = Line.Add(cost: 0.05, quiet: quiet, capacity: 64, depth: quiet > 0 ? 32 : 2);
            _commander = new(new BreakLineUart(Commander), baud);
            _responder = new(new BreakLineUart(Responder), baud);
            Line.Meanwhile = () =>
            {
                for (var e = _responder.Update(inHandler); e != LinEvent.None; e = _responder.Update(inHandler))
                {
                    Handle(e);
                }
            };
        }

        public BreakLine Line { get; }

        public BreakLinePort Commander { get; }

        public BreakLinePort Responder { get; }

        public List<string> Events { get; } = [];

        public byte[] Took { get; private set; } = [];

        public LinChecksum Checksum
        {
            set => _commander.Checksum = _responder.Checksum = value;
        }

        public LinChecksum ResponderChecksum
        {
            set => _responder.Checksum = value;
        }

        public void Publish(int id, byte[] data) => (_published, _subscribed) = ((id, data), _subscribed.Id == id ? (-1, 0) : _subscribed);

        public void Subscribe(int id, int length) => (_subscribed, _published) = ((id, length), _published.Id == id ? (-1, []) : _published);

        public (LinStatus Status, string Data) Ask(int id, int length)
        {
            Events.Clear();
            var data = new byte[length];
            data.AsSpan().Fill(0x63);
            var status = _commander.Request(id, data);
            Settle();
            return (status, Convert.ToHexString(data));
        }

        public LinStatus Tell(int id, params byte[] data)
        {
            Events.Clear();
            var status = _commander.Send(id, data);
            Settle();
            return status;
        }

        private void Settle()
        {
            Line.Damage = null;
            Line.Run(60 * Line.Bit);
        }

        private void Handle(LinEvent e)
        {
            switch (e)
            {
                case LinEvent.Header when _responder.Id == _published.Id:
                    if (!_responder.Respond(_published.Data))
                    {
                        Events.Add("not sent " + _responder.Status);
                    }

                    break;
                case LinEvent.Header when _responder.Id == _subscribed.Id:
                    Assert.True(_responder.Receive(_subscribed.Length));
                    break;
                case LinEvent.Received:
                    Took = [.. Enumerable.Range(0, _responder.Length).Select(i => _responder[i])];
                    Events.Add("received");
                    break;
                case LinEvent.Sent:
                    Events.Add("sent");
                    break;
                case LinEvent.Error:
                    Events.Add("error " + _responder.Status);
                    break;
            }
        }
    }
}
