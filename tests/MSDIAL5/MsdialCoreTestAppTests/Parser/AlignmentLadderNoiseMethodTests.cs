using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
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
        foreach (var line in new[] { Keys[0] + ": False", Keys[1] + ": 40", Keys[2] + ": 2", Keys[3] + ": 10" }) {
            StringAssert.Contains(template, "\n" + line + "\n");
        }
    }

    [TestMethod]
    public void TheParameterReportReadsBackToTheSameSettings() {
        var parameter = new MsdialLcmsParameter();
        parameter.AlignmentBaseParam.RemoveLadderNoise = true;
        parameter.AlignmentBaseParam.LadderNoiseMaxRisePercent = 32.5;
        parameter.AlignmentBaseParam.LadderNoiseMaxFiles = 3;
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
