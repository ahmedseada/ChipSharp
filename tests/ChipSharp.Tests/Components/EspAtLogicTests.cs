using System.Diagnostics;
using System.Reflection;
using System.Text;
using ChipSharp.Components;
using ChipSharp.Hardware;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' EspAt on .NET: its logic, EspAtCore, against a model of an ESP-AT modem on the other end of
/// the serial port (<see cref="EspAtModem"/>). Open's commands, with the echo before ATE0, a modem that starts late and
/// one that never answers; Connect's join and address, a wrong password and its reason, the escapes and UTF-8 of a
/// name, Wifi's limits (false here, where Wifi stops the program), an address that comes late, a join whose time ran
/// out and the busy p... the modem answers after it, a connection lost, a Connect while connected, Disconnect; what it
/// does before Open. And the static EspAt: Wifi's four members, signature for signature; before Open it does nothing on
/// .NET, and Open reaches ChipSharp.Hardware's Uart, which runs on a chip only.
/// </summary>
public sealed class EspAtLogicTests
{
    [Fact]
    public void Open_sends_AT_then_turns_the_echo_off_makes_it_a_station_and_leaves_any_network()
    {
        var modem = new EspAtModem { Joined = true };                 // it joined its saved network at power-up
        var core = new EspAtCore<EspAtPort>(new EspAtPort(modem));

        Assert.True(core.Open());

        Assert.Equal(["AT", "ATE0", "AT+CWMODE=1", "AT+CWQAP"], modem.Commands);
        Assert.False(modem.Joined);
        Assert.False(core.IsConnected);
        Assert.Equal(IpAddress.None, core.Address);
    }

    [Fact]
    public void Open_waits_for_a_modem_still_starting_and_says_false_for_one_that_never_answers()
    {
        // Open's waits run on the PC's own clock (Stopwatch), and a busy PC can hold the test up for a while at any point,
        // so what this checks holds however long that is: the modem, not the clock, says when Open gets its OK (a minute
        // is more than any hold-up), and the counts are the most the waits allow.
        var modem = new EspAtModem();
        var ats = 0;
        modem.Answer = command => command == "AT" && ++ats < 3 ? (ats == 2 ? "\u0000ÿready\r\n" : null) : modem.Standard(command);
        var core = new EspAtCore<EspAtPort>(new EspAtPort(modem));
        Assert.True(core.Open(timeoutMilliseconds: 60_000));

        // the first AT gets nothing, the second its "ready", the third its OK; a pause of more than an AT's 200 ms
        // before that OK was read sends one more AT, which the modem answers too
        var sentAt = modem.Commands.TakeWhile(command => command == "AT").Count();
        Assert.True(sentAt >= 3, $"{sentAt} ATs");
        Assert.Equal(["ATE0", "AT+CWMODE=1", "AT+CWQAP"], modem.Commands.Skip(sentAt));

        var silent = new EspAtModem { Answer = _ => null };
        var never = new EspAtCore<EspAtPort>(new EspAtPort(silent));
        var started = Stopwatch.GetTimestamp();
        Assert.False(never.Open(timeoutMilliseconds: 500));
        var took = Stopwatch.GetTimestamp() - started;
        Assert.True(took >= 500 * Stopwatch.Frequency / 1000, $"false after {took * 1000.0 / Stopwatch.Frequency} ms");
        Assert.InRange(silent.Commands.Count, 1, 3);                   // every 200 ms: 3 at most (fewer after a pause)
        Assert.All(silent.Commands, command => Assert.Equal("AT", command));
        var sent = silent.Commands.Count;

        // and then it sends nothing
        Assert.False(never.Connect("lab", "secret"));
        never.Disconnect();
        Assert.False(never.Open(timeoutMilliseconds: 0));
        Assert.Equal(sent, silent.Commands.Count);
    }

    [Fact]
    public void Connect_joins_with_CWJAP_asks_the_address_with_CIFSR_and_is_connected()
    {
        var (modem, core) = Opened();

        Assert.True(core.Connect("lab", "secret"));

        Assert.Equal(["AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR"], modem.Commands);
        Assert.True(core.IsConnected);
        Assert.Equal(new IpAddress(192, 168, 1, 42), core.Address);
        Assert.Equal(0, core.Reason);
    }

    [Fact]
    public void A_wrong_password_fails_with_the_modems_reason_and_leaves_it_not_connected()
    {
        var (modem, core) = Opened();

        Assert.False(core.Connect("lab", "wrong"));

        Assert.Equal(["AT+CWJAP=\"lab\",\"wrong\""], modem.Commands);  // no address asked
        Assert.Equal(2, core.Reason);
        Assert.False(core.IsConnected);
        Assert.Equal(IpAddress.None, core.Address);

        // an ERROR (a command the modem did not take) is false too, and the next join goes straight on
        modem.Answer = command => command.StartsWith("AT+CWJAP", StringComparison.Ordinal) ? "\r\nERROR\r\n" : modem.Standard(command);
        Assert.False(core.Connect("lab", "secret"));
        modem.Answer = modem.Standard;
        Assert.True(core.Connect("lab", "secret"));
        Assert.Equal(0, core.Reason);
        Assert.Equal(["AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR"], modem.Commands.TakeLast(2));
    }

