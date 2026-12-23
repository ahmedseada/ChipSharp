// The model differentials' I2C and SPI devices (tools/chipsim-diff/renode/README.md): Renode 1.17.1 compiles them
// (include @TraceDevices.cs) against Antmicro's framework, and the runner (cs/) against chipsim's port, with CHIPSHARP
// defined. Each tells the trace (Traced) what its controller did to it, and answers with bytes that follow from what
// it was sent and how often it was asked, so that a byte read back says which call it came from.
#nullable disable
using System;
using System.Linq;

#if CHIPSHARP
using ChipSharp.Simulators.Renode.Peripherals.I2C;
using ChipSharp.Simulators.Renode.Peripherals.SPI;
#else
using Antmicro.Renode.Peripherals.I2C;
using Antmicro.Renode.Peripherals.SPI;
#endif

#if CHIPSHARP
namespace ChipSharp.Simulators.Renode.Peripherals.Miscellaneous
#else
namespace Antmicro.Renode.Peripherals.Miscellaneous
#endif
{
    // An I2C target: a write is traced as its bytes, a read of n bytes answers n bytes counting up from the last one
    // given (the first is First), a stop is traced
    public class TraceI2C : II2CPeripheral
    {
        public TraceI2C()
        {
            First = 0xA0;
        }

        // the first byte answered (the platform loader of Renode's monitor takes no constructor argument on one line)
        public int First
        {
            get { return first; }
            set
            {
                first = (byte)value;
                next = first;
            }
        }

        public void Write(byte[] data)
        {
            Traced?.Invoke("i2cw " + Hex(data));
        }

        public byte[] Read(int count = 1)
        {
            var result = new byte[Math.Max(0, count)];
            for(var i = 0; i < result.Length; i++)
            {
                result[i] = next++;
            }
            Traced?.Invoke("i2cr " + count + " " + Hex(result));
            return result;
        }

        public void FinishTransmission()
        {
            Traced?.Invoke("i2cf");
        }

        public void Reset()
        {
            next = first;
        }

        public event Action<string> Traced;

        private static string Hex(byte[] data)
        {
            return data.Length == 0 ? "-" : string.Join(",", data.Select(b => b.ToString("x2")));
        }

        private byte next;
        private byte first;
    }

    // An SPI target: each byte sent is answered with that byte XOR a value that steps by 0x11 a byte (from First)
    public class TraceSPI : ISPIPeripheral
    {
        public TraceSPI()
        {
            First = 0x5A;
        }

        // the first byte answered (the platform loader of Renode's monitor takes no constructor argument on one line)
        public int First
        {
            get { return first; }
            set
            {
                first = (byte)value;
                next = first;
            }
        }

        public byte Transmit(byte data)
        {
            var response = (byte)(data ^ next);
            next = (byte)(next + 0x11);
            Traced?.Invoke("spi " + data.ToString("x2") + " " + response.ToString("x2"));
            return response;
        }

        public void FinishTransmission()
        {
            Traced?.Invoke("spif");
        }

        public void Reset()
        {
            next = first;
        }

        public event Action<string> Traced;

        private byte next;
        private byte first;
    }
}
