using System; using System.Collections.Generic; using ChipSharp.Hardware;
var seen = new List<string>();
ThreadNetwork.Open(5683);
seen.Add($"{ThreadNetwork.HasNetwork}");
if (!ThreadNetwork.Create("ChipSharp")) seen.Add($"{ThreadNetwork.Error}");
seen.Add(Console.ReadLine() ?? "");
ThreadNetwork.JoinWithCode(seen[^1]);
foreach (var line in seen) Console.WriteLine(line);
