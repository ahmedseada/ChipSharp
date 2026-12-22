using ChipSharp.Components;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' DMX512 on .NET, over a line of the test's own (<see cref="BreakLine"/>): the sender's frames (a break
/// of 176 us, a mark, the start code and at most 512 slots back to back, two breaks at least 1204 us apart, the rate it is
/// given, and what it does when the program was away); the receiver's events for short, long, empty and other frames, before
/// the first break and after the last one; and 1,500 lines with random frames, buffers and polling, from Main and from a
/// handler, where no level it shows is another slot's and nothing is written past the program's span. The limits are those the
/// drivers' comments cite (Microchip's AN1659 and the Open Lighting project's page).
/// </summary>
public sealed class DmxLogicTests
{
    private const double Bit = 4;                                               // 250 kbit/s
    private const int CharacterBits = 11;                                       // 8N2

    // --- the sender

    [Fact]
    public void A_frame_is_a_break_a_mark_the_start_code_and_at_most_512_slots_back_to_back()
    {
        var line = new BreakLine(Bit, CharacterBits);
        var port = line.Add(hearsItself: false);
        var sender = new DmxSenderCore<BreakLineUart>(new BreakLineUart(port));
        var levels = Levels(600);

        sender.Send([]);
        sender.Send(levels.AsSpan(0, 3), startCode: 23);
        sender.Send(levels);
        port.Wait();

        var frames = Frames(line);
        Assert.Equal([1, 4, 513], frames.Select(frame => frame.Bytes.Count));
        Assert.Equal([23, .. levels[..3]], frames[1].Bytes.Select(b => (byte)b.What));
        Assert.Equal([0, .. levels[..512]], frames[2].Bytes.Select(b => (byte)b.What));
        Assert.All(frames, frame => Assert.InRange(frame.Break.Length, 92, 200));                          // over 92 us; it says 176
        Assert.All(frames, frame => Assert.InRange(frame.Bytes[0].At - frame.Break.At - frame.Break.Length, 12, 40));
        Assert.All(frames.Zip(frames.Skip(1)), pair => Assert.InRange(pair.Second.Break.At - pair.First.Break.At, 1_204, 1_240));
        Assert.All(frames[2].Bytes.Zip(frames[2].Bytes.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, 44, 45));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(5_000)]
    public void Update_sends_whole_frames_at_its_rate_however_slow_the_programs_loop_is(int loop)
    {
        var line = new BreakLine(Bit, CharacterBits);
        var port = line.Add(hearsItself: false);
        var sender = new DmxSenderCore<BreakLineUart>(new BreakLineUart(port), rate: 40);
        var levels = Levels(512);
        var begun = 0;
        while (line.Time < 2_000_000)
        {
            begun += sender.Update(levels) ? 1 : 0;
            line.Run(loop);
        }

        port.Wait();
        var frames = Frames(line);
        Assert.InRange(frames.Count, loop == 20 ? 79 : 7, 81);
        Assert.InRange(begun, frames.Count - 1, frames.Count + 1);
        Assert.All(frames.SkipLast(1), frame => Assert.Equal([0, .. levels], frame.Bytes.Select(b => (byte)b.What)));
        Assert.All(frames.Zip(frames.Skip(1)), pair => Assert.True(pair.Second.Break.At - pair.First.Break.At >= 1_204));
        Assert.All(line.Log.Zip(line.Log.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At < 1_000_000));
    }

    [Fact]
    public void After_a_pause_of_the_program_in_the_middle_of_a_frame_a_new_one_begins()
    {
        var line = new BreakLine(Bit, CharacterBits);
        var port = line.Add(hearsItself: false);
        var sender = new DmxSenderCore<BreakLineUart>(new BreakLineUart(port));
        var levels = Levels(512);
        while (!sender.Update(levels))
        {
            line.Run(100);
        }

        line.Run(30_000);
        sender.Update(levels);
        port.Wait();
        line.Log.Clear();
        line.Run(2_000_000);                                                    // longer than a mark may be: a second

        sender.Update(levels);
        port.Wait();

        Assert.Equal(BreakLine.Break, line.Log[0].What);
    }

