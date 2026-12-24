using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public class JoinDividedRowsMethodTests
{
    private const string Key = "Join divided rows at alignment";

    [TestMethod]
    public void TheLcmsTemplateOffersItOff() {
        StringAssert.Contains(MethodFileTemplate.Create(MethodFileMode.Lcms), "\n" + Key + ": False\n");
    }

    [TestMethod]
    public void TheMethodFileSwitchesItOnAndTheLogSaysWhatTheRunDoes() {
        var parameter = new MsdialLcmsParameter();
        Assert.IsNull(LcmsProcess.DescribeDividedRowJoin(parameter, isAlignmentLightMode: false));

        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, Key, "sometimes").IsUnusableValue);
        Assert.IsFalse(parameter.AlignmentBaseParam.JoinDividedRows);
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, Key, "True").IsApplied);
        Assert.IsTrue(parameter.AlignmentBaseParam.JoinDividedRows);

        StringAssert.EndsWith(LcmsProcess.DescribeDividedRowJoin(parameter, isAlignmentLightMode: false), ": on");
        StringAssert.Contains(LcmsProcess.DescribeDividedRowJoin(parameter, isAlignmentLightMode: true), "not run, the alignment light mode");
        parameter.TogetherWithAlignment = false;
        StringAssert.EndsWith(LcmsProcess.DescribeDividedRowJoin(parameter, isAlignmentLightMode: false), "not run, there is no alignment");
    }
}
