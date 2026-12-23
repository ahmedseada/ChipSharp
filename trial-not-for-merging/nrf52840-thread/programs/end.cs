using System; using ChipSharp.Hardware;
Console.WriteLine("ready");
ThreadNetwork.Open(5683);
if (!(ThreadNetwork.HasNetwork ? ThreadNetwork.Join(ThreadRole.EndDevice) : ThreadNetwork.JoinWithCode(Console.ReadLine()!, ThreadRole.EndDevice)))
    Console.WriteLine($"not joined: {ThreadNetwork.Error}");
Span<byte> data = stackalloc byte[64];
while (true)
{
    var n = ThreadNetwork.Receive(data, out var from, out var port);
    if (n > 0) ThreadNetwork.Send(from, port, data[..n]);
    if (Console.KeyAvailable) { Console.Read(); Console.WriteLine(ThreadNetwork.State); }
}
