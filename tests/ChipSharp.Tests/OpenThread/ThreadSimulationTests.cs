using ChipSharp.Tests.Host;
using ChipSharp.Tests.Library;
using ChipSharp.Tests.Support;
using ChipSharp.Targets;

namespace ChipSharp.Tests.OpenThread;

/// <summary>
/// The Thread core every chip shares (chipsharp_thread.c) over its OpenThread port (chipsharp_thread_openthread.c) with
/// OpenThread's own code under them, on its simulated radio: what the PC's stand-in only plays (ThreadHostTests). The boards'
/// commands and answers are node.c's; the roles are ThreadRole's numbers, the states ThreadNetworkState's, and the second
/// number of an answer is ThreadError's.
/// </summary>
public sealed class ThreadSimulationTests
{
    private const int Sleepy = 0, EndDevice = 1, Router = 2;

    private const string Off = "0", Searching = "1", Child = "2", IsRouter = "3", Leader = "4";

    [OpenThreadTheory]
    [InlineData(Sleepy)]
    [InlineData(EndDevice)]
    public async Task A_board_joins_the_network_another_made_and_they_talk(int role)
    {
        await using var air = new Air();
        var (first, second) = (await air.RouterBoardAsync(1), await air.EndDeviceBoardAsync(2));
        Assert.Equal(("0", Off, "0 2 ", "0 2"), (await second.AskAsync("has"), await second.AskAsync("state"),
            await second.AskAsync("export"), await second.AskAsync($"join {role} 1000")));

        var credentials = await first.CreateAsync();
        await second.JoinAsync(credentials, role);
        Assert.Equal(("1", Child), (await second.AskAsync("has"), await second.AskAsync("state")));
        Assert.Equal(credentials, await second.ExportAsync());

        // the sender a message names is the address its board gives as its own
        var (one, two) = (await first.AddressAsync(), await second.AddressAsync());
        Assert.NotEqual(one, two);
        Assert.Equal(("1 0", "1 0"), (await first.AskAsync("open 5683"), await second.AskAsync("open 5684")));
        Assert.Equal("1 0", await second.AskAsync($"send {one} 5683"));
        Assert.Equal($"0 {two} 5684 ", await first.AskAsync("receive 5000"));
        Assert.Equal("1 0", await second.AskAsync("send all 5683 01ff"));
        Assert.Equal($"2 {two} 5684 01ff", await first.AskAsync("receive 5000"));
        Assert.Equal("1 0", await second.AskAsync("send routers 5683 02"));
        Assert.Equal($"1 {two} 5684 02", await first.AskAsync("receive 5000"));

        // a sleepy one asks for its messages every 3 seconds
        Assert.Equal("1 0", await first.AskAsync($"send {two} 5684 030405"));
        Assert.Equal($"3 {one} 5683 030405", await second.AskAsync("receive 5000"));

        // and gets none of those to all boards
        Assert.Equal("1 0", await first.AskAsync("send all 5684 06"));
        Assert.Equal(role == Sleepy ? "-1" : $"1 {one} 5683 06", await second.AskAsync("receive 5000"));

        // a board that keeps a network makes and takes no other
        Assert.Equal(("0 3", "0 3"), (await first.AskAsync("create other 1000"), await second.AskAsync("import " + credentials)));

        Assert.Equal("done", await second.AskAsync("leave"));
        Assert.Equal((Off, new string('0', 32), "0 7"), (await second.AskAsync("state"), await second.AddressAsync(),
            await second.AskAsync($"send {one} 5683 07")));
        Assert.Equal("1 0", await second.AskAsync($"join {role} 60000"));
        Assert.Equal(two, await second.AddressAsync());
    }

    [OpenThreadFact]
    public async Task A_joining_code_lets_a_board_in_and_a_wrong_one_does_not()
    {
        await using var air = new Air();
        var (first, late, wrong, router) = (await air.RouterBoardAsync(1), await air.EndDeviceBoardAsync(2),
            await air.EndDeviceBoardAsync(3), await air.RouterBoardAsync(4));
        var credentials = Records(await first.CreateAsync());

        // nobody lets it in: it looks until its time is over, and keeps nothing
        Assert.Equal("0 1", await late.AskAsync("code J01NME 1 8000"));
        Assert.Equal(("0", Off), (await late.AskAsync("has"), await late.AskAsync("state")));

        // someone does while it looks
        var joining = late.AskAsync("code J01NME 1 90000");
        await Task.Delay(TimeSpan.FromSeconds(5));
        Assert.Equal("1 0", await first.AskAsync("admit J01NME"));
        Assert.Equal("1 0", await joining);
        Assert.Equal(credentials, Records(await late.ExportAsync()));

        Assert.Equal("0 6", await wrong.AskAsync("code WR0NGC0DE 1 60000"));
        Assert.Equal(("0", Off), (await wrong.AskAsync("has"), await wrong.AskAsync("state")));
        Assert.Equal("1 0", await wrong.AskAsync("code J01NME 0 90000"));

        Assert.Equal("1 0", await router.AskAsync("code J01NME 2 90000"));
        Assert.Equal(credentials, Records(await router.ExportAsync()));
        Assert.Equal("0 3", await router.AskAsync("code J01NME 2 90000"));
    }

