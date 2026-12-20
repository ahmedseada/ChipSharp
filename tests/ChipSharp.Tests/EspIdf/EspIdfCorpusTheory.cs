using System.Security.Cryptography;
using System.Text;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.EspIdf;

/// <summary>
/// Like <see cref="EspIdfTheoryAttribute"/>, for a theory with a case for each program of a corpus (a hundred and more,
/// each an ESP-IDF build, all of one configuration): its cases go into <see cref="Shares"/> test collections, so that as
/// many run at once, each one case after another. In collections of their own, all of them (64 at once, the runner's
/// "4x" of 16 processors) would wait at once for the one build folder of their configuration, its builds one at a time
/// (Wi-Fi wave 2 F's first run: Chips/Generics waited past the runner's 900 s behind 70 others' builds, the folder's lock
/// taking them in no order). In a few collections, a case waits for the builds of the cases running then, in turn
/// (<see cref="EspIdfBuildTurns"/>), and the QEMU runs still go side by side with the builds.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.EspIdf.EspIdfCorpusTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class EspIdfCorpusTheoryAttribute : TheoryAttribute
{
    /// <summary>
    /// How many collections the cases go into: how many build and run at once. Builds of one configuration go one at a
    /// time, a few seconds each, and a case's QEMU run takes about as long as two or three builds; the more wait at once,
    /// the more often one of them has the shape of the build before (<see cref="EspIdfBuildTurns"/>).
    /// </summary>
    public const int Shares = 12;

    public EspIdfCorpusTheoryAttribute()
    {
        if (EspIdfTestBuild.Missing is { } reason)
        {
            Skip = reason;
        }
    }

    /// <summary>
    /// The collection of a case, by its data row: one of <see cref="Shares"/>, the same every time it is found (a hash of
    /// the row's values, so that a new program in the corpus moves no other case).
    /// </summary>
    public static string ShareOf(object?[]? dataRow)
    {
        var key = OwnCollection.Key(dataRow);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return $" (share {BitConverter.ToUInt32(hash, 0) % Shares + 1} of {Shares})";
    }
}

/// <summary>
/// Finds a corpus theory's cases as xunit does, each in one of <see cref="EspIdfCorpusTheoryAttribute.Shares"/> test
/// collections (<see cref="EspIdfCorpusTheoryAttribute.ShareOf"/>, through <see cref="OwnCollection.For"/>); a theory
/// skipped as a whole is one case in a collection of its own, as <see cref="OwnCollectionTheoryDiscoverer"/> makes it.
/// </summary>
public sealed class EspIdfCorpusTheoryDiscoverer(IMessageSink diagnosticMessageSink) : TheoryDiscoverer(diagnosticMessageSink)
{
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute, object[] dataRow) =>
        base.CreateTestCasesForDataRow(discoveryOptions, OwnCollection.For(testMethod, EspIdfCorpusTheoryAttribute.ShareOf(dataRow)),
            theoryAttribute, dataRow);

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForSkippedDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo theoryAttribute,
        object[] dataRow, string skipReason) =>
        base.CreateTestCasesForSkippedDataRow(discoveryOptions,
            OwnCollection.For(testMethod, EspIdfCorpusTheoryAttribute.ShareOf(dataRow)), theoryAttribute, dataRow, skipReason);

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForTheory(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute) =>
        base.CreateTestCasesForTheory(discoveryOptions, OwnCollection.For(testMethod, ""), theoryAttribute);

    protected override IEnumerable<IXunitTestCase> CreateTestCasesForSkip(ITestFrameworkDiscoveryOptions discoveryOptions,
        ITestMethod testMethod, IAttributeInfo theoryAttribute, string skipReason) =>
        [
            new OwnCollectionTestCase(DiagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(),
                discoveryOptions.MethodDisplayOptionsOrDefault(), OwnCollection.For(testMethod, "")),
        ];
}