    [Fact]
    public void The_name_and_password_go_in_UTF8_with_a_backslash_before_each_quote_comma_and_backslash()
    {
        var (modem, core) = Opened();
        modem.Network = "my \"net\",x\\y";
        modem.Password = "Café ☕ 🙂";

        Assert.True(core.Connect(modem.Network, modem.Password));

        Assert.Equal(Encoding.UTF8.GetBytes("AT+CWJAP=\"my \\\"net\\\"\\,x\\\\y\",\"Café ☕ 🙂\""), modem.Bytes[0]);
        Assert.Equal([0x66, 0xC3, 0xA9, 0x20, 0xE2, 0x98, 0x95, 0x20, 0xF0, 0x9F, 0x99, 0x82, 0x22], modem.Bytes[0][^13..]);
    }

    [Fact]
    public void Wifis_limits_say_false_at_once_and_send_nothing()
    {
        var (modem, core) = Opened();
        modem.Network = new string('n', 32);
        modem.Password = new string('p', 64);
        Assert.True(core.Connect(modem.Network, modem.Password));     // 32 and 64 bytes: the most
        modem.Commands.Clear();

        Assert.False(core.Connect(new string('n', 33), "secret"));
        Assert.False(core.Connect(new string('é', 17), "secret"));    // 17 chars, 34 bytes
        Assert.False(core.Connect("lab", new string('p', 65)));
        Assert.False(core.Connect("lab", "🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂🙂"));   // 17 x 4 bytes
        Assert.False(core.Connect(null!, "secret"));
        Assert.False(core.Connect("lab", null!));
        Assert.False(core.Connect("lab", "secret", timeoutMilliseconds: 0));
        Assert.False(core.Connect("lab", "secret", timeoutMilliseconds: -1));

        Assert.Empty(modem.Commands);
        Assert.False(core.IsConnected);                                 // a Connect that said false is not connected
    }

    [Fact]
    public void An_address_that_comes_after_the_join_is_asked_again_until_it_does()
    {
        var (modem, core) = Opened();
        var asked = 0;
        modem.Answer = command => command == "AT+CIFSR" && ++asked == 1
            ? "+CIFSR:STAIP,\"0.0.0.0\"\r\n\r\nOK\r\n" : modem.Standard(command);

        Assert.True(core.Connect("lab", "secret"));

        Assert.Equal(["AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR", "AT+CIFSR"], modem.Commands);
        Assert.Equal(new IpAddress(192, 168, 1, 42), core.Address);
    }

    [Fact]
    public void A_join_whose_time_ran_out_is_not_connected_and_the_next_Connect_waits_out_its_busy_and_leaves_first()
    {
        var (modem, core) = Opened();
        var joining = false;
        modem.Answer = command =>
        {
            if (command.StartsWith("AT+CWJAP", StringComparison.Ordinal) && !joining && modem.Commands.Count == 1)
            {
                joining = true;
                return null;                                            // still joining when the time runs out
            }

            if (command == "AT+CWQAP" && joining)
            {
                // dropped: the join goes on, then ends (it did join)
                joining = false;
                modem.Joined = true;
                return "busy p...\r\nWIFI CONNECTED\r\nWIFI GOT IP\r\n\r\nOK\r\n";
            }

            return modem.Standard(command);
        };

        var started = Stopwatch.GetTimestamp();
        Assert.False(core.Connect("lab", "secret", timeoutMilliseconds: 200));
        Assert.InRange(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 200, 3_000);
        Assert.False(core.IsConnected);
        Assert.Equal(IpAddress.None, core.Address);

        Assert.True(core.Connect("lab", "secret"));

        // AT+CWQAP dropped as busy, sent again once the join had ended, then the join
        Assert.Equal(
            ["AT+CWJAP=\"lab\",\"secret\"", "AT+CWQAP", "AT+CWQAP", "AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR"],
            modem.Commands);
        Assert.True(core.IsConnected);
    }

    [Fact]
    public void A_join_whose_time_ran_out_and_that_then_failed_needs_no_leaving()
    {
        var (modem, core) = Opened();
        modem.Answer = command => command.StartsWith("AT+CWJAP", StringComparison.Ordinal) && modem.Commands.Count == 1
            ? null : modem.Standard(command);
        Assert.False(core.Connect("lab", "secret", timeoutMilliseconds: 100));

        modem.Say("+CWJAP:1\r\n\r\nFAIL\r\n");                         // its end, read before the next command
        Assert.False(core.IsConnected);
        Assert.True(core.Connect("lab", "secret"));
        Assert.Equal(["AT+CWJAP=\"lab\",\"secret\"", "AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR"], modem.Commands);
    }

