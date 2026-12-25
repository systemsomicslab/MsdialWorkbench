using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

[TestClass]
public class LadderNoiseCleanupSettingTests
{
    [TestMethod]
    public void ItIsOffWithTheDefaultsShownAndEditingIsBuffered() {
        // A project made before the setting has none of its values.
        var parameter = new PeakPickBaseParameter {
            LadderNoiseMinRippleRatio = null, LadderNoiseMaxProminencePercent = null, LadderNoiseRippleWindow = null, LadderNoiseMinRipples = null,
            RemoveRegularLadders = null, RegularLadderMinPeaks = null, RegularLadderMaxSpacingVariationPercent = null,
        };
        var model = new PeakPickBaseParameterModel(parameter);
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        Assert.IsFalse(viewModel.RemoveLadderNoise.Value);
        Assert.IsTrue(viewModel.RemoveRegularLadders.Value);
        CollectionAssert.AreEqual(new[] { "2.5", "30", "120", "5", "9", "10" }, new[] {
            viewModel.LadderNoiseMinRippleRatio.Value, viewModel.LadderNoiseMaxProminence.Value, viewModel.LadderNoiseRippleWindow.Value,
            viewModel.LadderNoiseMinRipples.Value, viewModel.RegularLadderMinPeaks.Value, viewModel.RegularLadderMaxSpacingVariation.Value,
        });

        viewModel.RemoveLadderNoise.Value = true;
        viewModel.LadderNoiseMinRippleRatio.Value = "3";
        viewModel.LadderNoiseRippleWindow.Value = "60";
        viewModel.RemoveRegularLadders.Value = false;
        Assert.IsFalse(parameter.RemoveLadderNoise);
        Assert.IsNull(parameter.LadderNoiseRippleWindow);
        model.Commit();
        Assert.IsTrue(parameter.RemoveLadderNoise);
        Assert.AreEqual(3d, parameter.LadderNoiseMinRippleRatio);
        Assert.AreEqual(60, parameter.LadderNoiseRippleWindow);
        Assert.AreEqual(false, parameter.RemoveRegularLadders);
        Assert.AreEqual(9, parameter.RegularLadderMinPeaks);
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("29")]
    [DataRow("60.5")]
    [DataRow("99999999999")]
    public void AWindowThatCannotBeUsedIsAnErrorOnlyWhileTheCleanupIsOn(string value) {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        viewModel.LadderNoiseRippleWindow.Value = value;
        Assert.IsTrue(viewModel.LadderNoiseRippleWindow.HasErrors);
        Assert.IsFalse(viewModel.ObserveHasErrors.FirstAsync().Wait());
        viewModel.RemoveLadderNoise.Value = true;
        Assert.IsTrue(viewModel.ObserveHasErrors.FirstAsync().Wait());
        Assert.AreEqual(120, model.LadderNoiseRippleWindow);
    }

    [TestMethod]
    public void ANumberOfTheRegularLaddersCountsOnlyWhileTheyAreRemoved() {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        using var viewModel = new PeakDetectionSettingViewModel(new PeakDetectionSettingModel(model, ProcessOption.All), Observable.Return(true));
        viewModel.RemoveLadderNoise.Value = true;
        viewModel.RegularLadderMaxSpacingVariation.Value = "31";
        Assert.IsTrue(viewModel.ObserveHasErrors.FirstAsync().Wait());
        viewModel.RemoveRegularLadders.Value = false;
        Assert.IsFalse(viewModel.ObserveHasErrors.FirstAsync().Wait());
    }

    [TestMethod]
    public void TemplateLoadTransfersTheCleanup() {
        var model = new PeakPickBaseParameterModel(new PeakPickBaseParameter());
        model.LoadParameter(new PeakPickBaseParameter { RemoveLadderNoise = true, LadderNoiseMinRipples = 7 });
        Assert.IsTrue(model.RemoveLadderNoise);
        Assert.AreEqual(7, model.LadderNoiseMinRipples);
        model.LoadParameter(new PeakPickBaseParameter());
        Assert.IsFalse(model.RemoveLadderNoise);
        Assert.AreEqual(5, model.LadderNoiseMinRipples);
    }
}