    [Theory]
    [InlineData(1, 499_000, 502_000)]        // two frames a second at least: receivers want one a second
    [InlineData(100, 9_900, 10_300)]
    [InlineData(100_000, 1_204, 1_260)]      // no faster than two breaks may follow each other
    public void The_rate_is_held_to_what_DMX_allows(int rate, int least, int most)
    {
        var line = new BreakLine(Bit, CharacterBits);
        var sender = new DmxSenderCore<BreakLineUart>(new BreakLineUart(line.Add(hearsItself: false)), rate);
        while (line.Time < 1_200_000)
        {
            sender.Update(Levels(4));
        }

        var breaks = Frames(line).Select(frame => frame.Break.At).ToList();
        Assert.All(breaks.Zip(breaks.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, least, most));
    }

    // --- the receiver

    [Fact]
    public void A_receiver_tells_each_kind_of_frame_once_and_when_the_signal_is_lost()
    {
        var line = new BreakLine(Bit, CharacterBits);
        var receiver = new DmxReceiverCore<BreakLineUart>(new BreakLineUart(line.Add(cost: 1)), firstSlot: 509);
        var slots = new byte[8];
        slots.AsSpan().Fill(200);
        List<DmxEvent> Feed(params int[] bytes)
        {
            List<DmxEvent> events = [];
            foreach (var b in bytes)
            {
                line.Deliver(null, b);
                line.Run(44);
                for (var e = receiver.Update(slots); e != DmxEvent.None; e = receiver.Update(slots))
                {
                    events.Add(e);
                }
            }

            return events;
        }

        Assert.Empty(Feed([1, 2, 3, .. new int[600]]));                          // nobody knows whose slots they are
        Assert.False(receiver.HasSignal);

        // 700 bytes: four of the eight slots from 509 on are past the last one, 512
        Assert.Equal([DmxEvent.Frame], Feed([BreakLine.Break, 0, .. Enumerable.Range(1, 700).Select(i => i & 255)]));
        Assert.Equal(4, receiver.Count);
        Assert.Equal([253, 254, 255, 0, 200, 200, 200, 200], slots);
        Feed(BreakLine.Break);
        Assert.Equal(512, receiver.Slots);
        Assert.True(receiver.HasSignal);

        Assert.Equal([DmxEvent.Frame], Feed(0, 1, 2, 3, BreakLine.Break));       // a short one, told at the next break
        Assert.Equal((0, 3), (receiver.Count, receiver.Slots));
        Assert.Equal([DmxEvent.OtherFrame], Feed(23, 1, 2, 3));
        Assert.Equal(23, receiver.StartCode);

        line.Run(1_300_000);
        Assert.Equal(DmxEvent.SignalLost, receiver.Update(slots));
        Assert.Equal(DmxEvent.None, receiver.Update(slots));
        Assert.False(receiver.HasSignal);
        Feed(BreakLine.Break, 5);
        Assert.False(receiver.HasSignal);                                       // another kind of frame is no signal
        Feed(BreakLine.Break, 0, 1);
        Assert.True(receiver.HasSignal);
    }