    [OpenThreadFact]
    public async Task A_board_adds_another_by_its_code_and_nobody_after_that()
    {
        await using var air = new Air();
        var (first, second, third) = (await air.RouterBoardAsync(1), await air.EndDeviceBoardAsync(2), await air.EndDeviceBoardAsync(3));
        Assert.Equal("0 2", await first.AskAsync("add J01NME 1000"));
        var credentials = Records(await first.CreateAsync());
        Assert.Equal("0 5", await first.AskAsync("add J01N 1000"));

        var adding = first.AskAsync("add J01NME 90000");
        Assert.Equal("1 0", await second.AskAsync("code J01NME 1 90000"));
        Assert.Equal("1 0", await adding);
        Assert.Equal(credentials, Records(await second.ExportAsync()));
        Assert.Equal(Child, await second.AskAsync("state"));

        // the call is over, and nobody gets in any more
        Assert.Equal(("0 1", "0"), (await third.AskAsync("code J01NME 1 10000"), await third.AskAsync("has")));

        // a board with another code is told so, and the one that adds waits on for the right one until its time is over
        adding = first.AskAsync("add J01NME 25000");
        Assert.Equal("0 6", await third.AskAsync("code WR0NGC0DE 1 20000"));
        Assert.Equal("0 6", await adding);
        adding = first.AskAsync("add J01NME 90000");
        Assert.Equal("0 6", await third.AskAsync("code WR0NGC0DE 1 60000"));
        Assert.Equal("1 0", await third.AskAsync("code J01NME 0 90000"));
        Assert.Equal("1 0", await adding);

        // nobody came at all; and a board that left its network adds none
        Assert.Equal("0 1", await first.AskAsync("add J01NME 3000"));
        Assert.Equal((Leader, "done"), (await first.AskAsync("state"), await first.AskAsync("leave")));
        Assert.Equal("0 7", await first.AskAsync("add J01NME 3000"));
    }

    /// <summary>
    /// The leader has one commissioner at a time (OpenThread's src/core/meshcop/meshcop_leader.cpp), and knows two of the same
    /// name for one: the boards' names are their own (chipsharp_thread_openthread.c), so the second is refused, and not the
    /// first one ended.
    /// </summary>
    [OpenThreadFact]
    public async Task While_one_board_adds_another_is_busy_and_an_end_device_adds_too()
    {
        await using var air = new Air();
        var (first, second, third) = (await air.RouterBoardAsync(1), await air.RouterBoardAsync(2), await air.EndDeviceBoardAsync(3));
        await second.JoinAsync(await first.CreateAsync(), EndDevice);

        // the end device has the role, and the network's own leader is refused
        var adding = second.AskAsync("add J01NME 90000");
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal("0 9", await first.AskAsync("add J01NME 90000"));
        Assert.Equal("1 0", await third.AskAsync("code J01NME 1 90000"));
        Assert.Equal("1 0", await adding);
        Assert.Equal((Child, Leader), (await second.AskAsync("state"), await first.AskAsync("state")));

        // the role is free again once the leader heard that the first is done with it
        Assert.Equal("done", await first.AskAsync("wait 2000"));
        Assert.Equal("0 1", await first.AskAsync("add J01NME 3000"));

        // someone's app adds boards: a ChipSharp board is refused beside it as well
        Assert.Equal("1 0", await first.AskAsync("admit J01NME"));
        Assert.Equal("0 9", await second.AskAsync("add J01NME 90000"));
    }