    [Fact]
    public void A_connection_lost_ends_IsConnected_and_a_join_of_the_modems_own_does_not_bring_it_back()
    {
        var (modem, core) = Opened();
        Assert.True(core.Connect("lab", "secret"));

        modem.Say("WIFI DISCONNECT\r\n");
        Assert.False(core.IsConnected);
        Assert.Equal(IpAddress.None, core.Address);

        modem.Say("WIFI CONNECTED\r\nWIFI GOT IP\r\n");                // it joined again by itself
        modem.Joined = true;
        Assert.False(core.IsConnected);

        // so the next Connect leaves that network first
        modem.Commands.Clear();
        Assert.True(core.Connect("lab", "secret"));
        Assert.Equal(["AT+CWQAP", "AT+CWJAP=\"lab\",\"secret\"", "AT+CIFSR"], modem.Commands);
    }

    [Fact]
    public void A_Connect_while_connected_leaves_the_network_first_and_Disconnect_leaves_it()
    {
        var (modem, core) = Opened();
        Assert.True(core.Connect("lab", "secret"));
        modem.Network = "other";
        modem.Ip = "10.0.0.9";
        modem.Commands.Clear();

        Assert.True(core.Connect("other", "secret"));
        Assert.Equal(["AT+CWQAP", "AT+CWJAP=\"other\",\"secret\"", "AT+CIFSR"], modem.Commands);
        Assert.Equal(new IpAddress(10, 0, 0, 9), core.Address);

        modem.Commands.Clear();
        core.Disconnect();
        Assert.Equal(["AT+CWQAP"], modem.Commands);
        Assert.False(modem.Joined);
        Assert.False(core.IsConnected);
        Assert.Equal(IpAddress.None, core.Address);

        core.Disconnect();                                              // not connected: nothing
        Assert.Single(modem.Commands);
    }

    [Fact]
    public void Before_Open_nothing_is_sent_or_read()
    {
        var modem = new EspAtModem();
        modem.Say("WIFI GOT IP\r\n");
        var core = new EspAtCore<EspAtPort>(new EspAtPort(modem));

        Assert.False(core.Connect("lab", "secret"));
        Assert.False(core.IsConnected);
        Assert.Equal(IpAddress.None, core.Address);
        core.Disconnect();
        Assert.Empty(modem.Commands);
        Assert.Equal('W', modem.ReadByte());                          // still unread
    }

    [Fact]
    public void EspAt_has_Wifis_four_members_signature_for_signature()
    {
        static string Shape(MemberInfo member) => member switch
        {
            MethodInfo method => $"{method.ReturnType} {method.Name}(" + string.Join(", ", method.GetParameters()
                .Select(p => $"{p.ParameterType} {p.Name}" + (p.HasDefaultValue ? $" = {p.DefaultValue}" : ""))) + ")",
            PropertyInfo property => $"{property.PropertyType} {property.Name} {{ get; }}" + (property.CanWrite ? " set;" : ""),
            _ => member.ToString()!,
        };
        const BindingFlags Public = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var wifi = typeof(Wifi).GetMembers(Public).Where(m => m is not MethodInfo { IsSpecialName: true })
            .ToDictionary(m => m.Name, Shape);

        Assert.Equal(["Address", "Connect", "Disconnect", "IsConnected"], wifi.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("System.Boolean Connect(System.String network, System.String password, System.Int32 timeoutMilliseconds = 30000)",
            wifi["Connect"]);
        Assert.Equal("ChipSharp.Hardware.IpAddress Address { get; }", wifi["Address"]);
        // (EspAt has Net's Connect beside it since the modem's TCP and UDP: Connect(host, port, timeout) and
        // Connect(address, port, timeout); Wifi's is the one of its shape)
        foreach (var (name, shape) in wifi)
        {
            Assert.Single(typeof(EspAt).GetMember(name, Public), member => Shape(member) == shape);
        }

        Assert.True(typeof(EspAt).IsAbstract && typeof(EspAt).IsSealed);   // static, as Wifi
    }

    [Fact]
    public void The_static_EspAt_does_nothing_before_Open_on_dotnet_and_Open_reaches_Uart_which_runs_on_a_chip()
    {
        var error = Assert.Throws<PlatformNotSupportedException>(() => EspAt.Open(1));
        Assert.StartsWith("ChipSharp.Hardware.Uart.", error.Message);
        Assert.Contains(" runs on a chip, not on .NET", error.Message, StringComparison.Ordinal);

        Assert.False(EspAt.Connect("lab", "secret"));
        Assert.False(EspAt.IsConnected);
        Assert.Equal(IpAddress.None, EspAt.Address);
        EspAt.Disconnect();
        Assert.Equal(0, EspAt.Reason);
    }

    private static (EspAtModem Modem, EspAtCore<EspAtPort> Core) Opened()
    {
        var modem = new EspAtModem();
        var core = new EspAtCore<EspAtPort>(new EspAtPort(modem));
        Assert.True(core.Open());
        modem.Commands.Clear();
        modem.Bytes.Clear();
        return (modem, core);
    }
}
