using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Build;

/// <summary>
/// The build cache's trim against builds that link what they found: a file a build has just found is never one a trim
/// may delete, whatever its age, even when the trim runs in another process at the same moment. A full test run once
/// failed 34 tests on this: files made two hours before were found (their dates left as they were), then deleted by a
/// trim while their builds linked them ("clang: no such file or directory").
/// </summary>
public sealed class ObjectCacheTrimTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A cache file of <paramref name="bytes"/> bytes, last used <paramref name="age"/> ago.</summary>
    private string File(string name, int bytes, TimeSpan age)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        System.IO.File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    [Fact]
    public async Task A_file_a_build_finds_is_kept_by_a_trim_however_long_ago_it_was_made()
    {
        var found = File("found.o", 1000, TimeSpan.FromHours(2));
        var unused = File("unused.o", 1000, TimeSpan.FromHours(3));
        var cache = new ObjectCache(_scratch, maxBytes: 1500, trimmedBytes: 0); // a trim that would take everything it may

        // a build finds it (and so would not make it)
        var path = await cache.GetAsync("found.o", Path.Combine(_scratch, "never-made.o"),
            () => throw new InvalidOperationException("A file the cache has is not made again."));
        cache.TrimNow();

        Assert.Equal(found, path);
        Assert.True(System.IO.File.Exists(found), "the file the build found and is linking was deleted");
        Assert.False(System.IO.File.Exists(unused), "the trim kept a file no build used for hours");
    }

    [Fact]
    public void A_trim_takes_the_files_used_longest_ago_down_to_its_limit_but_none_of_the_last_hour()
    {
        var oldest = File("oldest.o", 1000, TimeSpan.FromHours(5));
        var older = File("older.o", 1000, TimeSpan.FromHours(4));
        var old = File("old.o", 1000, TimeSpan.FromHours(2));
        var recent = File("recent.o", 1000, TimeSpan.FromMinutes(30));
        var cache = new ObjectCache(_scratch, maxBytes: 3500, trimmedBytes: 2000);

        cache.TrimNow();

        Assert.False(System.IO.File.Exists(oldest));
        Assert.False(System.IO.File.Exists(older));
        Assert.True(System.IO.File.Exists(old));
        Assert.True(System.IO.File.Exists(recent));
    }
}