    [OpenThreadFact]
    public async Task A_network_outlives_a_power_cut_of_each_board()
    {
        await using var air = new Air();
        var (first, second) = (await air.RouterBoardAsync(1), await air.EndDeviceBoardAsync(2));
        var credentials = await first.CreateAsync();
        await second.JoinAsync(credentials, EndDevice);
        var (one, two) = (await first.AddressAsync(), await second.AddressAsync());

        second = await air.RestartAsync(second);
        Assert.Equal(("1", Off), (await second.AskAsync("has"), await second.AskAsync("state")));
        Assert.Equal("1 0", await second.AskAsync("join 1 60000"));
        Assert.Equal(two, await second.AddressAsync());

        first = await air.RestartAsync(first);
        Assert.Equal(credentials, await first.ExportAsync());
        Assert.Equal("1 0", await first.AskAsync("join 2 60000"));
        Assert.Equal((Leader, one), (await first.AskAsync("state"), await first.AddressAsync()));
        Assert.Equal(("1 0", "1 0"), (await first.AskAsync("open 7"), await second.AskAsync("open 7")));
        await second.ReachAsync(first, 7, "01");
        await first.ReachAsync(second, 7, "02");

        // an end device never leads: alone it goes on looking
        await second.CutPowerAsync();
        first = await air.RestartAsync(first);
        Assert.Equal("0 1", await first.AskAsync("join 1 8000"));
        Assert.Equal(Searching, await first.AskAsync("state"));
    }

    [OpenThreadFact]
    public async Task A_forgotten_network_is_gone_and_the_next_one_works()
    {
        await using var air = new Air();
        var (first, second) = (await air.RouterBoardAsync(1), await air.EndDeviceBoardAsync(2));
        var old = await first.CreateAsync("old");
        await second.JoinAsync(old, EndDevice);

        // the same network again
        Assert.Equal("done", await second.AskAsync("forget"));
        Assert.Equal(("0", Off, "0 2 "), (await second.AskAsync("has"), await second.AskAsync("state"), await second.AskAsync("export")));
        await second.JoinAsync(old, EndDevice);

        // a new one, with other keys
        Assert.Equal("done", await first.AskAsync("forget"));
        Assert.Equal("0", await first.AskAsync("has"));
        var other = await first.CreateAsync("new");
        Assert.NotEqual(Records(old)["05"], Records(other)["05"]);
        Assert.Equal("done", await second.AskAsync("forget"));
        await second.JoinAsync(other, EndDevice);
        Assert.Equal(("1 0", "1 0"), (await first.AskAsync("open 7"), await second.AskAsync("open 7")));
        await second.ReachAsync(first, 7, "01");

        Assert.Equal("done", await second.AskAsync("forget"));
        second = await air.RestartAsync(second);
        Assert.Equal("0", await second.AskAsync("has"));
    }

    [OpenThreadFact]
    [RunsLong]
    public async Task A_router_changes_its_role_and_leads_once_the_leader_is_gone()
    {
        // the others take a leader for gone after two minutes: OpenThread's clock runs 6 times as fast here
        await using var air = new Air(speed: 6);
        var (first, second, third) = (await air.RouterBoardAsync(1), await air.RouterBoardAsync(2), await air.EndDeviceBoardAsync(3));
        Assert.Equal(("done", "done"), (await first.AskAsync("hurry"), await second.AskAsync("hurry")));
        var credentials = await first.CreateAsync();
        await second.JoinAsync(credentials, Router);
        Assert.Equal(IsRouter, await second.AskAsync("until 3 120000"));
        var address = await second.AddressAsync();

        Assert.Equal("1 0", await second.AskAsync("join 1 60000"));
        Assert.Equal((Child, address), (await second.AskAsync("state"), await second.AddressAsync()));
        Assert.Equal("1 0", await second.AskAsync("join 2 60000"));
        Assert.Equal(IsRouter, await second.AskAsync("until 3 120000"));

        await third.JoinAsync(credentials, EndDevice);
        await first.CutPowerAsync();
        Assert.Equal(Leader, await second.AskAsync("until 4 400000"));
        Assert.Equal(address, await second.AddressAsync());
        Assert.Equal(("1 0", "1 0"), (await second.AskAsync("open 7"), await third.AskAsync("open 7")));
        await third.ReachAsync(second, 7, "01", seconds: 300);
    }

