using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Programs that use ChipSharp.Components' Fat over a block device of their own, each built once a test run with
/// <c>dotnet build</c>, as a program's project is (a device struct in a program over the library's generic code is
/// compiled from the reference assemblies, as ChipSharp's real builds are): the device alone (the baseline), a program
/// that reads a file and lists the root, one that appends a line to a log, and one that calls every member.
/// </summary>
internal static class FatPrograms
{
    /// <summary>The programs' names, as their .dll files are named.</summary>
    public const string Baseline = "FatBaseline", Reader = "FatReader", Logger = "FatLogger", Everything = "FatEverything";

    private static readonly string Folder =
        Path.Combine(Path.GetTempPath(), "chipsharp-tests", $"fat-programs-{Environment.ProcessId}-{Guid.NewGuid():N}");

    // one dotnet build at a time: they share the artifacts, ChipSharp.Components' among them
    private static readonly SemaphoreSlim Building = new(1, 1);
    private static readonly Dictionary<string, Task<string>> Built = [];

    /// <summary>The .dll of the program <paramref name="name"/>, next to ChipSharp.Components.dll and ChipSharp.Hardware.dll.</summary>
    public static Task<string> GetAsync(string name)
    {
        lock (Built)
        {
            if (!Built.TryGetValue(name, out var dll))
            {
                Built[name] = dll = BuildAsync(name);
            }

            return dll;
        }
    }

    /// <summary>
    /// A FAT16 volume made up block by block, with nothing of it in RAM: 8192 blocks of 512 bytes, a cluster a block,
    /// one reserved block, two FATs of 32 blocks, a root directory of 512 entries in 32 blocks (data from block 97, 8095
    /// clusters), HELLO.TXT in it, 600 bytes in clusters 2 and 3 whose byte i is i % 251. Writes are counted and dropped.
    /// </summary>
    public const string Device = """
        using System;
        using System.Buffers.Binary;
        using ChipSharp.Components;

        public struct RamDisk : IBlockDevice
        {
            public uint Writes;

            public uint BlockCount => 8192;

            public bool ReadBlock(uint block, Span<byte> data)
            {
                if (data.Length != 512 || block >= 8192)
                {
                    return false;
                }

                data.Clear();
                if (block == 0)
                {
                    data[0] = 0xEB;
                    data[1] = 0x3C;
                    data[2] = 0x90;
                    BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(11), 512);
                    data[13] = 1;
                    BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(14), 1);
                    data[16] = 2;
                    BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(17), 512);
                    BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(19), 8192);
                    data[21] = 0xF8;
                    BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(22), 32);
                    data[510] = 0x55;
                    data[511] = 0xAA;
                }
                else if (block == 1 || block == 33)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(data, 0xFFFFFFF8);
                    BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(4), 0xFFFF0003);
                }
                else if (block == 65)
                {
                    Hello.CopyTo(data);
                    data[11] = 0x20;
                    data[26] = 2;
                    BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(28), 600);
                }
                else if (block >= 97)
                {
                    for (int i = 0; i < 512; i++)
                    {
                        data[i] = (byte)(((block - 97) * 512 + (uint)i) % 251);
                    }
                }

                return true;
            }

            public bool WriteBlock(uint block, ReadOnlySpan<byte> data)
            {
                Writes++;
                return data.Length == 512 && block < 8192;
            }

            private static ReadOnlySpan<byte> Hello => "HELLO   TXT"u8;
        }
        """;

