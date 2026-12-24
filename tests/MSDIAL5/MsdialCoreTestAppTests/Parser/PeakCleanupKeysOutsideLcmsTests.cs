using CompMs.App.MsdialConsole.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace MsdialCoreTestAppTests.Parser;

/// <summary>
/// Only LC-MS removes tail spikes and ladder noise. The other modes read the same keys, recorded them as applied and did
/// nothing, so they are now recorded as not applicable.
/// </summary>
[TestClass]
public sealed class PeakCleanupKeysOutsideLcmsTests
{
    private const string Keys =
        "Remove tailing peak artifacts: True\n" +
        "Tailing peak cleanup strength: Strong\n" +
        "Tailing peak maximum height: 35\n" +
        "Tailing peak maximum prominence: 35\n" +
        "Tailing peak maximum width: 35\n" +
        "Tailing peak maximum distance: 7\n" +
        "Tailing peak minimum decline: 7\n" +
        "Tailing peak minimum raw support: 3\n" +
        "Remove ladder noise: True\n" +
        "Ladder noise minimum ratio to ripples: 2\n" +
        "Ladder noise maximum prominence: 40\n" +
        "Ladder noise ripple window: 100\n" +
        "Ladder noise minimum ripples: 5\n" +
        "Remove regular ladders: True\n" +
        "Regular ladder minimum peaks: 9\n" +
        "Regular ladder maximum spacing variation: 10\n" +
        "Remove ladder noise at alignment: True\n" +
        "Alignment ladder noise maximum rise: 50\n" +
        "Alignment ladder noise maximum files: 2\n" +
        "Alignment ladder noise minimum rows: 5\n";
    private const int KeyCount = 20;

    [TestMethod]
    [DataRow(MethodFileMode.Gcms)]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void AreRecordedAsNotApplicable(MethodFileMode mode) {
        var record = Read(mode);

        Assert.AreEqual(KeyCount, record.NotApplicable.Count, string.Join(", ", record.Applied));
        Assert.AreEqual(0, record.Applied.Count, string.Join(", ", record.Applied));
    }

    [TestMethod]
    public void TheConsoleSaysTheyApplyToLcmsOnlyAndDoesNotNameTheRtCorrection() {
        var original = Console.Out;
        using var output = new StringWriter();
        try {
            Console.SetOut(output);
            Read(MethodFileMode.Gcms);
        }
        finally {
            Console.SetOut(original);
        }

        var message = output.ToString();
        StringAssert.Contains(message, "20 parameter(s) apply to LC-MS only and had NO EFFECT in this mode: Remove tailing peak artifacts, ");
        Assert.IsFalse(message.Contains("RT correction", StringComparison.Ordinal), message);
    }

    [TestMethod]
    public void AreAppliedInLcms() {
        var record = Read(MethodFileMode.Lcms);

        Assert.AreEqual(KeyCount, record.Applied.Count, string.Join(", ", record.Unusable));
    }

    [TestMethod]
    [DataRow(MethodFileMode.Gcms)]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void AreLeftOutOfTheTemplate(MethodFileMode mode) {
        var template = MethodFileTemplate.Create(mode);

        Assert.IsFalse(template.Contains("ailing peak", StringComparison.Ordinal));
        Assert.IsFalse(template.Contains("ladder", StringComparison.OrdinalIgnoreCase));
    }

    private static MethodFileKeyRecord Read(MethodFileMode mode) {
        var method = Path.Combine(Path.GetTempPath(), $"msdial-cleanup-keys-{Guid.NewGuid():N}.txt");
        try {
            File.WriteAllText(method, Keys);
            var record = MethodFileKeyRecord.ForRun();
            switch (mode) {
                case MethodFileMode.Gcms: ConfigParser.ReadForGcms(method, record); break;
                case MethodFileMode.Dims: ConfigParser.ReadForDimsParameter(method, out _, record); break;
                case MethodFileMode.Imms: ConfigParser.ReadForImmsParameter(method, record); break;
                case MethodFileMode.Lcimms: ConfigParser.ReadForLcImMsParameter(method, record); break;
                default: ConfigParser.ReadForLcmsParameter(method, out _, out _, record); break;
            }
            return record;
        }
        finally {
            File.Delete(method);
        }
    }
}
