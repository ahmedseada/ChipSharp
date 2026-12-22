using System.Globalization;
using System.Text;

namespace ChipSharp.Flasher.Usb;

/// <summary>
/// A host whose every device opened, and every transfer on it, is written to a text file, one line each, as it happens:
/// what a real programmer said, which <see cref="ScriptedUsbLink.FromTrace"/> reads back as a script. The lines:
/// <code>
/// open 0483:3748 interface 0: STM32 STLink (USB 0483:3748, serial 066DFF...)
/// write 2: f1 80 00 00 00 00 00 00 00 00 00 00 00 00 00 00
/// read 1 (6): 26 00 83 04 48 37
/// control-in c0 01 0000 0000 (4): 01 02 03 04
/// control-out 40 02 0001 0000: aa bb
/// read 1 (64) ! timeout
/// close
/// </code>
/// A transfer that failed ends in "! " and why (<see cref="UsbFailure"/>, in lower case). Bytes are written as two hex
/// digits each, as USB traces are; control requests as their setup fields, in hex. The file is appended to, so a
/// flash after another adds its own lines.
/// </summary>
internal sealed class UsbTrace(IUsbHost host, string file) : IUsbHost
{
    private readonly object _gate = new();

    public IReadOnlyList<UsbFound> Find(UsbId id) => host.Find(id);

    public IUsbLink Open(UsbFound device, int interfaceNumber)
    {
        try
        {
            var link = host.Open(device, interfaceNumber);
            Line(string.Create(CultureInfo.InvariantCulture, $"open {device.Id} interface {interfaceNumber}: {device}"));
            return new Link(this, link);
        }
        catch (UsbException e)
        {
            Line(string.Create(CultureInfo.InvariantCulture, $"open {device.Id} interface {interfaceNumber} ! {Name(e.Failure)}"));
            throw;
        }
    }

    private void Line(string text)
    {
        lock (_gate)
        {
            File.AppendAllText(file, text + "\n");
        }
    }

    internal static string Name(UsbFailure failure) => failure.ToString().ToLowerInvariant();

    internal static string Bytes(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder(data.Length * 3);
        foreach (var b in data)
        {
            text.Append(text.Length == 0 ? "" : " ").Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    internal static string Setup(UsbRequest request) => string.Create(CultureInfo.InvariantCulture,
        $"{request.RequestType:x2} {request.Request:x2} {request.Value:x4} {request.Index:x4}");

    private sealed class Link(UsbTrace trace, IUsbLink link) : IUsbLink
    {
        public UsbFound Device => link.Device;

        public int Interface => link.Interface;

        public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds)
        {
            var head = string.Create(CultureInfo.InvariantCulture, $"control-in {Setup(request)} ({data.Length})");
            try
            {
                var count = link.ControlIn(request, data, timeoutMilliseconds);
                trace.Line($"{head}: {Bytes(data[..count])}");
                return count;
            }
            catch (UsbException e)
            {
                trace.Line($"{head} ! {Name(e.Failure)}");
                throw;
            }
        }

        public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds)
        {
            var head = $"control-out {Setup(request)}: {Bytes(data)}";
            try
            {
                link.ControlOut(request, data, timeoutMilliseconds);
                trace.Line(head);
            }
            catch (UsbException e)
            {
                trace.Line($"{head} ! {Name(e.Failure)}");
                throw;
            }
        }

        public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds)
        {
            var head = string.Create(CultureInfo.InvariantCulture, $"write {endpoint}: {Bytes(data)}");
            try
            {
                link.Write(endpoint, data, timeoutMilliseconds);
                trace.Line(head);
            }
            catch (UsbException e)
            {
                trace.Line($"{head} ! {Name(e.Failure)}");
                throw;
            }
        }

        public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds)
        {
            var head = string.Create(CultureInfo.InvariantCulture, $"read {endpoint} ({data.Length})");
            try
            {
                var count = link.Read(endpoint, data, timeoutMilliseconds);
                trace.Line($"{head}: {Bytes(data[..count])}");
                return count;
            }
            catch (UsbException e)
            {
                trace.Line($"{head} ! {Name(e.Failure)}");
                throw;
            }
        }

        public void Dispose()
        {
            link.Dispose();
            trace.Line("close");
        }
    }
}
