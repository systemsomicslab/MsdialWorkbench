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
        StringAssert.Contains(template, "May remove weak coeluting peaks");
        Assert.IsFalse(MethodFileTemplate.Create(MethodFileMode.Dims).Contains("Remove tailing peak artifacts:"));
    }
}
