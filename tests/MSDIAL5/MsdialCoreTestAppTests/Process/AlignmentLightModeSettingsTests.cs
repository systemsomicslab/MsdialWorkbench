using CompMs.App.MsdialConsole.Process;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The light alignment holds one peak per spot, so it neither filters by blank nor keeps only the top hit of each
/// name nor joins divided rows. Such a run is refused instead of ignoring the setting, as it is for isotope tracking.
/// </summary>
[TestClass]
public sealed class AlignmentLightModeSettingsTests
{
    private const string BlankFilter = "Remove feature based on peak height fold-change: True\n";
    private const string TopHit = "Only report top hit for MSP-based annotation: True\n";
    private const string DividedRows = "Join divided rows at alignment: True\n";
    private const string Light = "Alignment light mode: True\n";

    [TestMethod]
    [DataRow(Light + BlankFilter, "'Remove feature based on peak height fold-change'")]
    [DataRow(Light + TopHit, "'Only report top hit for MSP-based annotation'")]
    [DataRow(Light + BlankFilter + TopHit, "'Remove feature based on peak height fold-change' and 'Only report top hit for MSP-based annotation'")]
    [DataRow(Light + DividedRows, "'Join divided rows at alignment'")]
    public void ASettingTheLightModeDoesNotApplyIsRefused(string method, string named) {
        var refusal = Refusal(method);

        Assert.IsNotNull(refusal);
        StringAssert.Contains(refusal, named);
        StringAssert.Contains(refusal, "Alignment light mode");
    }

    [TestMethod]
    [DataRow(Light)]
    [DataRow(BlankFilter + TopHit + DividedRows)]
    [DataRow(Light + BlankFilter + TopHit + DividedRows + "Together with alignment: False\n")]
    public void OtherwiseTheRunStarts(string method) {
        Assert.IsNull(Refusal(method));
    }

    private static string? Refusal(string text) {
        var method = Path.Combine(Path.GetTempPath(), $"msdial-light-{Guid.NewGuid():N}.txt");
        try {
            File.WriteAllText(method, text);
            LcmsProcess.ReadMethod(method, null, out var refusal);
            return refusal;
        }
        finally {
            File.Delete(method);
        }
    }
}
