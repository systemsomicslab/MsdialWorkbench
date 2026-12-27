using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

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
        Assert.IsNull(LcmsProcess.DescribeDividedRowJoin(parameter));

        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, Key, "sometimes").IsUnusableValue);
        Assert.IsFalse(parameter.AlignmentBaseParam.JoinDividedRows);
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, Key, "True").IsApplied);
        Assert.IsTrue(parameter.AlignmentBaseParam.JoinDividedRows);

        StringAssert.EndsWith(LcmsProcess.DescribeDividedRowJoin(parameter), ": on");
        parameter.TogetherWithAlignment = false;
        StringAssert.EndsWith(LcmsProcess.DescribeDividedRowJoin(parameter), "not run, there is no alignment");
    }

    [TestMethod]
    [DataRow(MethodFileMode.Gcms)]
    [DataRow(MethodFileMode.Dims)]
    [DataRow(MethodFileMode.Imms)]
    [DataRow(MethodFileMode.Lcimms)]
    public void TheOtherModesDoNotOfferItAndSayItHasNoEffect(MethodFileMode mode) {
        Assert.IsFalse(MethodFileTemplate.Create(mode).Contains(Key, StringComparison.OrdinalIgnoreCase));

        ParameterBase parameter = mode switch
        {
            MethodFileMode.Gcms => new MsdialGcmsParameter(),
            MethodFileMode.Dims => new MsdialDimsParameter(),
            MethodFileMode.Imms => new MsdialImmsParameter(),
            _ => new MsdialLcImMsParameter(),
        };
        Assert.IsTrue(ConfigParser.ReadCommonParameter(parameter, Key, "True").IsNotApplicable);
        Assert.IsFalse(parameter.AlignmentBaseParam.JoinDividedRows);
    }
}
