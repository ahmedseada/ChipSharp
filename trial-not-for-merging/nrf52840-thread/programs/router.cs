using System; using ChipSharp.Hardware;
Console.WriteLine("ready");
ThreadNetwork.Open(5683);
if (!(ThreadNetwork.HasNetwork ? ThreadNetwork.Join(ThreadRole.Router) : ThreadNetwork.Create("ChipSharp")))
    Console.WriteLine($"no network: {ThreadNetwork.Error}");
Console.WriteLine(ThreadNetwork.State);
Span<byte> data = stackalloc byte[64];
while (true)
{
    var n = ThreadNetwork.Receive(data, out var from, out var port);
    if (n > 0) ThreadNetwork.Send(from, port, data[..n]);
    if (Console.KeyAvailable) { Console.Read(); Console.WriteLine(ThreadNetwork.State); }
}
