using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// The LC-MS factory gives its aligner the raw-spectra prefetch the host set, and none unless one is set.
/// </summary>
[TestClass]
public class LcmsAlignmentSpectraPrefetchTests
{
    [TestMethod]
    public void TheAlignerHasNoPrefetchUnlessTheHostSetsOne() {
        var factory = Factory();

        Assert.AreSame(PrefetchSettings.Off, factory.SpectraPrefetch);
        Assert.AreSame(PrefetchSettings.Off, factory.CreatePeakAligner().SpectraPrefetch);
    }

    [TestMethod]
    public void TheAlignerIsGivenThePrefetchTheHostSet() {
        var settings = new PrefetchSettings(3, () => 1L << 40, interactiveHost: false);
        var factory = Factory();
        factory.SpectraPrefetch = settings;

        Assert.AreSame(settings, factory.CreatePeakAligner().SpectraPrefetch);
    }

    [TestMethod]
    public void AtTheGuiDefaultOfTwoThreadsNothingIsPrefetched() {
        var parameter = new MsdialLcmsParameter();
        Assert.AreEqual(2, parameter.ProcessBaseParam.NumThreads, "the GUI default");

        var settings = AlignmentSpectraPrefetch.ForHost(parameter.ProcessBaseParam, interactiveHost: true);

        if (AlignmentSpectraPrefetch.DepthOverride() is null) {
            Assert.AreEqual(0, settings.Depth);
        }
        Assert.IsTrue(settings.InteractiveHost);
    }

    private static LcmsAlignmentProcessFactory Factory() {
        var parameter = new MsdialLcmsParameter { IonMode = IonMode.Positive, MachineCategory = MachineCategory.LCMS, };
        var storage = new MsdialLcmsDataStorage { MsdialLcmsParameter = parameter, DataBases = DataBaseStorage.CreateEmpty(), };
        return new LcmsAlignmentProcessFactory(storage, FacadeMatchResultEvaluator.FromDataBases(storage.DataBases));
    }
}