    [OpenThreadFact]
    public async Task The_longest_message_arrives_and_a_burst_is_refused_not_lost()
    {
        await using var air = new Air();
        var (first, second) = (await air.RouterBoardAsync(1), await air.EndDeviceBoardAsync(2));
        await second.JoinAsync(await first.CreateAsync(), EndDevice);
        var (one, two) = (await first.AddressAsync(), await second.AddressAsync());

        // Thread's own ports
        Assert.Equal(("0 8", "0 8"), (await first.AskAsync("open 19788"), await first.AskAsync("open 61631")));
        Assert.Equal(("1 0", "1 0"), (await first.AskAsync("open 65535"), await second.AskAsync("open 1")));

        // ThreadNetwork.MaxMessage to one board, to all of them, and to itself; the longest another maker's board may send
        var longest = string.Concat(Enumerable.Range(0, 1224).Select(i => $"{i * 7 & 255:x2}"));
        Assert.Equal("1 0", await second.AskAsync($"send {one} 65535 {longest}"));
        Assert.Equal($"1224 {two} 1 {longest}", await first.AskAsync("receive 8000"));
        Assert.Equal("1 0", await first.AskAsync($"send all 1 {longest}"));
        Assert.Equal($"1224 {one} 65535 {longest}", await second.AskAsync("receive 8000"));
        Assert.Equal("1 0", await first.AskAsync($"send {one} 65535 {longest}"));
        Assert.Equal($"1224 {one} 65535 {longest}", await first.AskAsync("receive 8000"));
        Assert.Equal("1 0", await first.AskAsync($"send {two} 1 {longest}0102030405060708"));
        Assert.Equal($"1232 {one} 65535 {longest}0102030405060708", await second.AskAsync("receive 8000"));

        // more than there is memory for: Send says so, and what it took arrives in order
        var took = new List<string>();
        for (var i = 0; i < 200; i++)
        {
            var said = await second.AskAsync($"send {one} 65535 {i:x4}");
            Assert.Contains(said, new[] { "1 0", "0 9" });
            if (said == "1 0")
            {
                took.Add($"{i:x4}");
            }
        }

        Assert.InRange(took.Count, 10, 199);
        var came = new List<string>();
        for (string line; (line = await first.AskAsync("receive 2000")) != "-1";)
        {
            came.Add(line[^4..]);
        }

        Assert.Equal(took, came);

        // a closed port takes nothing
        Assert.Equal(("done", "1 0"), (await first.AskAsync("close"), await second.AskAsync($"send {one} 65535 01")));
        Assert.Equal(("-1", "1 0", "-1"), (await first.AskAsync("receive 1000"), await first.AskAsync("open 65535"), await first.AskAsync("receive 1000")));
    }

    [OpenThreadFact]
    public async Task Credentials_that_are_no_network_s_are_refused_and_not_kept()
    {
        await using var air = new Air();
        var board = await air.EndDeviceBoardAsync(1);
        const string Channel = "000300000f", PanId = "01021234", ExtendedPanId = "02081122334455667788", Name = "0304686f6d65";
        const string Rest = Channel + PanId + ExtendedPanId + Name;
        var key = "0510" + string.Concat(Enumerable.Range(1, 16).Select(i => $"{i:x2}"));
        foreach (var bad in new[]
        {
            Rest, Rest + "0500", Rest + "050f" + key[4..34],
            "0003000000" + PanId + ExtendedPanId + Name + key, "000300001b" + PanId + ExtendedPanId + Name + key,
            Channel + PanId + ExtendedPanId + "0301ff" + key,
        })
        {
            Assert.Equal((bad, "0 4", "0"), (bad, await board.AskAsync("import " + bad), await board.AskAsync("has")));
        }

        Assert.Equal(("1 0", "1"), (await board.AskAsync("import " + Rest + key), await board.AskAsync("has")));
        Assert.Equal(Rest + key, await board.ExportAsync());

        // those the PC's stand-in gives look like a network's but have no key: no board takes them
        Assert.Equal("done", await board.AskAsync("forget"));
        var scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var program = PcProgram.Build("""
                using System;
                using ChipSharp.Hardware;
                Span<char> credentials = stackalloc char[ThreadNetwork.MaxCredentials];
                ThreadNetwork.Create("Workshop");
                foreach (var digit in credentials[..ThreadNetwork.Export(credentials)]) Console.Write(digit);
                """, "StandIn", new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("host"), scratch);
            var run = await PcProgram.RunAsync(program, scratch, ("CHIPSHARP_THREAD_SCRIPT", null), ("CHIPSHARP_THREAD_TRACE", null));
            Assert.Contains("0308576f726b73686f70", run.Output, StringComparison.Ordinal);
            Assert.Equal(("0 4", "0"), (await board.AskAsync("import " + run.Output.Trim()), await board.AskAsync("has")));
        }
        finally
        {
            Scratch.Delete(scratch);
        }
    }

    /// <summary>A dataset's records by type: a board that joined by code keeps the same ones in another order.</summary>
    private static SortedDictionary<string, string> Records(string credentials)
    {
        var records = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (var at = 0; at < credentials.Length;)
        {
            var end = at + 4 + Convert.ToInt32(credentials.Substring(at + 2, 2), 16) * 2;
            records.Add(credentials.Substring(at, 2), credentials[(at + 4)..end]);
            at = end;
        }

        return records;
    }
}
