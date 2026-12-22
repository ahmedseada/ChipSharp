using System.Buffers.Binary;
using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// An MQTT 3.1.1 client, over any network part (<see cref="INetwork"/>): it publishes and subscribes with QoS 0 and 1,
/// and keeps the messages that come in a buffer of the program's until <see cref="Poll"/> hands them out. No heap.
/// <code>
/// Span&lt;byte&gt; room = stackalloc byte[256];
/// var mqtt = new MqttClient&lt;NetStack&gt;(new NetStack(), room);
/// if (mqtt.Connect("192.168.1.10", clientId: "kitchen") &amp;&amp; mqtt.Subscribe("kitchen/lamp"))
/// {
///     mqtt.Publish("kitchen/state", "ready"u8);
///     while (mqtt.IsConnected)
///     {
///         if (mqtt.Poll(out var message))
///         {
///             Pin.Write(Lamp, message.Payload.SequenceEqual("on"u8));
///         }
///     }
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// <b>Not encrypted and not authenticated.</b> Over plain TCP whoever is on the way can read every message and change it.
/// <b>So can they read the user name and the password</b>, which MQTT sends as they are. There is no TLS yet (the port
/// 8883): use it on a network of your own, with a password that is used nowhere else.
/// </para>
/// <para>
/// The numbers in brackets are sections of the OASIS standard, "MQTT Version 3.1.1", 29 October 2014
/// (https://docs.oasis-open.org/mqtt/mqtt/v3.1.1/os/mqtt-v3.1.1-os.html).
/// </para>
/// <para>
/// <b>Call <see cref="Poll"/> often</b>, at least every half of the keep-alive time: it reads what came, and sends a
/// PINGREQ when the client has sent nothing for half of that time, so that never more than the whole passes between two
/// packets, which the server counts on [3.1.2.10]. A server that answers a PINGREQ with nothing for one keep-alive time
/// is gone: the connection is closed (<see cref="MqttError.Timeout"/>). With a keep-alive of 0 neither is done. It does
/// not wait for a message, so the program's loop goes on; only when the network takes no bytes may it wait, 2 seconds at
/// most, for an acknowledgement to go.
/// </para>
/// <para>
/// <b>The buffer</b> holds each message whole, with 7 bytes of its own: its topic, its payload. While
/// <see cref="Subscribe"/>, <see cref="Unsubscribe"/> or a <see cref="Publish"/> with QoS 1 waits for the server's answer,
/// messages that come first are kept there. When the next does not fit beside them, nothing more can be read, the answer
/// neither, and the call ends with <see cref="MqttError.Full"/>: take the messages with <see cref="Poll"/>, then call
/// again. A message longer than the whole buffer is read past and dropped, and a <see cref="Poll"/> that has no other
/// message says so (<see cref="MqttError.TooLong"/>).
/// </para>
/// <para>
/// <b>QoS 1</b> is "at least once" [4.3.2]: a message published with it that got no answer in time may have arrived, and
/// one published again arrives twice; one that comes twice from the server is handed out twice, whatever its
/// <see cref="MqttMessage.Duplicate"/> says. The client acknowledges a message (PUBACK) when it has stored it, a dropped
/// one too [4.5]. One publish is on its way at a time, which keeps their order [4.6]. QoS 2 is not offered; a server sends
/// no message with more than the subscription asked for [3.8.4], and one that does is cut off.
/// </para>
/// <para>
/// <b>Each connection is new</b> (a clean session, [3.1.2.4]): the server remembers no subscription and keeps no message
/// for a client that is away, so subscribe again after each <see cref="Connect(string, int, string, int, string, string, int)"/>.
/// </para>
/// <para>
/// What the server sends is checked before it is used: a packet that breaks the standard's rules closes the connection
/// [4.8] (<see cref="MqttError.Protocol"/>). What the program passes is checked before it is sent
/// (<see cref="MqttError.BadArgument"/>): no text may have a control character, a line end or a NUL among them [1.5.3].
/// Each call has one timeout for all it does, however slowly the server's bytes come. Nothing allocates and nothing stops
/// the program.
/// </para>
/// <para>
/// A <c>ref struct</c> over the buffer, so it lives in a method, <c>Main</c> mostly. It keeps the network by value, so give
/// it a part whose state is not in its struct: <see cref="NetStack"/>, or an ESP-AT modem's (<see cref="INetwork"/>). A
/// method that gets the client by <c>ref</c> makes a payload in a <see cref="Bytes16"/> or another of those buffers, not in a
/// <c>stackalloc</c> of its own, which <c>chipsharp check</c> takes for kept by the client.
/// </para>
/// </remarks>
/// <typeparam name="TNet">The network part: <see cref="NetStack"/>, a modem's, or a test's own.</typeparam>
public ref struct MqttClient<TNet> where TNet : struct, INetwork
{
    // the packets' first bytes: the type in the high four bits, the flags the standard gives each in the low ones [2.2]
    private const byte ConnectPacket = 0x10;
    private const byte ConnectAnswer = 0x20;        // CONNACK
    private const byte PublishPacket = 0x30;        // and DUP 8, QoS 2 and 4, RETAIN 1 [3.3.1]
    private const byte PublishAnswer = 0x40;        // PUBACK
    private const byte SubscribePacket = 0x82;
    private const byte SubscribeAnswer = 0x90;      // SUBACK
    private const byte UnsubscribePacket = 0xA2;
    private const byte UnsubscribeAnswer = 0xB0;    // UNSUBACK
    private const byte PingPacket = 0xC0;           // PINGREQ
    private const byte PingAnswer = 0xD0;           // PINGRESP
    private const byte DisconnectPacket = 0xE0;

    private const int MostRemaining = 268_435_455;  // a packet's length after its first bytes, at most [2.2.3]
    private const int RecordHead = 7;               // before a message in the buffer: its first byte, the topic's and the payload's length
    private const int ReplyTime = 2_000;            // milliseconds a packet of 2 or 4 bytes may take to go
    private const int Slice = 250;                  // milliseconds between two looks at the keep-alive while a call waits

    // what comes next of the packet that is coming
    private const byte First = 0;                   // its first byte and the first of its length
    private const byte Length = 1;                  // another byte of its length
    private const byte Answer = 2;                  // an acknowledgement's 2 or 3 bytes
    private const byte TopicLength = 3;
    private const byte Blocked = 4;                 // nothing: the message does not fit beside those in the buffer
    private const byte Topic = 5;
    private const byte Identifier = 6;
    private const byte Payload = 7;

    private TNet _network;
    private readonly Span<byte> _buffer;            // messages back to back, then the one that is coming
    private int _end;                               // the end of the whole messages in it
    private int _at;                                // the end of what came of the next one
    private int _lent;                              // the length of the first, when Poll has handed it out

    private Bytes8 _head;                           // the few bytes of a stage that go nowhere else
    private byte _have;                             // how many of them came
    private byte _stage;
    private byte _kind;                             // the packet's first byte
    private byte _shift;                            // its length's next 7 bits go here
    private bool _drop;                             // the message is longer than the buffer
    private int _want;                              // the bytes the stage still wants
    private int _left;                              // the packet's length; then its payload's
    private int _topic;                             // its topic's length
    private int _number;                            // its packet identifier; 0 for a message with QoS 0, which has none

    private bool _open;                             // _socket is the connection
    private bool _dropped;                          // a message was dropped, and Poll has not said so yet
    private bool _asked;                            // a PINGREQ went, and nothing came since
    private byte _awaited;                          // the answer a call waits for; 0 once it is there
    private byte _answer;                           // its return code
    private MqttError _error;
    private NetError _networkError;
    private ushort _identifier;                     // the last one given to a packet
    private int _socket;
    private int _keepAlive;                         // milliseconds; 0 for none
    private int _sentAt;                            // when the last packet went, as Environment.TickCount
    private int _askedAt;                           // when the PINGREQ went that nothing answered yet

    /// <summary>
    /// A client over <paramref name="network"/> that keeps the messages it gets in <paramref name="buffer"/>, a
    /// <c>stackalloc byte[256]</c> or a <c>static byte[]</c> of the program's: room for the longest message it is to get
    /// and 7 bytes more, and better for a few. One that only publishes needs none (<c>default</c>). Nothing is sent
    /// until it connects.
    /// </summary>
    public MqttClient(TNet network, Span<byte> buffer)
    {
        _network = network;
        _buffer = buffer;
        _want = 2;
    }

    /// <summary>True from a Connect that said true until <see cref="Disconnect"/>, or until a call finds the connection ended; <see cref="Poll"/> looks.</summary>
    public readonly bool IsConnected => _open;

    /// <summary>Why the last call failed; <see cref="MqttError.None"/> when it did not.</summary>
    public readonly MqttError Error => _error;

    /// <summary>What the network said, when <see cref="Error"/> is <see cref="MqttError.Network"/>; else <see cref="NetError.None"/>.</summary>
    public readonly NetError NetworkError => _networkError;

    /// <summary>
    /// The server's answer to the last Connect: 0 it accepted, 1 not this version of MQTT, 2 not this client id, 3 not
    /// available, 4 a bad user name or password, 5 not authorized [3.2.2.3]; or to the last <see cref="Subscribe"/>: the
    /// QoS it gives, 0 or 1, or 128 when it refused [3.9.3].
    /// </summary>
    public readonly int ReturnCode => _answer;

    /// <summary>
    /// Connects to the server at <paramref name="host"/>: true once it has accepted, within
    /// <paramref name="timeoutMilliseconds"/> from the name's look-up on. False with <see cref="MqttError.Refused"/> when it
    /// did not accept (<see cref="ReturnCode"/>), or <see cref="Error"/> says why. A client that is connected disconnects
    /// first; messages not taken yet are dropped.
    /// </summary>
    /// <param name="host">A name or a dotted address: ASCII letters, digits, <c>-</c>, <c>.</c> and <c>_</c>.</param>
    /// <param name="port">1883, MQTT's without TLS [4.2], unless the server has another.</param>
    /// <param name="clientId">
    /// This device's own name at the server, <b>another for each device</b>: a server that gets a second client of the same
    /// name cuts the first one off [3.1.4]. Every server takes 1 to 23 ASCII letters and digits; most take more, and
    /// others; <c>""</c> asks the server for one [3.1.3.1].
    /// </param>
    /// <param name="keepAliveSeconds">0 to 65535: the longest time without a packet, which <see cref="Poll"/> sees to; 0 for none.</param>
    /// <param name="userName">Null for none. It can be read on the network, and so can the password.</param>
    /// <param name="password">Null for none; only with a user name [3.1.2.9].</param>
    /// <param name="timeoutMilliseconds">How long all of it may take, above 0.</param>
    public bool Connect(string host, int port = 1883, string clientId = "chipsharp", int keepAliveSeconds = 60,
        string? userName = null, string? password = null, int timeoutMilliseconds = 10_000) =>
        Open(host, port, clientId, keepAliveSeconds, userName, password, null, default, 0, timeoutMilliseconds);

    /// <summary>
    /// Connects as the other Connect does, and leaves a will at the server: the message <paramref name="willMessage"/>,
    /// which it publishes to <paramref name="willTopic"/> when the connection ends without <see cref="Disconnect"/>
    /// [3.1.2.5]: <c>"kitchen/state"</c>, <c>"offline"u8</c>.
    /// </summary>
    /// <param name="host">As the other's.</param>
    /// <param name="port">As the other's.</param>
    /// <param name="clientId">As the other's.</param>
    /// <param name="keepAliveSeconds">As the other's; the server finds a silent client gone after one and a half of it.</param>
    /// <param name="userName">As the other's.</param>
    /// <param name="password">As the other's.</param>
    /// <param name="willTopic">Where the will goes: a topic, as <see cref="Publish"/>'s.</param>
    /// <param name="willMessage">Its bytes, at most 65,535.</param>
    /// <param name="willQos">How the server hands it out.</param>
    /// <param name="willRetain">True for the server to keep it for later subscribers.</param>
    /// <param name="timeoutMilliseconds">As the other's.</param>
    public bool Connect(string host, int port, string clientId, int keepAliveSeconds, string? userName, string? password,
        string willTopic, scoped ReadOnlySpan<byte> willMessage, MqttQos willQos = MqttQos.AtMostOnce, bool willRetain = false,
        int timeoutMilliseconds = 10_000)
    {
        if (willTopic is null || willQos > MqttQos.AtLeastOnce)
        {
            Disconnect();
            _error = MqttError.BadArgument;
            return false;
        }

        // the will's bits of the connect flags [3.1.2.5 to 3.1.2.7]
        return Open(host, port, clientId, keepAliveSeconds, userName, password, willTopic, willMessage,
            4 | (int)willQos << 3 | (willRetain ? 32 : 0), timeoutMilliseconds);
    }

    /// <summary>
    /// Publishes <paramref name="payload"/> to <paramref name="topic"/>. With QoS 0 true once the network has taken it; with
    /// QoS 1 once the server has acknowledged it, within <paramref name="timeoutMilliseconds"/>.
    /// </summary>
    /// <remarks>
    /// After a false with <see cref="MqttError.Timeout"/> or <see cref="MqttError.Full"/> a message with QoS 1 may have
    /// arrived all the same. When the network did not take the whole packet in the time, the connection is closed: the server
    /// cannot find the next one's start. The payload may be a message's that <see cref="Poll"/> has just handed out.
    /// </remarks>
    /// <param name="topic">1 to 65,535 bytes of UTF-8, with no <c>+</c>, no <c>#</c> and no control character [3.3.2.1, 4.7.3].</param>
    /// <param name="payload">Any bytes, or none.</param>
    /// <param name="qos">Whether the server is to acknowledge it.</param>
    /// <param name="retain">True for the server to keep it, the topic's last message, for later subscribers [3.3.1.3].</param>
    /// <param name="timeoutMilliseconds">How long all of it may take, above 0.</param>
    public bool Publish(string topic, scoped ReadOnlySpan<byte> payload, MqttQos qos = MqttQos.AtMostOnce, bool retain = false,
        int timeoutMilliseconds = 5_000)
    {
        var length = TextLength(topic);
        if (!IsReady(IsTopicName(topic, length) && qos <= MqttQos.AtLeastOnce && timeoutMilliseconds > 0))
        {
            return false;
        }

        var extra = qos == MqttQos.AtMostOnce ? 2 : 4;
        if (payload.Length > MostRemaining - extra - length)
        {
            _error = MqttError.TooLong;
            return false;
        }

        var start = Environment.TickCount;
        var writer = new NetWriter(_socket, start, timeoutMilliseconds);
        Start(ref writer, (byte)(PublishPacket | (int)qos << 1 | (retain ? 1 : 0)), extra + length + payload.Length);
        writer.Put16(ref _network, length);
        writer.PutUtf8(ref _network, topic);
        if (qos == MqttQos.AtLeastOnce)
        {
            writer.Put16(ref _network, NextIdentifier());
        }

        writer.Put(ref _network, payload);
        return Finish(ref writer, qos == MqttQos.AtMostOnce ? (byte)0 : PublishAnswer, start, timeoutMilliseconds);
    }

    /// <summary>
    /// Asks the server for the messages of every topic <paramref name="topicFilter"/> matches: true once it has agreed,
    /// within <paramref name="timeoutMilliseconds"/>. False with <see cref="MqttError.Refused"/> when it refused
    /// (<see cref="ReturnCode"/> 128); the connection stays.
    /// </summary>
    /// <remarks>
    /// The messages a server has kept (retained) for those topics may come before its answer; they wait in the buffer. A
    /// server may give less than the QoS asked for: <see cref="ReturnCode"/> says what it gives [3.9.3].
    /// </remarks>
    /// <param name="topicFilter">
    /// A topic, or one with wildcards: <c>+</c> for one whole level, <c>#</c> at the end for all below it
    /// (<c>"home/+/lamp"</c>, <c>"home/#"</c>) [4.7.1].
    /// </param>
    /// <param name="qos">The most the server is to send the messages with.</param>
    /// <param name="timeoutMilliseconds">How long all of it may take, above 0.</param>
    public bool Subscribe(string topicFilter, MqttQos qos = MqttQos.AtMostOnce, int timeoutMilliseconds = 5_000)
    {
        var length = TextLength(topicFilter);
        if (!IsReady(IsTopicFilter(topicFilter, length) && qos <= MqttQos.AtLeastOnce && timeoutMilliseconds > 0))
        {
            return false;
        }

        var start = Environment.TickCount;
        var writer = new NetWriter(_socket, start, timeoutMilliseconds);
        Start(ref writer, SubscribePacket, 5 + length);
        writer.Put16(ref _network, NextIdentifier());
        writer.Put16(ref _network, length);
        writer.PutUtf8(ref _network, topicFilter);
        writer.Put(ref _network, (byte)qos);
        if (!Finish(ref writer, SubscribeAnswer, start, timeoutMilliseconds))
        {
            return false;
        }

        if (_answer > 2)
        {
            _error = MqttError.Refused;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Ends the subscription of <paramref name="topicFilter"/>, the same text <see cref="Subscribe"/> was given: true once the
    /// server has answered, within <paramref name="timeoutMilliseconds"/>. Messages that came before are still handed out.
    /// </summary>
    public bool Unsubscribe(string topicFilter, int timeoutMilliseconds = 5_000)
    {
        var length = TextLength(topicFilter);
        if (!IsReady(IsTopicFilter(topicFilter, length) && timeoutMilliseconds > 0))
        {
            return false;
        }

        var start = Environment.TickCount;
        var writer = new NetWriter(_socket, start, timeoutMilliseconds);
        Start(ref writer, UnsubscribePacket, 4 + length);
        writer.Put16(ref _network, NextIdentifier());
        writer.Put16(ref _network, length);
        writer.PutUtf8(ref _network, topicFilter);
        return Finish(ref writer, UnsubscribeAnswer, start, timeoutMilliseconds);
    }

    /// <summary>
    /// The oldest message that came: true, and it in <paramref name="message"/>, whose topic and payload are in the client's
    /// buffer and stay until the next Poll or Connect; false when there is none, or the connection has ended
    /// (<see cref="Error"/>, <see cref="IsConnected"/>). It reads what the server has sent and keeps the connection alive,
    /// without waiting: call it often.
    /// </summary>
    /// <remarks>
    /// Messages that came before the connection ended are handed out first. False with <see cref="MqttError.TooLong"/>
    /// says that a message longer than the buffer was dropped; the connection goes on.
    /// </remarks>
    public bool Poll(out MqttMessage message)
    {
        message = default;
        _error = MqttError.None;
        _networkError = NetError.None;
        if (_lent > 0)
        {
            // the message handed out last goes, and those behind it move up, with what came of the next one
            _buffer[_lent.._at].CopyTo(_buffer);
            _end -= _lent;
            _at -= _lent;
            _lent = 0;
            if (_stage == Blocked)
            {
                Store();
            }
        }

        if (_end == 0)
        {
            if (!_open)
            {
                _error = MqttError.NotConnected;
                return false;
            }

            // up to a message, or while there is something; a few pieces at a time, whatever a server sends
            var more = true;
            for (var i = 0; i < 32 && more && _end == 0; i++)
            {
                more = Step(0);
            }

            KeepAlive(!more);
        }
        else
        {
            KeepAlive(false);
        }

        if (_end > 0)
        {
            var topic = BinaryPrimitives.ReadUInt16BigEndian(_buffer.Slice(1));
            var payload = BinaryPrimitives.ReadInt32BigEndian(_buffer.Slice(3));
            _lent = RecordHead + topic + payload;
            message = new MqttMessage(_buffer.Slice(RecordHead, topic), _buffer.Slice(RecordHead + topic, payload), _buffer[0]);
            return true;
        }

        if (_error == MqttError.None && _dropped)
        {
            _dropped = false;
            _error = MqttError.TooLong;
        }

        return false;
    }

    /// <summary>
    /// Says goodbye (DISCONNECT, after which the server drops the will [3.14.4]) and closes the connection; messages not taken
    /// yet are dropped. Nothing when not connected.
    /// </summary>
    public void Disconnect()
    {
        _error = MqttError.None;
        _networkError = NetError.None;
        if (_open)
        {
            Reply(DisconnectPacket, -1);
        }

        Close();
        _end = _at = _lent = 0;
        _dropped = false;
        _error = MqttError.None;
        _networkError = NetError.None;
    }

    /// <summary>The connection, the CONNECT packet [3.1] and the server's answer [3.2].</summary>
    private bool Open(string host, int port, string clientId, int keepAliveSeconds, string? userName, string? password,
        string? willTopic, scoped ReadOnlySpan<byte> willMessage, int flags, int timeout)
    {
        Disconnect();
        _answer = 0;
        var id = TextLength(clientId);
        var topic = willTopic is null ? 0 : TextLength(willTopic);
        var user = userName is null ? 0 : TextLength(userName);
        var secret = password is null ? 0 : TextLength(password);
        if (!NetText.IsHost(host) || port is < 1 or > 65535 || keepAliveSeconds is < 0 or > 65535 || timeout <= 0
            || id < 0 || user < 0 || secret < 0 || password is not null && userName is null
            || willTopic is not null && !IsTopicName(willTopic, topic))
        {
            _error = MqttError.BadArgument;
            return false;
        }

        if (willMessage.Length > 65535)
        {
            _error = MqttError.TooLong;
            return false;
        }

        var start = Environment.TickCount;
        _socket = _network.Connect(host, port, timeout);
        if (_socket < 0)
        {
            Lose(MqttError.Network, _network.Error);
            return false;
        }

        _open = true;
        _keepAlive = 0;                             // no PINGREQ before the server has accepted
        _asked = false;

        // the variable header's 10 bytes, then each text with its length [3.1.2, 3.1.3]
        var length = 12 + id;
        flags |= 2;                                 // a clean session
        if (willTopic is not null)
        {
            length += 4 + topic + willMessage.Length;
        }

        if (userName is not null)
        {
            length += 2 + user;
            flags |= 128;
        }

        if (password is not null)
        {
            length += 2 + secret;
            flags |= 64;
        }

        var writer = new NetWriter(_socket, start, timeout);
        Start(ref writer, ConnectPacket, length);
        writer.Put16(ref _network, 4);
        writer.Put(ref _network, "MQTT"u8);
        writer.Put(ref _network, 4);                // the protocol's level: 3.1.1
        writer.Put(ref _network, (byte)flags);
        writer.Put16(ref _network, keepAliveSeconds);
        writer.Put16(ref _network, id);
        writer.PutUtf8(ref _network, clientId);
        if (willTopic is not null)
        {
            writer.Put16(ref _network, topic);
            writer.PutUtf8(ref _network, willTopic);
            writer.Put16(ref _network, willMessage.Length);
            writer.Put(ref _network, willMessage);
        }

        if (userName is not null)
        {
            writer.Put16(ref _network, user);
            writer.PutUtf8(ref _network, userName);
        }

        if (password is not null)
        {
            writer.Put16(ref _network, secret);
            writer.PutUtf8(ref _network, password);
        }

        if (!Finish(ref writer, ConnectAnswer, start, timeout))
        {
            Close();
            return false;
        }

        if (_answer != 0)
        {
            Lose(MqttError.Refused, NetError.None);
            return false;
        }

        _keepAlive = keepAliveSeconds * 1000;
        return true;
    }

    /// <summary>Whether a packet may be sent: what the program passed is <paramref name="valid"/>, and there is a connection.</summary>
    private bool IsReady(bool valid)
    {
        _networkError = NetError.None;
        _error = !valid ? MqttError.BadArgument : !_open ? MqttError.NotConnected : MqttError.None;
        return _error == MqttError.None;
    }

    /// <summary>A packet's first byte and its length, in 1 to 4 bytes of 7 bits, the lowest first [2.2.3].</summary>
    private void Start(ref NetWriter writer, byte kind, int length)
    {
        writer.Put(ref _network, kind);
        for (; length > 127; length >>= 7)
        {
            writer.Put(ref _network, (byte)(length | 128));
        }

        writer.Put(ref _network, (byte)length);
    }

    /// <summary>
    /// Sends the packet's rest, and waits for its answer (<paramref name="answer"/>, 0 for none), storing the messages that
    /// come before it: true when all of it was done in the time.
    /// </summary>
    private bool Finish(ref NetWriter writer, byte answer, int start, int timeout)
    {
        writer.Flush(ref _network);
        if (writer.Error != NetError.None)
        {
            Lose(MqttError.Network, writer.Error);
            return false;
        }

        _sentAt = Environment.TickCount;
        _awaited = answer;
        while (_awaited != 0)
        {
            var left = NetText.Left(start, timeout);
            if (left == 0 || _stage == Blocked)
            {
                _awaited = 0;
                _error = left == 0 ? MqttError.Timeout : MqttError.Full;
                return false;
            }

            var more = Step(left < Slice ? left : Slice);
            KeepAlive(!more);
            if (!_open)
            {
                _awaited = 0;
                return false;
            }
        }

        return true;
    }

    /// <summary>The next packet identifier, 1 to 65535 and round again: never 0 [2.3.1].</summary>
    private int NextIdentifier()
    {
        _identifier = (ushort)(_identifier == ushort.MaxValue ? 1 : _identifier + 1);
        return _identifier;
    }

    /// <summary>
    /// Sends a PINGREQ when nothing went for half of the keep-alive time; gives the server up when a PINGREQ got no packet
    /// for all of it, and none is waiting to be read (<paramref name="idle"/>) [3.1.2.10].
    /// </summary>
    private void KeepAlive(bool idle)
    {
        if (!_open || _keepAlive == 0)
        {
            return;
        }

        // TickCount wraps round after 49.7 days: the differences are unsigned, so they are right across it
        var now = Environment.TickCount;
        if (_asked && idle && (uint)(now - _askedAt) >= (uint)_keepAlive)
        {
            Lose(MqttError.Timeout, NetError.None);
            return;
        }

        if ((uint)(now - _sentAt) >= (uint)_keepAlive / 2)
        {
            if (!_asked)
            {
                _asked = true;
                _askedAt = now;
            }

            Reply(PingPacket, -1);
        }
    }

    /// <summary>Sends a packet that is only its first byte, or that and an <paramref name="identifier"/> of 0 or more.</summary>
    private void Reply(byte kind, int identifier)
    {
        Span<byte> packet = stackalloc byte[4];
        packet[0] = kind;
        packet[1] = 0;
        var length = 2;
        if (identifier >= 0)
        {
            packet[1] = 2;
            packet[2] = (byte)(identifier >> 8);
            packet[3] = (byte)identifier;
            length = 4;
        }

        if (_network.Write(_socket, packet.Slice(0, length), ReplyTime) != length)
        {
            Lose(MqttError.Network, _network.Error);
            return;
        }

        _sentAt = Environment.TickCount;
    }

    /// <summary>
    /// Reads once, waiting at most <paramref name="wait"/> milliseconds, no more than the packet that is coming still wants,
    /// and goes on to its next stage when that is there. False when nothing came, nothing can be read, or the connection
    /// ended.
    /// </summary>
    private bool Step(int wait)
    {
        if (!_open || _stage == Blocked)
        {
            return false;
        }

        // to the buffer, to the few bytes of _head, or, of a message that is dropped, to nowhere
        Span<byte> nowhere = stackalloc byte[32];
        Span<byte> head = _head;
        var isText = _stage is Topic or Payload;
        int count;
        if (!isText)
        {
            count = _network.Read(_socket, head.Slice(_have, _want), wait);
        }
        else if (_drop)
        {
            count = _network.Read(_socket, _want < nowhere.Length ? nowhere.Slice(0, _want) : nowhere, wait);
        }
        else
        {
            count = _network.Read(_socket, _buffer.Slice(_at, _want), wait);
        }

        if (count <= 0)
        {
            if (count < 0 || _network.Error is not (NetError.None or NetError.Timeout))
            {
                Lose(MqttError.Network, _network.Error);
            }

            return false;
        }

        _want -= count;
        if (!isText)
        {
            _have += (byte)count;
        }
        else if (!_drop)
        {
            _at += count;
        }

        if (_want == 0)
        {
            Next(head);
        }

        return _open;
    }

    /// <summary>The stage has all its bytes: what they say, and the stage after it.</summary>
    private void Next(scoped ReadOnlySpan<byte> head)
    {
        var number = head[0] << 8 | head[1];
        switch (_stage)
        {
            case First:
                _kind = head[0];
                _left = 0;
                _shift = 0;
                More(head[1]);
                break;

            case Length:
                More(head[0]);
                break;

            case Answer:
                if (_kind == ConnectAnswer)
                {
                    if (head[0] != 0)
                    {
                        Break();                    // a session of before, where a clean one was asked for [3.2.2.2]
                        return;
                    }

                    _answer = head[1];
                    _awaited = 0;
                }
                else if (_kind == SubscribeAnswer && head[2] is > 2 and not 128)
                {
                    Break();                        // [3.9.3]
                    return;
                }
                else if (_kind == _awaited && number == _identifier)
                {
                    _answer = _kind == SubscribeAnswer ? head[2] : _answer;
                    _awaited = 0;
                }

                Done();                             // an answer that came after its call had given up is nothing
                break;

            case TopicLength:
                _topic = number;
                _number = 0;
                _left -= 2 + number + ((_kind & 2) != 0 ? 2 : 0);
                if (number == 0 || _left < 0)
                {
                    Break();                        // no topic [4.7.3], or one longer than the packet
                    return;
                }

                _drop = _topic + _left > _buffer.Length - RecordHead;
                Store();
                break;

            case Topic:
                if (!_drop && !IsTopicName(_buffer.Slice(_at - _topic, _topic)))
                {
                    Break();                        // [1.5.3, 3.3.2.1]
                    return;
                }

                if ((_kind & 2) != 0)
                {
                    Want(Identifier, 2);
                }
                else
                {
                    Rest();
                }

                break;

            case Identifier:
                if (number == 0)
                {
                    Break();                        // [2.3.1]
                    return;
                }

                _number = number;
                Rest();
                break;

            default:
                Whole();
                break;
        }
    }

    /// <summary>Seven bits more of the packet's length, and whether another byte of it comes, the fourth at most [2.2.3].</summary>
    private void More(int bits)
    {
        _left |= (bits & 127) << _shift;
        _shift += 7;
        if (bits < 128)
        {
            Begin();
        }
        else if (_shift > 21)
        {
            Break();
        }
        else
        {
            Want(Length, 1);
        }
    }

    /// <summary>The packet's type, flags and length are known: whether it may come now, and what of it comes first.</summary>
    private void Begin()
    {
        // the server's first packet is its answer to CONNECT, and only that one [3.2]
        var valid = (_kind == ConnectAnswer) == (_awaited == ConnectAnswer);
        if ((_kind & 0xF0) == PublishPacket)
        {
            // QoS 0 or 1, no duplicate of a QoS 0 message [3.3.1], and room for a topic
            var qos = _kind >> 1 & 3;
            if (!valid || qos > 1 || qos == 0 && (_kind & 8) != 0 || _left < 3 + 2 * qos)
            {
                Break();
                return;
            }

            Want(TopicLength, 2);
            return;
        }

        var length = _kind switch
        {
            ConnectAnswer or PublishAnswer or UnsubscribeAnswer => 2,
            SubscribeAnswer => 3,                   // one filter a packet, so one return code
            PingAnswer => 0,
            _ => -1,
        };
        if (!valid || _left != length)
        {
            Break();                                // a client's packet, one of QoS 2's, or a length that is not its [2.2]
        }
        else if (length == 0)
        {
            Done();
        }
        else
        {
            Want(Answer, length);
        }
    }

    /// <summary>The message's topic comes next, when the message fits beside those in the buffer or is dropped; else nothing, until <see cref="Poll"/> has made room.</summary>
    private void Store()
    {
        if (_drop)
        {
            Want(Topic, _topic);
        }
        else if (_topic + _left > _buffer.Length - RecordHead - _end)
        {
            Want(Blocked, 0);
        }
        else
        {
            _at = _end + RecordHead;
            Want(Topic, _topic);
        }
    }

    /// <summary>The payload comes next, if there is one.</summary>
    private void Rest()
    {
        if (_left == 0)
        {
            Whole();
        }
        else
        {
            Want(Payload, _left);
        }
    }

    /// <summary>The message is whole: kept, or dropped, and acknowledged when its QoS is 1 [4.3.2].</summary>
    private void Whole()
    {
        if (_drop)
        {
            _dropped = true;
        }
        else
        {
            _buffer[_end] = _kind;
            BinaryPrimitives.WriteUInt16BigEndian(_buffer.Slice(_end + 1), (ushort)_topic);
            BinaryPrimitives.WriteInt32BigEndian(_buffer.Slice(_end + 3), _left);
            _end = _at;
        }

        Done();
        if (_number != 0)
        {
            Reply(PublishAnswer, _number);
        }
    }

    /// <summary>The packet has ended: the server is there, and another packet may come.</summary>
    private void Done()
    {
        _asked = false;
        Want(First, 2);
    }

    private void Want(byte stage, int count)
    {
        _stage = stage;
        _want = count;
        _have = 0;
    }

    /// <summary>The server broke the standard's rules: the connection is closed [4.8].</summary>
    private void Break() => Lose(MqttError.Protocol, NetError.None);

    private void Lose(MqttError error, NetError networkError)
    {
        if (error == MqttError.Network && networkError == NetError.Timeout)
        {
            error = MqttError.Timeout;
            networkError = NetError.None;
        }

        _error = error;
        _networkError = networkError;
        Close();
    }

    /// <summary>Closes the connection, if there is one, and forgets what came of a message that is not whole.</summary>
    private void Close()
    {
        if (_open)
        {
            _open = false;
            _network.Close(_socket);
        }

        _at = _end;
        _awaited = 0;
        Want(First, 2);
    }

    /// <summary>The bytes a text of a packet takes in UTF-8, at most 65,535; -1 for null, for more, or for a character it may not have [1.5.3].</summary>
    private static int TextLength(string? text)
    {
        // a character is a byte at least, so a longer one is not counted
        var length = text is null || text.Length > 65535 ? -1 : NetText.Utf8Length(text);
        return length > 65535 ? -1 : length;
    }

    /// <summary>Whether a text of <paramref name="length"/> bytes is a topic to publish to: not empty, no wildcard in it.</summary>
    private static bool IsTopicName(string topic, int length)
    {
        for (var i = 0; length > 0 && i < topic.Length; i++)
        {
            if (topic[i] is '+' or '#')
            {
                return false;
            }
        }

        return length > 0;
    }

    /// <summary>Whether a text of <paramref name="length"/> bytes is a topic filter: <c>+</c> a whole level, <c>#</c> the whole last one [4.7.1].</summary>
    private static bool IsTopicFilter(string filter, int length)
    {
        for (var i = 0; length > 0 && i < filter.Length; i++)
        {
            if (filter[i] is '+' or '#' && (i > 0 && filter[i - 1] != '/'
                || i + 1 < filter.Length && (filter[i] == '#' || filter[i + 1] != '/')))
            {
                return false;
            }
        }

        return length > 0;
    }

    /// <summary>
    /// Whether the server's <paramref name="topic"/> is one: well-formed UTF-8 (RFC 3629, section 4) without NUL [1.5.3] or a
    /// wildcard [3.3.2.1].
    /// </summary>
    private static bool IsTopicName(scoped ReadOnlySpan<byte> topic)
    {
        // the bytes a character still wants, and the range of the next one, which is narrower after some first bytes
        var more = 0;
        byte low = 0x80, high = 0xBF;
        for (var i = 0; i < topic.Length; i++)
        {
            var c = topic[i];
            if (more > 0)
            {
                if (c < low || c > high)
                {
                    return false;
                }

                more--;
                low = 0x80;
                high = 0xBF;
            }
            else if (c >= 0x80)
            {
                if (c is < 0xC2 or > 0xF4)
                {
                    return false;
                }

                more = c < 0xE0 ? 1 : c < 0xF0 ? 2 : 3;
                low = c == 0xE0 ? (byte)0xA0 : c == 0xF0 ? (byte)0x90 : low;
                high = c == 0xED ? (byte)0x9F : c == 0xF4 ? (byte)0x8F : high;
            }
            else if (c is 0 or (byte)'+' or (byte)'#')
            {
                return false;
            }
        }

        return more == 0;
    }
}

/// <summary>
/// A message an <see cref="MqttClient{TNet}"/> got. Its topic and payload are the client's own buffer's bytes: they stay
/// until the client's next <see cref="MqttClient{TNet}.Poll"/> or Connect; copy what must last longer.
/// </summary>
public readonly ref struct MqttMessage
{
    private readonly byte _kind;                    // the PUBLISH packet's first byte: DUP 8, QoS 2, RETAIN 1 [3.3.1]

    internal MqttMessage(ReadOnlySpan<byte> topic, ReadOnlySpan<byte> payload, byte kind)
    {
        Topic = topic;
        Payload = payload;
        _kind = kind;
    }

    /// <summary>The topic it was published to, in UTF-8: <c>message.Topic.SequenceEqual("home/lamp"u8)</c>.</summary>
    public ReadOnlySpan<byte> Topic { get; }

    /// <summary>What was published: any bytes, or none.</summary>
    public ReadOnlySpan<byte> Payload { get; }

    /// <summary>How the server sent it.</summary>
    public MqttQos Qos => (_kind & 2) != 0 ? MqttQos.AtLeastOnce : MqttQos.AtMostOnce;

    /// <summary>True when the server had kept it from before the subscription.</summary>
    public bool Retain => (_kind & 1) != 0;

    /// <summary>True when the server says that it has tried to send it before; it may be the first the program sees of it.</summary>
    public bool Duplicate => (_kind & 8) != 0;
}

/// <summary>How sure the delivery of a message is, between the client and the server (MQTT 3.1.1, section 4.3).</summary>
public enum MqttQos : byte
{
    /// <summary>QoS 0: sent once and not acknowledged; it is lost when the connection breaks.</summary>
    AtMostOnce = 0,

    /// <summary>QoS 1: acknowledged; it may come twice.</summary>
    AtLeastOnce = 1,
}

/// <summary>Why the last call of an <see cref="MqttClient{TNet}"/> failed.</summary>
public enum MqttError : byte
{
    /// <summary>It did not fail.</summary>
    None = 0,

    /// <summary>
    /// The program passed what MQTT does not allow, and nothing was sent: a host, a port, a topic or another text with a
    /// character it may not have (a line end, a NUL, a wildcard in a topic to publish to), an empty topic, a password without
    /// a user name, or a timeout of 0 or less.
    /// </summary>
    BadArgument,

    /// <summary>
    /// The network failed: no such name, a refused connection, no network yet, or the server closed the connection.
    /// <see cref="MqttClient{TNet}.NetworkError"/> says which. The client is not connected.
    /// </summary>
    Network,

    /// <summary>The server refused the connection, or the subscription: <see cref="MqttClient{TNet}.ReturnCode"/> says why.</summary>
    Refused,

    /// <summary>
    /// The time ran out first. In <see cref="MqttClient{TNet}.Poll"/>: the server answered no PINGREQ, and the connection is
    /// closed.
    /// </summary>
    Timeout,

    /// <summary>A message longer than the buffer came and was dropped; or one longer than MQTT takes was to be sent.</summary>
    TooLong,

    /// <summary>
    /// The buffer has no room for the next message, so the server's answer behind it cannot be read: take messages with
    /// <see cref="MqttClient{TNet}.Poll"/>, then call again. The client stays connected.
    /// </summary>
    Full,

    /// <summary>The server sent what MQTT 3.1.1 does not allow, or not MQTT at all; the connection is closed.</summary>
    Protocol,

    /// <summary>There is no connection: before Connect, after <see cref="MqttClient{TNet}.Disconnect"/>, or after it ended.</summary>
    NotConnected,
}
