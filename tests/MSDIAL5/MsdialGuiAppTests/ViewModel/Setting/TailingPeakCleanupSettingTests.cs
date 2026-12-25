using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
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
        viewModel.TailingPeakCleanupPreset.Value = viewModel.TailingPeakCleanupPresets.Single(preset => preset.Label == "Strong");
        Assert.IsFalse(parameter.RemoveTailingPeakArtifacts, "Editing is buffered.");
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, parameter.TailingPeakCleanupStrength);
        model.Commit();
        Assert.IsTrue(parameter.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Strong, parameter.TailingPeakCleanupStrength);
    }

    [TestMethod]
    public void PresetFillsTheNumbersAndAChangedNumberIsCustom() {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        string[] Shown() => new[] {
            viewModel.TailingPeakMaxHeight.Value, viewModel.TailingPeakMaxProminence.Value, viewModel.TailingPeakMaxWidth.Value,
            viewModel.TailingPeakMaxDistance.Value, viewModel.TailingPeakMinDecline.Value, viewModel.TailingPeakMinRawSupport.Value,
        };
        Assert.AreEqual("Conservative", viewModel.TailingPeakCleanupPreset.Value.Label);
        CollectionAssert.AreEqual(new[] { "20", "20", "50", "6", "10", "3" }, Shown());

        viewModel.TailingPeakCleanupPreset.Value = viewModel.TailingPeakCleanupPresets.Single(preset => preset.Label == "Balanced");
        CollectionAssert.AreEqual(new[] { "30", "40", "100", "8", "8", "3" }, Shown());

        viewModel.TailingPeakMaxWidth.Value = "120";
        Assert.AreEqual("Custom", viewModel.TailingPeakCleanupPreset.Value.Label);
        CollectionAssert.AreEqual(new[] { "30", "40", "120", "8", "8", "3" }, Shown());

        viewModel.TailingPeakCleanupPreset.Value = viewModel.TailingPeakCleanupPresets.Single(preset => preset.Label == "Strong");
        CollectionAssert.AreEqual(new[] { "50", "60", "150", "10", "4", "3" }, Shown());
        viewModel.TailingPeakCleanupPreset.Value = viewModel.TailingPeakCleanupPresets.Single(preset => preset.Label == "Custom");
        CollectionAssert.AreEqual(new[] { "50", "60", "150", "10", "4", "3" }, Shown(), "Custom keeps the numbers for editing.");
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("-1")]
    [DataRow("101")]
    [DataRow("high")]
    public void ANumberOutOfRangeIsAnErrorAndNotStored(string value) {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        viewModel.TailingPeakMaxHeight.Value = value;
        Assert.IsTrue(viewModel.TailingPeakMaxHeight.HasErrors);
        Assert.IsFalse(viewModel.ObserveHasErrors.FirstAsync().Wait(), "Not used while the cleanup is off.");
        viewModel.RemoveTailingPeakArtifacts.Value = true;
        Assert.IsTrue(viewModel.ObserveHasErrors.FirstAsync().Wait());
        Assert.AreEqual(20d, model.TailingPeakMaxHeightPercent);
        viewModel.TailingPeakMaxHeight.Value = "25";
        Assert.IsFalse(viewModel.ObserveHasErrors.FirstAsync().Wait());
        Assert.AreEqual(25d, model.TailingPeakMaxHeightPercent);
    }

    [TestMethod]
    public void OpeningAnOldProjectShowsTheNumbersOfItsStrength() {
        var parameter = new PeakPickBaseParameter { RemoveTailingPeakArtifacts = true, TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong };
        var model = new PeakPickBaseParameterModel(parameter);
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        Assert.AreEqual("Strong", viewModel.TailingPeakCleanupPreset.Value.Label);
        Assert.AreEqual("4", viewModel.TailingPeakMinDecline.Value);
        Assert.IsNull(parameter.TailingPeakMinDeclinePercent, "Opening does not write.");
    }

    [TestMethod]
    public void TemplateLoadTransfersTheCleanupChoice() {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        model.LoadParameter(new PeakPickBaseParameter { RemoveTailingPeakArtifacts = true, TailingPeakCleanupStrength = TailingPeakCleanupStrength.Balanced });
        Assert.IsTrue(model.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Balanced, model.TailingPeakCleanupStrength);
        Assert.AreEqual(30d, model.TailingPeakMaxHeightPercent);
        model.LoadParameter(new PeakPickBaseParameter());
        Assert.IsFalse(model.RemoveTailingPeakArtifacts);
        Assert.AreEqual(TailingPeakCleanupStrength.Conservative, model.TailingPeakCleanupStrength);
        Assert.AreEqual(20d, model.TailingPeakMaxHeightPercent);
    }
}
