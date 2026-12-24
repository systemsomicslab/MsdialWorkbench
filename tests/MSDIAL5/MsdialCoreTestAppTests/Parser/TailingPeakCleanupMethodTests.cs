using CompMs.App.MsdialConsole.Parser;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.Linq;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public class TailingPeakCleanupMethodTests
{
    [DataTestMethod]
    [DataRow("True", true)]
    [DataRow("False", false)]
    public void ConsoleReadsTheOptInKey(string value, bool expected) {
        var parameter = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Remove tailing peak artifacts", value).IsApplied);
        Assert.AreEqual(expected, parameter.RemoveTailingPeakArtifacts);
    }

    [TestMethod]
    public void InvalidValueDoesNotEnableCleanup() {
        var parameter = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Remove tailing peak artifacts", "sometimes").IsUnusableValue);
        Assert.IsFalse(parameter.RemoveTailingPeakArtifacts);
    }

    [TestMethod]
    public void LcmsTemplateOffersCleanupDisabledWithItsWarning() {
        var template = MethodFileTemplate.Create(MethodFileMode.Lcms);
        StringAssert.Contains(template, "Remove tailing peak artifacts: False");
        StringAssert.Contains(template, "Tailing peak cleanup strength: Conservative");
        StringAssert.Contains(template, "May remove weak coeluting peaks");
        StringAssert.Contains(template, "\nTailing peak maximum height:\n");
        Assert.IsFalse(template.Contains("xperimental post-detection"), template);
        Assert.IsFalse(MethodFileTemplate.Create(MethodFileMode.Dims).Contains("Remove tailing peak artifacts:"));
    }

    [DataTestMethod]
    [DataRow("Conservative", 0)]
    [DataRow("balanced", 1)]
    [DataRow("Strong", 2)]
    public void StrengthIsReadIndependentlyOfEnableFlag(string value, int expected) {
        var parameter = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Tailing peak cleanup strength", value).IsApplied);
        Assert.AreEqual(expected, (int)parameter.TailingPeakCleanupStrength);
        Assert.IsFalse(parameter.RemoveTailingPeakArtifacts);
    }

    [DataTestMethod]
    [DataRow("Tailing peak maximum height", "35.5", 100d)]
    [DataRow("Tailing peak maximum prominence", "45", 100d)]
    [DataRow("Tailing peak maximum width", "120", 1000d)]
    [DataRow("Tailing peak maximum distance", "7.5", 100d)]
    [DataRow("Tailing peak minimum decline", "0", 100d)]
    [DataRow("Tailing peak minimum raw support", "5", 1000d)]
    public void EachLimitIsReadAndRefusedOutsideItsRange(string key, string value, double upperBound) {
        var parameter = new MsdialLcmsParameter();
        foreach (var refused in new[] { "-0.1", (upperBound + 1).ToString(CultureInfo.InvariantCulture), "NaN", "twenty" }) {
            Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, key, refused).IsUnusableValue, refused);
        }
        Assert.IsFalse(Limits(parameter).Any(limit => limit.HasValue), "A refused value must not be set.");
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, key, value).IsApplied);
        Assert.AreEqual(double.Parse(value, CultureInfo.InvariantCulture), Limits(parameter).Single(limit => limit.HasValue));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ANumberWinsOverTheStrengthWhereverTheLinesStand(bool strengthFirst) {
        var parameter = new MsdialLcmsParameter();
        var lines = new[] { ("Tailing peak cleanup strength", "Strong"), ("Tailing peak maximum height", "35") };
        foreach (var (key, value) in strengthFirst ? lines : lines.Reverse()) {
            Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, key, value).IsApplied);
        }
        var limits = parameter.PeakPickBaseParam.GetTailingPeakCleanupOptions();
        Assert.AreEqual(35d, limits.MaxHeightPercent);
        Assert.AreEqual(60d, limits.MaxProminencePercent);
    }

    [TestMethod]
    public void TheParameterReportReadsBackToTheSameLimits() {
        var parameter = new MsdialLcmsParameter { TailingPeakCleanupStrength = TailingPeakCleanupStrength.Balanced };
        parameter.PeakPickBaseParam.TailingPeakMaxDistance = 7.25;
        var restored = new MsdialLcmsParameter();
        foreach (var line in parameter.ParametersAsText().Where(line => line.StartsWith("Tailing peak ", StringComparison.Ordinal))) {
            var parts = line.Split(new[] { ": " }, StringSplitOptions.None);
            Assert.IsTrue(ConfigParser.ReadCommonParameter(restored, parts[0], parts[1]).IsApplied, line);
        }
        CollectionAssert.AreEqual(new double?[] { 30, 40, 100, 7.25, 8, 3 }, Limits(restored));
    }

    private static double?[] Limits(MsdialLcmsParameter parameter) {
        var pick = parameter.PeakPickBaseParam;
        return new[] {
            pick.TailingPeakMaxHeightPercent, pick.TailingPeakMaxProminencePercent, pick.TailingPeakMaxWidthPercent,
            pick.TailingPeakMaxDistance, pick.TailingPeakMinDeclinePercent, pick.TailingPeakMinRawSupport,
        };
    }

    [DataTestMethod]
    [DataRow("999")]
    [DataRow("Strongest")]
    public void InvalidStrengthDoesNotChangeSettings(string value) {
        var parameter = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Tailing peak cleanup strength", value).IsUnusableValue);
        Assert.AreEqual(0, (int)parameter.TailingPeakCleanupStrength);
    }
}
