using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

[TestClass]
public class TailingPeakCleanupSettingTests
{
    [TestMethod]
    public void SettingStartsOffAndCommitsOnlyWhenRequested() {
        var parameter = new PeakPickBaseParameter();
        var model = new PeakPickBaseParameterModel(parameter);
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        Assert.IsFalse(viewModel.RemoveTailingPeakArtifacts.Value);
        viewModel.RemoveTailingPeakArtifacts.Value = true;
        viewModel.TailingPeakCleanupStrength.Value = TailingPeakCleanupStrength.Strong;
        Assert.IsFalse(parameter.RemoveTailingPeakArtifacts, "Editing is buffered.");
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, parameter.TailingPeakCleanupStrength);
        model.Commit();
        Assert.IsTrue(parameter.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Strong, parameter.TailingPeakCleanupStrength);
    }

    [TestMethod]
    public void TemplateLoadTransfersTheCleanupChoice() {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        model.LoadParameter(new PeakPickBaseParameter { RemoveTailingPeakArtifacts = true, TailingPeakCleanupStrength = TailingPeakCleanupStrength.Balanced });
        Assert.IsTrue(model.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Balanced, model.TailingPeakCleanupStrength);
        model.LoadParameter(new PeakPickBaseParameter());
        Assert.IsFalse(model.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, model.TailingPeakCleanupStrength);
    }
}
