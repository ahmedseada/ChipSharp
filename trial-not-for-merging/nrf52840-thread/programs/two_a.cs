using System; using ChipSharp.Hardware;
Console.WriteLine("A starts");
ThreadNetwork.Open(5683);
Console.WriteLine($"A create {ThreadNetwork.Create("ChipSharp")} {ThreadNetwork.Error} {ThreadNetwork.State}");
Span<char> text = stackalloc char[ThreadNetwork.MaxCredentials];
var count = ThreadNetwork.Export(text);
for (var i = 0; i < count; i++) Console.Write(text[i]);
Console.WriteLine();
Span<byte> data = stackalloc byte[64];
while (true)
{
    var n = ThreadNetwork.Receive(data, out var from, out var port);
    if (n > 0) Console.WriteLine($"A got {n} bytes, answers {ThreadNetwork.Send(from, port, data[..n])}");
    Timing.DelayMilliseconds(5);
}
