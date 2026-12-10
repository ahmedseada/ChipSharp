// a ChipTheory's cases, one per chip, are its discoverer's (ChipTheoryDiscoverer), not a data attribute's
#pragma warning disable xUnit1003

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The conformance suite's ChipSharp.Hardware.Storage: on every chip with a storage area ("storage": true), in its
/// simulator, the area's sizes agree (a whole number of erase units, a write unit that divides one); the area's last
/// unit (64 bytes on an EEPROM) is erased and reads 0xFF; 32 bytes written there read back; a second write over them is
/// refused on flash (not erased) and done on an EEPROM (no erase needed); erased again, they read 0xFF. The program says
/// how many of the eight held on the console.
/// </summary>
public sealed class StorageConformanceTests : ConformanceTests
{
    [ChipTheory("storage")]
    public async Task Storage_erases_writes_reads_back_and_refuses_a_write_over_flash_not_erased(string target)
    {
        var chip = ChipSimulators.Get(target);

        var run = await RunAsync(chip, "StorageRoundTrip", """
            Span<byte> bytes = stackalloc byte[32];
            Span<byte> back = stackalloc byte[32];
            var size = Storage.Size;
            var erase = Storage.EraseSize;
            var write = Storage.WriteSize;
            var unit = erase < 64 ? 64 : erase;
            var passed = 0;
            if (size >= unit && size % erase == 0 && write <= erase && erase % write == 0)
            {
                passed++;
            }

            var last = size - unit;
            passed += Storage.Erase(last, unit) ? 1 : 0;
            Storage.Read(last, back);
            passed += Program.All(back, 0xFF) ? 1 : 0;
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(i * 7 + 1);
            }

            passed += Storage.Write(last, bytes) ? 1 : 0;
            passed += Storage.Read(last, back) && Program.Same(back, bytes) ? 1 : 0;
            passed += Storage.Write(last, bytes) == (erase == 1) ? 1 : 0;
            passed += Storage.Erase(last, unit) ? 1 : 0;
            Storage.Read(last, back);
            passed += Program.All(back, 0xFF) ? 1 : 0;
            Console.WriteLine($"storage {passed} of 8");
            """, new ChipStimulus(4000), """
                internal static bool All(Span<byte> bytes, byte value)
                {
                    for (var i = 0; i < bytes.Length; i++)
                    {
                        if (bytes[i] != value)
                        {
                            return false;
                        }
                    }

                    return true;
                }

                internal static bool Same(Span<byte> a, Span<byte> b)
                {
                    for (var i = 0; i < a.Length; i++)
                    {
                        if (a[i] != b[i])
                        {
                            return false;
                        }
                    }

                    return true;
                }
            """);

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        Assert.Contains("storage 8 of 8", System.Text.Encoding.ASCII.GetString(run.SerialOf(chip.ConsolePort)), StringComparison.Ordinal);
    }
}