    [Fact]
    public void No_level_shown_is_another_slots_or_another_frames_whatever_the_buffer_and_the_polling()
    {
        var random = new Random(7);
        var (shown, lost) = (0, 0);
        for (var round = 0; round < 1_500; round++)
        {
            var line = new BreakLine(Bit, CharacterBits);
            var capacity = new[] { 16, 32, 64, 256 }[random.Next(4)];
            var port = line.Add(capacity: capacity, cost: random.Next(1, 9), quiet: capacity == 256 ? random.Next(2) * 32 : 0);
            var first = random.Next(1, 513);
            var length = new[] { random.Next(1, 9), random.Next(1, 100), 512 }[random.Next(3)];
            var receiver = new DmxReceiverCore<BreakLineUart>(new BreakLineUart(port), first);
            var (counts, end) = SendFrames(line, random);
            var inHandler = random.Next(2) == 0;
            var poll = new[] { 10, random.Next(10, 1_000), random.Next(1_000, 4_000), random.Next(2_000, 15_000) }[random.Next(4)];
            poll = inHandler && capacity == 16 ? Math.Min(poll, 300) : poll;
            var slots = new byte[length + 32];
            slots.AsSpan().Fill(0xEE);
            var newest = 0;
            while (line.Time < end + 20_000)
            {
                line.InHandler = inHandler;
                var what = receiver.Update(slots.AsSpan(0, length), inHandler);
                line.InHandler = false;
                if (what == DmxEvent.Frame)
                {
                    shown++;
                    Assert.InRange(receiver.Count, 0, length);
                    if (receiver.Count > 0)
                    {
                        // the frame it was: one with those slots, and never one before the last shown
                        var frame = Enumerable.Range(newest, counts.Count - newest).Reverse().FirstOrDefault(f =>
                            counts[f] >= first + receiver.Count - 1
                            && Enumerable.Range(0, receiver.Count).All(i => slots[i] == Level(f, first + i)), -1);
                        Assert.True(frame >= 0, $"round {round}: the slots shown are no frame's (buffer {capacity}, poll {poll}, handler {inHandler})");
                        newest = frame;
                    }
                }

                line.Run(what == DmxEvent.None ? random.Next(poll / 2, poll + 1) : 5);
            }

            Assert.True(slots.AsSpan(length).IndexOfAnyExcept((byte)0xEE) < 0, $"round {round}: written past the span");
            Assert.True(poll >= 200 || receiver.Lost == 0, $"round {round}: {receiver.Lost} lost though polled every {poll} us");
            lost += receiver.Lost;
        }

        Assert.True(shown > 5_000 && lost > 500, $"{shown} shown, {lost} given up: the lines test one side only");
    }

    // --- helpers

    private static byte[] Levels(int count) => [.. Enumerable.Range(0, count).Select(i => (byte)(7 * i + 1))];

    /// <summary>A level that says its frame and its slot.</summary>
    private static byte Level(int frame, int slot) => (byte)(frame * 131 + slot * 29 + slot / 7);

    private static List<(BreakLine.Sent Break, List<BreakLine.Sent> Bytes)> Frames(BreakLine line)
    {
        var frames = new List<(BreakLine.Sent Break, List<BreakLine.Sent> Bytes)>();
        foreach (var sent in line.Log)
        {
            if (sent.What == BreakLine.Break)
            {
                frames.Add((sent, []));
            }
            else
            {
                frames[^1].Bytes.Add(sent);
            }
        }

        return frames;
    }

    /// <summary>Twelve frames of random lengths, some of another start code, some with pauses in them: each one's slots (-1: another code), and the end.</summary>
    private static (List<int> Counts, double End) SendFrames(BreakLine line, Random random)
    {
        var counts = new List<int>();
        var time = 100.0;
        var pauses = random.Next(3) == 0;
        for (var frame = 0; frame < 12; frame++)
        {
            var count = new[] { random.Next(24, 100), random.Next(24), 512, 512 }[random.Next(4)];
            var code = random.Next(6) == 0 ? random.Next(1, 256) : 0;
            counts.Add(code == 0 ? count : -1);
            var start = time;
            line.At(start + 40, () => line.Deliver(null, BreakLine.Break));
            var at = start + 192;
            for (var slot = 0; slot <= count; slot++)
            {
                var value = slot == 0 ? code : Level(frame, slot);
                line.At(at + 38, () => line.Deliver(null, value));
                at += 44 + (pauses && random.Next(20) == 0 ? random.Next(900) : 0);
            }

            time = Math.Max(at, start + 1_204) + random.Next(3) * random.Next(3_000);
        }

        return (counts, time);
    }
}
