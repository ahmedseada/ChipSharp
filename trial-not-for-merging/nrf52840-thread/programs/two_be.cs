using System; using System.Diagnostics; using ChipSharp.Hardware;
Console.WriteLine("B starts");
ThreadNetwork.Open(5683);
Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
do
{
    var count = 0;
    for (var key = Console.Read(); key is not ('\r' or '\n'); key = Console.Read())
        if (count < text.Length) text[count++] = (char)key;
    if (count > 40 && ThreadNetwork.Import(text[..count])) break;
} while (true);
Console.WriteLine("B has the credentials");
var clock = Stopwatch.GetTimestamp();
Console.WriteLine($"B join {ThreadNetwork.Join(ThreadRole.EndDevice)} {ThreadNetwork.Error} {ThreadNetwork.State} after {(int)Stopwatch.GetElapsedTime(clock).TotalMilliseconds} ms");
Span<byte> data = stackalloc byte[64];
var sent = 0; var back = 0;
while (true)
{
    if (sent < 20) { data[0] = (byte)sent; if (ThreadNetwork.Send(Ipv6Address.AllNodes, 5683, data[..20])) sent++; }
    for (var i = 0; i < 40; i++)
    {
        if (ThreadNetwork.Receive(data, out _, out _) == 20) back++;
        Timing.DelayMilliseconds(5);
    }
    if (sent == 20) { Console.WriteLine($"B sent {sent}, answers {back}, {ThreadNetwork.State}"); sent = 21; }
}
