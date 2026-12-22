using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public class AlignmentLadderNoiseMethodTests
{
    private static readonly string[] Keys = {
        "Remove ladder noise at alignment", "Alignment ladder noise maximum rise", "Alignment ladder noise maximum files", "Alignment ladder noise minimum rows",
    };

    [TestMethod]
    public void TheTemplateOffersItOffWithTheDefaults() {
        var template = MethodFileTemplate.Create(MethodFileMode.Lcms);
        foreach (var line in new[] { Keys[0] + ": False", Keys[1] + ": 40", Keys[2] + ": 1", Keys[3] + ": 10" }) {
            StringAssert.Contains(template, "\n" + line + "\n");
        }
    }

    [TestMethod]
    public void TheParameterReportReadsBackToTheSameSettings() {
        var parameter = new MsdialLcmsParameter();
        parameter.AlignmentBaseParam.RemoveLadderNoise = true;
        parameter.AlignmentBaseParam.LadderNoiseMaxRisePercent = 32.5;
        parameter.AlignmentBaseParam.LadderNoiseMaxFiles = 2;
        parameter.AlignmentBaseParam.LadderNoiseMinRows = 15;
        var lines = Report(parameter);
        Assert.AreEqual(Keys.Length, lines.Length);

        var restored = new MsdialLcmsParameter();
        foreach (var line in lines) {
            var parts = line.Split(new[] { ": " }, StringSplitOptions.None);
            Assert.IsTrue(ConfigParser.ReadCommonParameter(restored, parts[0], parts[1]).IsApplied, line);
        }
        CollectionAssert.AreEqual(lines, Report(restored));
        Assert.IsTrue(restored.AlignmentBaseParam.RemoveLadderNoise);
        Assert.IsFalse(restored.PeakPickBaseParam.RemoveLadderNoise, "The cleanup of the peak lists has its own switch.");
    }

    [TestMethod]
    public void EachStepIsSwitchedByItsOwnKey() {
        var parameter = new MsdialLcmsParameter();
        Assert.IsNull(LcmsProcess.DescribeLadderNoiseCleanup(parameter, 8));
        // A method file made before the second step has the first key only and keeps its result.
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Remove ladder noise", "True").IsApplied);
        Assert.IsFalse(parameter.AlignmentBaseParam.RemoveLadderNoise);
        Assert.AreEqual("Ladder noise cleanup: 'Remove ladder noise' (peak lists) on, 'Remove ladder noise at alignment' (aligned rows) off", LcmsProcess.DescribeLadderNoiseCleanup(parameter, 8));
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, Keys[0], "True").IsApplied);
        StringAssert.EndsWith(LcmsProcess.DescribeLadderNoiseCleanup(parameter, 4), "(peak lists) on, 'Remove ladder noise at alignment' (aligned rows) on");
        StringAssert.EndsWith(LcmsProcess.DescribeLadderNoiseCleanup(parameter, 3), "not run, it needs 4 files or more");
        parameter.TogetherWithAlignment = false;
        StringAssert.EndsWith(LcmsProcess.DescribeLadderNoiseCleanup(parameter, 8), "not run, there is no alignment");
        parameter.CompoundListInTargetMode = new List<MoleculeMsReference> { new() };
        Assert.IsNull(LcmsProcess.DescribeLadderNoiseCleanup(parameter, 8), "Listed compounds are never cleaned.");
    }

    [TestMethod]
    public void TheTemplateNamesTheOtherStepAtEachKey() {
        var lines = MethodFileTemplate.Create(MethodFileMode.Lcms).Split('\n');
        string CommentsAbove(string line) => string.Join("\n", lines.Take(Array.IndexOf(lines, line)).Reverse().TakeWhile(text => text.StartsWith("#", StringComparison.Ordinal)));
        StringAssert.Contains(CommentsAbove("Remove ladder noise: False"), "Remove ladder noise at alignment");
        StringAssert.Contains(CommentsAbove(Keys[0] + ": False"), "only when its own key is True");
    }

    [DataTestMethod]
    [DataRow("Remove ladder noise at alignment", "sometimes")]
    [DataRow("Alignment ladder noise maximum rise", "81")]
    [DataRow("Alignment ladder noise maximum rise", "NaN")]
    [DataRow("Alignment ladder noise maximum files", "0")]
    [DataRow("Alignment ladder noise maximum files", "1.5")]
    [DataRow("Alignment ladder noise minimum rows", "2")]
    public void AValueOutOfRangeIsRefused(string key, string value) {
        var parameter = new MsdialLcmsParameter();
        var before = parameter.ParametersAsText();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, key, value).IsUnusableValue);
        CollectionAssert.AreEqual(before, parameter.ParametersAsText());
    }

    private static string[] Report(MsdialLcmsParameter parameter) =>
        parameter.ParametersAsText().Where(line => Keys.Any(key => line.StartsWith(key + ":", StringComparison.Ordinal))).ToArray();
}
