using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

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
    public void LcmsTemplateOffersCleanupDisabledWithItsExperimentalWarning() {
        var template = MethodFileTemplate.Create(MethodFileMode.Lcms);
        StringAssert.Contains(template, "Remove tailing peak artifacts: False");
        StringAssert.Contains(template, "Tailing peak cleanup strength: Conservative");
        StringAssert.Contains(template, "May remove weak coeluting peaks");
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
    [DataRow("999")]
    [DataRow("Strongest")]
    public void InvalidStrengthDoesNotChangeSettings(string value) {
        var parameter = new MsdialLcmsParameter();
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, "Tailing peak cleanup strength", value).IsUnusableValue);
        Assert.AreEqual(0, (int)parameter.TailingPeakCleanupStrength);
    }
}
