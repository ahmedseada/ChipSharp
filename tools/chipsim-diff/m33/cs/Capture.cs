// The port's logger and console.warn written as lines of a trace, as the Node side's logger and console.warn write them.
using System.Text;
using ChipSharp.Simulators.Rp2040;

namespace M33Diff;

internal sealed class ListLogger(List<string> output) : ILogger
{
    public void Debug(string componentName, string message) => output.Add($"L debug [{componentName}] {message}");

    public void Info(string componentName, string message) => output.Add($"L info [{componentName}] {message}");

    public void Warn(string componentName, string message) => output.Add($"L warn [{componentName}] {message}");

    public void Error(string componentName, string message) => output.Add($"L error [{componentName}] {message}");
}

internal sealed class LineWriter(List<string> output) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;

    public override void WriteLine(string? value) => output.Add("CW " + value);
}