    /// <summary>The programs' Program.cs, by name.</summary>
    public static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string>
    {
        // the device's two methods and the printing, as the others have them
        [Baseline] = """
            using System;
            using ChipSharp.Components;

            Span<byte> sector = stackalloc byte[512];
            var device = new RamDisk();
            uint sum = 0;
            int count = 0;
            if (device.ReadBlock(97, sector))
            {
                for (int i = 0; i < 512; i++)
                {
                    sum = sum * 31 + sector[i];
                    count++;
                }
            }

            Console.WriteLine(device.WriteBlock(97, sector) ? sum : 0u);
            Console.WriteLine(count);
            Console.WriteLine(0);
            """,

        // Mount, Open, Read, OpenDirectory and Next: what a program that only reads calls
        [Reader] = """
            using System;
            using ChipSharp.Components;

            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<RamDisk>(new RamDisk(), sector);
            uint sum = 0;
            int count = 0;
            if (disk.Mount() && disk.Open("HELLO.TXT", out var file))
            {
                Span<byte> data = stackalloc byte[100];
                int read;
                while ((read = disk.Read(ref file, data)) > 0)
                {
                    for (int i = 0; i < read; i++)
                    {
                        sum = sum * 31 + data[i];
                        count++;
                    }
                }
            }

            if (disk.OpenDirectory("", out var root))
            {
                while (disk.Next(ref root, out var entry))
                {
                    count += (int)entry.Size;
                }
            }

            Console.WriteLine(sum);
            Console.WriteLine(count);
            Console.WriteLine((int)disk.Error);
            """,

        // Mount, Append, Write and Close: a logger's
        [Logger] = """
            using System;
            using ChipSharp.Components;

            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<RamDisk>(new RamDisk(), sector);
            uint sum = 0;
            if (disk.Mount() && disk.Append("LOG.TXT", out var log))
            {
                sum = (uint)disk.Write(ref log, "hello\r\n"u8);
                disk.Close(ref log);
            }

            Console.WriteLine(sum);
            Console.WriteLine(disk.Device.Writes);
            Console.WriteLine((int)disk.Error);
            """,

        // every member
        [Everything] = """
            using System;
            using ChipSharp.Components;

            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<RamDisk>(new RamDisk(), sector);
            uint sum = 0;
            if (disk.Mount())
            {
                disk.Time = Fat.Stamp(2026, 11, 29, 12, 0, 0);
                Span<byte> data = stackalloc byte[64];
                Span<char> name = stackalloc char[12];
                if (disk.Open("HELLO.TXT", out var file) && disk.Seek(ref file, 100))
                {
                    sum += (uint)disk.Read(ref file, data);
                }

                if (disk.Create("NEW.TXT", out var made))
                {
                    sum += (uint)disk.Write(ref made, data);
                    disk.Flush(ref made);
                    disk.Close(ref made);
                }

                if (disk.Append("LOG.TXT", out var log))
                {
                    sum += (uint)disk.Write(ref log, "hello\r\n"u8);
                    disk.Close(ref log);
                }

                if (disk.CreateDirectory("DIR") && disk.Find("DIR", out var found))
                {
                    sum += (uint)found.Name(name) + found.FirstCluster + found.Modified + found.Attributes;
                }

                if (disk.OpenDirectory("/", out var root))
                {
                    while (disk.Next(ref root, out var entry))
                    {
                        sum += entry.Size + (entry.IsDirectory ? 1u : 0u);
                    }
                }

                disk.Delete("DIR");
                sum += disk.FreeClusters() + disk.Clusters + disk.ClusterBytes + (uint)disk.Type;
                disk.Flush();
            }

            Console.WriteLine(sum);
            Console.WriteLine(disk.Device.Writes);
            Console.WriteLine((int)disk.Error);
            """,
    };

    private static async Task<string> BuildAsync(string name)
    {
        string source = Sources[name];
        await Building.WaitAsync();
        try
        {
            if (!Directory.Exists(Folder))
            {
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Scratch.Delete(Folder);
            }

            string components = Path.Combine(Repository.Root, "src", "ChipSharp.Components", "ChipSharp.Components.csproj");
            string project = Path.Combine(Folder, name);
            Directory.CreateDirectory(project);
            File.WriteAllText(Path.Combine(project, "Program.cs"), source);
            File.WriteAllText(Path.Combine(project, "RamDisk.cs"), Device);

            File.WriteAllText(Path.Combine(project, name + ".csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net10.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <LangVersion>latest</LangVersion>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{components}" />
                  </ItemGroup>
                </Project>
                """);
            return await ExampleProjects.DotnetBuildAsync(Path.Combine(project, name + ".csproj"), Folder);
        }
        finally
        {
            Building.Release();
        }
    }
}
