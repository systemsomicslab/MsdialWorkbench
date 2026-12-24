using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public class LadderNoiseCleanupMethodTests
{
    private static readonly string[] Report = {
        "Remove ladder noise", "Ladder noise minimum ratio to ripples", "Ladder noise maximum prominence", "Ladder noise ripple window",
        "Ladder noise minimum ripples", "Remove regular ladders", "Regular ladder minimum peaks", "Regular ladder maximum spacing variation",
    };

    [TestMethod]
    public void TheTemplateOffersItOffWithTheDefaultsAndOnlyForLcms() {
        var template = MethodFileTemplate.Create(MethodFileMode.Lcms);
        StringAssert.Contains(template, "\nRemove ladder noise: False\n");
        StringAssert.Contains(template, "\nLadder noise minimum ratio to ripples: 2.5\n");
        StringAssert.Contains(template, "\nRegular ladder minimum peaks: 9\n");
        foreach (var mode in new[] { MethodFileMode.Dims, MethodFileMode.Gcms, MethodFileMode.Imms, MethodFileMode.Lcimms }) {
            Assert.IsFalse(MethodFileTemplate.Create(mode).Contains("ladder"), mode.ToString());
        }
    }

    [TestMethod]
    public void AMethodFileWithoutTheKeysLeavesItOff() {
        var parameter = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Remove tailing peak artifacts", "True").IsApplied);
        Assert.IsFalse(parameter.PeakPickBaseParam.RemoveLadderNoise);
    }

    [TestMethod]
    public void TheParameterReportReadsBackToTheSameSettings() {
        var parameter = new MsdialLcmsParameter();
        var pick = parameter.PeakPickBaseParam;
        pick.RemoveLadderNoise = true;
        pick.LadderNoiseMinRippleRatio = 1.5;
        pick.LadderNoiseRippleWindow = 60;
        pick.RemoveRegularLadders = false;
        var lines = parameter.ParametersAsText().Where(line => Report.Any(key => line.StartsWith(key + ":", StringComparison.Ordinal))).ToArray();
        Assert.AreEqual(Report.Length, lines.Length);

        var restored = new MsdialLcmsParameter();
        foreach (var line in lines) {
            var parts = line.Split(new[] { ": " }, StringSplitOptions.None);
            Assert.IsTrue(ConfigParser.ReadCommonParameter(restored, parts[0], parts[1]).IsApplied, line);
        }
        CollectionAssert.AreEqual(lines, restored.ParametersAsText().Where(line => Report.Any(key => line.StartsWith(key + ":", StringComparison.Ordinal))).ToArray());
        Assert.IsTrue(restored.PeakPickBaseParam.RemoveLadderNoise);
        Assert.AreEqual(false, restored.PeakPickBaseParam.RemoveRegularLadders);
    }

    [DataTestMethod]
    [DataRow("Remove ladder noise", "sometimes")]
    [DataRow("Ladder noise minimum ratio to ripples", "0.9")]
    [DataRow("Ladder noise minimum ratio to ripples", "NaN")]
    [DataRow("Ladder noise maximum prominence", "81")]
    [DataRow("Ladder noise ripple window", "29")]
    [DataRow("Ladder noise ripple window", "60.5")]
    [DataRow("Ladder noise minimum ripples", "2")]
    [DataRow("Remove regular ladders", "1")]
    [DataRow("Regular ladder minimum peaks", "51")]
    [DataRow("Regular ladder maximum spacing variation", "0")]
    public void AValueOutOfRangeIsRefused(string key, string value) {
        var parameter = new MsdialLcmsParameter();
        var before = parameter.ParametersAsText();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, key, value).IsUnusableValue);
        CollectionAssert.AreEqual(before, parameter.ParametersAsText());
    }
}
